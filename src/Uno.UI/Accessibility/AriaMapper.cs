#nullable enable

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Uno.UI.Runtime;

/// <summary>
/// Maps automation peers to ARIA attributes and semantic element types.
/// </summary>
public static class AriaMapper
{
	/// <summary>
	/// Maps AutomationControlType to ARIA role.
	/// </summary>
	/// <remarks>
	/// Built once and read once per element of every accessibility-tree sync, so it is frozen.
	/// </remarks>
	private static readonly FrozenDictionary<AutomationControlType, string> ControlTypeToRoleMap = new Dictionary<AutomationControlType, string>()
	{
		{ AutomationControlType.Button, "button" },
		{ AutomationControlType.CheckBox, "checkbox" },
		{ AutomationControlType.RadioButton, "radio" },
		{ AutomationControlType.Slider, "slider" },
		{ AutomationControlType.Edit, "textbox" },
		{ AutomationControlType.ComboBox, "combobox" },
		{ AutomationControlType.List, "listbox" },
		{ AutomationControlType.ListItem, "option" },
		{ AutomationControlType.Menu, "menu" },
		{ AutomationControlType.MenuItem, "menuitem" },
		{ AutomationControlType.MenuBar, "menubar" },
		{ AutomationControlType.Tab, "tablist" },
		{ AutomationControlType.TabItem, "tab" },
		{ AutomationControlType.Tree, "tree" },
		{ AutomationControlType.TreeItem, "treeitem" },
		{ AutomationControlType.ProgressBar, "progressbar" },
		{ AutomationControlType.ScrollBar, "scrollbar" },
		// Note: AutomationControlType.Text intentionally omitted.
		// The ARIA "label" role is for labeling form elements, not displaying text.
		// Plain text should have no explicit ARIA role (use aria-label instead).
		{ AutomationControlType.Hyperlink, "link" },
		{ AutomationControlType.Image, "img" },
		{ AutomationControlType.Group, "group" },
		{ AutomationControlType.Header, "heading" },
		{ AutomationControlType.ToolTip, "tooltip" },
		{ AutomationControlType.DataGrid, "grid" },
		{ AutomationControlType.DataItem, "row" },
		{ AutomationControlType.Table, "table" },
		{ AutomationControlType.Separator, "separator" },
		{ AutomationControlType.Document, "document" },
		{ AutomationControlType.Window, "dialog" },
		{ AutomationControlType.Pane, "region" },
		{ AutomationControlType.Spinner, "spinbutton" },
		{ AutomationControlType.StatusBar, "status" },
		{ AutomationControlType.Thumb, "slider" },
		{ AutomationControlType.ToolBar, "toolbar" },
		{ AutomationControlType.Custom, "generic" },
	}.ToFrozenDictionary();

	/// <summary>
	/// Gets the ARIA role for an automation control type.
	/// </summary>
	/// <param name="controlType">The automation control type.</param>
	/// <returns>The corresponding ARIA role, or null if no mapping exists.</returns>
	public static string? GetAriaRole(AutomationControlType controlType)
	{
		return ControlTypeToRoleMap.TryGetValue(controlType, out var role) ? role : null;
	}

