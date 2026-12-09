// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference RichTextBlock_Partial.cpp, tag winui3/release/2.4.0, commit e8442d07a
#nullable enable

#pragma warning disable CS0109

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Uno.Disposables;
using Uno.Extensions;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml;
using Uno.UI.DataBinding;
using Uno.UI;
using System.Collections;
using System.Diagnostics;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;
using Windows.Foundation;
using Windows.UI.Input;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Automation.Peers;
using Uno;
using Uno.Foundation.Logging;
using Uno.UI.Helpers;
using Uno.UI.Helpers.Boxes;
using Uno.UI.Xaml;
using Uno.UI.Xaml.Input;

namespace Microsoft.UI.Xaml.Controls
{
	[ContentProperty(Name = nameof(Blocks))]
	public partial class RichTextBlock : FrameworkElement, IThemeChangeAware
	{
		private IDisposable? _foregroundBrushChangedSubscription;

		private bool _isPressed;
		private Range _selectionOnPointerPressed;

		private Hyperlink? _hyperlinkOver; // do not use: use HyperlinkOver instead
		private Hyperlink? HyperlinkOver
		{
			get => _hyperlinkOver;
			set
			{
				if (_hyperlinkOver != value)
				{
					_hyperlinkOver = value;
					UpdateProtectedCursor();
				}
			}
		}

		private bool _subscribeToPointerEvents;
		private Action? _foregroundChanged;
		private Range _selection;

		internal Range Selection
		{
			get => _selection;
			set => SetSelectionInternal(value);
		}

		// Sets the flat selection + raises SelectionChanged / updates SelectedText, without routing
		// back to the selection manager. Both the public setter (programmatic callers) and the
		// manager's container->flat OnSelectionChanged callback funnel through here.
		private void SetSelectionInternal(Range value)
		{
			if (_selection != value)
			{
				var drawn = _selection;
				_selection = value;
				// A banded page records again only the bands of the characters whose selected state changed.
				_selectionBandsInvalidated = InvalidateSelectionBands(drawn, value);
				OnSelectionChanged();
				_selectionBandsInvalidated = false;
			}
		}

		partial void OnSelectionChanged();
		partial void OnPointerReleasedForSelectionFlyout(PointerRoutedEventArgs e);

		public RichTextBlock()
		{
			IFrameworkElementHelper.Initialize(this);
			UpdateLastUsedTheme();

			Blocks = new BlockCollection();
			Blocks.SetParent(this);
			Blocks.VectorChanged += OnBlocksChanged;

			// IsTextSelectionEnabled defaults to true, so its changed callback never fires for the
			// default value - seed the cursor here or selectable text would keep the arrow.
			UpdateProtectedCursor();

			InitializePartial();
		}

		partial void InitializePartial();

		/// <summary>
		/// Gets the contents of the RichTextBlock.
		/// </summary>
		public BlockCollection Blocks { get; }

		internal override bool CanHaveChildren() => true;

		public new bool Focus(FocusState value) => base.Focus(value);

		public bool IsTextScaleFactorEnabled
		{
			get => (bool)GetValue(IsTextScaleFactorEnabledProperty);
			set => SetValue(IsTextScaleFactorEnabledProperty, value);
		}

		public static DependencyProperty IsTextScaleFactorEnabledProperty { get; } =
			DependencyProperty.Register(
				nameof(IsTextScaleFactorEnabled),
				typeof(bool),
				typeof(RichTextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: BoolBoxes.True,
					options: FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure
				)
			);

		protected override Automation.Peers.AutomationPeer OnCreateAutomationPeer()
			=> new Automation.Peers.RichTextBlockAutomationPeer(this);
		internal override bool IsFocusable =>
			IsVisible() &&
			(IsTextSelectionEnabled || IsTabStop || FocusProperties.GetCaretBrowsingModeEnable()) &&
			AreAllAncestorsVisible();

		private void OnBlocksChanged(global::Windows.Foundation.Collections.IObservableVector<Block> sender, global::Windows.Foundation.Collections.IVectorChangedEventArgs e)
		{
			InvalidateBlockContent();
		}

		internal void InvalidateBlockContent()
		{
			// Delete the cached collection of focusable children on any content change.
			// It gets repopulated on the next usage.
			_focusableChildrenCollection = null;

			// The links are found again on first use or at the next measure: a scan of every block per change made
			// adding N blocks cost N scans. Selectable text takes pointer input whatever its links.
			HyperlinkOver = null;
			ReleaseRemovedHyperlinks();
			_hyperlinksDirty = true;
			if (IsTextSelectionEnabled)
			{
				SubscribeToPointerEvents = true;
			}

			InvalidateRichTextBlock();

			// Clear selection, since content has changed selection start/end may no longer be valid. After the invalidation, as in
			// WinUI: before it, the view would format the new text against the old lines.
			ClearSelectionOnContentChangedPartial();
		}

