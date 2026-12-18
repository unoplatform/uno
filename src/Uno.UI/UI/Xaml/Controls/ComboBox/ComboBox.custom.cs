// This contains Uno-specific logic for ComboBox. Ideally, it will be possible to remove when we port further portions
// of the control from WinUI

#nullable enable

using System;
using DirectUI;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Uno.Foundation.Logging;
using Uno.UI;
using Uno.UI.DataBinding;
using Uno.UI.Xaml;
using Uno.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.System;

using _View = Microsoft.UI.Xaml.FrameworkElement;

namespace Microsoft.UI.Xaml.Controls;

public partial class ComboBox : Selector
{
	private bool _areItemTemplatesForwarded;

	private TextBox? m_tpEditableTextPart;
	private ContentPresenter? m_tpContentPresenterPart;

	private IPopup? _popup;
	private Popup? m_tpPopupPart;
	private Border? _popupBorder;

	internal Popup? GetPopup() => m_tpPopupPart;
	private ContentPresenter? _contentPresenter;
	private TextBlock? _placeholderTextBlock;
	private ContentPresenter? m_tpHeaderContentPresenterPart;
	private Border? m_tpDropDownOverlayPart;
	private FrameworkElement? m_tpBackgroundPart;

	private int m_indexForcedToUnselectedVisual = -1;
	private int m_indexForcedToSelectedVisual = -1;

	internal ContentPresenter? GetContentPresenterPart() => m_tpContentPresenterPart;

	internal TextBox? GetEditableTextPart() => m_tpEditableTextPart;

	public ComboBox()
	{
		ResourceResolver.ApplyResource(this, LightDismissOverlayBackgroundProperty, "ComboBoxLightDismissOverlayBackground", isThemeResourceExtension: true, isHotReloadSupported: true);

		DefaultStyleKey = typeof(ComboBox);

		PrepareState();
	}

	protected override void OnApplyTemplate()
	{
		ReleaseMembers();

		// bring Content back to swapped container
		if (m_tpContentPresenterPart is not null && m_tpSwappedOutComboBoxItem is not null)
		{
			SetContentPresenter(-1);
		}

		IsDropDownOpen = false;

		if (IsEditable)
		{
			DisableEditableMode();
		}

		base.OnApplyTemplate();

		if (_popup is Popup oldPopup)
		{
			oldPopup.CustomLayouter = null;
		}

		_popup = this.GetTemplateChild("Popup") as IPopup;
		m_tpPopupPart = _popup as Popup;
		_popupBorder = this.GetTemplateChild("PopupBorder") as Border;
		_contentPresenter = this.GetTemplateChild("ContentPresenter") as ContentPresenter;
		m_tpContentPresenterPart = _contentPresenter;
		_placeholderTextBlock = this.GetTemplateChild("PlaceholderTextBlock") as TextBlock;
		m_tpDropDownOverlayPart = this.GetTemplateChild("DropDownOverlay") as Border;
		m_tpBackgroundPart = this.GetTemplateChild("Background") as FrameworkElement;
		m_tpEditableTextPart = this.GetTemplateChild("EditableText") as TextBox;

		if (_popup is Popup popup)
		{
			////TODO Uno specific: Ensures popup does not take focus when opened.
			////This can be removed when the actual ComboBox code is fully ported
			////from WinUI.
			//if (_popupBorder is { } border)
			//{
			//	border.AllowFocusOnInteraction = false;
			//	border.Child 
			//}

#if HAS_UNO
			if (IsLoaded)
			{
				popup.Closed -= OnPopupClosed;
				popup.Closed += OnPopupClosed;
			}
#endif

			popup.CustomLayouter = new DropDownLayouter(this, popup);

			popup.IsLightDismissEnabled = true;

			popup.BindToEquivalentProperty(this, nameof(LightDismissOverlayMode));
		}


		UpdateContentPresenter();
		UpdateDescriptionVisibility(true);

		if (_contentPresenter != null)
		{
			_contentPresenter.SynchronizeContentWithOuterTemplatedParent = false;

			var thisRef = (this as IWeakReferenceProvider).WeakReference;
			_contentPresenter.DataContextChanged += (snd, evt) =>
			{
				if (thisRef.Target is ComboBox that)
				{
					// The ContentPresenter will automatically clear its local DataContext
					// on first load.
					//
					// When there's no selection, this will cause this ContentPresenter to
					// received the same DataContext as the ComboBox itself, which could
					// lead to strange result or errors.
					//
					// See comments in ContentPresenter.ResetDataContextOnFirstLoad() method.
					// Fixed in this PR: https://github.com/unoplatform/uno/pull/1465

					if (evt.NewValue != null && that.SelectedItem == null && that._contentPresenter != null)
					{
						that._contentPresenter.DataContext = null; // Remove problematic inherited DataContext
					}
				}
			};
		}


		//Initialize header visibility
		UpdateHeaderPresenterVisibility();

		m_tpElementPopupChild = m_tpPopupPart?.Child as FrameworkElement;
		SetupElementPopupChild();

		if (IsEditable)
		{
			SetupEditableMode();
			CreateEditableContentPresenterTextBlock();
		}

		//if (IsInline)
		//{
		//	ForceApplyInlineLayoutUpdate();
		//}

		ChangeVisualState(false);
	}