	/// <summary>
	/// Gets the semantic element type for an automation peer based on its control type and patterns.
	/// </summary>
	/// <param name="peer">The automation peer.</param>
	/// <param name="owner">The optional owner UIElement (used for additional context).</param>
	/// <returns>The semantic element type to create.</returns>
	public static SemanticElementType GetSemanticElementType(AutomationPeer peer, UIElement? owner = null)
	{
		if (peer.GetHeadingLevel() != AutomationHeadingLevel.None)
		{
			return SemanticElementType.Heading;
		}

		var controlType = peer.GetAutomationControlType();

		// A column header (e.g. DataGridColumnHeaderAutomationPeer) reports HeaderItem. ARIA has no
		// "headeritem" role, so without this it fell through to a role-less generic <div>.
		if (controlType is AutomationControlType.HeaderItem)
		{
			return SemanticElementType.ColumnHeader;
		}

		// A grid cell (e.g. DataGridCellAutomationPeer) is identified by the GridItem pattern, not by its
		// control type: the Toolkit cell peer reports Text, CheckBox, ComboBox or Custom depending on the
		// column. Mapping by type would leave a text cell as a bare <p> and a checkbox cell as a nested
		// <input>, so no column but the template one would be a role="gridcell" with aria-rowindex/colindex.
		// A typed peer outside a DataGrid (e.g. a CalendarView item) keeps its role: a gridcell needs a grid.
		if (peer.GetPattern(PatternInterface.GridItem) is IGridItemProvider
			&& (controlType is AutomationControlType.Custom || IsInDataGrid(owner ?? (peer as FrameworkElementAutomationPeer)?.Owner)))
		{
			return SemanticElementType.GridCell;
		}

		// A column headers presenter (e.g. DataGridColumnHeadersPresenterAutomationPeer) reports Header and
		// is the header row: the column headers must be the children of a row, not of the grid itself.
		if (controlType is AutomationControlType.Header && IsColumnHeaderRow(owner))
		{
			return SemanticElementType.GridRow;
		}

		return controlType switch
		{
			AutomationControlType.Button => GetButtonType(peer),
			AutomationControlType.CheckBox => SemanticElementType.Checkbox,
			AutomationControlType.RadioButton => SemanticElementType.RadioButton,
			AutomationControlType.Slider => SemanticElementType.Slider,
			AutomationControlType.Edit => GetTextBoxType(peer),
			AutomationControlType.ComboBox => SemanticElementType.ComboBox,
			AutomationControlType.List => SemanticElementType.ListBox,
			AutomationControlType.ListItem => SemanticElementType.ListItem,
			AutomationControlType.Hyperlink => SemanticElementType.Link,
			AutomationControlType.Header => SemanticElementType.Heading,
			AutomationControlType.Tab => SemanticElementType.TabList,
			AutomationControlType.TabItem => SemanticElementType.Tab,
			AutomationControlType.Tree => SemanticElementType.Tree,
			AutomationControlType.TreeItem => SemanticElementType.TreeItem,
			AutomationControlType.DataGrid => SemanticElementType.Grid,
			AutomationControlType.SplitButton => SemanticElementType.SplitButton,
			AutomationControlType.DataItem => SemanticElementType.GridRow,
			AutomationControlType.Menu => SemanticElementType.Menu,
			AutomationControlType.MenuItem => SemanticElementType.MenuItem,
			AutomationControlType.Text => GetTextSemanticType(owner),
			_ => SemanticElementType.Generic
		};
	}

	/// <summary>
	/// Whether an element hosting a Header peer is a header row, i.e. its children are column headers.
	/// </summary>
	internal static bool IsColumnHeaderRow(UIElement? owner)
	{
		if (owner is null)
		{
			return false;
		}

		foreach (var child in owner.GetChildren())
		{
			if (child.GetOrCreateAutomationPeer()?.GetAutomationControlType() is AutomationControlType.HeaderItem)
			{
				return true;
			}
		}

		return false;
	}