		partial void ClearSelectionOnContentChangedPartial();

		// CRichTextBlock::InvalidateContent
		internal void InvalidateContent()
		{
			InvalidateRichTextBlockPartial();
			InvalidateMeasure();
		}

		private void InvalidateRichTextBlock() => InvalidateContent();

		partial void InvalidateRichTextBlockPartial();

		/// <summary>
		/// Gets the full plain text content of the RichTextBlock by concatenating all paragraph inlines.
		/// </summary>
		internal override string GetPlainText()
		{
			if (Blocks.Count == 0)
			{
				return string.Empty;
			}

			var parts = new List<string>();
			foreach (var paragraph in Blocks.OfType<Paragraph>())
			{
				parts.Add(string.Concat(paragraph.Inlines.Select(GetPlainTextOf)));
			}

			// Every paragraph is terminated, the last one included: each Paragraph's reserved
			// close position expands to a CRLF in the container's run model.
			return parts.Count == 0 ? string.Empty : string.Join("\r\n", parts) + "\r\n";
		}

		// InlineExtensions.GetText yields a bare LF for a LineBreak because the layout path uses it
		// as a flat character index space; the text a container reports uses CRLF.
		private static string GetPlainTextOf(Inline inline) => inline switch
		{
			Run run => run.Text ?? string.Empty,
			LineBreak => "\r\n",
			Span span => string.Concat(span.Inlines.Select(GetPlainTextOf)),
			_ => string.Empty,
		};

		#region Pointer events

		private static bool SupportsSelection(PointerRoutedEventArgs args)
			=> args.Pointer.PointerDeviceType is PointerDeviceType.Mouse;

		private static readonly RightTappedEventHandler OnRightTapped = (object sender, RightTappedRoutedEventArgs e) =>
		{
			if (sender is not RichTextBlock that || !that.IsTextSelectionEnabled)
			{
				return;
			}

			if (e.Handled)
			{
				return;
			}

			if (!that.IsFocused && !Internal.TextControlFlyoutHelper.IsOpen(that.ContextFlyout))
			{
				that.Focus(FocusState.Pointer);
			}
		};

		// CRichTextBlock::OnHolding: the selection manager's, which focuses the block for a touch hold.
		private protected override void OnHoldingClassHandler(HoldingRoutedEventArgs args)
		{
			if (IsTextSelectionEnabled && _pSelectionManager is { } manager && _pTextView is { } view)
			{
				manager.OnHolding(this, args, view);
			}
		}

		private static readonly PointerEventHandler OnPointerPressed = (object sender, PointerRoutedEventArgs e) =>
		{
			if (sender is not RichTextBlock that)
			{
				return;
			}

			if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed)
			{
				return;
			}

			that._isPressed = true;

			if (e.Pointer.PointerDeviceType is PointerDeviceType.Touch or PointerDeviceType.Pen)
			{
				that.FlyoutController.OnTouchPressed(e);
			}

			if (that.FindHyperlinkAt(e) is Hyperlink hyperlink)
			{
				if (!that.CapturePointer(e.Pointer))
				{
					return;
				}

				hyperlink.SetPointerPressed(e.Pointer);
				e.Handled = true;
				that.CompleteGesture();
			}
			else if (that.IsTextSelectionEnabled && that._pSelectionManager is { } manager && that._pTextView is { } view)
			{
				manager.OnPointerPressed(that, e, view);
			}
			else if (that.IsTextSelectionEnabled && SupportsSelection(e))
			{
				var point = e.GetCurrentPoint(that);
				var index = that.GetCharacterIndexAtPoint(point.Position);
				that._selectionOnPointerPressed = that.Selection;
				if (index >= 0)
				{
					that.Selection = new Range(index, index);
				}

				e.Handled = true;
				if (!Internal.TextControlFlyoutHelper.IsOpen(that.ContextFlyout))
				{
					that.Focus(FocusState.Pointer);
				}

				that.CapturePointer(e.Pointer);
			}
		};