	private protected override void OnLoaded()
	{
		base.OnLoaded();

		UpdateVisualState();

		if (m_tpPopupPart != null)
		{
			m_tpPopupPart.Closed += OnPopupClosed;
		}

		if (XamlRoot is null)
		{
			throw new InvalidOperationException("XamlRoot must be set on Loaded");
		}

		XamlRoot.Changed += OnXamlRootChanged;
	}

	private protected override void OnUnloaded()
	{
		base.OnUnloaded();

		if (m_tpPopupPart != null)
		{
			m_tpPopupPart.Closed -= OnPopupClosed;
		}

		if (XamlRoot is not null)
		{
			XamlRoot.Changed -= OnXamlRootChanged;
		}
	}

	private void OnXamlRootChanged(object sender, XamlRootChangedEventArgs e)
	{
		IsDropDownOpen = false;
	}

	private protected virtual void OnIsDropDownOpenChanged(bool oldIsDropDownOpen, bool newIsDropDownOpen)
	{
		OnIsDropDownOpenChangedPartial(oldIsDropDownOpen, newIsDropDownOpen);
		OnIsDropDownOpenChangedPartialNative(oldIsDropDownOpen, newIsDropDownOpen);
	}

	partial void OnIsDropDownOpenChangedPartial(bool oldIsDropDownOpen, bool newIsDropDownOpen);

	partial void OnIsDropDownOpenChangedPartialNative(bool oldIsDropDownOpen, bool newIsDropDownOpen);

	private void UpdateDescriptionVisibility(bool initialization)
	{
		if (initialization && Description == null)
		{
			// Avoid loading DescriptionPresenter element in template if not needed.
			return;
		}

		var descriptionPresenter = this.FindName("DescriptionPresenter") as ContentPresenter;
		if (descriptionPresenter != null)
		{
			descriptionPresenter.Visibility = Description != null ? Visibility.Visible : Visibility.Collapsed;
		}
	}

	internal override void OnSelectedItemChanged(object oldSelectedItem, object selectedItem, bool updateItemSelectedState)
	{
		var oldValue = SelectionBoxItem is not null
			? FrameworkElement.GetStringFromObject(SelectionBoxItem)
			: string.Empty;

		base.OnSelectedItemChanged(
			oldSelectedItem: oldSelectedItem,
			selectedItem: selectedItem,
			updateItemSelectedState: updateItemSelectedState);

		UpdateContentPresenter();

		if (updateItemSelectedState)
		{
			TryUpdateSelectorItemIsSelected(oldSelectedItem, false);
			TryUpdateSelectorItemIsSelected(selectedItem, true);
		}

		// Notify accessibility of the selection change so screen readers
		// announce the newly selected item (e.g., "Favorite color, Red, combo box").
		if (GetOrCreateAutomationPeer() is Automation.Peers.ComboBoxAutomationPeer peer)
		{
			var newValue = SelectionBoxItem is not null
				? FrameworkElement.GetStringFromObject(SelectionBoxItem)
				: string.Empty;
			peer.RaisePropertyChangedEvent(
				Automation.ValuePatternIdentifiers.ValueProperty,
				oldValue,
				newValue);
		}
	}

