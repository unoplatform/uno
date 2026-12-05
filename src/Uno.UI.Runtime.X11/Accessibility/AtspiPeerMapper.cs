#nullable enable

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Uno.UI.Runtime.X11;

/// <summary>
/// Maps an automation peer's properties and control patterns onto an <see cref="AtspiNode"/>.
/// Kept free of bus and window state so the mapping can be unit tested.
/// </summary>
internal static class AtspiPeerMapper
{
	public static void PopulateNode(AtspiNode node, AutomationPeer peer)
	{
		var attributes = AriaMapper.GetAriaAttributes(peer);

		node.Description = attributes.Description;
		node.HeadingLevel = attributes.Level ?? 0;
		node.Landmark = attributes.LandmarkRole;
		node.Required = attributes.Required;
		node.PositionInSet = attributes.PositionInSet ?? 0;
		node.SizeOfSet = attributes.SizeOfSet ?? 0;
		ApplyStructuralRole(node);

		bool invoke = false, toggle = false, select = false;
		try
		{
			invoke = peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider;

			if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider toggleProvider)
			{
				toggle = true;
				node.HasToggle = true;
				node.Checked = toggleProvider.ToggleState == ToggleState.On;
				node.Indeterminate = toggleProvider.ToggleState == ToggleState.Indeterminate;

				// ToggleButton and ToggleSwitch are Button-typed; as push buttons screen readers
				// would never say whether they are on.
				if (node.Role == AtspiRoleMap.PushButtonRoleId)
				{
					(node.Role, node.RoleName) = (AtspiRoleMap.ToggleButtonRoleId, AtspiRoleMap.ToggleButtonRoleName);
				}
			}

			if (peer.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider rangeProvider)
			{
				node.HasRange = true;
				node.Min = rangeProvider.Minimum;
				node.Max = rangeProvider.Maximum;
				node.Val = rangeProvider.Value;
				node.ReadOnly = rangeProvider.IsReadOnly;
			}

			if (peer.GetPattern(PatternInterface.Value) is IValueProvider valueProvider)
			{
				// A password's text is never published, as in the base class: the mask leaks its length,
				// and an edit applied to the mask would overwrite the real password.
				var isPassword = peer.IsPassword();
				node.HasText = true;
				node.Text = isPassword ? "" : valueProvider.Value ?? "";
				node.ReadOnly = valueProvider.IsReadOnly;
				node.Editable = !valueProvider.IsReadOnly && !isPassword;
			}

			if (peer.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider expandProvider)
			{
				// UIA's LeafNode (e.g. a TreeViewItem without children) has nothing to expand.
				node.Expandable = expandProvider.ExpandCollapseState != ExpandCollapseState.LeafNode;
				node.Expanded = expandProvider.ExpandCollapseState is ExpandCollapseState.Expanded or ExpandCollapseState.PartiallyExpanded;
			}

			if (peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider selectionItemProvider)
			{
				select = true;
				if (peer.GetAutomationControlType() == AutomationControlType.RadioButton)
				{
					// AT-SPI (like GTK and Qt) reports a selected radio button as checked, not selected.
					node.SelectedIsChecked = true;
					node.HasToggle = true;
					node.Checked = selectionItemProvider.IsSelected;
				}
				else
				{
					node.Selectable = true;
					node.Selected = selectionItemProvider.IsSelected;
				}
			}
			else if (attributes.Selected is { } ariaSelected)
			{
				// ListViewItem/ListBoxItem container peers lack SelectionItem: WinUI clients reach it
				// through their data peer (EventsSource). AriaMapper still resolves the selected state.
				select = true;
				node.Selectable = true;
				node.Selected = ariaSelected;
			}

			if (!node.HasToggle && attributes.Checked is not null)
			{
				node.HasToggle = true;
				node.Checked = attributes.Checked == "true";
			}
		}
		catch
		{
			// Some peers throw when queried before fully initialized; the attributes
			// above were captured already and are refreshed on property changes.
		}

		node.Actions = AtspiActionMap.GetActions(invoke, toggle, node.Expandable, select);
	}

	/// <summary>
	/// Applies a <c>SelectionItem.IsSelected</c> change and returns the AT-SPI state it changed.
	/// </summary>
	public static string ApplySelected(AtspiNode node, bool selected)
	{
		if (node.SelectedIsChecked)
		{
			node.Checked = selected;
			return "checked";
		}

		node.Selected = selected;
		return "selected";
	}

	public static (uint Id, string Name) GetRole(AutomationPeer peer)
		=> peer.IsPassword()
			? (AtspiRoleMap.PasswordTextRoleId, AtspiRoleMap.PasswordTextRoleName)
			: AtspiRoleMap.GetRole(peer.GetAutomationControlType());

	// Headings and landmarks have dedicated AT-SPI roles; screen readers navigate by
	// role (e.g. Orca's H key), so a "level" attribute on a label is not enough.
	public static void ApplyStructuralRole(AtspiNode node)
	{
		if (node.HeadingLevel > 0)
		{
			(node.Role, node.RoleName) = (AtspiRoleMap.HeadingRoleId, AtspiRoleMap.HeadingRoleName);
		}
		else if (!string.IsNullOrEmpty(node.Landmark))
		{
			(node.Role, node.RoleName) = (AtspiRoleMap.LandmarkRoleId, AtspiRoleMap.LandmarkRoleName);
		}
	}

	public static string ResolveName(AutomationPeer? peer)
	{
		if (peer is null)
		{
			return string.Empty;
		}

		var label = AriaMapper.ResolveLabel(peer);
		if (!string.IsNullOrEmpty(label))
		{
			return label;
		}

		return peer.GetName() ?? string.Empty;
	}

	// MUX Reference ItemAutomationPeer::GetNameCore: the container's name, else the item's string.
	public static string GetComboBoxItemName(ComboBox comboBox, object? item, int index)
	{
		var container = item as ComboBoxItem ?? comboBox.ContainerFromIndex(index) as ComboBoxItem;
		if (container?.GetOrCreateAutomationPeer() is { } containerPeer
			&& ResolveName(containerPeer) is { Length: > 0 } name)
		{
			return name;
		}

		return item is null ? string.Empty : FrameworkElement.GetStringFromObject(item) ?? string.Empty;
	}
}