	private static bool IsInDataGrid(UIElement? owner)
	{
		for (var current = owner?.GetParent() as UIElement; current is not null; current = current.GetParent() as UIElement)
		{
			if (current.GetOrCreateAutomationPeer()?.GetAutomationControlType() is AutomationControlType.DataGrid)
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// Classifies a non-heading text element. A TextBlock reaches the factory either as plain
	/// standalone body text (FR-015 — emit a bare &lt;p&gt; carrying only its text) or because it was
	/// kept for an explicit automation property (Name / Landmark / LiveSetting / AutomationId), which
	/// needs the full ARIA surface (role, aria-label, aria-live, xamlautomationid). Only the former is
	/// a Text element; the latter takes the generic path so those attributes are still emitted.
	/// </summary>
	private static SemanticElementType GetTextSemanticType(UIElement? owner)
	{
		if (owner is not null &&
			(!string.IsNullOrEmpty(AutomationProperties.GetName(owner)) ||
			AutomationProperties.GetLandmarkType(owner) != AutomationLandmarkType.None ||
			AutomationProperties.GetLiveSetting(owner) != AutomationLiveSetting.Off ||
			!string.IsNullOrEmpty(AutomationProperties.GetAutomationId(owner))))
		{
			return SemanticElementType.Generic;
		}

		return SemanticElementType.Text;
	}

	private static SemanticElementType GetButtonType(AutomationPeer peer)
	{
		if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider)
		{
			// ToggleSwitch maps to the ARIA switch pattern (role="switch" + aria-checked)
			// rather than toggle button (aria-pressed), so VoiceOver announces "On"/"Off".
			if (peer is ToggleSwitchAutomationPeer)
			{
				return SemanticElementType.Switch;
			}

			return SemanticElementType.ToggleButton;
		}

		return SemanticElementType.Button;
	}

	/// <summary>
	/// Determines the appropriate textbox type (text, textarea, or password).
	/// </summary>
	private static SemanticElementType GetTextBoxType(AutomationPeer peer)
	{
		if (peer.IsPassword())
		{
			return SemanticElementType.Password;
		}

		if (peer is FrameworkElementAutomationPeer { Owner: Microsoft.UI.Xaml.Controls.RichEditBox })
		{
			return SemanticElementType.TextArea;
		}

		if (peer is FrameworkElementAutomationPeer frameworkPeer &&
			frameworkPeer.Owner is Microsoft.UI.Xaml.Controls.TextBox textBox)
		{
			if (textBox.AcceptsReturn)
			{
				return SemanticElementType.TextArea;
			}
		}

		return SemanticElementType.TextBox;
	}

	/// <summary>
	/// Gets the ARIA attributes for an automation peer.
	/// </summary>
	/// <param name="peer">The automation peer.</param>
	/// <returns>A dictionary of ARIA attribute names to values.</returns>
	public static AriaAttributes GetAriaAttributes(AutomationPeer peer)
	{
		var controlType = peer.GetAutomationControlType();
		var attributes = new AriaAttributes
		{
			Role = GetAriaRole(controlType),
			Label = ResolveLabel(peer),
			Disabled = !peer.IsEnabled(),
		};

		// IsDialog peers (ContentDialog, custom dialogs) need role="dialog" + aria-modal
		// even when the control type maps to a different ARIA role (e.g. Pane → region).
		// Screen readers use these to scope their announcements while the dialog is open.
		if (peer.IsDialog())
		{
			attributes.Role = "dialog";
			attributes.Modal = true;
		}

		var fullDescription = peer.GetFullDescription();
		// HelpText is used as a fallback because VoiceOver reads it as secondary context
		var helpText = peer.GetHelpText();
		if (!string.IsNullOrEmpty(fullDescription))
		{
			attributes.Description = fullDescription;
		}
		else if (!string.IsNullOrEmpty(helpText))
		{
			attributes.Description = helpText;
		}

		if (peer.IsRequiredForForm())
		{
			attributes.Required = true;
		}

		// aria-invalid has inverted polarity: IsDataValidForForm() defaults to true (valid),
		// so the attribute is emitted only when the field is explicitly marked invalid (WCAG 3.3.1).
		if (!peer.IsDataValidForForm())
		{
			attributes.Invalid = true;
		}

		// VoiceOver uses landmark roles for rotor navigation
		var landmarkType = peer.GetLandmarkType();
		if (landmarkType != AutomationLandmarkType.None)
		{
			attributes.LandmarkRole = GetLandmarkRole(landmarkType);
		}

		// aria-roledescription is sourced from the AUTHORED AutomationProperties.LocalizedLandmarkType /
		// LocalizedControlType attached properties (null when unset) — NOT the peer's GetLocalized*Type(),
		// which DEFAULTS to the role name (e.g. "button") and would restate the role on every named
		// control, an ARIA anti-pattern. roledescription is also not a name substitute (FR-014/FR-025):
		// emit it only when the element has an accessible name AND the app explicitly authored a type.
		if (!string.IsNullOrEmpty(attributes.Label)
			&& peer is FrameworkElementAutomationPeer { Owner: { } roleDescriptionOwner })
		{
			var localizedLandmarkType = landmarkType != AutomationLandmarkType.None
				? AutomationProperties.GetLocalizedLandmarkType(roleDescriptionOwner)
				: null;
			if (!string.IsNullOrEmpty(localizedLandmarkType))
			{
				attributes.RoleDescription = localizedLandmarkType;
			}
			else
			{
				var localizedControlType = AutomationProperties.GetLocalizedControlType(roleDescriptionOwner);
				if (!string.IsNullOrEmpty(localizedControlType))
				{
					attributes.RoleDescription = localizedControlType;
				}
			}
		}

		var positionInSet = peer.GetPositionInSet();
		if (positionInSet > 0)
		{
			attributes.PositionInSet = positionInSet;
		}

		var sizeOfSet = peer.GetSizeOfSet();
		if (sizeOfSet > 0)
		{
			attributes.SizeOfSet = sizeOfSet;
		}

		var headingLevel = peer.GetHeadingLevel();
		if (headingLevel != AutomationHeadingLevel.None)
		{
			attributes.Level = (int)headingLevel;
		}

		// aria-keyshortcuts is sourced ONLY from AcceleratorKey (e.g. "Ctrl+S"), the activation
		// shortcut NVDA/JAWS/VoiceOver announce. AccessKey is a mnemonic (e.g. "F" for Alt+F) and
		// maps to the HTML `accesskey` attribute instead (FR-028) — conflating it into
		// aria-keyshortcuts was a wrong-target mapping.
		var acceleratorKey = peer.GetAcceleratorKey();
		if (!string.IsNullOrEmpty(acceleratorKey))
		{
			attributes.KeyShortcuts = acceleratorKey;
		}

		var accessKey = peer.GetAccessKey();
		if (!string.IsNullOrEmpty(accessKey))
		{
			attributes.AccessKey = accessKey;
		}

		// Pattern queries are wrapped in try-catch because some peers (e.g.,
		// CalendarViewBaseItemAutomationPeer) may throw NRE if queried before
		// they are fully initialized in the visual tree.
		try
		{
			if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider toggleProvider)
			{
				attributes.Checked = ConvertToggleStateToAriaChecked(toggleProvider.ToggleState);
			}

			if (peer.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider expandCollapseProvider)
			{
				attributes.Expanded = expandCollapseProvider.ExpandCollapseState == ExpandCollapseState.Expanded ||
									  expandCollapseProvider.ExpandCollapseState == ExpandCollapseState.PartiallyExpanded;

				if (controlType == AutomationControlType.ComboBox)
				{
					attributes.HasPopup = "listbox";
				}
				else if (controlType == AutomationControlType.Menu || controlType == AutomationControlType.MenuItem)
				{
					attributes.HasPopup = "menu";
				}
				else if (peer is SplitButtonAutomationPeer or DropDownButtonAutomationPeer)
				{
					// SplitButton's secondary area and DropDownButton both open a menu flyout.
					// Keyed on the concrete peer types on purpose: DropDownButton reports the
					// Button control type and Expander ALSO reports Button + ExpandCollapse (for
					// inline expand/collapse) — so a control-type check would wrongly tag Expander
					// as a menu button. Expander still gets aria-expanded, just not aria-haspopup.
					attributes.HasPopup = "menu";
				}
			}

			if (peer.GetPattern(PatternInterface.Selection) is ISelectionProvider selectionProvider)
			{
				attributes.MultiSelectable = selectionProvider.CanSelectMultiple;
			}

			if (peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider selectionItemProvider)
			{
				attributes.Selected = selectionItemProvider.IsSelected;

				// RadioButton renders as a native <input type="radio">; its state is the native
				// "checked" property, not aria-selected (invalid on role="radio"). RadioButton's
				// peer exposes only SelectionItem (not Toggle), so without this Checked stays null
				// and the radio always renders unchecked.
				if (controlType == AutomationControlType.RadioButton)
				{
					attributes.Checked = selectionItemProvider.IsSelected ? "true" : "false";
				}
			}
			else if (peer is FrameworkElementAutomationPeer { Owner: SelectorItem selectorItem })
			{
				// ListViewItemAutomationPeer and ListBoxItemAutomationPeer are container
				// peers that don't implement ISelectionItemProvider (that's on the data
				// peer SelectorItemAutomationPeer). Fall back to SelectorItem.IsSelected
				// so the initial aria-selected state is correct for list items.
				attributes.Selected = selectorItem.IsSelected;
			}

			if (peer.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider rangeValueProvider)
			{
				attributes.ValueNow = rangeValueProvider.Value;
				attributes.ValueMin = rangeValueProvider.Minimum;
				attributes.ValueMax = rangeValueProvider.Maximum;

				// aria-valuetext for VoiceOver: read human-friendly text instead of raw number
				// Use the automation name if it contains the value context (e.g., "Volume: 50%")
				if (peer is FrameworkElementAutomationPeer frameworkPeerRange &&
					frameworkPeerRange.Owner is Slider slider)
				{
					var headerText = slider.Header?.ToString();
					if (!string.IsNullOrEmpty(headerText))
					{
						attributes.ValueText = $"{headerText}: {rangeValueProvider.Value}";
					}
				}
			}
		}
		catch
		{
			// Some peers may throw if queried before fully initialized.
			// Attributes will be updated later when properties change.
		}

		return attributes;
	}