	protected override void OnPointerCanceled(PointerRoutedEventArgs e)
	{
		base.OnPointerCanceled(e);
		m_bIsPressed = false;
		m_IsPointerOverMain = false;

		UpdateVisualState();
	}

	internal override void OnItemClicked(int clickedIndex, VirtualKeyModifiers modifiers)
	{
		base.OnItemClicked(clickedIndex, modifiers);
		IsDropDownOpen = false;
	}

	private void UpdateContentPresenter()
	{
		if (_contentPresenter == null) return;

		GiveBackSwappedOutContent();

		if (SelectedItem == null)
		{
			ShowEmptyContent();
			return;
		}

		var item = GetSelectionContent();
		var displayMemberPath = DisplayMemberPath;

		// As WinUI ComboBox::SetContentPresenter: the box shows what the container shows. Only an item template beside the
		// path (WinUI rejects it) gets the path's value.
		var displayMemberTemplate = GetDisplayMemberTemplate(SelectedItem);
		var content = string.IsNullOrEmpty(displayMemberPath) || displayMemberTemplate is not null || SelectedItem is UIElement
			? item
			: new BindingPath(displayMemberPath, item) { DataContext = item }.Value;
		if (content is UIElement element)
		{
			if (IsDropDownOpen)
			{
				// WinUI shows the empty content while the drop-down is open: the element stays in its item.
				ShowEmptyContent();
				return;
			}

			if (ContainerFromItem(SelectedItem) is ComboBoxItem container && ReferenceEquals(container.Content, element))
			{
				// WinUI ComboBox::SetContentPresenter: an element has one parent, so its item lets go of it while the
				// selection box shows it, and gets it back when the drop-down opens.
				container.Content = null;
				m_tpSwappedOutComboBoxItem = container;
			}
		}

		if (displayMemberTemplate is not null)
		{
			_contentPresenter.ContentTemplate = displayMemberTemplate;
			_contentPresenter.ClearValue(ContentPresenter.ContentTemplateSelectorProperty);
			_areItemTemplatesForwarded = false;
		}

		_contentPresenter.Content = content;

		if (displayMemberTemplate is null && !_areItemTemplatesForwarded)
		{
			SetContentPresenterBinding(ContentPresenter.ContentTemplateProperty, nameof(ItemTemplate));
			SetContentPresenterBinding(ContentPresenter.ContentTemplateSelectorProperty, nameof(ItemTemplateSelector));

			_areItemTemplatesForwarded = true;
		}

		void SetContentPresenterBinding(DependencyProperty targetProperty, string sourcePropertyPath)
		{
			_contentPresenter?.SetBinding(targetProperty, new Binding(sourcePropertyPath) { RelativeSource = RelativeSource.TemplatedParent });
		}
	}

	// WinUI's empty content (m_tpEmptyContent, the presenter's content in the template) is Uno's placeholder text block.
	// It is hidden while an item is selected, as on WinUI; WinUI also hides it while the drop-down is open, as its popup
	// covers the box, where Uno's drop-down can leave the box in view.
	private void ShowEmptyContent()
	{
		if (_contentPresenter is null)
		{
			return;
		}

		if (_placeholderTextBlock is not null)
		{
			_placeholderTextBlock.Opacity = SelectedItem is null ? 1 : 0;
		}

		_contentPresenter.Content = _placeholderTextBlock;
		if (_areItemTemplatesForwarded || _contentPresenter.ContentTemplate is DisplayMemberTemplate)
		{
			_contentPresenter.ClearValue(ContentPresenter.ContentTemplateProperty);
			_contentPresenter.ClearValue(ContentPresenter.ContentTemplateSelectorProperty);

			_areItemTemplatesForwarded = false;
		}
	}

