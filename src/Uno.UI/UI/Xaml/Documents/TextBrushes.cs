#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Microsoft.UI.Xaml.Documents;

/// <summary>
/// The brushes a TextBlock or RichTextBlock draws with that its inlines brought (an inline's own brush or an ancestor
/// inline's) or its text highlighters hold, each listened to once by the control. As in WinUI
/// (CMultiParentShareableDependencyObject::NWPropagateDirtyFlag), a brush changed in place (its Color, its Opacity, an
/// animation) dirties the text drawn with it: a brush only colors what is drawn, so the layers it colors record again
/// and the layout stays.
/// </summary>
/// <remarks>
/// A control has a set only while an inline has a brush of its own or a highlighter has a brush: a label and inlines that
/// inherit the control's brush, which the control listens to itself, cost no bytes. The set lives in a table keyed by the
/// control, so it goes with the control, and a brush holds its handler weakly, so a long-lived brush keeps no text alive.
/// </remarks>
internal sealed class TextBrushes
{
	private static readonly ConditionalWeakTable<FrameworkElement, TextBrushes> _sets = new();

	private const TextDrawLayers InkLayers = TextDrawLayers.Decorations | TextDrawLayers.Glyphs | TextDrawLayers.Top;

	// What a highlighter's brushes color, as the controls invalidate for a highlighter's change: the characters' fills
	// and their glyphs.
	private const TextDrawLayers HighlightLayers = TextDrawLayers.Fills | TextDrawLayers.Glyphs;

	private readonly FrameworkElement _owner;
	private readonly Dictionary<Brush, Registration> _registrations = new(ReferenceEqualityComparer.Instance);
	private Action? _onInkBrushChanged;
	private Action? _onHighlightBrushChanged;
	private Action? _onInkAndHighlightBrushChanged;

	// Set when the inlines, the highlighters or their brushes may have changed: the set is taken again when the control
	// draws next, once for any number of changes (a theme change replaces the brushes of every run).
	private bool _stale = true;

	// Flipped by each refresh; a registration whose mark wasn't reached is no longer drawn with.
	private bool _mark;

	private struct Registration
	{
		public IDisposable? Disposable;
		public TextDrawLayers Layers;
		public TextDrawLayers Seen;
		public bool Mark;
	}

	private TextBrushes(FrameworkElement owner) => _owner = owner;

	/// <summary>An inline's brush changed, to or from one of its own (a local, style or animated value, a link's state brush).</summary>
	internal static void OnOwnForegroundChanged(TextElement element, bool isOwn)
	{
		if (element.GetContainingFrameworkElement() is { } owner)
		{
			if (_sets.TryGetValue(owner, out var set))
			{
				set._stale = true;
			}
			else if (isOwn)
			{
				_sets.Add(owner, new TextBrushes(owner));
			}
		}
	}

	/// <summary>
	/// The inlines of <paramref name="owner"/> were taken again for a layout: some may have joined with a brush of their own,
	/// which sets no property on them, or left. A RichTextBlock lays its paragraphs out again on any change of its content.
	/// </summary>
	internal static void OnInlinesChanged(FrameworkElement owner, Inline[] leafInlines)
	{
		if (_sets.TryGetValue(owner, out var set))
		{
			set._stale = true;
		}
		else if (AnyOwnBrush(leafInlines))
		{
			_sets.Add(owner, new TextBrushes(owner));
		}
	}

	/// <summary>A highlighter of <paramref name="owner"/> came, went, or had its brush replaced.</summary>
	internal static void OnHighlightersChanged(FrameworkElement owner, IList<TextHighlighter> highlighters)
	{
		if (_sets.TryGetValue(owner, out var set))
		{
			set._stale = true;
		}
		else
		{
			for (var i = 0; i < highlighters.Count; i++)
			{
				if (highlighters[i] is { } highlighter && (highlighter.Background is not null || highlighter.Foreground is not null))
				{
					_sets.Add(owner, new TextBrushes(owner));
					return;
				}
			}
		}
	}

	/// <summary>
	/// The control's own brush was replaced. An inline that has its own brush only because it set the brush it inherited
	/// (which raises no change) now draws with a brush other than the control's.
	/// </summary>
	internal static void OnOwnerForegroundChanged(FrameworkElement owner)
	{
		if (_sets.TryGetValue(owner, out var set))
		{
			set._stale = true;
			return;
		}

		switch (owner)
		{
			case TextBlock { InlinesIfCreated: { } inlines } textBlock:
				OnInlinesChanged(textBlock, inlines.TraversedTree.leafTree);
				break;

			case RichTextBlock { Blocks: { } blocks } richTextBlock:
				for (var i = 0; i < blocks.Count; i++)
				{
					if (blocks[i] is Paragraph paragraph && AnyOwnBrush(paragraph.Inlines.TraversedTree.leafTree))
					{
						_sets.Add(richTextBlock, new TextBrushes(richTextBlock));
						return;
					}
				}
				break;
		}
	}