		private static readonly PointerEventHandler OnPointerReleased = (object sender, PointerRoutedEventArgs e) =>
		{
			if (sender is not RichTextBlock that)
			{
				return;
			}

			if (that._isPressed && that.IsTextSelectionEnabled && that.FindHyperlinkAt(e) is { })
			{
				that.Selection = new Range(0, 0);
			}

			that._isPressed = false;

			if (that.IsCaptured(e.Pointer))
			{
				var hyperlink = that.FindHyperlinkAt(e);
				if (hyperlink is { })
				{
					that.CompleteGesture();
				}

				that.ReleasePointerCapture(e.Pointer.UniqueId, muteEvent: true);

				if (!(hyperlink?.ReleasePointerPressed(e.Pointer) ?? false))
				{
					that.AbortHyperlinkCaptures(e.Pointer);
				}
			}

			if (that.IsTextSelectionEnabled && that._pSelectionManager is { } manager && that._pTextView is { } view)
			{
				manager.OnPointerReleased(that, e, view);
			}
			else
			{
				// Uno: a press that ends without a release passed to the manager ends its drag, or a later hover would select.
				that._pSelectionManager?.OnPressEndedWithoutRelease();
			}

			that.OnPointerReleasedForSelectionFlyout(e);
			e.Handled |= that.IsTextSelectionEnabled;
		};

		private static readonly PointerEventHandler OnPointerCaptureLost = (object sender, PointerRoutedEventArgs e) =>
		{
			if (sender is RichTextBlock that)
			{
				that._isPressed = false;
				if (SupportsSelection(e))
				{
					that.Selection = that._selectionOnPointerPressed;
				}

				// A pan that starts with the finger on the text ends the press here, with no release.
				if (e.CanceledByDirectManipulation)
				{
					that._flyoutController?.OnPressEndedWithoutRelease();
				}

				e.Handled = that.AbortHyperlinkCaptures(e.Pointer);
			}
		};

		// The drag's capture is lost: the release won't reach the manager. Registered for handled events too, as WinUI's
		// OnPointerCaptureLost is a class handler, and the capture-lost an explicit release raises can arrive handled.
		private static readonly PointerEventHandler OnSelectionCaptureLost = (sender, e) =>
		{
			if (sender is RichTextBlock that && that._pSelectionManager is { } manager && manager.IsPressedBy(e.Pointer.PointerId))
			{
				manager.OnPressEndedWithoutRelease();
			}
		};

		// A press the system cancels gets no release either.
		private static readonly PointerEventHandler OnPointerCanceled = (sender, e) =>
		{
			if (sender is RichTextBlock that)
			{
				if (that._pSelectionManager is { } manager && manager.IsPressedBy(e.Pointer.PointerId))
				{
					manager.OnPressEndedWithoutRelease();
				}
				that._flyoutController?.OnPressEndedWithoutRelease();
			}
		};

		private static readonly PointerEventHandler OnPointerMoved = (sender, e) =>
		{
			if (sender is not RichTextBlock that)
			{
				return;
			}

			var hyperlink = that.FindHyperlinkAt(e);
			if (that.HyperlinkOver != hyperlink)
			{
				that.HyperlinkOver?.ReleasePointerOver(e.Pointer);
				that.HyperlinkOver = hyperlink;
				hyperlink?.SetPointerOver(e.Pointer);
			}

			if (that.IsTextSelectionEnabled && that._pSelectionManager is { } manager && that._pTextView is { } view)
			{
				manager.OnPointerMoved(that, e, view);
				return;
			}

			if (that._isPressed && that.IsTextSelectionEnabled && SupportsSelection(e))
			{
				var point = e.GetCurrentPoint(that);
				var index = that.GetCharacterIndexAtPoint(point.Position);
				if (index >= 0)
				{
					that.Selection = that.Selection with { end = index };
				}
			}
		};

		private static readonly PointerEventHandler OnPointerEntered = (sender, e) =>
		{
			if (sender is not RichTextBlock that || !that.EnsureHasHyperlinks())
			{
				return;
			}

			var hyperlink = that.FindHyperlinkAt(e);
			that.HyperlinkOver = hyperlink;
			hyperlink?.SetPointerOver(e.Pointer);
		};

		private static readonly PointerEventHandler OnPointerExit = (sender, e) =>
		{
			if (sender is not RichTextBlock that || !that.EnsureHasHyperlinks())
			{
				return;
			}

			that.HyperlinkOver?.ReleasePointerOver(e.Pointer);
			that.HyperlinkOver = null;
		};

		private bool AbortHyperlinkCaptures(Pointer pointer)
		{
			EnsureHyperlinks();
			var aborted = false;
			foreach (var hyperlink in _hyperlinks.ToList())
			{
				aborted |= hyperlink.AbortPointerPressed(pointer);
				aborted |= hyperlink.ReleasePointerOver(pointer);
			}

			aborted |= HyperlinkOver?.ReleasePointerOver(pointer) ?? false;
			HyperlinkOver = null;

			return aborted;
		}