	/// <summary>
	/// Converts a ToggleState to an ARIA checked value.
	/// </summary>
	/// <param name="state">The toggle state.</param>
	/// <returns>The ARIA checked value ("true", "false", or "mixed").</returns>
	public static string ConvertToggleStateToAriaChecked(ToggleState state)
	{
		return state switch
		{
			ToggleState.On => "true",
			ToggleState.Off => "false",
			ToggleState.Indeterminate => "mixed",
			_ => "false"
		};
	}

	/// <summary>
	/// Resolves a label for an automation peer using a fallback chain aligned with WinUI's
	/// <c>FrameworkElementAutomationPeer::GetNameCore()</c> while preserving Skia-specific fallbacks:
	/// 1. <c>peer.GetName()</c>
	/// 2. Owner-side <c>AutomationProperties.LabeledBy</c> / <c>AutomationProperties.Name</c>
	/// 3. <c>Content.ToString()</c> for content controls
	/// 4. First child <see cref="TextBlock"/> text
	/// </summary>
	public static string? ResolveLabel(AutomationPeer peer)
	{
		try
		{
			// 1. Standard automation peer name — this already resolves:
			//    - AutomationProperties.Name
			//    - LabeledBy → peer.GetName()
			//    - GetPlainText / GetAccessibilityInnerText
			// Matches WinUI's GetNameCore resolution chain.
			var name = peer.GetName();
			if (!string.IsNullOrEmpty(name))
			{
				return name;
			}

			// Try to get the owner element for additional fallbacks.
			if (peer is not FrameworkElementAutomationPeer frameworkPeer)
			{
				return name;
			}

			var owner = frameworkPeer.Owner;

			// 2. Explicit owner-side fallback for LabeledBy / Name.
			// In most cases peer.GetName() already covers these, but some peers can still
			// surface an empty name while the owner metadata is available.
			// A Collapsed labeller gets no peer from GetOrCreateAutomationPeer, so as in WinUI it contributes no name.
			var labeledBy = AutomationProperties.GetLabeledBy(owner);
			if (labeledBy is TextBlock { Visibility: Visibility.Visible } labelTextBlock && !string.IsNullOrEmpty(labelTextBlock.Text))
			{
				return labelTextBlock.Text;
			}
			else if (labeledBy is UIElement labelElement)
			{
				var labelPeer = labelElement.GetOrCreateAutomationPeer();
				var labelName = labelPeer?.GetName();
				if (!string.IsNullOrEmpty(labelName))
				{
					return labelName;
				}
			}

			var automationName = AutomationProperties.GetName(owner);
			if (!string.IsNullOrEmpty(automationName))
			{
				return automationName;
			}

			// 3. For ContentControls, try Content.ToString()
			// This is a Skia-specific enhancement for buttons with non-text content
			if (owner is ContentControl contentControl && contentControl.Content is not null)
			{
				var contentString = contentControl.Content switch
				{
					string s => s,
					// FR-033: a direct TextBlock content names the control (its inner text is otherwise
					// unreachable — the visual child-walk only sees the ContentPresenter).
					TextBlock textBlockContent => textBlockContent.Text,
					// Avoid calling ToString() on UIElement / complex objects
					UIElement => null,
					_ => contentControl.Content.ToString()
				};
				if (!string.IsNullOrEmpty(contentString))
				{
					return contentString;
				}
			}

			// 4. Walk immediate children looking for a TextBlock with text
			// This is a Skia-specific enhancement for controls with text children
			if (owner is UIElement uiElement)
			{
				foreach (var child in uiElement.GetChildren())
				{
					if (child is TextBlock textBlock && !string.IsNullOrEmpty(textBlock.Text))
					{
						return textBlock.Text;
					}
				}
			}

			return name; // May still be empty, but we tried
		}
		catch (Exception ex)
		{
			// Some peers may throw if queried before fully initialized.
			// Return empty rather than crashing the accessibility system.
			System.Diagnostics.Debug.WriteLine($"[A11y] AriaMapper.ResolveLabel failed for {peer.GetType().Name}: {ex.Message}");
			return null;
		}
	}

