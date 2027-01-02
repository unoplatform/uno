#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Uno.Foundation.Logging;

namespace Microsoft.UI.Xaml.Automation.Peers;

public partial class RichEditBoxAutomationPeer
{
	internal static AutomationProperty IsSpellCheckEnabledProperty { get; } = new();

	private List<RichEditBoxTextObjectAutomationPeer> _textObjectPeers = new();
	private HashSet<RichEditBoxTextObjectAutomationPeer> _textObjectPeerSet = new();
	private bool _textObjectCacheInitialized;
	private long _textObjectCacheVersion = -1;
	private int _textObjectIdentityLookupCount;
	private List<RichEditBoxSpellingErrorAutomationPeer> _spellingErrorPeers = new();
	private HashSet<RichEditBoxSpellingErrorAutomationPeer> _spellingErrorPeerSet = new();
	private bool _spellingErrorCacheInitialized;
	private (TextBlock? Block, long LayoutVersion) _spellingErrorSource = (null, -1);
	// The display block and its layout version when the text was last edited: a layout of that block up to that version
	// has the old positions. Another block (the template re-applied) has none of them.
	private (TextBlock? Block, long LayoutVersion) _spellingEditMark = (null, long.MinValue);
	private TextBlock? _structurePendingBlock;
	// A structure change since the last StructureChanged raised, for the one raised when the display has drawn.
	private bool _structureChangePending;

	private readonly record struct TextObjectKey(
		RichEditTextObjectKind Kind,
		RichEditTextObjectIdentity Identity);

	private readonly record struct SpellingErrorKey(
		int Start,
		int End,
		string Text);

	internal int TextObjectIdentityLookupCount => _textObjectIdentityLookupCount;

	private IList<AutomationPeer> GetTextObjectChildrenCore()
	{
		RefreshAccessibilityPeers();
		if (_textObjectPeers.Count == 0 && _spellingErrorPeers.Count == 0)
		{
			return Array.Empty<AutomationPeer>();
		}

		var children = new List<AutomationPeer>(_textObjectPeers.Count + _spellingErrorPeers.Count);
		children.AddRange(_textObjectPeers);
		children.AddRange(_spellingErrorPeers);
		return children;
	}

	private bool RefreshAccessibilityPeers()
	{
		var textObjectsChanged = RefreshTextObjectPeers();
		var spellingErrorsChanged = RefreshSpellingErrorPeers();
		var changed = textObjectsChanged || spellingErrorsChanged;
		if (changed && _structurePendingBlock is not null)
		{
			// A query refreshed before the display drew: the event raised then must still report it.
			_structureChangePending = true;
		}
		return changed;
	}

	internal IRawElementProviderSimple[] GetSpellingErrorAnnotations(int start, int end)
	{
		RefreshAccessibilityPeers();
		if (_spellingErrorPeers.Count == 0)
		{
			return Array.Empty<IRawElementProviderSimple>();
		}

		var annotations = new List<IRawElementProviderSimple>();
		foreach (var peer in _spellingErrorPeers)
		{
			var info = peer.Info;
			var intersects = start == end
				? info.Start <= start && start < info.End
				: info.Start < end && info.End > start;
			if (intersects)
			{
				annotations.Add(new IRawElementProviderSimple(peer));
			}
		}

		return annotations.Count == 0
			? Array.Empty<IRawElementProviderSimple>()
			: annotations.ToArray();
	}

	internal IRawElementProviderSimple[] GetTextObjectChildren(int start, int end)
	{
		RefreshAccessibilityPeers();
		if (_textObjectPeers.Count == 0)
		{
			return Array.Empty<IRawElementProviderSimple>();
		}

		var children = new List<IRawElementProviderSimple>();
		foreach (var peer in _textObjectPeers)
		{
			var info = peer.Info;
			var intersects = start == end
				? info.Start <= start && start < info.End
				: info.Start < end && info.End > start;
			if (intersects)
			{
				children.Add(new IRawElementProviderSimple(peer));
			}
		}

		return children.ToArray();
	}

	internal bool TryGetTextObjectRange(AutomationPeer child, out int start, out int end)
	{
		RefreshAccessibilityPeers();
		if (child is RichEditBoxTextObjectAutomationPeer textObjectPeer
			&& _textObjectPeerSet.Contains(textObjectPeer))
		{
			return textObjectPeer.TryGetRange(out start, out end);
		}

		start = 0;
		end = 0;
		return false;
	}