		private readonly List<Hyperlink> _hyperlinks = new();
		private bool _hyperlinksDirty;

		// The linked overflow columns host this element's links, so they need the same list to clear a
		// press that ended outside the link it started on.
		internal IReadOnlyList<Hyperlink> GetHyperlinks()
		{
			EnsureHyperlinks();
			return _hyperlinks;
		}

		// CRichTextBlock::m_focusableChildrenCollection - lazily built, dropped on any content change.
		private List<DependencyObject>? _focusableChildrenCollection;

		private void RecalculateSubscribeToPointerEvents()
		{
			// Selection first, so that a selectable RichTextBlock doesn't look for its links.
			SubscribeToPointerEvents = IsTextSelectionEnabled
				|| EnsureHasHyperlinks()
				;
		}

		// Every reader of the list calls this, and so does the measure, so that the pointer subscription follows new
		// content before input can reach it.
		internal void EnsureHyperlinks()
		{
			if (_hyperlinksDirty)
			{
				_hyperlinksDirty = false;
				UpdateHyperlinks();
			}
		}

		// A link that left the content loses its pointer state at once, as when the list was rebuilt on every change: the
		// rebuild now waits for the next read or measure, which a control that isn't laid out again never gets. Only the
		// links of the last built list are checked, so this never costs more than that rebuild did.
		private void ReleaseRemovedHyperlinks()
		{
			for (var i = _hyperlinks.Count - 1; i >= 0; i--)
			{
				var hyperlink = _hyperlinks[i];
				if (!ReferenceEquals(hyperlink.GetContainingFrameworkElement(), this))
				{
					hyperlink.AbortAllPointerState();
					_hyperlinks.RemoveAt(i);
				}
			}
		}

		private void UpdateHyperlinks()
		{
			HashSet<Hyperlink>? previousHyperLinks = null;
			if (_hyperlinks.Count > 0)
			{
				previousHyperLinks = _hyperlinks.ToHashSet();
				_hyperlinks.Clear();
			}

			for (var i = 0; i < Blocks.Count; i++)
			{
				if (Blocks[i] is Paragraph paragraph)
				{
					AddHyperlinks(paragraph.Inlines, previousHyperLinks);
				}
			}

			if (previousHyperLinks is not null)
			{
				foreach (var removed in previousHyperLinks)
				{
					removed.AbortAllPointerState();
				}
			}

			// Also what subscribes for the default IsTextSelectionEnabled, whose changed callback never runs.
			RecalculateSubscribeToPointerEvents();
		}

		// In document order, as the paragraph's preorder tree lists them, without building that tree.
		private void AddHyperlinks(InlineCollection inlines, HashSet<Hyperlink>? previousHyperLinks)
		{
			for (var i = 0; i < inlines.Count; i++)
			{
				if (inlines[i] is Span span)
				{
					if (span is Hyperlink hyperlink)
					{
						_hyperlinks.Add(hyperlink);
						previousHyperLinks?.Remove(hyperlink);
					}

					AddHyperlinks(span.Inlines, previousHyperLinks);
				}
			}
		}

		// Rebuilds the list first when the content changed, which can also change the pointer subscription.
		private bool EnsureHasHyperlinks()
		{
			EnsureHyperlinks();
			return _hyperlinks.Count > 0;
		}

		// CRichTextBlock::GetFocusableChildrenHelper: navigates through the TextElement collection and
		// retrieves the list of focusable elements.
		private static void GetFocusableChildrenHelper(List<DependencyObject> focusChildren, IEnumerable<TextElement> collection)
		{
			foreach (var element in collection)
			{
				if (FocusableHelper.IsFocusableDO(element))
				{
					focusChildren.Add(element);
				}
				else if (element is InlineUIContainer inlineUIContainer)
				{
					if (inlineUIContainer.Child is { } child)
					{
						focusChildren.Add(child);
					}
				}
				else if (element is Paragraph paragraph)
				{
					GetFocusableChildrenHelper(focusChildren, paragraph.Inlines);
				}
				else if (element is Span span)
				{
					GetFocusableChildrenHelper(focusChildren, span.Inlines);
				}
			}
		}