	/// <summary>
	/// Resolves the element that provides the accessible label for a peer's owner via
	/// <see cref="AutomationProperties.LabeledByProperty"/> (FR-019). Distinct from <see cref="ResolveLabel"/>:
	/// this returns the *labeller element* (so its semantic node id can be referenced by
	/// <c>aria-labelledby</c>), rather than flattening the label into an <c>aria-label</c> string.
	/// </summary>
	/// <param name="peer">The automation peer whose owner may carry an <c>AutomationProperties.LabeledBy</c>.</param>
	/// <returns>The labelling <see cref="UIElement"/>, or <c>null</c> when none is set or the peer has no owner.</returns>
	public static UIElement? ResolveLabelledByElement(AutomationPeer peer)
	{
		if (peer is not FrameworkElementAutomationPeer frameworkPeer)
		{
			return null;
		}

		var owner = frameworkPeer.Owner;
		if (owner is null)
		{
			return null;
		}

		// GetLabeledBy is declared non-nullable but returns null when the attached property is unset.
		return AutomationProperties.GetLabeledBy(owner);
	}

	/// <summary>
	/// Determines whether an element is actually scrollable for accessibility purposes (FR-013).
	/// A ScrollViewer that cannot scroll its content is not a meaningful <c>role=region</c> landmark.
	/// Scrollability is taken from the <see cref="IScrollProvider"/> pattern when present, falling back
	/// to the element's <c>IsScrollPort</c> flag for scroll ports without a scroll-aware peer.
	/// </summary>
	/// <param name="peer">The automation peer (may expose <see cref="IScrollProvider"/>).</param>
	/// <param name="owner">The owning UIElement, used for the <c>IsScrollPort</c> fallback.</param>
	/// <returns>True when the element can scroll along at least one axis.</returns>
	public static bool IsScrollable(AutomationPeer? peer, UIElement? owner)
	{
		if (peer?.GetPattern(PatternInterface.Scroll) is IScrollProvider scrollProvider)
		{
			return scrollProvider.HorizontallyScrollable || scrollProvider.VerticallyScrollable;
		}

		return owner?.IsScrollPort == true;
	}