	internal bool TryGetSpellingAnnotationRange(AutomationPeer child, out int start, out int end)
	{
		RefreshAccessibilityPeers();
		if (child is RichEditBoxSpellingErrorAutomationPeer spellingErrorPeer
			&& _spellingErrorPeerSet.Contains(spellingErrorPeer))
		{
			return spellingErrorPeer.TryGetRange(out start, out end);
		}

		start = 0;
		end = 0;
		return false;
	}

	internal bool TryGetEnclosingTextObject(int start, int end, out RichEditBoxTextObjectAutomationPeer textObject)
	{
		RefreshAccessibilityPeers();
		RichEditBoxTextObjectAutomationPeer? bestMatch = null;
		var bestLength = int.MaxValue;
		foreach (var peer in _textObjectPeers)
		{
			var info = peer.Info;
			var contains = start == end
				? info.Start <= start && start < info.End
				: info.Start <= start && end <= info.End;
			var length = info.End - info.Start;
			if (contains && length < bestLength)
			{
				bestMatch = peer;
				bestLength = length;
			}
		}

		textObject = bestMatch!;
		return bestMatch is not null;
	}

	internal void OnDocumentAccessibilityChanged()
	{
		InvalidatePeer();

		// The children are refreshed when a client asks for them (or for a range). For a client listening for structure
		// changes, they are refreshed and the change raised now, or, while the display has a layout to run (an edit),
		// once it has run: the spelling errors come from the layout. Layout runs for a box that isn't drawn (hidden,
		// clipped out, a minimized window); one out of the tree or collapsed is laid out when it is back.
		if (!ListenerExistsHelper(AutomationEvents.StructureChanged)
			|| Owner is not RichEditBox { AccessibilityDisplayBlock: { } block })
		{
			return;
		}

		if (IsLayoutPending(block))
		{
			if (!ReferenceEquals(_structurePendingBlock, block))
			{
				// A block replaced before it was laid out (the template re-applied) won't be: wait for the current one.
				if (_structurePendingBlock is { } replaced)
				{
					replaced.LayoutUpdated -= OnDisplayBlockLaidOut;
				}
				_structurePendingBlock = block;
				block.LayoutUpdated += OnDisplayBlockLaidOut;
			}
		}
		else if (_structurePendingBlock is null)
		{
			// No layout is coming for this change (spell check toggled, nothing to re-measure): raise it now.
			RaiseStructureChangedIfChanged();
		}
	}

	// The display has a layout to run: it is measure-dirty, or hasn't laid out the last edit yet.
	private bool IsLayoutPending(TextBlock block)
		=> block.IsMeasureDirty
			|| (ReferenceEquals(block, _spellingEditMark.Block) && block.TextLayoutVersion <= _spellingEditMark.LayoutVersion);

	private void RaiseStructureChangedIfChanged()
	{
		var changed = RefreshAccessibilityPeers() || _structureChangePending;
		_structureChangePending = false;
		if (changed && ListenerExistsHelper(AutomationEvents.StructureChanged))
		{
			RaiseAutomationEvent(AutomationEvents.StructureChanged);
		}
	}

	// The template re-applied: a pending change waits for the new display block.
	internal void OnDisplayBlockReplaced()
	{
		if (_structurePendingBlock is { } pending
			&& Owner is RichEditBox { AccessibilityDisplayBlock: { } block }
			&& !ReferenceEquals(pending, block))
		{
			pending.LayoutUpdated -= OnDisplayBlockLaidOut;
			_structurePendingBlock = block;
			block.LayoutUpdated += OnDisplayBlockLaidOut;
		}
	}

	internal void RaiseIsSpellCheckEnabledPropertyChangedEvent(bool oldValue, bool newValue)
		=> RaisePropertyChangedEvent(IsSpellCheckEnabledProperty, oldValue, newValue);

	internal void RaisePlatformTextEditTextChangedEvent(
		AutomationTextEditChangeType changeType,
		IReadOnlyList<string> changedData)
	{
		var listener = AutomationPeerListener;
		if (listener is not null
			&& listener.ListenerExistsHelper(AutomationEvents.TextEditTextChanged))
		{
			listener.NotifyTextEditTextChangedEvent(this, changeType, changedData);
		}
	}