	private object? GetSelectionContent()
	{
		return SelectedItem is ComboBoxItem cbi ? cbi.Content : SelectedItem;
	}

	private void GiveBackSwappedOutContent()
	{
		if (m_tpSwappedOutComboBoxItem is { } container && _contentPresenter is not null)
		{
			var content = _contentPresenter.Content;
			m_tpSwappedOutComboBoxItem = null;
			_contentPresenter.Content = null;
			container.Content = content;
		}
	}

	internal bool TryHandleKeyDown(KeyRoutedEventArgs args, ComboBoxItem? focusedContainer)
	{
		if (!IsEnabled)
		{
			return false;
		}

		var nModifierKeys = CoreImports.Input_GetKeyboardModifiers();

		// Editable and Alt key are handled in ported code.
		if (IsEditable || 0 != (nModifierKeys & VirtualKeyModifiers.Menu))
		{
			return false;
		}

		if (args.Key == VirtualKey.Down)
		{
			if (IsDropDownOpen)
			{
				return TryMoveKeyboardFocus(+1, focusedContainer);
			}
			else
			{
				if (IsIndexValid(SelectedIndex + 1))
				{
					SelectedIndex = SelectedIndex + 1;
					return true;
				}
			}
		}
		else if (args.Key == VirtualKey.Up)
		{
			if (IsDropDownOpen)
			{
				return TryMoveKeyboardFocus(-1, focusedContainer);
			}
			else
			{
				if (IsIndexValid(SelectedIndex - 1))
				{
					SelectedIndex = SelectedIndex - 1;
					return true;
				}
			}
		}
		return false;
	}

	private bool TryMoveKeyboardFocus(int offset, ComboBoxItem? focusedContainer)
	{
		var focusedIndex = SelectedIndex;
		if (focusedContainer != null)
		{
			focusedIndex = IndexFromContainer(focusedContainer);
		}
		else if (XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is ComboBoxItem currentlyFocusedItem)
		{
			focusedIndex = IndexFromContainer(currentlyFocusedItem);
		}

		var index = focusedIndex + offset;
		if (!IsIndexValid(index))
		{
			return false;
		}

		var container = ContainerFromIndex(index);
		if (container is not ComboBoxItem item)
		{
			return false;
		}

		item.StartBringIntoView(new BringIntoViewOptions()
		{
			AnimationDesired = false
		});
		item.Focus(FocusState.Keyboard);

		SetFocusedIndex(index);
		return true;
	}

	private bool IsIndexValid(int index) => index >= 0 && index < NumberOfItems;

	/// <summary>
	/// Stretches the opened Popup horizontally, and uses the VerticalAlignment
	/// of the first child for positioning.
	/// </summary>
	/// <remarks>
	/// This is required by some apps trying to emulate the native iPhone look for ComboBox.
	/// The standard popup layouter works like on Windows, and doesn't stretch to take the full size of the screen.
	/// </remarks>
	[GeneratedDependencyProperty(DefaultValue = false)]
	public partial bool IsPopupFullscreen { get; set; }

	/// <summary>
	/// Sets the light-dismiss colour, if the overlay is enabled. The external API for modifying this is to override the PopupLightDismissOverlayBackground, etc, static resource values.
	/// </summary>
	internal Brush LightDismissOverlayBackground
	{
		get { return (Brush)GetValue(LightDismissOverlayBackgroundProperty); }
		set { SetValue(LightDismissOverlayBackgroundProperty, value); }
	}