	/// <summary>Before <paramref name="owner"/> draws: listens to the brushes it draws with now.</summary>
	internal static void Update(FrameworkElement owner)
	{
		if (_sets.TryGetValue(owner, out var set) && set._stale)
		{
			set.Refresh();
		}
	}

	internal static bool ListensToForTesting(FrameworkElement owner, Brush brush)
	{
		Update(owner);
		return _sets.TryGetValue(owner, out var set) && set._registrations.ContainsKey(brush);
	}

	internal static bool HasSetForTesting(FrameworkElement owner) => _sets.TryGetValue(owner, out _);

	private void Refresh()
	{
		_mark = !_mark;
		IList<TextHighlighter>? highlighters = null;
		switch (_owner)
		{
			case TextBlock textBlock:
				// Taking the tree can report a change: the walk below sees it.
				var leaves = textBlock.Inlines.TraversedTree.leafTree;
				_stale = false;
				Visit(leaves);
				highlighters = textBlock.TextHighlighters;
				break;

			case RichTextBlock richTextBlock:
				_stale = false;
				var blocks = richTextBlock.Blocks;
				for (var i = 0; i < blocks.Count; i++)
				{
					if (blocks[i] is Paragraph paragraph)
					{
						Visit(paragraph.Inlines.TraversedTree.leafTree);
					}
				}
				highlighters = richTextBlock.TextHighlighters;
				break;
		}

		if (highlighters is not null)
		{
			for (var i = 0; i < highlighters.Count; i++)
			{
				Add(highlighters[i].Background, HighlightLayers);
				Add(highlighters[i].Foreground, HighlightLayers);
			}
		}

		foreach (var (brush, registration) in _registrations)
		{
			if (registration.Mark != _mark)
			{
				registration.Disposable?.Dispose();
				_registrations.Remove(brush);
			}
			else if (registration.Seen != registration.Layers)
			{
				// New, or now coloring other layers.
				ref var entry = ref CollectionsMarshal.GetValueRefOrNullRef(_registrations, brush);
				entry.Disposable?.Dispose();
				entry.Disposable = brush.RegisterInvalidateRender(GetHandler(entry.Seen));
				entry.Layers = entry.Seen;
			}
		}

		if (_registrations.Count == 0)
		{
			_sets.Remove(_owner);
		}
	}

	private void Visit(Inline[] leaves)
	{
		for (var i = 0; i < leaves.Length; i++)
		{
			if (leaves[i] is Run run && run.Foreground is { } brush && HasOwnBrush(run))
			{
				Add(brush, InkLayers);
			}
		}
	}

	private void Add(Brush? brush, TextDrawLayers layers)
	{
		if (brush is null)
		{
			return;
		}

		ref var registration = ref CollectionsMarshal.GetValueRefOrAddDefault(_registrations, brush, out _);
		if (registration.Mark != _mark)
		{
			registration.Mark = _mark;
			registration.Seen = 0;
		}
		registration.Seen |= layers;
	}

	private Action GetHandler(TextDrawLayers layers) => layers switch
	{
		InkLayers => _onInkBrushChanged ??= () => OnBrushChanged(InkLayers),
		HighlightLayers => _onHighlightBrushChanged ??= () => OnBrushChanged(HighlightLayers),
		_ => _onInkAndHighlightBrushChanged ??= () => OnBrushChanged(InkLayers | HighlightLayers),
	};

	private static bool AnyOwnBrush(Inline[] leafInlines)
	{
		for (var i = 0; i < leafInlines.Length; i++)
		{
			if (leafInlines[i] is Run run && HasOwnBrush(run))
			{
				return true;
			}
		}

		return false;
	}

	// Whether the run's brush comes from an inline rather than from the control, which listens to its own brush. A link's
	// state brushes are applied at animation precedence, so they count: a theme brush changed in place repaints the link.
	private static bool HasOwnBrush(Run run)
	{
		// The inline collections between an inline and its parent inline are on the way up too.
		for (var element = (object?)run; element is DependencyObject and not FrameworkElement; element = ((DependencyObject)element).GetParent())
		{
			if (element is TextElement textElement
				&& textElement.GetCurrentHighestValuePrecedence(TextElement.ForegroundProperty) < DependencyPropertyValuePrecedences.Inheritance)
			{
				return true;
			}
		}

		return false;
	}

	private void OnBrushChanged(TextDrawLayers layers)
	{
		switch (_owner)
		{
			case TextBlock textBlock:
				textBlock.InvalidateInk(layers);
				break;
			case RichTextBlock richTextBlock:
				richTextBlock.InvalidateInk(layers);
				break;
		}
	}
}