	/// <summary>
	/// Gates the <c>region</c> landmark role (FR-013/FR-014). A ScrollViewer (control type <c>Pane</c>)
	/// or a custom landmark only earns <c>role=region</c> when it is actually scrollable AND has a real
	/// accessible name resolved through <see cref="ResolveLabel"/> (never raw <c>GetName()</c> or a
	/// descendant-text dump). An unnamed or non-scrollable candidate MUST NOT be exposed as a region,
	/// since an unlabeled landmark is an axe "region must have a name" violation.
	/// </summary>
	/// <param name="peer">The automation peer.</param>
	/// <param name="owner">The owning UIElement, used for the <c>IsScrollPort</c> fallback.</param>
	/// <returns>True when the element qualifies as a named, scrollable region.</returns>
	public static bool QualifiesAsNamedScrollRegion(AutomationPeer? peer, UIElement? owner)
	{
		if (peer is null)
		{
			return false;
		}

		return IsScrollable(peer, owner) && !string.IsNullOrEmpty(ResolveLabel(peer));
	}

	/// <summary>
	/// Maps AutomationLandmarkType to ARIA landmark role.
	/// VoiceOver uses landmarks for rotor navigation.
	/// </summary>
	public static string? GetLandmarkRole(AutomationLandmarkType landmarkType)
	{
		return landmarkType switch
		{
			AutomationLandmarkType.Main => "main",
			AutomationLandmarkType.Navigation => "navigation",
			AutomationLandmarkType.Search => "search",
			AutomationLandmarkType.Form => "form",
			AutomationLandmarkType.Custom => "region",
			_ => null
		};
	}