	private bool RefreshTextObjectPeers()
	{
		if (Owner is not RichEditBox owner)
		{
			foreach (var peer in _textObjectPeers)
			{
				peer.Invalidate();
			}
			_textObjectPeers.Clear();
			_textObjectPeerSet.Clear();
			_textObjectCacheInitialized = true;
			return true;
		}

		var version = owner.Document.AutomationVersion;
		if (_textObjectCacheInitialized && _textObjectCacheVersion == version)
		{
			return false;
		}

		var objects = owner.Document.GetAutomationTextObjects();
		_textObjectIdentityLookupCount = 0;
		var unmatched = new Dictionary<TextObjectKey, Queue<RichEditBoxTextObjectAutomationPeer>>();
		foreach (var peer in _textObjectPeers)
		{
			var key = new TextObjectKey(peer.Info.Kind, peer.Info.Identity);
			if (!unmatched.TryGetValue(key, out var queue))
			{
				queue = new Queue<RichEditBoxTextObjectAutomationPeer>();
				unmatched.Add(key, queue);
			}
			queue.Enqueue(peer);
		}

		var next = new List<RichEditBoxTextObjectAutomationPeer>(objects.Count);
		var structureChanged = !_textObjectCacheInitialized && objects.Count != 0;
		foreach (var info in objects)
		{
			_textObjectIdentityLookupCount++;
			RichEditBoxTextObjectAutomationPeer? match = null;
			var key = new TextObjectKey(info.Kind, info.Identity);
			if (unmatched.TryGetValue(key, out var queue) && queue.Count > 0)
			{
				match = queue.Dequeue();
				if (queue.Count == 0)
				{
					unmatched.Remove(key);
				}
			}

			if (match is null)
			{
				match = info.Kind switch
				{
					RichEditTextObjectKind.Link => new RichEditBoxLinkAutomationPeer(owner, info),
					RichEditTextObjectKind.Image => new RichEditBoxImageAutomationPeer(owner, info),
					_ => throw new InvalidOperationException($"Unsupported RichEditBox text object kind: {info.Kind}."),
				};
				match.SetParent(this);
				structureChanged = true;
			}
			else
			{
				match.Update(info);
			}

			next.Add(match);
		}

		if (unmatched.Count != 0)
		{
			structureChanged = true;
			foreach (var queue in unmatched.Values)
			{
				while (queue.Count > 0)
				{
					var stale = queue.Dequeue();
					stale.Invalidate();
					stale.SetParent(null);
				}
			}
		}

		if (!structureChanged && _textObjectPeers.Count == next.Count)
		{
			for (var i = 0; i < next.Count; i++)
			{
				if (!ReferenceEquals(_textObjectPeers[i], next[i]))
				{
					structureChanged = true;
					break;
				}
			}
		}

		_textObjectPeers = next;
		_textObjectPeerSet = new HashSet<RichEditBoxTextObjectAutomationPeer>(next);
		_textObjectCacheInitialized = true;
		_textObjectCacheVersion = version;
		foreach (var peer in next)
		{
			peer.RaisePendingPropertyChanges();
		}
		return structureChanged;
	}

