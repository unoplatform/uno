#pragma warning disable 67

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Uno.Client;
using Uno.Disposables;
using Uno.UI;
using Windows.Foundation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Uno.UI.DataBinding;
using Uno.UI.Extensions;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.UI.ViewManagement;
using Windows.UI.Core;
using DirectUI;
using Uno.UI.Xaml.Core;
using WinUICoreServices = Uno.UI.Xaml.Core.CoreServices;

using WindowSizeChangedEventArgs = Microsoft.UI.Xaml.WindowSizeChangedEventArgs;

namespace Microsoft.UI.Xaml.Controls
{
	public partial class
		ContentDialog : ContentControl, IBackButtonListener
	{
		internal readonly Popup _popup;
		private TaskCompletionSource<ContentDialogResult> _tcs;
		private readonly SerialDisposable _subscriptions = new SerialDisposable();
		private readonly SerialDisposable _templateSubscriptions = new SerialDisposable();

		private bool _hiding;
		private bool _templateApplied;
		private bool _isBackButtonListener;
		private FocusBeforeShow _focusBeforeShow;
		private bool _isFocusBeforeShowFinal;

		// The click whose handlers or deferral haven't finished. Each show starts without one, as WinUI's per-show deferral manager.
		private ContentDialogButtonClickEventArgs _pendingButtonClick;
		private bool _isProcessingKeyboardAccelerators;

		private Border m_tpBackgroundElementPart;
		private Border m_tpButton1HostPart;
		private Border m_tpButton2HostPart;
		private ButtonBase m_tpCloseButtonPart;
		private Grid m_tpCommandSpacePart;
		private Border m_tpContainerPart;
		private Grid m_tpContentPanelPart;
		private ContentPresenter m_tpContentPart;
		private ScrollViewer m_tpContentScrollViewerPart;
		private Grid m_tpDialogSpacePart;
		private Grid m_tpLayoutRootPart;
		private ButtonBase m_tpPrimaryButtonPart;
		private ScaleTransform m_tpScaleTransformPart;
		private ButtonBase m_tpSecondaryButtonPart;
		private ContentControl m_tpTitlePart;
		private FrameworkElement m_tpSmokeLayerPart;

		public ContentDialog() : base()
		{
			_popup = new Popup()
			{
				IsContentDialog = true,
				LightDismissOverlayMode = LightDismissOverlayMode.On,
			};

			ResourceResolver.ApplyResource(_popup, Popup.LightDismissOverlayBackgroundProperty, "SystemControlPageBackgroundMediumAltMediumBrush", isThemeResourceExtension: true, isHotReloadSupported: true);

			_popup.PopupPanel = new ContentDialogPopupPanel(this);

			var thisRef = (this as IWeakReferenceProvider).WeakReference;
			_popup.Opened += (s, e) =>
			{
				if (thisRef.Target is ContentDialog that)
				{
					that.SetInitialFocus();

					that.Opened?.Invoke(that, new ContentDialogOpenedEventArgs());
					that.UpdateVisualState();
				}
			};

			_popup.Closed += (s, e) =>
			{
				// Closed comes after IsOpen is set back to false, so a dialog shown again from its Closed event is open by then.
				if (thisRef.Target is ContentDialog that && !that._popup.IsOpen)
				{
					that.Hide();
				}
			};

			this.KeyDown += OnPopupKeyDown;
			var inputPane = InputPane.GetForCurrentView();
			inputPane.Showing += (o, e) =>
			  {
				  if (thisRef.Target is ContentDialog that)
				  {
					  that.UpdateVisualState();
				  }
			  };
			inputPane.Hiding += (o, e) =>
			{
				if (thisRef.Target is ContentDialog that)
				{
					that.UpdateVisualState();
				}
			};

			Loaded += (s, e) => RegisterEvents();
			Unloaded += (s, e) =>
			{
				UnregisterEvents();
				HideIfLeftTheTreeWhileShowingInPlace();
			};
			DefaultStyleKey = typeof(ContentDialog);
		}

		private void XamlRootChanged(object sender, XamlRootChangedEventArgs e) =>
			UpdateSizeProperties();

		private void UpdateSizeProperties()
		{
			if (!_templateApplied)
			{
				return;
			}

			UpdateVisualState();

			// WinUI sizes a dialog only once it has a popup (SizeAndPositionContentInPopup returns without m_tpPopup);
			// size only dialogs in popup placement, not ones shown in place or waiting in the tree.
			if (m_placementMode is PlacementMode.EntireControlInPopup or PlacementMode.TransplantedRootInPopup)
			{
				SizeAndPositionContentInPopup();
			}
		}

		// MUX Reference: ContentDialog::SetInitialFocusElement
		private void SetInitialFocus()
		{
			// Saved here, as on WinUI, so that focus the app moved after calling ShowAsync counts.
			SaveFocusedElement();
			_isFocusBeforeShowFinal = true;

			SetDialogFocus();
		}

		private void SetDialogFocus()
		{
			bool focusSet = false;

			var focusManager = VisualTree.GetFocusManagerForElement(this);

			if (m_tpContentPart is not null)
			{
				if (focusManager.GetFirstFocusableElement(m_tpContentPart) is UIElement focusableElement)
				{
					focusSet = focusableElement.Focus(FocusState.Programmatic);
				}
			}

			if (!focusSet)
			{
				ButtonBase button = DefaultButton switch
				{
					ContentDialogButton.Primary => m_tpPrimaryButtonPart,
					ContentDialogButton.Secondary => m_tpSecondaryButtonPart,
					ContentDialogButton.Close => m_tpCloseButtonPart,
					_ => null,
				};
				focusSet = button?.Focus(FocusState.Programmatic) ?? false;
			}

			if (!focusSet && m_tpCommandSpacePart is not null)
			{
				if (focusManager.GetFirstFocusableElement(m_tpCommandSpacePart) is UIElement focusableCommandElement)
				{
					focusableCommandElement.Focus(FocusState.Programmatic);
				}
			}
		}

		// MUX Reference: ContentDialog::ProcessLayoutRootKey
		private protected virtual void OnPopupKeyDown(object sender, KeyRoutedEventArgs e)
		{
			switch (e.Key)
			{
				case VirtualKey.Escape:
					ExecuteCloseAction();
					e.Handled = true;
					break;

				case VirtualKey.Enter:
					var defaultButton = DefaultButton switch
					{
						ContentDialogButton.Primary => m_tpPrimaryButtonPart,
						ContentDialogButton.Secondary => m_tpSecondaryButtonPart,
						ContentDialogButton.Close => m_tpCloseButtonPart,
						_ => null,
					};

					if (defaultButton is { IsEnabled: true })
					{
						switch (DefaultButton)
						{
							case ContentDialogButton.Primary:
								ProcessPrimaryButton();
								break;

							case ContentDialogButton.Secondary:
								ProcessSecondaryButton();
								break;

							default:
								ProcessCloseButton();
								break;
						}

						e.Handled = true;
					}
					break;
			}
		}

		// MUX Reference: ContentDialog::ExecuteCloseAction
		private void ExecuteCloseAction()
		{
			if (!string.IsNullOrEmpty(CloseButtonText) && m_tpCloseButtonPart is { IsEnabled: true })
			{
				ProcessCloseButton();
			}
			else
			{
				Hide();
			}
		}

		public void Hide()
		{
			if (_hiding || !m_isShowing)
			{
				return;
			}
			Hide(ContentDialogResult.None);
		}

		internal bool Hide(ContentDialogResult result)
		{
			// MUX Reference: ContentDialog::HideInternal (nothing to hide without a show, or while one is already ending)
			if (_hiding || m_hideInProgress || !m_isShowing)
			{
				return false;
			}

			_hiding = true;
			var closed = false;

			// MUX Reference: ContentDialog::ShouldFireClosing (a canceled operation closes the dialog without Closing)
			var isOperationCanceled = _tcs?.Task.IsCanceled == true;
			void Complete(ContentDialogClosingEventArgs args)
			{
				// MUX Reference: ContentDialog::HideAfterDeferralWorker (a cancel only counts while the popup is still open)
				// Uno: the same goes for an in-place dialog that left the tree.
				if (args.Cancel && !isOperationCanceled && (m_placementMode == PlacementMode.InPlace ? IsInLiveTree : _popup.IsOpen))
				{
					_hiding = false;
					return;
				}

				closed = true;

				// Restore focus before the popup closes, so focus doesn't move elsewhere first.
				RestoreFocusedElement();
				UnregisterBackButtonListener();

				if (m_placementMode == PlacementMode.InPlace)
				{
					HideInPlace(result);
					return;
				}

				m_isShowing = false;
				_popup.IsOpen = false;
				_popup.Child = null;
				UpdateVisualState();

				// MUX Reference: ContentDialog::OnFinishedClosing (re-evaluated on the next show)
				m_placementMode = PlacementMode.Undetermined;
				CompleteShow(result);
			}
			var closingArgs = new ContentDialogClosingEventArgs(Complete, result);

			if (isOperationCanceled)
			{
				Complete(closingArgs);
				return closed;
			}

			try
			{
				Closing?.Invoke(this, closingArgs);
			}
			catch
			{
				_hiding = false;
				throw;
			}

			return closingArgs.DeferralManager.EventRaiseCompleted() && closed;
		}

		// MUX Reference: ContentDialog::OnFinishedClosing
		private void CompleteShow(ContentDialogResult result)
		{
			_hiding = false;
			_pendingButtonClick = null;

			// Taken before Closed, so a dialog shown again from Closed keeps its new task.
			(var tcs, _tcs) = (_tcs, null);
			try
			{
				Closed?.Invoke(this, new ContentDialogClosedEventArgs(result));
			}
			finally
			{
				DispatcherQueue.TryEnqueue(() => tcs?.TrySetResult(result));
			}
		}

		protected override void OnApplyTemplate()
		{
			base.OnApplyTemplate();
			_templateSubscriptions.Disposable = null;
			CompositeDisposable subscriptions = new CompositeDisposable();
			GetTemplateParts();

			m_dialogMinHeight = ResourceResolver.ResolveTopLevelResourceDouble("ContentDialogMinHeight");

			// For dialogs that were shown when not in the visual tree, since we couldn't prepare
			// their content during the ShowAsync() call, do it now that it's loaded.
			if (m_placementMode == PlacementMode.EntireControlInPopup)
			{
				PrepareContent();
			}

			// If the template changes while the dialog is showing in place, re-attach to the
			// dialog showing states so that the closed event still fires at the right time.
			if (m_placementMode == PlacementMode.InPlace && m_isShowing)
			{
				AttachDialogShowingStates();
			}

			// UNO TODO
			//IFC_RETURN(m_epLayoutRootGotFocusHandler.AttachEventHandler(
			//m_tpLayoutRootPart.AsOrNull<IUIElement>().Get(),

			//[this](IInspectable *, xaml::IRoutedEventArgs *)

			//{
			//	// Update which command button has the default button visualization.
			//	return UpdateVisualState();
			//}));

			m_tpBackgroundElementPart.SizeChanged += BackgroundElementSizeChanged;
			subscriptions.Add(() =>
			{
				m_tpBackgroundElementPart.SizeChanged -= BackgroundElementSizeChanged;
			});

			if (m_tpLayoutRootPart is { } layoutRoot)
			{
				layoutRoot.ProcessKeyboardAccelerators += OnLayoutRootProcessKeyboardAccelerators;
				subscriptions.Add(() => layoutRoot.ProcessKeyboardAccelerators -= OnLayoutRootProcessKeyboardAccelerators);
			}

			// MUX Reference: ContentDialog::AttachButtonEvents
			AttachClick(m_tpPrimaryButtonPart, OnPrimaryButtonClicked);
			AttachClick(m_tpSecondaryButtonPart, OnSecondaryButtonClicked);
			AttachClick(m_tpCloseButtonPart, OnCloseButtonClicked);

			void AttachClick(ButtonBase button, RoutedEventHandler handler)
			{
				if (button is not null)
				{
					button.Click += handler;
					subscriptions.Add(() => button.Click -= handler);
				}
			}

			_templateSubscriptions.Disposable = subscriptions;
			_templateApplied = true;

			// A template replaced while the dialog shows starts out hidden.
			if (m_isShowing)
			{
				if (m_placementMode == PlacementMode.InPlace)
				{
					CollapseSmokeLayer();
				}

				UpdateTitleSpaceVisibility();
			}

			UpdateVisualState();
		}

		// Uno specific: Ensure we respond to window sizing
		private void BackgroundElementSizeChanged(object sender, SizeChangedEventArgs args) =>
			UpdateSizeProperties();

		void GetTemplateParts()
		{
			m_tpBackgroundElementPart = GetTemplateChild("BackgroundElement") as Border;
			m_tpButton1HostPart = GetTemplateChild("Button1Host") as Border;
			m_tpButton2HostPart = GetTemplateChild("Button2Host") as Border;
			m_tpCloseButtonPart = GetTemplateChild("CloseButton") as ButtonBase;
			m_tpCommandSpacePart = GetTemplateChild("CommandSpace") as Grid;
			m_tpContainerPart = GetTemplateChild("Container") as Border;
			m_tpContentPanelPart = GetTemplateChild("ContentPanel") as Grid;
			m_tpContentPart = GetTemplateChild("Content") as ContentPresenter;
			m_tpContentScrollViewerPart = GetTemplateChild("ContentScrollViewer") as ScrollViewer;
			m_tpDialogSpacePart = GetTemplateChild("DialogSpace") as Grid;
			m_tpLayoutRootPart = GetTemplateChild("LayoutRoot") as Grid;
			m_tpPrimaryButtonPart = GetTemplateChild("PrimaryButton") as ButtonBase;
			m_tpScaleTransformPart = GetTemplateChild("ScaleTransform") as ScaleTransform;
			m_tpSecondaryButtonPart = GetTemplateChild("SecondaryButton") as ButtonBase;
			m_tpTitlePart = GetTemplateChild("Title") as ContentControl;
			m_tpSmokeLayerPart = GetTemplateChild("SmokeLayerBackground") as FrameworkElement;
		}

		private bool HasValidAppliedTemplate() => m_tpBackgroundElementPart != null; // Uno note: stand-in for m_templateVersion != TemplateVersion::Unsupported, which is used in this sense

		public IAsyncOperation<ContentDialogResult> ShowAsync()
			=> ShowAsyncWithPlacement(ContentDialogPlacement.Popup);

		public IAsyncOperation<ContentDialogResult> ShowAsync(ContentDialogPlacement placement)
			=> ShowAsyncWithPlacement(placement);

		// MUX Reference: ContentDialog::ShowAsyncWithPlacementImpl
		private IAsyncOperation<ContentDialogResult> ShowAsyncWithPlacement(ContentDialogPlacement placement)
			=> AsyncOperation.FromTask(async ct =>
			{
				// Uno: unlike WinUI, other dialogs may be open at the same time; only showing this one twice is refused.
				if (_popup.IsOpen || m_isShowing)
				{
					throw new InvalidOperationException("A ContentDialog is already opened.");
				}

				_isFocusBeforeShowFinal = false;
				SaveFocusedElement();

				// A dialog in the live tree can be shown in place. Uno doesn't support TransplantedRootInPopup:
				// a dialog in the tree shown with Popup placement moves to the popup as a whole.
				m_placementMode = placement == ContentDialogPlacement.InPlace && IsInLiveTree && VisualTreeHelper.GetParent(this) is not null
					? PlacementMode.InPlace
					: PlacementMode.EntireControlInPopup;

				m_hasPreparedContent = false;

				// This show's own task: the dialog can close, and even be shown again, before it is awaited or cancelled.
				var tcs = _tcs = new TaskCompletionSource<ContentDialogResult>();

				// Before showing: ShowInPlace can raise Opened, and a handler can hide the dialog.
				RegisterBackButtonListener();

				try
				{
					if (m_placementMode == PlacementMode.InPlace)
					{
						ShowInPlace();
					}
					else
					{
						// Make sure default template is applied, so visual states etc can be set correctly
						EnsureTemplate();

						// An in-place show of a template without DialogShowingStates leaves LayoutRoot collapsed. With the
						// states, the template's own value stays: DialogHidden falls back to it.
						if (GetTemplateChild("DialogShowingStates") is not VisualStateGroup)
						{
							m_tpLayoutRootPart?.ClearValue(VisibilityProperty);
						}

						if (HasValidAppliedTemplate())
						{
							PrepareContent();
						}

						_popup.Child = this;

						m_isShowing = true;
						_popup.IsOpen = true;
						_popup.IsLightDismissEnabled = false;
					}
				}
				catch when (ReferenceEquals(_tcs, tcs))
				{
					AbandonShow();
					throw;
				}

				using (ct.Register(() =>
				{
					tcs.TrySetCanceled();
					if (ReferenceEquals(_tcs, tcs))
					{
						Hide();
					}
				}
					, useSynchronizationContext: true
					))
				{
					return await tcs.Task;
				}
			});

		// MUX Reference: ContentDialog::ShowAsyncWithPlacementImpl (cleanupOnFailure)
		private void AbandonShow()
		{
			_tcs = null;
			_focusBeforeShow = null;
			_hiding = false;
			_pendingButtonClick = null;
			m_isShowing = false;
			UnregisterBackButtonListener();

			if (m_placementMode == PlacementMode.InPlace)
			{
				AbandonInPlaceShow();
			}
			else
			{
				_popup.IsOpen = false;
				_popup.Child = null;
			}

			m_placementMode = PlacementMode.Undetermined;
		}

		public event TypedEventHandler<ContentDialog, ContentDialogClosedEventArgs> Closed;

		public event TypedEventHandler<ContentDialog, ContentDialogClosingEventArgs> Closing;

		public event TypedEventHandler<ContentDialog, ContentDialogOpenedEventArgs> Opened;

		public event TypedEventHandler<ContentDialog, ContentDialogButtonClickEventArgs> PrimaryButtonClick;

		public event TypedEventHandler<ContentDialog, ContentDialogButtonClickEventArgs> SecondaryButtonClick;

		public event TypedEventHandler<ContentDialog, ContentDialogButtonClickEventArgs> CloseButtonClick;

		// The template's own handlers stay: they belong to the dialog, which is shown again after leaving the tree.
		private void UnregisterEvents() => _subscriptions.Disposable = null;

		private void RegisterEvents()
		{
			_subscriptions.Disposable = null;

			var d = new CompositeDisposable();

			var xamlRoot = XamlRoot;
			xamlRoot.Changed += XamlRootChanged;
			d.Add(() =>
			{
				xamlRoot.Changed -= XamlRootChanged;
			});

			d.Add(_popup.PopupPanel.RegisterDisposablePropertyChangedCallback(VisibilityProperty, OnPopupPanelVisibilityChanged));

			_subscriptions.Disposable = d;
		}

		// Only a showing dialog handles back, so one waiting in the tree doesn't swallow it.
		// MUX Reference: ContentDialog::ShowAsyncWithPlacementImpl, ContentDialog::HideAfterDeferralWorker
		private void RegisterBackButtonListener()
		{
			if (!_isBackButtonListener && DXamlCore.Current.BackButtonSupported)
			{
				BackButtonIntegration.RegisterListener(this);
				_isBackButtonListener = true;
			}
		}

		private void UnregisterBackButtonListener()
		{
			if (_isBackButtonListener)
			{
				BackButtonIntegration.UnregisterListener(this);
				_isBackButtonListener = false;
			}
		}

		// The element that had focus before a show. If it was in another dialog, also that dialog and what had focus before
		// it: with several dialogs open, the one it was in can close first.
		private sealed record FocusBeforeShow(WeakReference<DependencyObject> Element, WeakReference<ContentDialog> Dialog, FocusBeforeShow Outer);

		private bool IsOpenAndNotHiding => m_isShowing && !m_hideInProgress;

		private void SaveFocusedElement()
		{
			var focused = XamlRoot is { } xamlRoot ? FocusManager.GetFocusedElement(xamlRoot) as DependencyObject : null;
			var dialogs = GetShowingDialogs(focused).ToList();

			// Uno: focus can be in this dialog before Opened, and then what was saved when the show started is right.
			if (dialogs.Contains(this))
			{
				return;
			}

			var dialog = dialogs.FirstOrDefault();
			_focusBeforeShow = focused is null
				? null
				: new(new(focused), dialog is null ? null : new(dialog), dialog?._focusBeforeShow);
		}

		// MUX Reference: ContentDialog::HideAfterDeferralWorker
		// Uno: WinUI restores unconditionally, which pulls focus out of a dialog shown above this one; here it stays there.
		private void RestoreFocusedElement()
		{
			if (!_isFocusBeforeShowFinal)
			{
				// Hidden before it opened: focus stays where the app has put it since.
				SaveFocusedElement();
			}

			var saved = _focusBeforeShow;
			_focusBeforeShow = null;

			var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
			if (saved is null || IsInAnotherShowingDialog(focused))
			{
				return;
			}

			// An in-place dialog that left the tree lost focus then and closes a tick later, so what has focus now was focused since.
			if (focused is not null && m_placementMode == PlacementMode.InPlace && !IsInLiveTree)
			{
				return;
			}

			for (; saved is not null; saved = saved.Outer)
			{
				ContentDialog dialog = null;
				saved.Dialog?.TryGetTarget(out dialog);

				// This dialog is in the chain when it was shown again from a dialog it had opened.
				var isClosing = dialog is { m_hideInProgress: true } || dialog == this;

				// Focusing it again would only change its FocusState.
				if (!isClosing && saved.Element.TryGetTarget(out var target) && target == FocusManager.GetFocusedElement(XamlRoot))
				{
					return;
				}

				if (!isClosing
					&& saved.Element.TryGetTarget(out var element)
					&& element is not UIElement { IsInLiveTree: false }
					&& this.SetFocusedElement(element, FocusState.Programmatic, animateIfBringIntoView: false))
				{
					return;
				}

				// Only go on once the dialog the element was in has closed, so focus doesn't move behind an open one.
				if (!isClosing && dialog is { IsOpenAndNotHiding: true })
				{
					return;
				}
			}
		}

		private bool IsInAnotherShowingDialog(DependencyObject element)
		{
			// A dialog inside this one closes with it.
			var dialogs = GetShowingDialogs(element).ToList();
			return dialogs.Count > 0 && !dialogs.Contains(this);
		}

		// The showing dialogs an element is in, innermost first. Climbs from a popup's child to the popup, and from a flyout's
		// popup to the element it was opened from. A popup without a parent belongs to the dialog it was opened over.
		private static IEnumerable<ContentDialog> GetShowingDialogs(DependencyObject element)
		{
			var isInDialog = false;
			for (var current = element; current is not null;)
			{
				if (current is ContentDialog { IsOpenAndNotHiding: true } dialog)
				{
					isInDialog = true;
					yield return dialog;
				}

				current = current switch
				{
					Popup { IsContentDialog: true } => null,
					Popup { AssociatedFlyout.Target: { } target } => target,
					FrameworkElement { LogicalParentOverride: Popup popup } => popup,
					_ when current.GetParent() is DependencyObject parent => parent,
					// A submenu's popup and a TeachingTip's have no parent, but their content knows its owner.
					Popup { Child: IMenuPresenter { Owner: DependencyObject owner } } => owner,
					Popup { Child: FrameworkElement child } when child.GetTemplatedParent() is { } owner => owner,
					Popup { XamlRoot: not null } popup when !isInDialog => GetShowingDialogBelow(popup),
					_ => null,
				};
			}
		}

		// Open popups are listed from the most recently opened one.
		private static ContentDialog GetShowingDialogBelow(Popup popup)
			=> VisualTreeHelper.GetOpenPopupsForXamlRoot(popup.XamlRoot)
				.SkipWhile(p => p != popup)
				.Select(p => p.Child as ContentDialog)
				.FirstOrDefault(d => d is { IsOpenAndNotHiding: true });

		private void OnPopupPanelVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
		{
			if (_popup.PopupPanel.Visibility == Visibility.Visible)
			{
				SetDialogFocus();
			}
		}

		// MUX Reference: ContentDialog::OnBackButtonPressedImpl
		bool IBackButtonListener.OnBackButtonPressed()
		{
			ExecuteCloseAction();

			return true; // ContentDialog always handles back
		}

		private void OnCloseButtonClicked(object sender, RoutedEventArgs e)
			=> ProcessCloseButton();

		private void OnSecondaryButtonClicked(object sender, RoutedEventArgs e)
			=> ProcessSecondaryButton();

		private void OnPrimaryButtonClicked(object sender, RoutedEventArgs e)
			=> ProcessPrimaryButton();

		// MUX Reference: ContentDialog::OnLayoutRootProcessKeyboardAccelerators
		private void OnLayoutRootProcessKeyboardAccelerators(UIElement sender, ProcessKeyboardAcceleratorEventArgs args)
		{
			// TryInvokeKeyboardAccelerator raises this event on the layout root again. A dialog that isn't shown takes no keys.
			if (_isProcessingKeyboardAccelerators || !m_isShowing)
			{
				return;
			}

			// The dialog acts on these before its own accelerators; the root's global pass still runs those for a key it leaves.
			var isDialogKey = args.Key is VirtualKey.Escape or VirtualKey.Enter;

			_isProcessingKeyboardAccelerators = true;
			try
			{
				sender.TryInvokeKeyboardAccelerator(args);

				// Uno: the dialog's own accelerators, which otherwise only run in the root's global pass that the flag below skips.
				if (!args.Handled
					&& !isDialogKey
					&& KeyboardAcceleratorUtility.ProcessLocalAccelerators(args.Key, args.Modifiers, this, VisualTree.GetFocusManagerForElement(this)?.FocusedElement, isCallFromTryInvoke: true))
				{
					args.Handled = true;
				}
			}
			finally
			{
				_isProcessingKeyboardAccelerators = false;

				if (!isDialogKey && !args.Handled)
				{
					// Keeps the accelerators of the page behind from running, as if the dialog were modal.
					args.HandledShouldNotImpedeTextInput = true;

					// Uno: only in place, where the key would bubble to the page. In a popup, KeyDown and the host (a browser's F5) still need it.
					if (m_placementMode == PlacementMode.InPlace)
					{
						// Uno: arrow-key focus runs at the root, which skips a handled key; WinUI runs it on each element below LayoutRoot.
						if (args.Key is VirtualKey.Left or VirtualKey.Up or VirtualKey.Right or VirtualKey.Down)
						{
							VisualTree.GetForElement(this)?.UnoFocusInputHandler?.TryHandleDirectionalFocus(args.Key, stopAt: sender);
						}

						args.Handled = true;
					}
				}
			}
		}

		private void ProcessCloseButton()
			=> ProcessButton(CloseButtonClick, ContentDialogResult.None, CloseButtonCommand, CloseButtonCommandParameter);

		private void ProcessSecondaryButton()
			=> ProcessButton(SecondaryButtonClick, ContentDialogResult.Secondary, SecondaryButtonCommand, SecondaryButtonCommandParameter);

		private void ProcessPrimaryButton()
			=> ProcessButton(PrimaryButtonClick, ContentDialogResult.Primary, PrimaryButtonCommand, PrimaryButtonCommandParameter);

		// MUX Reference: ContentDialog::OnCommandButtonClicked
		private void ProcessButton(
			TypedEventHandler<ContentDialog, ContentDialogButtonClickEventArgs> click,
			ContentDialogResult result,
			global::System.Windows.Input.ICommand command,
			object commandParameter)
		{
			// No click while a hide or another click is in progress.
			if (_hiding || m_hideInProgress || _pendingButtonClick is not null)
			{
				return;
			}

			void Complete(ContentDialogButtonClickEventArgs a)
			{
				// Cleared when the show ended: a deferral completed after that has nothing left to do.
				var isCurrent = _pendingButtonClick == a;
				if (!isCurrent && a.Deferral is not null)
				{
					return;
				}

				if (isCurrent)
				{
					_pendingButtonClick = null;
				}

				if (!a.Cancel)
				{
					command.ExecuteIfPossible(commandParameter);

					// Not after a click handler hid the dialog itself: it can be showing again by now.
					if (isCurrent)
					{
						Hide(result);
					}
				}
			}

			var args = _pendingButtonClick = new ContentDialogButtonClickEventArgs(Complete);
			try
			{
				click?.Invoke(this, args);
			}
			catch
			{
				_pendingButtonClick = null;
				throw;
			}

			if (args.Deferral is null)
			{
				Complete(args);
			}
		}
	}
}