	internal void ScrollIntoView(object item, ScrollIntoViewAlignment alignment = ScrollIntoViewAlignment.Default)
	{
		if (ItemsPanelRoot is null)
		{
			// Not ready.
			return;
		}

		if (ContainerFromItem(item) is UIElement element)
		{
			// The container we want to jump to is already materialized, so just jump to it.
			// This means we're in a non-virtualizing panel or in a virtualizing panel where the container we want is materialized for some reason (e.g. partially in view)
			ScrollIntoViewFastPath(element, alignment);
		}
		else if (VirtualizingPanel?.GetLayouter() is { } layouter)
		{
			layouter.ScrollIntoView(item, alignment);
		}
	}

	private void ScrollIntoViewFastPath(UIElement element, ScrollIntoViewAlignment alignment)
	{
		if (ScrollViewer is { } sv && sv.Presenter is { } presenter)
		{
			var offsetXY = element.TransformToVisual(presenter).TransformPoint(
#if __SKIA__ // Skia correctly doesn't include the offsets in TransformToVisual
				new Point(presenter.HorizontalOffset, presenter.VerticalOffset)
#else
				Point.Zero
#endif
				);

			var orientation = ItemsPanelRoot?.PhysicalOrientation ?? Orientation.Vertical;

			var (elementOffset, elementLength, presenterOffset, presenterViewportLength) =
				orientation is Orientation.Vertical
					? (offsetXY.Y, element.ActualSize.Y, presenter.VerticalOffset, presenter.ViewportHeight)
					: (offsetXY.X, element.ActualSize.X, presenter.HorizontalOffset, presenter.ViewportWidth);

			if (presenterOffset <= elementOffset && elementOffset + elementLength <= presenterOffset + presenterViewportLength)
			{
				// if the element is within the visible viewport, do nothing.
				return;
			}

			// If we use the above offset directly, the item we want to jump to will be the start of the viewport, i.e. leading.
			// For the default alignment, we move the element to either of the viewport ends (i.e. to the top or the bottom of the
			// viewport. To move to the bottom, we scroll one "viewport page" less. This brings the element's start right after the
			// viewport's length ends we then scroll again by elementLength so that the end of the element is the end of the viewport.
			var newOffset = alignment is ScrollIntoViewAlignment.Default && presenterOffset < elementOffset
				? elementOffset - presenterViewportLength + elementLength
				: elementOffset;

			if (orientation is Orientation.Vertical)
			{
				sv.ScrollToVerticalOffset(newOffset);
			}
			else
			{
				sv.ScrollToHorizontalOffset(newOffset);
			}
		}
	}

	internal static DependencyProperty LightDismissOverlayBackgroundProperty { get; } =
		DependencyProperty.Register("LightDismissOverlayBackground", typeof(Brush), typeof(ComboBox), new FrameworkPropertyMetadata(null, (s, e) => ((ComboBox)s).OnLightDismissOverlayBackgroundChanged(e)));

	private void OnLightDismissOverlayBackgroundChanged(DependencyPropertyChangedEventArgs e)
	{
		if (_popup is Popup winUIPopup)
		{
			winUIPopup.LightDismissOverlayBackground = (Brush)e.NewValue;
		}
	}

	/// <summary>
	/// The element the drop-down is placed and sized against: the template's Background part when present, so a Header
	/// or Description doesn't shift it, else the ComboBox itself (WinUI's TransformComboBoxToVisual and ArrangePopup).
	/// </summary>
	private FrameworkElement GetDropDownReference() => m_tpBackgroundPart ?? this;

	private class DropDownLayouter : Popup.IDynamicPopupLayouter
	{
		private ManagedWeakReference _combo;
		private ManagedWeakReference _popup;

		private ComboBox? Combo => _combo.Target as ComboBox;
		private Popup? Popup => _popup.Target as Popup;

		public DropDownLayouter(ComboBox combo, Popup popup)
		{
			_combo = (combo as IWeakReferenceProvider).WeakReference;
			_popup = (popup as IWeakReferenceProvider).WeakReference;
		}

