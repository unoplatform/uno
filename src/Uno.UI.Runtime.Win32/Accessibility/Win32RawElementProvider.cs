using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Uno.Extensions;
using Uno.Foundation.Logging;

namespace Uno.UI.Runtime.Win32;

/// <summary>
/// UIA provider for a single UIElement in the accessibility tree.
/// Implements IRawElementProviderSimple and IRawElementProviderFragment.
/// The root element additionally implements IRawElementProviderFragmentRoot.
///
/// Navigation uses the automation peer tree (which flattens layout-only elements)
/// rather than the raw visual tree, matching WinUI3 behavior.
/// </summary>
[ComVisible(true)]
internal class Win32RawElementProvider :
	IRawElementProviderSimple,
	IRawElementProviderFragment,
	IRawElementProviderFragmentRoot
{
	private static int _nextRuntimeId;

	private UIElement? _owner;
	private readonly nint _hwnd;
	private readonly int _runtimeId;
	private readonly bool _isRoot;
	private readonly bool _isVirtualPeer;
	private readonly Win32Accessibility _accessibility;
	private readonly WeakReference<AutomationPeer>? _representedPeer;
	private IList<AutomationPeer>? _cachedAutomationChildren;
	private bool _isInvalidating;
	private bool _isInvalidated;
	private const int MaxHitTestDepth = 1024;

	internal UIElement? Owner => _owner;
	internal bool IsInvalidated => _isInvalidated;
	internal AutomationPeer? RepresentedPeer => _representedPeer is not null && _representedPeer.TryGetTarget(out var peer) ? peer : null;

	internal Win32RawElementProvider(
		UIElement owner,
		nint hwnd,
		bool isRoot,
		Win32Accessibility accessibility,
		AutomationPeer? representedPeer = null,
		bool isVirtualPeer = false)
	{
		_owner = owner;
		_hwnd = hwnd;
		_isRoot = isRoot;
		_isVirtualPeer = isVirtualPeer;
		_accessibility = accessibility;
		_representedPeer = representedPeer is not null ? new WeakReference<AutomationPeer>(representedPeer) : null;
		_runtimeId = GetNextRuntimeId();
	}

	private static int GetNextRuntimeId() => Interlocked.Increment(ref _nextRuntimeId);

	internal bool RepresentsPeer(AutomationPeer peer)
		=> ReferenceEquals(GetAutomationPeer(), peer);

	// MUX Reference AutomationPeer.cpp CAutomationPeer::Deinit → CUIAWrapper::Invalidate
	/// <summary>
	/// Detaches this provider from its element when the underlying subtree is
	/// removed. Mirrors WinUI's <c>CUIAWrapper::Invalidate</c>: the provider is
	/// disconnected from UIA (<c>UiaDisconnectProvider</c>) and every subsequent
	/// call fails with <c>UIA_E_ELEMENTNOTAVAILABLE</c> via <see cref="ThrowIfDisconnected"/>.
	/// </summary>
	/// <remarks>
	/// This is the fix for out-of-proc clients (Narrator, FlaUI, WinAppDriver)
	/// that cache element references: without a clean disconnect the provider's
	/// COM-callable wrapper could be GC'd while the client still held the proxy,
	/// so the next call marshalled back to a severed object and surfaced as
	/// <c>0x80070002</c> (FileNotFound) instead of the expected
	/// element-not-available error. The cascade disconnects cached (possibly
	/// virtual) children too — e.g. WCT DataGrid row/cell providers that are keyed
	/// only by peer and are never reachable through the element table.
	/// </remarks>
	internal void Invalidate(HashSet<Win32RawElementProvider>? visited = null, bool allowRoot = false)
	{
		if ((_isRoot && !allowRoot) || _isInvalidating || _isInvalidated)
		{
			return;
		}

		visited ??= new HashSet<Win32RawElementProvider>(ReferenceEqualityComparer.Instance);
		if (!visited.Add(this))
		{
			return;
		}

		_isInvalidating = true;
		try
		{
			var children = _cachedAutomationChildren;
			_cachedAutomationChildren = null;
			if (children is not null)
			{
				for (var i = 0; i < children.Count; i++)
				{
					var childProvider = _accessibility.TryGetExistingProviderResolvingEventsSource(children[i]);
					if (childProvider is not null && !ReferenceEquals(childProvider, this))
					{
						childProvider.Invalidate(visited);
					}
				}
			}

			_accessibility.OnProviderInvalidated(this);

			// UIA can call back into the provider while disconnecting it.
			if (!Win32UIAutomationInterop.TryDisconnectProvider(this, out var error)
				&& this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().Warn($"[UIA] UiaDisconnectProvider failed for {DescribeElement()}: 0x{error?.HResult:X8} {error?.Message}", error);
			}
		}
		finally
		{
			_isInvalidated = true;
			_owner = null;
			_isInvalidating = false;
		}
	}

	// MUX Reference UIAWrapper.cpp — the `if (!m_pAP) IFC(E_FAIL)` guard at the
	// top of each provider method. We use UIA_E_ELEMENTNOTAVAILABLE (the standard
	// code UiaDisconnectProvider makes clients observe) rather than E_FAIL.
	private void ThrowIfDisconnected()
	{
		if (_isInvalidated)
		{
			throw CreateElementNotAvailableException();
		}
	}

	private UIElement ConnectedOwner => _owner ?? throw CreateElementNotAvailableException();

	private static COMException CreateElementNotAvailableException() =>
		new(
			"The UI Automation element is no longer available.",
			Win32UIAutomationInterop.UIA_E_ELEMENTNOTAVAILABLE);

	// IRawElementProviderSimple

	public ProviderOptions ProviderOptions
	{
		get
		{
			ThrowIfDisconnected();
			return ProviderOptions.ServerSideProvider | ProviderOptions.UseComThreading;
		}
	}

	public object? GetPatternProvider(int patternId)
	{
		ThrowIfDisconnected();
		try
		{
			var peer = GetAutomationPeer();
			if (peer is null)
			{
				return null;
			}

			object? result = patternId switch
			{
				Win32UIAutomationInterop.UIA_InvokePatternId
					when peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke
					=> new UiaInvokeProviderWrapper(invoke),
				Win32UIAutomationInterop.UIA_TogglePatternId
					when peer.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle
					=> new UiaToggleProviderWrapper(toggle),
				Win32UIAutomationInterop.UIA_ValuePatternId
					when peer.GetPattern(PatternInterface.Value) is IValueProvider value
					=> new UiaValueProviderWrapper(value),
				Win32UIAutomationInterop.UIA_RangeValuePatternId
					when peer.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider rangeValue
					=> new UiaRangeValueProviderWrapper(rangeValue),
				Win32UIAutomationInterop.UIA_ExpandCollapsePatternId
					when peer.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider expandCollapse
					=> new UiaExpandCollapseProviderWrapper(expandCollapse),
				Win32UIAutomationInterop.UIA_SelectionPatternId
					when peer.GetPattern(PatternInterface.Selection) is Microsoft.UI.Xaml.Automation.Provider.ISelectionProvider selection
					=> new UiaSelectionProviderWrapper(selection, _accessibility),
				Win32UIAutomationInterop.UIA_SelectionItemPatternId
					when peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider selectionItem
					=> new UiaSelectionItemProviderWrapper(selectionItem, _accessibility),
				Win32UIAutomationInterop.UIA_ScrollPatternId
					when peer.GetPattern(PatternInterface.Scroll) is IScrollProvider scroll
					=> new UiaScrollProviderWrapper(scroll),
				Win32UIAutomationInterop.UIA_ScrollItemPatternId
					when peer.GetPattern(PatternInterface.ScrollItem) is IScrollItemProvider scrollItem
					=> new UiaScrollItemProviderWrapper(scrollItem),
				Win32UIAutomationInterop.UIA_GridPatternId
					when peer.GetPattern(PatternInterface.Grid) is IGridProvider grid
					=> new UiaGridProviderWrapper(grid, _accessibility),
				Win32UIAutomationInterop.UIA_GridItemPatternId
					when peer.GetPattern(PatternInterface.GridItem) is IGridItemProvider gridItem
					=> new UiaGridItemProviderWrapper(gridItem, _accessibility),
				Win32UIAutomationInterop.UIA_TablePatternId
					when peer.GetPattern(PatternInterface.Table) is ITableProvider table
					=> new UiaTableProviderWrapper(table, _accessibility),
				Win32UIAutomationInterop.UIA_WindowPatternId
					when peer.GetPattern(PatternInterface.Window) is IWindowProvider window
					=> new UiaWindowProviderWrapper(window),
				Win32UIAutomationInterop.UIA_TransformPatternId
					when peer.GetPattern(PatternInterface.Transform) is ITransformProvider transform
					=> new UiaTransformProviderWrapper(transform),
				Win32UIAutomationInterop.UIA_DockPatternId
					when peer.GetPattern(PatternInterface.Dock) is IDockProvider dock
					=> new UiaDockProviderWrapper(dock),
				Win32UIAutomationInterop.UIA_MultipleViewPatternId
					when peer.GetPattern(PatternInterface.MultipleView) is IMultipleViewProvider multiView
					=> new UiaMultipleViewProviderWrapper(multiView),
				Win32UIAutomationInterop.UIA_TextPatternId
					when peer.GetPattern(PatternInterface.Text) is ITextProvider text
					=> new UiaTextProviderWrapper(text, _accessibility),
				Win32UIAutomationInterop.UIA_TextPattern2Id
					when peer.GetPattern(PatternInterface.Text2) is ITextProvider2 text2
					=> new UiaTextProvider2Wrapper(text2, _accessibility),
				Win32UIAutomationInterop.UIA_TextEditPatternId
					when GetTextEditProvider(peer) is { } textEdit
					=> new UiaTextEditProviderWrapper(textEdit, _accessibility),
				Win32UIAutomationInterop.UIA_ItemContainerPatternId
					when peer.GetPattern(PatternInterface.ItemContainer) is IItemContainerProvider itemContainer
					=> new UiaItemContainerProviderWrapper(itemContainer, _accessibility),
				Win32UIAutomationInterop.UIA_VirtualizedItemPatternId
					when peer.GetPattern(PatternInterface.VirtualizedItem) is IVirtualizedItemProvider virtualizedItem
					=> new UiaVirtualizedItemProviderWrapper(virtualizedItem),
				Win32UIAutomationInterop.UIA_TableItemPatternId
					when peer.GetPattern(PatternInterface.TableItem) is ITableItemProvider tableItem
					=> new UiaTableItemProviderWrapper(tableItem, _accessibility),
				Win32UIAutomationInterop.UIA_TextChildPatternId
					when peer.GetPattern(PatternInterface.TextChild) is ITextChildProvider textChild
					=> new UiaTextChildProviderWrapper(textChild, _accessibility),
				Win32UIAutomationInterop.UIA_AnnotationPatternId
					when peer.GetPattern(PatternInterface.Annotation) is IAnnotationProvider annotation
					=> new UiaAnnotationProviderWrapper(annotation, _accessibility),
				Win32UIAutomationInterop.UIA_DragPatternId
					when peer.GetPattern(PatternInterface.Drag) is IDragProvider drag
					=> new UiaDragProviderWrapper(drag, _accessibility),
				Win32UIAutomationInterop.UIA_DropTargetPatternId
					when peer.GetPattern(PatternInterface.DropTarget) is IDropTargetProvider dropTarget
					=> new UiaDropTargetProviderWrapper(dropTarget),
				Win32UIAutomationInterop.UIA_ObjectModelPatternId
					when peer.GetPattern(PatternInterface.ObjectModel) is IObjectModelProvider objectModel
					=> new UiaObjectModelProviderWrapper(objectModel),
				Win32UIAutomationInterop.UIA_SpreadsheetPatternId
					when peer.GetPattern(PatternInterface.Spreadsheet) is ISpreadsheetProvider spreadsheet
					=> new UiaSpreadsheetProviderWrapper(spreadsheet, _accessibility),
				Win32UIAutomationInterop.UIA_SpreadsheetItemPatternId
					when peer.GetPattern(PatternInterface.SpreadsheetItem) is ISpreadsheetItemProvider spreadsheetItem
					=> new UiaSpreadsheetItemProviderWrapper(spreadsheetItem, _accessibility),
				Win32UIAutomationInterop.UIA_StylesPatternId
					when peer.GetPattern(PatternInterface.Styles) is IStylesProvider styles
					=> new UiaStylesProviderWrapper(styles),
				Win32UIAutomationInterop.UIA_SynchronizedInputPatternId
					when peer.GetPattern(PatternInterface.SynchronizedInput) is ISynchronizedInputProvider synchronizedInput
					=> new UiaSynchronizedInputProviderWrapper(synchronizedInput),
				Win32UIAutomationInterop.UIA_CustomNavigationPatternId
					when peer.GetPattern(PatternInterface.CustomNavigation) is ICustomNavigationProvider customNavigation
					=> new UiaCustomNavigationProviderWrapper(customNavigation, _accessibility),
				Win32UIAutomationInterop.UIA_TransformPattern2Id
					when peer.GetPattern(PatternInterface.Transform2) is ITransformProvider2 transform2
					=> new UiaTransformProvider2Wrapper(transform2),
				_ => null,
			};

			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				var patternName = GetPatternName(patternId);
				this.Log().Trace($"[UIA] GetPatternProvider({patternName}) on {DescribeElement()} → {(result is not null ? result.GetType().Name : "(null)")}");
			}

			return result;
		}
		catch (Exception ex)
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"GetPatternProvider({patternId}) failed: {ex.Message}");
			}
			return null;
		}
	}

	private static ITextEditProvider? GetTextEditProvider(AutomationPeer peer)
		=> peer.GetPattern(PatternInterface.TextEdit) as ITextEditProvider
			?? (peer is RichEditBoxAutomationPeer
				? peer.GetPattern(PatternInterface.Text) as ITextEditProvider
				: null);

	public object? GetPropertyValue(int propertyId)
	{
		ThrowIfDisconnected();
		try
		{
			var peer = GetAutomationPeer();

			object? result = propertyId switch
			{
				// Identity & structure
				Win32UIAutomationInterop.UIA_NamePropertyId => GetName(peer),
				Win32UIAutomationInterop.UIA_AutomationIdPropertyId => GetAutomationId(peer),
				Win32UIAutomationInterop.UIA_ClassNamePropertyId => peer?.GetClassName(),
				Win32UIAutomationInterop.UIA_ControlTypePropertyId => GetControlTypeId(peer),
				Win32UIAutomationInterop.UIA_LocalizedControlTypePropertyId => peer?.GetLocalizedControlType(),
				Win32UIAutomationInterop.UIA_FrameworkIdPropertyId => "XAML",
				Win32UIAutomationInterop.UIA_ProviderDescriptionPropertyId => "Uno Platform UIA Provider",
				Win32UIAutomationInterop.UIA_ProcessIdPropertyId => GetProcessId(),
				Win32UIAutomationInterop.UIA_NativeWindowHandlePropertyId => _isRoot ? (int)_hwnd : 0,
				Win32UIAutomationInterop.UIA_ClickablePointPropertyId => GetClickablePoint(peer),

				// State
				Win32UIAutomationInterop.UIA_IsEnabledPropertyId => peer?.IsEnabled() ?? (ConnectedOwner is not Control c || c.IsEnabled),
				Win32UIAutomationInterop.UIA_IsKeyboardFocusablePropertyId => peer?.IsKeyboardFocusable() ?? false,
				Win32UIAutomationInterop.UIA_HasKeyboardFocusPropertyId => peer?.HasKeyboardFocus() ?? false,
				Win32UIAutomationInterop.UIA_IsOffscreenPropertyId => peer?.IsOffscreen() ?? false,
				Win32UIAutomationInterop.UIA_IsPasswordPropertyId => peer?.IsPassword() ?? false,
				Win32UIAutomationInterop.UIA_IsRequiredForFormPropertyId => peer?.IsRequiredForForm() ?? false,

				// Tree view membership
				Win32UIAutomationInterop.UIA_IsControlElementPropertyId => GetIsControlElement(peer),
				Win32UIAutomationInterop.UIA_IsContentElementPropertyId => GetIsContentElement(peer),

				// Description & labels
				Win32UIAutomationInterop.UIA_HelpTextPropertyId => peer?.GetHelpText(),
				Win32UIAutomationInterop.UIA_AcceleratorKeyPropertyId => GetNonEmpty(peer?.GetAcceleratorKey()),
				Win32UIAutomationInterop.UIA_AccessKeyPropertyId => GetNonEmpty(peer?.GetAccessKey()),
				Win32UIAutomationInterop.UIA_ItemTypePropertyId => GetNonEmpty(peer?.GetItemType()),
				Win32UIAutomationInterop.UIA_ItemStatusPropertyId => GetNonEmpty(peer?.GetItemStatus()),
				Win32UIAutomationInterop.UIA_FullDescriptionPropertyId => _isVirtualPeer ? null : GetNonEmpty(AutomationProperties.GetFullDescription(ConnectedOwner)),

				// Semantics
				Win32UIAutomationInterop.UIA_HeadingLevelPropertyId => _isVirtualPeer ? null : MapHeadingLevel(AutomationProperties.GetHeadingLevel(ConnectedOwner)),
				Win32UIAutomationInterop.UIA_LandmarkTypePropertyId => _isVirtualPeer ? null : GetLandmarkTypeProperty(),
				Win32UIAutomationInterop.UIA_LocalizedLandmarkTypePropertyId => _isVirtualPeer ? null : GetNonEmpty(AutomationProperties.GetLocalizedLandmarkType(ConnectedOwner)),
				Win32UIAutomationInterop.UIA_LiveSettingPropertyId => _isVirtualPeer ? 0 : (int)AutomationProperties.GetLiveSetting(ConnectedOwner),
				Win32UIAutomationInterop.UIA_OrientationPropertyId => MapOrientation(peer),

				// Position in group
				Win32UIAutomationInterop.UIA_PositionInSetPropertyId => GetPositiveOrNull(peer?.GetPositionInSet() ?? (_isVirtualPeer ? 0 : AutomationProperties.GetPositionInSet(ConnectedOwner))),
				Win32UIAutomationInterop.UIA_SizeOfSetPropertyId => GetPositiveOrNull(peer?.GetSizeOfSet() ?? (_isVirtualPeer ? 0 : AutomationProperties.GetSizeOfSet(ConnectedOwner))),
				Win32UIAutomationInterop.UIA_LevelPropertyId => GetPositiveOrNull(peer?.GetLevel() ?? (_isVirtualPeer ? 0 : AutomationProperties.GetLevel(ConnectedOwner))),

				// Form validation
				Win32UIAutomationInterop.UIA_IsDataValidForFormPropertyId => peer?.IsDataValidForForm() ?? true,

				// Dialog
				Win32UIAutomationInterop.UIA_IsDialogPropertyId => peer?.IsDialog() ?? false,

				// Relation properties
				Win32UIAutomationInterop.UIA_LabeledByPropertyId => GetLabeledByProvider(peer),
				Win32UIAutomationInterop.UIA_DescribedByPropertyId => GetRelationProviders(peer?.GetDescribedBy()),
				Win32UIAutomationInterop.UIA_ControllerForPropertyId => GetRelationProviders(peer?.GetControlledPeers()),
				Win32UIAutomationInterop.UIA_FlowsToPropertyId => GetRelationProviders(peer?.GetFlowsTo()),
				Win32UIAutomationInterop.UIA_FlowsFromPropertyId => GetRelationProviders(peer?.GetFlowsFrom()),

				// ARIA properties - not applicable for non-web frameworks
				Win32UIAutomationInterop.UIA_AriaRolePropertyId => null,
				Win32UIAutomationInterop.UIA_AriaPropertiesPropertyId => null,

				// Culture / peripheral / other
				// UIAWrapper::ConvertToVariant returns VT_I4, including an explicit zero LCID.
				Win32UIAutomationInterop.UIA_CulturePropertyId => peer?.GetCulture() ?? 0,
				Win32UIAutomationInterop.UIA_IsPeripheralPropertyId => peer?.IsPeripheral() ?? false,

				// Annotations — one GetAnnotations() serves both the type ids and the element providers
				// (WinUI UIAWrapper.cpp:707-712).
				Win32UIAutomationInterop.UIA_AnnotationTypesPropertyId => GetAnnotationTypes(peer),
				Win32UIAutomationInterop.UIA_AnnotationObjectsPropertyId => GetAnnotationObjects(peer),

				_ => null,
			};

			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				var propName = GetPropertyName(propertyId);
				this.Log().Trace($"[UIA] GetPropertyValue({propName}) on {DescribeElement()} → {DescribePropertyValue(result)}");
			}

			return result;
		}
		catch (Exception ex)
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"GetPropertyValue({propertyId}) failed: {ex.Message}");
			}
			return null;
		}
	}

	public IRawElementProviderSimple? HostRawElementProvider
	{
		get
		{
			ThrowIfDisconnected();
			if (_isRoot)
			{
				var hr = Win32UIAutomationInterop.UiaHostProviderFromHwnd(_hwnd, out var hostProvider);

				if (this.Log().IsEnabled(LogLevel.Trace))
				{
					this.Log().Trace($"[UIA] HostRawElementProvider: hwnd=0x{_hwnd:X}, hr=0x{hr:X}, hostProvider={(hostProvider is not null ? "present" : "NULL")}");
				}

				return hostProvider;
			}
			return null;
		}
	}

	// IRawElementProviderFragment

	public IRawElementProviderFragment? Navigate(NavigateDirection direction)
	{
		ThrowIfDisconnected();
		try
		{
			var result = direction switch
			{
				NavigateDirection.Parent => FindParentProvider(),
				NavigateDirection.FirstChild => GetFirstChild(),
				NavigateDirection.LastChild => GetLastChild(),
				NavigateDirection.NextSibling => GetNextSibling(),
				NavigateDirection.PreviousSibling => GetPreviousSibling(),
				_ => null,
			};

			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				var targetDesc = result is Win32RawElementProvider targetProvider
					? targetProvider.DescribeElement()
					: "(null)";
				this.Log().Trace($"[UIA] Navigate({direction}) on {DescribeElement()} → {targetDesc}");
			}

			return result;
		}
		catch (Exception ex)
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"Navigate({direction}) on {DescribeElement()} failed: {ex.Message}");
			}
			return null;
		}
	}

	public int[]? GetRuntimeId()
	{
		ThrowIfDisconnected();
		return [Win32UIAutomationInterop.UiaAppendRuntimeId, _runtimeId];
	}

	public UiaRect BoundingRectangle
	{
		get
		{
			ThrowIfDisconnected();
			try
			{
				Windows.Foundation.Rect logicalRect;

				if (_isVirtualPeer && RepresentedPeer is { } virtualPeer)
				{
					// Virtual peers (e.g. DataGridItemAutomationPeer) share their
					// UIElement owner with other peers. The peer overrides
					// GetBoundingRectangleCore to delegate to the actual visual
					// element (e.g. the DataGridRow), so use the peer's bounds.
					logicalRect = virtualPeer.GetBoundingRectangle();
					if (logicalRect.Width <= 0 || logicalRect.Height <= 0)
					{
						return default;
					}
				}
				else
				{
					// Clipped global bounds — the same machinery as IsOffscreen and GetClickablePoint,
					// so composition-level clips (e.g. the ScrollViewer viewport InsetClip and layout
					// clips) are honored, not just the Clip DP.
					logicalRect = ConnectedOwner.GetGlobalBoundsWithOptions(
						ignoreClipping: false,
						ignoreClippingOnScrollContentPresenters: false,
						useTargetInformation: false);

					if (logicalRect.Width <= 0 || logicalRect.Height <= 0)
					{
						return default;
					}
				}

				// Convert logical pixels to physical screen coordinates
				var dpiScale = GetLogicalToPhysicalScale();

				var clientOrigin = new System.Drawing.Point(0, 0);
				Win32UIAutomationInterop.ClientToScreen(_hwnd, ref clientOrigin);

				return new UiaRect
				{
					Left = clientOrigin.X + logicalRect.X * dpiScale,
					Top = clientOrigin.Y + logicalRect.Y * dpiScale,
					Width = logicalRect.Width * dpiScale,
					Height = logicalRect.Height * dpiScale,
				};
			}
			catch (Exception ex)
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().Debug($"BoundingRectangle failed: {ex.Message}");
				}
				return default;
			}
		}
	}

	// MUX Reference UIAWrapper.cpp CUIAWrapper::GetPropertyValueImpl (ClickablePoint_Property)
	// Returns the peer-supplied clickable point converted to physical screen
	// coordinates. A (0,0) point is treated as unset (VT_EMPTY → null) so UIA
	// falls back to its bounding-rectangle heuristic — matching WinUI, whose
	// default GetClickablePointCore also returns (0,0). Only peers that override
	// GetClickablePointCore produce a non-empty value here.
	private double[]? GetClickablePoint(AutomationPeer? peer)
	{
		if (peer is null)
		{
			return null;
		}

		var point = peer.GetClickablePoint();
		if ((point.X == 0 && point.Y == 0) || double.IsNaN(point.X) || double.IsNaN(point.Y))
		{
			return null;
		}

		// Convert logical client coordinates to physical screen coordinates,
		// mirroring BoundingRectangle's DPI scale + ClientToScreen step.
		var dpiScale = GetLogicalToPhysicalScale();

		var clientOrigin = new System.Drawing.Point(0, 0);
		if (!Win32UIAutomationInterop.ClientToScreen(_hwnd, ref clientOrigin))
		{
			return null;
		}

		// UIA_ClickablePointPropertyId is a VT_R8 | VT_ARRAY of [x, y].
		return
		[
			clientOrigin.X + point.X * dpiScale,
			clientOrigin.Y + point.Y * dpiScale,
		];
	}

	// The scale Uno draws this window at: the display scale override when one is set, else the window's DPI.
	private float GetLogicalToPhysicalScale()
	{
		if (Win32DisplayScale.Override is { } scaleOverride)
		{
			return scaleOverride;
		}

		float dpiScale = Win32UIAutomationInterop.GetDpiForWindow(_hwnd)
			/ (float)Win32UIAutomationInterop.USER_DEFAULT_SCREEN_DPI;
		return dpiScale <= 0 ? 1.0f : dpiScale;
	}

	public IRawElementProviderFragment[]? GetEmbeddedFragmentRoots()
	{
		ThrowIfDisconnected();
		return null;
	}

	public void SetFocus()
	{
		ThrowIfDisconnected();
		if (ConnectedOwner is Control control)
		{
			control.Focus(FocusState.Programmatic);
		}
		else
		{
			// For non-Control elements, try to set focus via the automation peer
			GetAutomationPeer()?.SetFocus();
		}
	}

	public IRawElementProviderFragmentRoot? FragmentRoot
	{
		get
		{
			ThrowIfDisconnected();
			return _accessibility.RootProvider;
		}
	}

	// IRawElementProviderFragmentRoot (only meaningful on root element)

	public IRawElementProviderFragment? ElementProviderFromPoint(double x, double y)
	{
		ThrowIfDisconnected();
		try
		{
			var deepest = FindDeepestProviderAtPoint(x, y) ?? this;

			// If the deepest hit lives anywhere inside a ControlTemplate (its
			// visual chain crosses an element whose TemplatedParent is set), return
			// the outermost owning control instead. Matches WinUI behavior where
			// hit-testing addresses the user-facing control (TextBox/Button), not
			// the inner template parts. Walking the visual tree (not just
			// TemplatedParent directly) covers the case where a ContentPresenter
			// synthesizes a TextBlock for string content — that TextBlock has no
			// TemplatedParent of its own, but its visual parent does.
			var result = WalkUpToContainingControl(deepest, x, y);

			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				var resultDesc = result is Win32RawElementProvider rp ? rp.DescribeElement() : "self";
				this.Log().Trace($"[UIA] ElementProviderFromPoint({x:F0}, {y:F0}) → {resultDesc}");
			}

			return result;
		}
		catch (Exception ex)
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"ElementProviderFromPoint({x}, {y}) failed: {ex.Message}");
			}
			return this;
		}
	}

	/// <summary>
	/// Walks the visual ancestors of <paramref name="provider"/>'s owner. If any
	/// ancestor (including the owner itself) has a templated parent (i.e. it lives
	/// inside that control's ControlTemplate), return the outermost such templated
	/// parent so UIA clients see the control, not its template parts.
	/// </summary>
	/// <remarks>
	/// Reads the templated parent via the internal weak-reference store
	/// (<see cref="DependencyObjectExtensions.GetTemplatedParent"/>) rather than
	/// the generated <c>TemplatedParent</c> DependencyProperty. Uno's template
	/// instantiation code (<c>FrameworkTemplatePool</c>, <c>XamlObjectBuilder</c>,
	/// <c>ContentPresenter</c>) only populates the weak-reference store; the DP
	/// remains unset, so reading <c>fe.TemplatedParent</c> directly always returns
	/// null and the walk-up would never trigger.
	/// </remarks>
	private IRawElementProviderFragment WalkUpToContainingControl(
		IRawElementProviderFragment provider, double screenX, double screenY)
	{
		if (provider is not Win32RawElementProvider current || current._isRoot)
		{
			return provider;
		}

		// (1) If the deepest hit is already a user-level Control (TP=null AND is Control),
		// don't promote — we're at the user-facing widget. This avoids walking past a
		// hit RadioButton/Button/etc. up into its container's template chrome.
		var currentOwner = current.ConnectedOwner;
		if (currentOwner is Control && currentOwner.GetTemplatedParent() is null)
		{
			return current;
		}

		// (2) Walk visual ancestors looking for the FIRST element with a TemplatedParent.
		// That element is part of some control's template; its TemplatedParent is the
		// control we should address. Required because some inner rendering elements
		// (e.g. the DisplayBlock TextBlock inside a TextBox's template) have TP=null
		// themselves but live inside a TP-bearing visual subtree.
		DependencyObject? walker = currentOwner;
		UIElement? final = null;
		var iter = 0;
		while (walker is not null && iter++ < 64)
		{
			if (walker.GetTemplatedParent() is UIElement tpElement)
			{
				final = tpElement;
				break;
			}
			walker = VisualTreeHelper.GetParent(walker);
		}

		if (final is null)
		{
			return current;
		}

		// (3) Follow the TemplatedParent chain from `final` upward. This handles nested
		// templates like ImplicitTextBlock → ContentPresenter → RadioButton, where each
		// jump moves us out one nesting level.
		iter = 0;
		while (iter++ < 64)
		{
			if (final.GetTemplatedParent() is not UIElement tpElement)
			{
				break;
			}
			final = tpElement;
		}

		var tpProv = _accessibility.GetOrCreateProvider(final);
		if (tpProv is null || !tpProv.ContainsPoint(screenX, screenY))
		{
			return current;
		}

		return tpProv;
	}

	public IRawElementProviderFragment? GetFocus()
	{
		ThrowIfDisconnected();
		try
		{
			var xamlRoot = ConnectedOwner.XamlRoot;
			if (xamlRoot is null)
			{
				if (this.Log().IsEnabled(LogLevel.Trace))
				{
					this.Log().Trace($"[UIA] GetFocus: XamlRoot is null on {DescribeElement()}");
				}
				return null;
			}

			var focusedElement = FocusManager.GetFocusedElement(xamlRoot);
			if (focusedElement is UIElement uiElement)
			{
				var focusedPeer = uiElement.GetOrCreateAutomationPeer();

				// Return the provider for the focused element's effective automation peer,
				// or its nearest ancestor that has an automation peer.
				var result = focusedPeer is not null
					? _accessibility.GetProviderForPeer(focusedPeer, resolveEventsSource: true)
						?? FindNearestProviderAncestor(uiElement)
					: FindNearestProviderAncestor(uiElement);

				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					var desc = result is Win32RawElementProvider p ? p.DescribeElement() : "(null)";
					this.Log().Debug($"[UIA] GetFocus → focused={uiElement.GetType().Name}, provider={desc}");
				}

				return result;
			}
			else
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().Debug($"[UIA] GetFocus → no focused UIElement (focusedElement={focusedElement?.GetType().Name ?? "null"})");
				}
			}
		}
		catch (Exception ex)
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"GetFocus failed: {ex.Message}");
			}
		}
		return null;
	}

	// Navigation helpers - use automation peer tree, not visual tree

	/// <summary>
	/// Gets the automation peer children for this element. If the element has an
	/// automation peer, its <see cref="AutomationPeer.GetChildren"/> provides the
	/// filtered/flattened list. Otherwise we walk the visual tree to collect peers,
	/// mimicking <see cref="FrameworkElementAutomationPeer.GetChildrenCore"/>.
	/// </summary>
	internal void InvalidateChildrenCache() => InvalidateChildrenCache(null);

	/// <summary>
	/// Clears this provider's cached automation children and cascades the
	/// invalidation through the UIA child links we previously built.
	/// </summary>
	/// <remarks>
	/// Cascading is required for correctness, not just hygiene. Structure-change
	/// signals only reach providers that are registered by <see cref="UIElement"/>
	/// in <see cref="Win32Accessibility"/>'s element table (resolved by walking the
	/// visual tree). "Virtual" peers — e.g. WCT DataGrid's
	/// <c>DataGridItemAutomationPeer</c>, whose owner is the DataGrid itself and
	/// whose children are computed live from the currently-displayed row — are
	/// keyed only by peer, so the visual-tree walk can never reach them. Without
	/// the cascade their cached children survive a data refresh and the row keeps
	/// reporting the now-detached (empty) cell peers. By following the cached child
	/// peers to their providers we drop the whole stale subtree, so the next UIA
	/// query re-invokes <c>GetChildren()</c> and rebuilds it from current state.
	/// </remarks>
	private void InvalidateChildrenCache(HashSet<Win32RawElementProvider>? visited)
	{
		var children = _cachedAutomationChildren;
		_cachedAutomationChildren = null;

		if (children is null || children.Count == 0)
		{
			return;
		}

		visited ??= new HashSet<Win32RawElementProvider>(ReferenceEqualityComparer.Instance);
		if (!visited.Add(this))
		{
			return;
		}

		for (var i = 0; i < children.Count; i++)
		{
			var childProvider = _accessibility.TryGetExistingProviderResolvingEventsSource(children[i]);
			if (childProvider is not null && !ReferenceEquals(childProvider, this))
			{
				childProvider.InvalidateChildrenCache(visited);
			}
		}
	}

	private IList<AutomationPeer>? GetAutomationChildren()
	{
		if (_cachedAutomationChildren is not null)
		{
			return _cachedAutomationChildren;
		}

		var peer = GetAutomationPeer();
		IList<AutomationPeer>? result;

		if (peer is not null)
		{
			result = peer.GetChildren();
		}
		else
		{
			// Fallback for elements without automation peers (e.g. root if it's a raw panel):
			// Walk visual tree and collect automation peers from descendants.
			var children = new List<AutomationPeer>();
			CollectAutomationPeers(ConnectedOwner, children);
			result = children.Count > 0 ? children : null;
		}

		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			var count = result?.Count ?? 0;
			var peerDesc = peer?.GetType().Name ?? "none";
			this.Log().Trace($"[UIA] GetAutomationChildren on {DescribeElement()} (peer={peerDesc}) → {count} children");
		}

		_cachedAutomationChildren = result;
		return result;
	}

	private static void CollectAutomationPeers(UIElement element, List<AutomationPeer> result)
	{
		CollectAutomationPeers(element, result, 0);
	}

	private static void CollectAutomationPeers(UIElement element, List<AutomationPeer> result, int depth)
	{
		if (depth > MaxHitTestDepth)
		{
			return;
		}

		foreach (var child in element.GetChildren())
		{
			if (child.Visibility == Visibility.Collapsed)
			{
				continue;
			}

			var peer = child.GetOrCreateAutomationPeer();
			if (peer is not null)
			{
				result.Add(peer);
			}
			else
			{
				// No peer on this element - flatten by recursing into its children
				CollectAutomationPeers(child, result, depth + 1);
			}
		}
	}

	private IRawElementProviderFragment? GetFirstChild()
	{
		// The HWND root must expose the outer synthetic pane as its only child,
		// matching WinAppSDK's window → pane → pane → content structure. The
		// inner pane forwards back into GetFirstChildCore to walk the user
		// content normally.
		if (_isRoot)
		{
			return _accessibility.OuterPane;
		}

		return GetFirstChildCore();
	}

	private IRawElementProviderFragment? GetLastChild()
	{
		if (_isRoot)
		{
			return _accessibility.OuterPane;
		}

		return GetLastChildCore();
	}

	/// <summary>
	/// Performs the actual first-child resolution against the automation peer
	/// tree (bypassing the synthetic-pane interception applied at the root).
	/// Called directly by the inner synthetic pane to forward child queries
	/// into the user content.
	/// </summary>
	internal IRawElementProviderFragment? GetFirstChildCore()
	{
		var children = GetAutomationChildren();
		if (children is null || children.Count == 0)
		{
			return null;
		}

		HashSet<Win32RawElementProvider>? ancestors = null;
		for (var i = 0; i < children.Count; i++)
		{
			var provider = _accessibility.GetProviderForPeer(children[i], resolveEventsSource: true);
			if (provider is not null)
			{
				ancestors ??= BuildAncestorSet();
				if (!ancestors.Contains(provider))
				{
					return provider;
				}
				if (this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().Warn(
						$"[UIA] Cycle detected: skipping child {provider.DescribeElement()} " +
						$"(runtimeId={provider._runtimeId}) of {DescribeElement()} — it is an ancestor");
				}
			}
		}
		return null;
	}

	/// <summary>
	/// Performs the actual last-child resolution. See <see cref="GetFirstChildCore"/>.
	/// </summary>
	internal IRawElementProviderFragment? GetLastChildCore()
	{
		var children = GetAutomationChildren();
		if (children is null || children.Count == 0)
		{
			return null;
		}

		HashSet<Win32RawElementProvider>? ancestors = null;
		for (var i = children.Count - 1; i >= 0; i--)
		{
			var provider = _accessibility.GetProviderForPeer(children[i], resolveEventsSource: true);
			if (provider is not null)
			{
				ancestors ??= BuildAncestorSet();
				if (!ancestors.Contains(provider))
				{
					return provider;
				}
				if (this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().Warn(
						$"[UIA] Cycle detected: skipping child {provider.DescribeElement()} " +
						$"(runtimeId={provider._runtimeId}) of {DescribeElement()} — it is an ancestor");
				}
			}
		}
		return null;
	}

	private IRawElementProviderFragment? GetNextSibling()
	{
		// Walk siblings via the real (non-synthetic) parent so this logic stays
		// in the user-content tree. The synthetic panes have a single child each,
		// so an element whose real parent is the root has no UIA siblings anyway.
		var parentProvider = FindRealParentProvider();
		if (parentProvider is null)
		{
			return null;
		}

		var siblings = parentProvider.GetAutomationChildren();
		if (siblings is null)
		{
			return null;
		}

		var myPeer = GetAutomationPeer();
		var foundSelf = false;
		HashSet<Win32RawElementProvider>? ancestors = null;

		for (var i = 0; i < siblings.Count; i++)
		{
			if (foundSelf)
			{
				var provider = _accessibility.GetProviderForPeer(siblings[i], resolveEventsSource: true);
				if (provider is not null)
				{
					ancestors ??= BuildAncestorSet();
					if (!ancestors.Contains(provider))
					{
						return provider;
					}
				}
			}
			else if (IsSamePeer(siblings[i], myPeer))
			{
				foundSelf = true;
			}
		}
		return null;
	}

	private IRawElementProviderFragment? GetPreviousSibling()
	{
		// See GetNextSibling — walk via the real parent so synthetic panes
		// remain invisible to sibling navigation.
		var parentProvider = FindRealParentProvider();
		if (parentProvider is null)
		{
			return null;
		}

		var siblings = parentProvider.GetAutomationChildren();
		if (siblings is null)
		{
			return null;
		}

		var myPeer = GetAutomationPeer();
		Win32RawElementProvider? previous = null;
		HashSet<Win32RawElementProvider>? ancestors = null;

		for (var i = 0; i < siblings.Count; i++)
		{
			if (IsSamePeer(siblings[i], myPeer))
			{
				return previous;
			}
			var provider = _accessibility.GetProviderForPeer(siblings[i], resolveEventsSource: true);
			if (provider is not null)
			{
				ancestors ??= BuildAncestorSet();
				if (!ancestors.Contains(provider))
				{
					previous = provider;
				}
			}
		}
		return null;
	}

	/// <summary>
	/// Builds a set containing this provider and all its ancestors in the UIA tree.
	/// Used by child/sibling navigation to detect and break cycles where a descendant
	/// peer resolves to an ancestor's provider (e.g. WCT DataGrid whose
	/// DataGridRowsPresenterAutomationPeer returns the DataGrid's canonical peer
	/// as a child via CreatePeerForElement).
	/// </summary>
	private HashSet<Win32RawElementProvider> BuildAncestorSet()
	{
		// Walk the real provider chain only. Synthetic panes are intentionally
		// excluded from cycle detection — they have no automation peer and
		// cannot participate in WCT-style peer-tree cycles.
		var ancestors = new HashSet<Win32RawElementProvider>(ReferenceEqualityComparer.Instance);
		ancestors.Add(this);
		var current = FindRealParentProvider();
		var maxDepth = 200;
		while (current is not null && maxDepth-- > 0)
		{
			if (!ancestors.Add(current))
			{
				break; // cycle in parent chain itself
			}
			if (current._isRoot)
			{
				break;
			}
			current = current.FindRealParentProvider();
		}
		return ancestors;
	}

	/// <summary>
	/// Finds the parent UIA provider for this element. Prefers the automation
	/// peer tree (via <see cref="AutomationPeer.GetParent"/>) since it may
	/// differ from the visual tree — e.g. <see cref="ItemAutomationPeer"/>'s
	/// parent is the <see cref="ItemsControlAutomationPeer"/>, not the visual
	/// parent. Falls back to walking the visual tree if the peer tree doesn't
	/// resolve to a provider.
	/// </summary>
	/// <summary>
	/// Returns the UIA parent for this provider, promoting the HWND root to
	/// the inner synthetic pane so that <see cref="NavigateDirection.Parent"/>
	/// chains walk window → outer pane → inner pane → user content (matches
	/// WinAppSDK's content-island tree shape).
	/// </summary>
	private IRawElementProviderFragment? FindParentProvider()
	{
		var realParent = FindRealParentProvider();
		if (realParent is null)
		{
			return null;
		}

		// Promote the HWND root to the inner synthetic pane so that the user
		// content's parent chain walks into the synthesized pane structure
		// rather than jumping straight to the window.
		if (realParent._isRoot)
		{
			return _accessibility.InnerPane;
		}

		return realParent;
	}

	/// <summary>
	/// Returns the real (non-synthetic) <see cref="Win32RawElementProvider"/>
	/// parent, walking the automation peer tree with a visual-tree fallback.
	/// Used by sibling navigation and cycle detection where synthetic panes
	/// must remain invisible.
	/// </summary>
	private Win32RawElementProvider? FindRealParentProvider()
	{
		if (_isRoot)
		{
			return null;
		}

		// First, try the automation peer tree. This is the correct path for
		// ItemAutomationPeer and other peers whose logical parent differs
		// from the visual parent.
		var myPeer = GetAutomationPeer();
		if (myPeer?.GetParent() is { } parentPeer)
		{
			var parentProvider = _accessibility.GetProviderForPeer(parentPeer);
			if (parentProvider is not null)
			{
				return parentProvider;
			}
		}

		// Fall back to the visual tree when the peer tree doesn't yield a
		// provider (e.g. the parent peer has no owner element yet).
		var current = VisualTreeHelper.GetParent(ConnectedOwner) as UIElement;
		while (current is not null)
		{
			// Check if this is the root element
			if (_accessibility.RootProvider is { } root && ReferenceEquals(root.Owner, current))
			{
				return root;
			}

			// Check if this ancestor has an automation peer
			if (current.GetOrCreateAutomationPeer() is not null)
			{
				return _accessibility.GetOrCreateProvider(current);
			}

			current = VisualTreeHelper.GetParent(current) as UIElement;
		}

		// If no ancestor with a peer was found, return the root
		return _accessibility.RootProvider;
	}

	/// <summary>
	/// Finds the nearest ancestor with a UIA provider, for elements that
	/// might not have a direct provider themselves.
	/// </summary>
	private Win32RawElementProvider? FindNearestProviderAncestor(UIElement element)
	{
		var current = VisualTreeHelper.GetParent(element) as UIElement;
		while (current is not null)
		{
			// Use GetOrCreateProvider so that ancestor providers are lazily created —
			// GetProvider only looks in the already-created cache and would fall back to
			// root when no providers have been created yet (e.g. on first GetFocus call).
			var provider = _accessibility.GetOrCreateProvider(current);
			if (provider is not null)
			{
				return provider;
			}
			current = VisualTreeHelper.GetParent(current) as UIElement;
		}
		return _accessibility.RootProvider;
	}

	/// <summary>
	/// Compares two automation peers for identity. Uses reference equality first,
	/// then falls back to checking if they wrap the same UIElement — but only
	/// when both peers are the canonical (element-owned) peer. Virtual peers
	/// (e.g., DataGridItemAutomationPeer) share the same UIElement owner and
	/// must be compared by reference only.
	/// </summary>
	private static bool IsSamePeer(AutomationPeer? a, AutomationPeer? b)
	{
		if (a is null || b is null)
		{
			return false;
		}

		if (ReferenceEquals(a, b))
		{
			return true;
		}

		// Fall back to comparing owner UIElements, but only when each
		// peer IS the canonical peer for its owner. Skip the fallback
		// when either peer is a "virtual" peer that shares its owner
		// with other peers (e.g. DataGridItemAutomationPeer).
		if (a is FrameworkElementAutomationPeer feapA
			&& b is FrameworkElementAutomationPeer feapB
			&& ReferenceEquals(feapA.Owner, feapB.Owner))
		{
			// Verify both are canonical for their shared owner
			var canonicalPeer = feapA.Owner.GetOrCreateAutomationPeer();
			return canonicalPeer is not null
				&& (ReferenceEquals(a, canonicalPeer) || ReferenceEquals(b, canonicalPeer));
		}

		return false;
	}

	// Hit testing helper

	private Win32RawElementProvider? FindDeepestProviderAtPoint(double screenX, double screenY)
		=> FindDeepestProviderAtPoint(screenX, screenY, new HashSet<Win32RawElementProvider>(), 0);

	private Win32RawElementProvider? FindDeepestProviderAtPoint(double screenX, double screenY, HashSet<Win32RawElementProvider> visited, int depth)
	{
		if (!visited.Add(this))
		{
			return null;
		}

		if (depth > MaxHitTestDepth)
		{
			return null;
		}

		// Use the automation children (filtered tree) for hit testing
		var children = GetAutomationChildren();
		if (children is not null)
		{
			// Search in reverse order (topmost Z-index first)
			for (var i = children.Count - 1; i >= 0; i--)
			{
				var childProvider = _accessibility.GetProviderForPeer(children[i], resolveEventsSource: true);
				if (childProvider is not null && !ReferenceEquals(childProvider, this))
				{
					var found = childProvider.FindDeepestProviderAtPoint(screenX, screenY, visited, depth + 1);
					if (found is not null)
					{
						return found;
					}
				}
			}
		}

		// Check if point is within this element's bounds
		if (ContainsPoint(screenX, screenY))
		{
			return this;
		}

		return null;
	}

	// Property helpers

	private IRawElementProviderSimple? GetLabeledByProvider(AutomationPeer? peer)
	{
		if (!_isVirtualPeer)
		{
			// Check AutomationProperties.LabeledBy attached property first
			var labeledByElement = AutomationProperties.GetLabeledBy(ConnectedOwner);
			if (labeledByElement is UIElement labelElement)
			{
				return _accessibility.GetProviderForRelatedElement(labelElement);
			}
		}

		// Fall back to peer's GetLabeledBy()
		if (peer?.GetLabeledBy() is { } labeledByPeer)
		{
			return _accessibility.GetProviderForRelatedPeer(labeledByPeer);
		}

		return null;
	}

	// Converts a peer relation list (DescribedBy / ControllerFor / FlowsTo / FlowsFrom) to the UIA
	// provider array the relation property expects. Returns null when empty so the property reads as
	// not-supported rather than an empty array, matching WinUI (UIAWrapper.cpp relation handling).
	private IRawElementProviderSimple[]? GetRelationProviders(IEnumerable<AutomationPeer>? peers)
	{
		if (peers is null)
		{
			return null;
		}

		List<IRawElementProviderSimple>? providers = null;
		foreach (var relatedPeer in peers)
		{
			if (relatedPeer is not null && _accessibility.GetProviderForRelatedPeer(relatedPeer) is { } provider)
			{
				(providers ??= new List<IRawElementProviderSimple>()).Add(provider);
			}
		}

		return providers?.ToArray();
	}

	// Serves UIA_AnnotationTypesPropertyId: the AnnotationType id of each annotation on this element
	// (WinUI ConvertToVariant for AnnotationTypes_Property). AutomationPeerAnnotation.Type mirrors the
	// WinUI AnnotationType enum, so the raw int value is the UIA annotation type id.
	private int[]? GetAnnotationTypes(AutomationPeer? peer)
	{
		var annotations = peer?.GetAnnotations();
		if (annotations is null || annotations.Count == 0)
		{
			return null;
		}

		var types = new int[annotations.Count];
		for (var i = 0; i < annotations.Count; i++)
		{
			types[i] = (int)annotations[i].Type;
		}

		return types;
	}

	// Serves UIA_AnnotationObjectsPropertyId: an array index-aligned with AnnotationTypes carrying the
	// provider for each annotation's target element (AutomationPeerAnnotation.Peer), with a null entry
	// for element-less annotations, returning nothing when every entry is null. Mirrors WinUI's
	// CUIAWindow::AutomationPeerAnnotationCollectionToVariant (a null is a valid annotation object).
	private IRawElementProviderSimple?[]? GetAnnotationObjects(AutomationPeer? peer)
	{
		var annotations = peer?.GetAnnotations();
		if (annotations is null || annotations.Count == 0)
		{
			return null;
		}

		var objects = new IRawElementProviderSimple?[annotations.Count];
		var hasNonNull = false;
		for (var i = 0; i < annotations.Count; i++)
		{
			if (annotations[i].Peer is { } annotationPeer &&
				_accessibility.GetProviderForPeer(annotationPeer) is { } provider)
			{
				objects[i] = provider;
				hasNonNull = true;
			}
		}

		return hasNonNull ? objects : null;
	}

	private string? GetName(AutomationPeer? peer)
	{
		if (_isRoot && peer is null)
		{
			// Root without a peer returns the window title
			return GetWindowTitle();
		}

		// Return null instead of empty string so UIA knows the name is unset
		// and can fall back to other name computation strategies.
		return GetNonEmpty(peer?.GetName());
	}

	private string? GetAutomationId(AutomationPeer? peer)
	{
		if (!_isVirtualPeer)
		{
			// Prefer the attached property on the owner element, fall back to the peer
			var id = AutomationProperties.GetAutomationId(ConnectedOwner);
			if (!string.IsNullOrEmpty(id))
			{
				return id;
			}
		}

		return GetNonEmpty(peer?.GetAutomationId());
	}

	private int GetControlTypeId(AutomationPeer? peer)
	{
		if (peer is null)
		{
			// The HWND root has no managed AutomationPeer; expose it to UIA as a Window so screen
			// readers treat the Skia/Win32 host as a top-level window (matches WinUI behavior).
			return _isRoot
				? Win32UIAutomationInterop.UIA_WindowControlTypeId
				: Win32UIAutomationInterop.UIA_CustomControlTypeId;
		}

		return MapControlType(peer.GetAutomationControlType());
	}

	private bool GetIsControlElement(AutomationPeer? peer)
	{
		if (_isRoot)
		{
			return true;
		}

		// Elements without automation peers are not control elements
		return peer?.IsControlElement() ?? false;
	}

	private bool GetIsContentElement(AutomationPeer? peer)
	{
		if (_isRoot)
		{
			return true;
		}

		return peer?.IsContentElement() ?? false;
	}

	private int GetProcessId()
	{
		_ = Win32UIAutomationInterop.GetWindowThreadProcessId(_hwnd, out var processId);
		return processId;
	}

	private string? GetWindowTitle()
	{
		if (!_isRoot)
		{
			return null;
		}

		// Try to get the window title from the HWND
		try
		{
			var titleLength = GetWindowTextLength(_hwnd);
			if (titleLength > 0)
			{
				var buffer = new char[titleLength + 1];
				unsafe
				{
					fixed (char* pBuffer = buffer)
					{
						var charsRead = GetWindowText(_hwnd, pBuffer, buffer.Length);
						if (charsRead > 0)
						{
							return new string(buffer, 0, charsRead);
						}
					}
				}
			}
		}
		catch
		{
			// Fall through
		}

		return "Uno Platform";
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetWindowTextLength(nint hWnd);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern unsafe int GetWindowText(nint hWnd, char* lpString, int nMaxCount);

	private static string? GetNonEmpty(string? value)
		=> string.IsNullOrEmpty(value) ? null : value;

	private static int? GetPositiveOrNull(int value)
		=> value > 0 ? value : null;

	private static int? MapOrientation(AutomationPeer? peer)
	{
		if (peer is null)
		{
			return null;
		}
		return peer.GetOrientation() switch
		{
			AutomationOrientation.Horizontal => Win32UIAutomationInterop.OrientationType_Horizontal,
			AutomationOrientation.Vertical => Win32UIAutomationInterop.OrientationType_Vertical,
			_ => Win32UIAutomationInterop.OrientationType_None,
		};
	}

	internal static int MapHeadingLevel(AutomationHeadingLevel level) => level switch
	{
		AutomationHeadingLevel.None => Win32UIAutomationInterop.HeadingLevel_None,
		AutomationHeadingLevel.Level1 => Win32UIAutomationInterop.HeadingLevel1,
		AutomationHeadingLevel.Level2 => Win32UIAutomationInterop.HeadingLevel2,
		AutomationHeadingLevel.Level3 => Win32UIAutomationInterop.HeadingLevel3,
		AutomationHeadingLevel.Level4 => Win32UIAutomationInterop.HeadingLevel4,
		AutomationHeadingLevel.Level5 => Win32UIAutomationInterop.HeadingLevel5,
		AutomationHeadingLevel.Level6 => Win32UIAutomationInterop.HeadingLevel6,
		AutomationHeadingLevel.Level7 => Win32UIAutomationInterop.HeadingLevel7,
		AutomationHeadingLevel.Level8 => Win32UIAutomationInterop.HeadingLevel8,
		AutomationHeadingLevel.Level9 => Win32UIAutomationInterop.HeadingLevel9,
		_ => Win32UIAutomationInterop.HeadingLevel_None,
	};

	private int? GetLandmarkTypeProperty()
	{
		var owner = ConnectedOwner;
		var type = AutomationProperties.GetLandmarkType(owner);
		if (type == AutomationLandmarkType.None &&
			!string.IsNullOrEmpty(AutomationProperties.GetLocalizedLandmarkType(owner)))
		{
			// Match WinUI (UIAWrapper.cpp): a LocalizedLandmarkType with no LandmarkType is a Custom landmark.
			return Win32UIAutomationInterop.UIA_CustomLandmarkTypeId;
		}

		return MapLandmarkType(type);
	}

	internal static int? MapLandmarkType(AutomationLandmarkType type) => type switch
	{
		AutomationLandmarkType.None => null,
		AutomationLandmarkType.Custom => Win32UIAutomationInterop.UIA_CustomLandmarkTypeId,
		AutomationLandmarkType.Form => Win32UIAutomationInterop.UIA_FormLandmarkTypeId,
		AutomationLandmarkType.Main => Win32UIAutomationInterop.UIA_MainLandmarkTypeId,
		AutomationLandmarkType.Navigation => Win32UIAutomationInterop.UIA_NavigationLandmarkTypeId,
		AutomationLandmarkType.Search => Win32UIAutomationInterop.UIA_SearchLandmarkTypeId,
		_ => null,
	};

	internal static int MapControlType(AutomationControlType controlType) => controlType switch
	{
		AutomationControlType.Button => Win32UIAutomationInterop.UIA_ButtonControlTypeId,
		AutomationControlType.Calendar => Win32UIAutomationInterop.UIA_CalendarControlTypeId,
		AutomationControlType.CheckBox => Win32UIAutomationInterop.UIA_CheckBoxControlTypeId,
		AutomationControlType.ComboBox => Win32UIAutomationInterop.UIA_ComboBoxControlTypeId,
		AutomationControlType.Edit => Win32UIAutomationInterop.UIA_EditControlTypeId,
		AutomationControlType.Hyperlink => Win32UIAutomationInterop.UIA_HyperlinkControlTypeId,
		AutomationControlType.Image => Win32UIAutomationInterop.UIA_ImageControlTypeId,
		AutomationControlType.ListItem => Win32UIAutomationInterop.UIA_ListItemControlTypeId,
		AutomationControlType.List => Win32UIAutomationInterop.UIA_ListControlTypeId,
		AutomationControlType.Menu => Win32UIAutomationInterop.UIA_MenuControlTypeId,
		AutomationControlType.MenuBar => Win32UIAutomationInterop.UIA_MenuBarControlTypeId,
		AutomationControlType.MenuItem => Win32UIAutomationInterop.UIA_MenuItemControlTypeId,
		AutomationControlType.ProgressBar => Win32UIAutomationInterop.UIA_ProgressBarControlTypeId,
		AutomationControlType.RadioButton => Win32UIAutomationInterop.UIA_RadioButtonControlTypeId,
		AutomationControlType.ScrollBar => Win32UIAutomationInterop.UIA_ScrollBarControlTypeId,
		AutomationControlType.Slider => Win32UIAutomationInterop.UIA_SliderControlTypeId,
		AutomationControlType.Spinner => Win32UIAutomationInterop.UIA_SpinnerControlTypeId,
		AutomationControlType.StatusBar => Win32UIAutomationInterop.UIA_StatusBarControlTypeId,
		AutomationControlType.Tab => Win32UIAutomationInterop.UIA_TabControlTypeId,
		AutomationControlType.TabItem => Win32UIAutomationInterop.UIA_TabItemControlTypeId,
		AutomationControlType.Text => Win32UIAutomationInterop.UIA_TextControlTypeId,
		AutomationControlType.ToolBar => Win32UIAutomationInterop.UIA_ToolBarControlTypeId,
		AutomationControlType.ToolTip => Win32UIAutomationInterop.UIA_ToolTipControlTypeId,
		AutomationControlType.Tree => Win32UIAutomationInterop.UIA_TreeControlTypeId,
		AutomationControlType.TreeItem => Win32UIAutomationInterop.UIA_TreeItemControlTypeId,
		AutomationControlType.Custom => Win32UIAutomationInterop.UIA_CustomControlTypeId,
		AutomationControlType.Group => Win32UIAutomationInterop.UIA_GroupControlTypeId,
		AutomationControlType.Thumb => Win32UIAutomationInterop.UIA_ThumbControlTypeId,
		AutomationControlType.DataGrid => Win32UIAutomationInterop.UIA_DataGridControlTypeId,
		AutomationControlType.DataItem => Win32UIAutomationInterop.UIA_DataItemControlTypeId,
		AutomationControlType.Document => Win32UIAutomationInterop.UIA_DocumentControlTypeId,
		AutomationControlType.SplitButton => Win32UIAutomationInterop.UIA_SplitButtonControlTypeId,
		AutomationControlType.Window => Win32UIAutomationInterop.UIA_WindowControlTypeId,
		AutomationControlType.Pane => Win32UIAutomationInterop.UIA_PaneControlTypeId,
		AutomationControlType.Header => Win32UIAutomationInterop.UIA_HeaderControlTypeId,
		AutomationControlType.HeaderItem => Win32UIAutomationInterop.UIA_HeaderItemControlTypeId,
		AutomationControlType.Table => Win32UIAutomationInterop.UIA_TableControlTypeId,
		AutomationControlType.TitleBar => Win32UIAutomationInterop.UIA_TitleBarControlTypeId,
		AutomationControlType.Separator => Win32UIAutomationInterop.UIA_SeparatorControlTypeId,
		AutomationControlType.SemanticZoom => Win32UIAutomationInterop.UIA_SemanticZoomControlTypeId,
		AutomationControlType.AppBar => Win32UIAutomationInterop.UIA_AppBarControlTypeId,
		AutomationControlType.FlipView => Win32UIAutomationInterop.UIA_FlipViewControlTypeId,
		_ => Win32UIAutomationInterop.UIA_CustomControlTypeId,
	};

	// MUX Reference UIAWindow.cpp, CUIAWindow::ConvertIdToAPAutomationControlType
	// Unknown ids (FlipView included, as in WinUI) map to (APAutomationControlType)0, which is Button.
	internal static AutomationControlType MapControlTypeId(int controlTypeId) => controlTypeId switch
	{
		Win32UIAutomationInterop.UIA_ButtonControlTypeId => AutomationControlType.Button,
		Win32UIAutomationInterop.UIA_CalendarControlTypeId => AutomationControlType.Calendar,
		Win32UIAutomationInterop.UIA_CheckBoxControlTypeId => AutomationControlType.CheckBox,
		Win32UIAutomationInterop.UIA_ComboBoxControlTypeId => AutomationControlType.ComboBox,
		Win32UIAutomationInterop.UIA_EditControlTypeId => AutomationControlType.Edit,
		Win32UIAutomationInterop.UIA_HyperlinkControlTypeId => AutomationControlType.Hyperlink,
		Win32UIAutomationInterop.UIA_ImageControlTypeId => AutomationControlType.Image,
		Win32UIAutomationInterop.UIA_ListItemControlTypeId => AutomationControlType.ListItem,
		Win32UIAutomationInterop.UIA_ListControlTypeId => AutomationControlType.List,
		Win32UIAutomationInterop.UIA_MenuControlTypeId => AutomationControlType.Menu,
		Win32UIAutomationInterop.UIA_MenuBarControlTypeId => AutomationControlType.MenuBar,
		Win32UIAutomationInterop.UIA_MenuItemControlTypeId => AutomationControlType.MenuItem,
		Win32UIAutomationInterop.UIA_ProgressBarControlTypeId => AutomationControlType.ProgressBar,
		Win32UIAutomationInterop.UIA_RadioButtonControlTypeId => AutomationControlType.RadioButton,
		Win32UIAutomationInterop.UIA_ScrollBarControlTypeId => AutomationControlType.ScrollBar,
		Win32UIAutomationInterop.UIA_SliderControlTypeId => AutomationControlType.Slider,
		Win32UIAutomationInterop.UIA_SpinnerControlTypeId => AutomationControlType.Spinner,
		Win32UIAutomationInterop.UIA_StatusBarControlTypeId => AutomationControlType.StatusBar,
		Win32UIAutomationInterop.UIA_TabControlTypeId => AutomationControlType.Tab,
		Win32UIAutomationInterop.UIA_TabItemControlTypeId => AutomationControlType.TabItem,
		Win32UIAutomationInterop.UIA_TextControlTypeId => AutomationControlType.Text,
		Win32UIAutomationInterop.UIA_ToolBarControlTypeId => AutomationControlType.ToolBar,
		Win32UIAutomationInterop.UIA_ToolTipControlTypeId => AutomationControlType.ToolTip,
		Win32UIAutomationInterop.UIA_TreeControlTypeId => AutomationControlType.Tree,
		Win32UIAutomationInterop.UIA_TreeItemControlTypeId => AutomationControlType.TreeItem,
		Win32UIAutomationInterop.UIA_CustomControlTypeId => AutomationControlType.Custom,
		Win32UIAutomationInterop.UIA_GroupControlTypeId => AutomationControlType.Group,
		Win32UIAutomationInterop.UIA_ThumbControlTypeId => AutomationControlType.Thumb,
		Win32UIAutomationInterop.UIA_DataGridControlTypeId => AutomationControlType.DataGrid,
		Win32UIAutomationInterop.UIA_DataItemControlTypeId => AutomationControlType.DataItem,
		Win32UIAutomationInterop.UIA_DocumentControlTypeId => AutomationControlType.Document,
		Win32UIAutomationInterop.UIA_SplitButtonControlTypeId => AutomationControlType.SplitButton,
		Win32UIAutomationInterop.UIA_WindowControlTypeId => AutomationControlType.Window,
		Win32UIAutomationInterop.UIA_PaneControlTypeId => AutomationControlType.Pane,
		Win32UIAutomationInterop.UIA_HeaderControlTypeId => AutomationControlType.Header,
		Win32UIAutomationInterop.UIA_HeaderItemControlTypeId => AutomationControlType.HeaderItem,
		Win32UIAutomationInterop.UIA_TableControlTypeId => AutomationControlType.Table,
		Win32UIAutomationInterop.UIA_TitleBarControlTypeId => AutomationControlType.TitleBar,
		Win32UIAutomationInterop.UIA_SeparatorControlTypeId => AutomationControlType.Separator,
		Win32UIAutomationInterop.UIA_SemanticZoomControlTypeId => AutomationControlType.SemanticZoom,
		Win32UIAutomationInterop.UIA_AppBarControlTypeId => AutomationControlType.AppBar,
		_ => (AutomationControlType)0,
	};

	// Diagnostic helpers

	internal string DescribeElement()
	{
		if (_owner is not { } owner)
		{
			return $"Invalidated(rid={_runtimeId}){(_isRoot ? " [ROOT]" : "")}";
		}

		var resolvedPeer = _representedPeer is not null && _representedPeer.TryGetTarget(out var rp) ? rp : null;
		var typeName = resolvedPeer is not null && resolvedPeer is not FrameworkElementAutomationPeer
			? $"{resolvedPeer.GetType().Name}->{owner.GetType().Name}"
			: owner.GetType().Name;
		return $"{typeName}(rid={_runtimeId}){(_isRoot ? " [ROOT]" : "")}";
	}

	private static string DescribePropertyValue(object? value) => value switch
	{
		null => "(null)",
		string text => $"String(length={text.Length})",
		Array array => $"{array.GetType().GetElementType()?.Name ?? "Object"}[{array.Length}]",
		bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal or Enum
			=> value.ToString() ?? value.GetType().Name,
		_ => value.GetType().Name,
	};

	private static string GetPropertyName(int propertyId) => propertyId switch
	{
		Win32UIAutomationInterop.UIA_NamePropertyId => "Name",
		Win32UIAutomationInterop.UIA_AutomationIdPropertyId => "AutomationId",
		Win32UIAutomationInterop.UIA_ClassNamePropertyId => "ClassName",
		Win32UIAutomationInterop.UIA_ControlTypePropertyId => "ControlType",
		Win32UIAutomationInterop.UIA_LocalizedControlTypePropertyId => "LocalizedControlType",
		Win32UIAutomationInterop.UIA_FrameworkIdPropertyId => "FrameworkId",
		Win32UIAutomationInterop.UIA_ProviderDescriptionPropertyId => "ProviderDescription",
		Win32UIAutomationInterop.UIA_ProcessIdPropertyId => "ProcessId",
		Win32UIAutomationInterop.UIA_NativeWindowHandlePropertyId => "NativeWindowHandle",
		Win32UIAutomationInterop.UIA_IsEnabledPropertyId => "IsEnabled",
		Win32UIAutomationInterop.UIA_IsKeyboardFocusablePropertyId => "IsKeyboardFocusable",
		Win32UIAutomationInterop.UIA_HasKeyboardFocusPropertyId => "HasKeyboardFocus",
		Win32UIAutomationInterop.UIA_IsOffscreenPropertyId => "IsOffscreen",
		Win32UIAutomationInterop.UIA_IsPasswordPropertyId => "IsPassword",
		Win32UIAutomationInterop.UIA_IsRequiredForFormPropertyId => "IsRequiredForForm",
		Win32UIAutomationInterop.UIA_IsControlElementPropertyId => "IsControlElement",
		Win32UIAutomationInterop.UIA_IsContentElementPropertyId => "IsContentElement",
		Win32UIAutomationInterop.UIA_HelpTextPropertyId => "HelpText",
		Win32UIAutomationInterop.UIA_AcceleratorKeyPropertyId => "AcceleratorKey",
		Win32UIAutomationInterop.UIA_AccessKeyPropertyId => "AccessKey",
		Win32UIAutomationInterop.UIA_ItemTypePropertyId => "ItemType",
		Win32UIAutomationInterop.UIA_ItemStatusPropertyId => "ItemStatus",
		Win32UIAutomationInterop.UIA_FullDescriptionPropertyId => "FullDescription",
		Win32UIAutomationInterop.UIA_HeadingLevelPropertyId => "HeadingLevel",
		Win32UIAutomationInterop.UIA_LandmarkTypePropertyId => "LandmarkType",
		Win32UIAutomationInterop.UIA_LocalizedLandmarkTypePropertyId => "LocalizedLandmarkType",
		Win32UIAutomationInterop.UIA_LiveSettingPropertyId => "LiveSetting",
		Win32UIAutomationInterop.UIA_OrientationPropertyId => "Orientation",
		Win32UIAutomationInterop.UIA_PositionInSetPropertyId => "PositionInSet",
		Win32UIAutomationInterop.UIA_SizeOfSetPropertyId => "SizeOfSet",
		Win32UIAutomationInterop.UIA_LevelPropertyId => "Level",
		Win32UIAutomationInterop.UIA_BoundingRectanglePropertyId => "BoundingRectangle",
		Win32UIAutomationInterop.UIA_RuntimeIdPropertyId => "RuntimeId",
		Win32UIAutomationInterop.UIA_ClickablePointPropertyId => "ClickablePoint",
		Win32UIAutomationInterop.UIA_AnnotationTypesPropertyId => "AnnotationTypes",
		Win32UIAutomationInterop.UIA_AnnotationObjectsPropertyId => "AnnotationObjects",
		Win32UIAutomationInterop.UIA_CulturePropertyId => "Culture",
		Win32UIAutomationInterop.UIA_LabeledByPropertyId => "LabeledBy",
		Win32UIAutomationInterop.UIA_DescribedByPropertyId => "DescribedBy",
		Win32UIAutomationInterop.UIA_FlowsToPropertyId => "FlowsTo",
		Win32UIAutomationInterop.UIA_FlowsFromPropertyId => "FlowsFrom",
		Win32UIAutomationInterop.UIA_AriaRolePropertyId => "AriaRole",
		Win32UIAutomationInterop.UIA_AriaPropertiesPropertyId => "AriaProperties",
		Win32UIAutomationInterop.UIA_IsDataValidForFormPropertyId => "IsDataValidForForm",
		Win32UIAutomationInterop.UIA_ControllerForPropertyId => "ControllerFor",
		Win32UIAutomationInterop.UIA_IsPeripheralPropertyId => "IsPeripheral",
		Win32UIAutomationInterop.UIA_IsDialogPropertyId => "IsDialog",
		Win32UIAutomationInterop.UIA_OptimizeForVisualContentPropertyId => "OptimizeForVisualContent",
		_ => $"Unknown({propertyId})",
	};

	private static string GetPatternName(int patternId) => patternId switch
	{
		Win32UIAutomationInterop.UIA_InvokePatternId => "Invoke",
		Win32UIAutomationInterop.UIA_TogglePatternId => "Toggle",
		Win32UIAutomationInterop.UIA_ValuePatternId => "Value",
		Win32UIAutomationInterop.UIA_RangeValuePatternId => "RangeValue",
		Win32UIAutomationInterop.UIA_ExpandCollapsePatternId => "ExpandCollapse",
		Win32UIAutomationInterop.UIA_SelectionPatternId => "Selection",
		Win32UIAutomationInterop.UIA_SelectionItemPatternId => "SelectionItem",
		Win32UIAutomationInterop.UIA_ScrollPatternId => "Scroll",
		Win32UIAutomationInterop.UIA_ScrollItemPatternId => "ScrollItem",
		Win32UIAutomationInterop.UIA_GridPatternId => "Grid",
		Win32UIAutomationInterop.UIA_GridItemPatternId => "GridItem",
		Win32UIAutomationInterop.UIA_TablePatternId => "Table",
		Win32UIAutomationInterop.UIA_WindowPatternId => "Window",
		Win32UIAutomationInterop.UIA_TransformPatternId => "Transform",
		Win32UIAutomationInterop.UIA_DockPatternId => "Dock",
		Win32UIAutomationInterop.UIA_MultipleViewPatternId => "MultipleView",
		Win32UIAutomationInterop.UIA_TextPatternId => "Text",
		Win32UIAutomationInterop.UIA_TextPattern2Id => "Text2",
		Win32UIAutomationInterop.UIA_TextEditPatternId => "TextEdit",
		Win32UIAutomationInterop.UIA_TextChildPatternId => "TextChild",
		Win32UIAutomationInterop.UIA_ItemContainerPatternId => "ItemContainer",
		Win32UIAutomationInterop.UIA_VirtualizedItemPatternId => "VirtualizedItem",
		Win32UIAutomationInterop.UIA_TableItemPatternId => "TableItem",
		Win32UIAutomationInterop.UIA_AnnotationPatternId => "Annotation",
		Win32UIAutomationInterop.UIA_DragPatternId => "Drag",
		Win32UIAutomationInterop.UIA_DropTargetPatternId => "DropTarget",
		Win32UIAutomationInterop.UIA_ObjectModelPatternId => "ObjectModel",
		Win32UIAutomationInterop.UIA_SpreadsheetPatternId => "Spreadsheet",
		Win32UIAutomationInterop.UIA_SpreadsheetItemPatternId => "SpreadsheetItem",
		Win32UIAutomationInterop.UIA_StylesPatternId => "Styles",
		Win32UIAutomationInterop.UIA_SynchronizedInputPatternId => "SynchronizedInput",
		Win32UIAutomationInterop.UIA_CustomNavigationPatternId => "CustomNavigation",
		Win32UIAutomationInterop.UIA_TransformPattern2Id => "Transform2",
		_ => $"Unknown({patternId})",
	};

	// IRawElementProviderAdviseEvents

	public void AdviseEventAdded(int eventId, int[]? propertyIds)
	{
		_accessibility.OnAdviseEventAdded(eventId, propertyIds);
	}

	public void AdviseEventRemoved(int eventId, int[]? propertyIds)
	{
		_accessibility.OnAdviseEventRemoved(eventId, propertyIds);
	}

	private AutomationPeer? GetAutomationPeer()
	{
		if (_representedPeer is not null)
		{
			return _representedPeer.TryGetTarget(out var peer)
				? peer
				: _isVirtualPeer ? null : ConnectedOwner.GetOrCreateAutomationPeer();
		}

		return ConnectedOwner.GetOrCreateAutomationPeer();
	}

	private bool ContainsPoint(double screenX, double screenY)
	{
		var bounds = BoundingRectangle;
		return screenX >= bounds.Left
			&& screenX < bounds.Left + bounds.Width
			&& screenY >= bounds.Top
			&& screenY < bounds.Top + bounds.Height;
	}
}