		// CRichTextBlock::GetFocusableChildren: builds a collection of elements for the focus manager to
		// discover and work with for tab navigation. The collection is cached until the content changes.
		internal IReadOnlyList<DependencyObject> GetFocusableChildren()
		{
			if (_focusableChildrenCollection is null)
			{
				var focusableChildren = new List<DependencyObject>();
				GetFocusableChildrenHelper(focusableChildren, Blocks);
				_focusableChildrenCollection = focusableChildren;
			}

			return _focusableChildrenCollection;
		}

		private bool SubscribeToPointerEvents
		{
			get => _subscribeToPointerEvents;
			set
			{
				if (_subscribeToPointerEvents == value)
				{
					return;
				}

				_subscribeToPointerEvents = value;

				if (value)
				{
					InsertHandler(PointerPressedEvent, OnPointerPressed);
					InsertHandler(PointerReleasedEvent, OnPointerReleased);
					InsertHandler(PointerMovedEvent, OnPointerMoved);
					InsertHandler(PointerEnteredEvent, OnPointerEntered);
					InsertHandler(PointerExitedEvent, OnPointerExit);
					InsertHandler(PointerCaptureLostEvent, OnPointerCaptureLost);
					InsertHandler(PointerCaptureLostEvent, OnSelectionCaptureLost, handledEventsToo: true);
					InsertHandler(PointerCanceledEvent, OnPointerCanceled);
					InsertHandler(RightTappedEvent, OnRightTapped);
					if (IsTextSelectionEnabled)
					{
						// IsTextSelectionEnabled defaults to true, so its changed callback, which turns holds on, may never run.
						EnsureContextMenuGesturesEnabled();
					}
				}
				else
				{
					RemoveHandler(PointerPressedEvent, OnPointerPressed);
					RemoveHandler(PointerReleasedEvent, OnPointerReleased);
					RemoveHandler(PointerMovedEvent, OnPointerMoved);
					RemoveHandler(PointerEnteredEvent, OnPointerEntered);
					RemoveHandler(PointerExitedEvent, OnPointerExit);
					RemoveHandler(PointerCaptureLostEvent, OnPointerCaptureLost);
					RemoveHandler(PointerCaptureLostEvent, OnSelectionCaptureLost);
					RemoveHandler(PointerCanceledEvent, OnPointerCanceled);
					RemoveHandler(RightTappedEvent, OnRightTapped);
				}
			}
		}

		// Most text has no link: skip resolving the text position under the pointer.
		private Hyperlink? FindHyperlinkAt(PointerRoutedEventArgs e) => EnsureHasHyperlinks() ? HitTestLink(e.GetCurrentPoint(this).Position) : null;

		#endregion


		public override string GetAccessibilityInnerText() => GetPlainText();

		private protected override double GetActualWidthCore() => GetContentSize().Width;
		private protected override double GetActualHeightCore() => GetContentSize().Height;

		// CRichTextBlock::GetActualWidth/GetActualHeight report what the block layout engine
		// measured rather than the framework's DesiredSize, so neither an explicit size on the
		// control nor a constraining arrange slot changes the size the text reports.
		private Size GetContentSize()
		{
			if (_pageNode is not null)
			{
				return _pageNode.GetDesiredSize();
			}

			return DesiredSize;
		}

		internal override void UpdateThemeBindings(Data.ResourceUpdateReason updateReason)
		{
			base.UpdateThemeBindings(updateReason);
			UpdateLastUsedTheme();

			var blocks = Blocks.GetEnumeratorFast();
			while (blocks.MoveNext())
			{
				UpdateChildThemeBindings(blocks.Current, updateReason, this);
			}
		}

		void IThemeChangeAware.OnThemeChanged() => OnForegroundChanged();

		/// <summary>
		/// Gets the character index at the given point, searching across all paragraphs.
		/// </summary>
		private int GetCharacterIndexAtPoint(Point point) => GetCharacterIndexAtPointCore(point);

		/// <summary>
		/// Copies the current selection to the clipboard.
		/// </summary>
		public void CopySelectionToClipboard()
		{
			if (_pSelectionManager is not null)
			{
				_pSelectionManager.CopySelectionToClipboard();
				return;
			}

			if (Selection.start != Selection.end)
			{
				var dataPackage = new global::Windows.ApplicationModel.DataTransfer.DataPackage();
				dataPackage.SetText(SelectedText);
				global::Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dataPackage);
			}
		}

		/// <summary>
		/// Selects all the content of the RichTextBlock.
		/// </summary>
		public void SelectAll()
		{
			if (_pSelectionManager is not null)
			{
				_pSelectionManager.SelectAll();
				return;
			}

			Selection = new Range(0, GetPlainText().Length);
		}

		internal record struct Range(int start, int end);
	}
}