		/// <inheritdoc />
		public Size Measure(Size available, Size visibleSize)
		{
			var popup = Popup;
			var combo = Combo;

			if (!(popup?.Child is FrameworkElement child) || combo == null)
			{
				return new Size();
			}

			var reference = combo.GetDropDownReference();

			// Inject layouting constraints
			// Note: Even if this is ugly (as we should never alter properties of a random child like this),
			//		 it's how UWP behaves (but it does that only if the child is a Border, otherwise everything is messed up).
			//		 It sets (at least) those properties :
			//			MinWidth
			//			MinHeight
			//			MaxWidth
			//			MaxHeight

			if (combo.IsPopupFullscreen)
			{
				// In full screen mode, we want the popup to stretch horizontally, so we set MinWidth and MaxWidth to the available width.
				// However, we don't want it to stretch vertically.
				// We want the height to exactly show all the items, i.e, reference.ActualHeight * combo.Items.Count. However, we want to limit that by
				// both MaxDropDownHeight and visible height (quite similar to non-fullscreen mode).
				// This also allows the child to set MinHeight and provide a VerticalAlignment
				var maxHeight = Math.Min(visibleSize.Height, Math.Min(combo.MaxDropDownHeight, reference.ActualHeight * combo.Items.Count));

				child.MinWidth = available.Width;
				child.MaxWidth = available.Width;
				child.MinHeight = reference.ActualHeight;
				child.MaxHeight = maxHeight;
			}
			else
			{
				// Set the popup child as max 9 x the height of the combo
				// (UWP seams to actually limiting to 9 visible items ... which is not necessarily the 9 x the combo height)
				var maxHeight = Math.Min(visibleSize.Height, Math.Min(combo.MaxDropDownHeight, reference.ActualHeight * _itemsToShow));

				child.MinHeight = reference.ActualHeight;
				child.MinWidth = reference.ActualWidth;
				child.MaxHeight = maxHeight;
				child.MaxWidth = visibleSize.Width;

				if (UsesManagedLayouting)
				// This is a breaking change for Android/iOS in some specialized cases (see ComboBox_VisibleBounds sample), and
				// since the layouting on those platforms is not yet as aligned with UWP as on WASM/Skia, and in particular
				// virtualizing panels aren't used in the ComboBox yet (#556 and #1133), we skip it for now
				{
#pragma warning disable CS0162 // Unreachable code detected
					child.HorizontalAlignment = HorizontalAlignment.Left;
					child.VerticalAlignment = VerticalAlignment.Top;
#pragma warning restore CS0162 // Unreachable code detected
				}
			}

			child.Measure(visibleSize);

			return child.DesiredSize;
		}

		private const int _itemsToShow = 9;

		/// <inheritdoc />
		public void Arrange(Size finalSize, Rect visibleBounds, Size desiredSize)
		{
			var popup = Popup;
			var combo = Combo;

			if (!(popup?.Child is FrameworkElement child) || combo == null)
			{
				return;
			}

			if (combo.IsPopupFullscreen)
			{
				Point getChildLocation()
				{
					switch (child.VerticalAlignment)
					{
						default:
						case VerticalAlignment.Top:
							return new Point();
						case VerticalAlignment.Bottom:
							return new Point(0, finalSize.Height - child.DesiredSize.Height);
					}
				}

				var childSize = new Size(finalSize.Width, Math.Min(finalSize.Height, child.DesiredSize.Height));
				var finalRect = new Rect(getChildLocation(), childSize);

				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().Debug($"FullScreen Layout for dropdown (desired: {desiredSize} / available: {finalSize} / visible: {visibleBounds} / finalRect: {finalRect} )");
				}

				child.Arrange(finalRect);

				return;
			}

			var reference = combo.GetDropDownReference();
			var comboRect = reference.GetAbsoluteBoundsRect();
			var frame = new Rect(comboRect.Location, desiredSize.AtMost(visibleBounds.Size));