	internal static bool CanExposeLandmarkRole(string? landmarkRole, bool hasAccessibleName)
		=> !string.IsNullOrEmpty(landmarkRole) &&
			(landmarkRole is not ("region" or "form") || hasAccessibleName);

	/// <summary>
	/// Gets the pattern capabilities for an automation peer.
	/// </summary>
	/// <param name="peer">The automation peer.</param>
	/// <returns>The pattern capabilities.</returns>
	public static PatternCapabilities GetPatternCapabilities(AutomationPeer peer)
	{
		return new PatternCapabilities
		{
			CanInvoke = peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider,
			CanToggle = peer.GetPattern(PatternInterface.Toggle) is IToggleProvider,
			CanRangeValue = peer.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider,
			CanValue = peer.GetPattern(PatternInterface.Value) is IValueProvider,
			CanExpandCollapse = peer.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider,
			CanSelect = peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider,
			CanScroll = peer.GetPattern(PatternInterface.Scroll) is IScrollProvider
		};
	}
}

/// <summary>
/// Type of semantic HTML element to create.
/// </summary>
public enum SemanticElementType
{
	/// <summary>div with ARIA role</summary>
	Generic,
	/// <summary>non-interactive <p>/<span> standalone body text (no role, no tabindex)</summary>
	Text,
	/// <summary>button element</summary>
	Button,
	/// <summary>heading element (h1-h6)</summary>
	Heading,
	/// <summary>input type="checkbox"</summary>
	Checkbox,
	/// <summary>input type="radio"</summary>
	RadioButton,
	/// <summary>input type="range"</summary>
	Slider,
	/// <summary>input type="text"</summary>
	TextBox,
	/// <summary>textarea element</summary>
	TextArea,
	/// <summary>input type="password"</summary>
	Password,
	/// <summary>div with role="combobox"</summary>
	ComboBox,
	/// <summary>div with role="listbox"</summary>
	ListBox,
	/// <summary>div with role="option"</summary>
	ListItem,
	/// <summary>anchor element</summary>
	Link,
	Switch,
	ToggleButton,
	/// <summary>div with role="tablist"</summary>
	TabList,
	/// <summary>div with role="tab"</summary>
	Tab,
	/// <summary>div with role="tree"</summary>
	Tree,
	/// <summary>div with role="treeitem"</summary>
	TreeItem,
	/// <summary>div with role="grid"</summary>
	Grid,
	/// <summary>div with role="row"</summary>
	GridRow,
	/// <summary>div with role="gridcell"</summary>
	GridCell,
	/// <summary>div with role="columnheader"</summary>
	ColumnHeader,
	/// <summary>div with role="menu"</summary>
	Menu,
	/// <summary>div with role="menuitem"</summary>
	MenuItem,
	/// <summary>role="group" holding the primary and menu buttons of a split button</summary>
	SplitButton
}