	private bool RefreshSpellingErrorPeers()
	{
		if (Owner is not RichEditBox owner)
		{
			foreach (var peer in _spellingErrorPeers)
			{
				peer.Invalidate();
				peer.SetParent(null);
			}
			var hadPeers = _spellingErrorPeers.Count != 0 || !_spellingErrorCacheInitialized;
			_spellingErrorPeers.Clear();
			_spellingErrorPeerSet.Clear();
			_spellingErrorCacheInitialized = true;
			return hadPeers;
		}

		// The annotations change only with the display's layout or the spell-check setting.
		var source = owner.AccessibilitySpellingSource;
		if (_spellingErrorCacheInitialized && source == _spellingErrorSource)
		{
			return false;
		}

		// A layout of the edited block made before the edit has the old positions: the peers, moved with the edit, stand
		// until the next one.
		if (source.Block is not null
			&& ReferenceEquals(source.Block, _spellingEditMark.Block)
			&& source.LayoutVersion <= _spellingEditMark.LayoutVersion)
		{
			return false;
		}
		_spellingErrorSource = source;

		var annotations = owner.GetAccessibilitySpellingAnnotations();
		var unmatched = new Dictionary<SpellingErrorKey, RichEditBoxSpellingErrorAutomationPeer>(_spellingErrorPeers.Count);
		var structureChanged = !_spellingErrorCacheInitialized && annotations.Count != 0;
		foreach (var peer in _spellingErrorPeers)
		{
			if (peer.TryGetRange(out var start, out var end) && unmatched.TryAdd(new SpellingErrorKey(start, end, peer.Info.Text), peer))
			{
				continue;
			}

			peer.SetParent(null);
			structureChanged = true;
		}

		var next = new List<RichEditBoxSpellingErrorAutomationPeer>(annotations.Count);
		foreach (var info in annotations)
		{
			if (unmatched.Remove(new SpellingErrorKey(info.Start, info.End, info.Text), out var match))
			{
				match.Update(info);
			}
			else
			{
				match = new RichEditBoxSpellingErrorAutomationPeer(owner, info);
				match.SetParent(this);
				structureChanged = true;
			}

			next.Add(match);
		}

		if (unmatched.Count != 0)
		{
			structureChanged = true;
			foreach (var stale in unmatched.Values)
			{
				stale.Invalidate();
				stale.SetParent(null);
			}
		}

		if (!structureChanged && _spellingErrorPeers.Count == next.Count)
		{
			for (var i = 0; i < next.Count; i++)
			{
				if (!ReferenceEquals(_spellingErrorPeers[i], next[i]))
				{
					structureChanged = true;
					break;
				}
			}
		}

		_spellingErrorPeers = next;
		_spellingErrorPeerSet = new HashSet<RichEditBoxSpellingErrorAutomationPeer>(next);
		_spellingErrorCacheInitialized = true;
		return structureChanged;
	}

	/// <summary>
	/// Moves the spelling errors with a text edit, so a word the edit didn't touch keeps its peer, and one it touched
	/// (corrected, deleted, typed into, or in a paragraph the edit re-rendered) loses it. Called for every text change,
	/// before the display is laid out again.
	/// </summary>
	/// <remarks>
	/// A dropped peer leaves the list here rather than at the next refresh, so a client asking between the edit and
	/// the next layout (when it reacts to the text change) is never handed it, by any enumeration.
	/// </remarks>
	internal void OnDocumentTextEdited(global::Microsoft.UI.Text.RichEditTextDocument.RenderInvalidation? edit, TextBlock displayBlock)
	{
		_spellingEditMark = (displayBlock, displayBlock.TextLayoutVersion);
		List<RichEditBoxSpellingErrorAutomationPeer>? kept = null;
		for (var i = 0; i < _spellingErrorPeers.Count; i++)
		{
			var peer = _spellingErrorPeers[i];
			bool keep;
			if (!peer.TryGetRange(out var start, out var end) || edit is not { Full: false } range)
			{
				// Gone already, or the positions are unknown (edits merged, or the whole text replaced).
				keep = false;
			}
			else if (end <= Math.Min(range.OldStart, range.NewStart))
			{
				// Before the edit: unchanged.
				keep = true;
			}
			else if (start >= range.OldEnd)
			{
				peer.Move(range.NewEnd - range.OldEnd);
				keep = true;
			}
			else
			{
				keep = false;
			}

			if (keep)
			{
				kept?.Add(peer);
				continue;
			}

			kept ??= _spellingErrorPeers.GetRange(0, i);
			peer.Invalidate();
			peer.SetParent(null);
			_spellingErrorPeerSet.Remove(peer);
		}

		if (kept is not null)
		{
			_spellingErrorPeers = kept;
			if (ListenerExistsHelper(AutomationEvents.StructureChanged))
			{
				_structureChangePending = true;
			}
		}
	}

	// Raised after every layout pass while a change waits (LayoutUpdated has no sender).
	private void OnDisplayBlockLaidOut(object? sender, object e)
	{
		if (_structurePendingBlock is not { } block)
		{
			return;
		}

		// A pass that didn't lay the display out (another element's, or the box is collapsed): wait for the one that does.
		if (IsLayoutPending(block))
		{
			return;
		}

		block.LayoutUpdated -= OnDisplayBlockLaidOut;
		_structurePendingBlock = null;

		try
		{
			RaiseStructureChangedIfChanged();
		}
		catch (Exception error) when (global::Microsoft.UI.Text.RichEditTextDocument.FindFatalException(error) is null)
		{
			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error("Failed to refresh RichEditBox accessibility state.", error);
			}
		}
	}
}