			// On windows, the popup is Y-aligned accordingly to the selected item in order to keep
			// the selected at the same place no matter if the drop down is open or not.
			// For instance if selected is:
			//  * the first option: The drop-down appears below the combobox
			//  * the last option: The dop-down appears above the combobox
			// However this would requires us to determine the actual location of the SelectedItem container's
			// which might not be ready at this point (we could try a 2-pass arrange), and to scroll into view to make it visible.
			// So for now we only rely on the SelectedIndex and make a highly improvable vertical alignment based on it.

			var itemsCount = combo.NumberOfItems;
			var selectedIndex = combo.SelectedIndex;
			if (selectedIndex < 0 && itemsCount > 0)
			{
				selectedIndex = itemsCount / 2;
			}

			var unoPlacement = Uno.UI.Xaml.Controls.ComboBox.GetDropDownPreferredPlacement(combo);
			var winUIPlacement = popup.DesiredPlacement;

			if (combo.IsEditable)
			{
				unoPlacement = DropDownPlacement.Below;

				if (comboRect.Bottom + frame.Height > visibleBounds.Bottom)
				{
					unoPlacement = DropDownPlacement.Above;
				}
			}

			if (unoPlacement == DropDownPlacement.Auto)
			{
				// If the Uno placement is Auto, we use the WinUI placement
				unoPlacement = winUIPlacement switch
				{
					PopupPlacementMode.Auto => DropDownPlacement.Auto,
					PopupPlacementMode.Bottom => DropDownPlacement.Below,
					PopupPlacementMode.Top => DropDownPlacement.Above,
					_ => DropDownPlacement.Centered
				};
			}

			var stickyThreshold = Math.Max(1, Math.Min(4, (itemsCount / 2) - 1));
			switch (unoPlacement)
			{
				case DropDownPlacement.Below:
					frame.Y = comboRect.Bottom;
					break;
				case DropDownPlacement.Auto when selectedIndex >= 0 && selectedIndex < stickyThreshold:
					frame.Y = comboRect.Top;
					break;
				case DropDownPlacement.Above:
					frame.Y = comboRect.Top - frame.Height;
					break;
				case DropDownPlacement.Auto when
						selectedIndex >= 0 && selectedIndex >= itemsCount - stickyThreshold
						// As we don't scroll into view to the selected item, this case seems awkward if the selected item
						// is not directly visible (i.e. without scrolling) when the drop-down appears.
						// So if we detect that we should had to scroll to make it visible, we don't try to appear above!
						&& (itemsCount <= _itemsToShow && frame.Height < (reference.ActualHeight * _itemsToShow) - 3):
					frame.Y = comboRect.Bottom - frame.Height;
					break;
				case DropDownPlacement.Centered:
				case DropDownPlacement.Auto: // For now we don't support other alignments than top/bottom/center, but on UWP auto can also be 2/3 - 1/3
				default:
					// Try to appear centered
					frame.Y = comboRect.Top - (frame.Height / 2.0) + (comboRect.Height / 2.0);
					break;
			}

			frame.X += popup.HorizontalOffset;
			frame.Y += popup.VerticalOffset;

			// Make sure that the popup does not appears out of the viewport
			if (frame.Left < visibleBounds.Left)
			{
				frame.X = visibleBounds.X;
			}
			else if (frame.Right > visibleBounds.Width)
			{
				// On UWP, the popup is just aligned to the right on the window if it overflows on right
				// Note: frame.Width is already at most visibleBounds.Width
				frame.X = visibleBounds.Width - frame.Width;
			}
			if (frame.Top < visibleBounds.Top)
			{
				frame.Y = visibleBounds.Y;
			}
			else if (frame.Bottom > visibleBounds.Height)
			{
				// On UWP, the popup always let 1 px free at the bottom
				// Note: frame.Height is already at most visibleBounds.Height
				frame.Y = visibleBounds.Height - frame.Height - 1;
			}

			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"Layout the combo's dropdown at {frame} (desired: {desiredSize} / available: {finalSize} / visible: {visibleBounds} / selected: {selectedIndex} of {itemsCount})");
			}

			child.Arrange(frame);

			combo.m_bPopupHasBeenArrangedOnce = true;
		}
	}
}