/// <summary>
/// Collection of ARIA attributes for a semantic element.
/// </summary>
public class AriaAttributes
{
	/// <summary>ARIA role</summary>
	public string? Role { get; set; }

	/// <summary>aria-label</summary>
	public string? Label { get; set; }

	/// <summary>aria-checked (true/false/mixed)</summary>
	public string? Checked { get; set; }

	/// <summary>aria-expanded</summary>
	public bool? Expanded { get; set; }

	/// <summary>aria-selected</summary>
	public bool? Selected { get; set; }

	/// <summary>aria-disabled</summary>
	public bool Disabled { get; set; }

	/// <summary>aria-required</summary>
	public bool Required { get; set; }

	/// <summary>aria-invalid (true when the form field's value is not valid for submission)</summary>
	public bool Invalid { get; set; }

	/// <summary>aria-valuenow</summary>
	public double? ValueNow { get; set; }

	/// <summary>aria-valuemin</summary>
	public double? ValueMin { get; set; }

	/// <summary>aria-valuemax</summary>
	public double? ValueMax { get; set; }

	/// <summary>aria-posinset</summary>
	public int? PositionInSet { get; set; }

	/// <summary>aria-setsize</summary>
	public int? SizeOfSet { get; set; }

	/// <summary>aria-level</summary>
	public int? Level { get; set; }

	/// <summary>aria-multiselectable</summary>
	public bool? MultiSelectable { get; set; }

	/// <summary>aria-haspopup</summary>
	public string? HasPopup { get; set; }

	/// <summary>aria-controls</summary>
	public string? Controls { get; set; }

	/// <summary>aria-describedby</summary>
	public string? DescribedBy { get; set; }

	/// <summary>aria-labelledby</summary>
	public string? LabelledBy { get; set; }

	/// <summary>aria-description (VoiceOver secondary text from HelpText)</summary>
	public string? Description { get; set; }

	/// <summary>aria-valuetext (human-readable slider value)</summary>
	public string? ValueText { get; set; }

	/// <summary>ARIA landmark role (main, navigation, search, form, region)</summary>
	public string? LandmarkRole { get; set; }

	/// <summary>aria-roledescription (custom role description for VoiceOver)</summary>
	public string? RoleDescription { get; set; }

	/// <summary>aria-keyshortcuts (from AcceleratorKey only)</summary>
	public string? KeyShortcuts { get; set; }

	/// <summary>HTML accesskey attribute (from AccessKey mnemonic)</summary>
	public string? AccessKey { get; set; }

	/// <summary>aria-modal (true when the peer's IsDialog() is true)</summary>
	public bool? Modal { get; set; }
}

/// <summary>
/// Describes which automation patterns a UIElement supports.
/// </summary>
public class PatternCapabilities
{
	/// <summary>Has IInvokeProvider</summary>
	public bool CanInvoke { get; set; }

	/// <summary>Has IToggleProvider</summary>
	public bool CanToggle { get; set; }

	/// <summary>Has IRangeValueProvider</summary>
	public bool CanRangeValue { get; set; }

	/// <summary>Has IValueProvider</summary>
	public bool CanValue { get; set; }

	/// <summary>Has IExpandCollapseProvider</summary>
	public bool CanExpandCollapse { get; set; }

	/// <summary>Has ISelectionItemProvider</summary>
	public bool CanSelect { get; set; }

	/// <summary>Has IScrollProvider</summary>
	public bool CanScroll { get; set; }
}
