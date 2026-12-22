#nullable enable

using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Microsoft.UI.Xaml.Controls
{
	public partial class GroupStyle
	{
		private ItemsPanelTemplate? _panel;
		private Style? _containerStyle;
		private StyleSelector? _containerStyleSelector;
		private DataTemplate? _headerTemplate;
		private DataTemplateSelector? _headerTemplateSelector;
		private Style? _headerContainerStyle;
		private bool _hidesIfEmpty;

		/// <summary>
		/// Gets or sets a template that creates the panel used to layout the items of a group.
		/// </summary>
		public ItemsPanelTemplate? Panel
		{
			get => _panel;
			set => Set(ref _panel, value);
		}

		/// <summary>
		/// Gets or sets the style that is applied to the GroupItem generated for each group.
		/// </summary>
		public Style? ContainerStyle
		{
			get => _containerStyle;
			set => Set(ref _containerStyle, value);
		}

		/// <summary>
		/// Enables the app writer to provide custom logic for selecting the style to apply to each generated GroupItem.
		/// </summary>
		public StyleSelector? ContainerStyleSelector
		{
			get => _containerStyleSelector;
			set => Set(ref _containerStyleSelector, value);
		}

		public DataTemplate? HeaderTemplate
		{
			get => _headerTemplate;
			set => Set(ref _headerTemplate, value);
		}

		public DataTemplateSelector? HeaderTemplateSelector
		{
			get => _headerTemplateSelector;
			set => Set(ref _headerTemplateSelector, value);
		}

		public Style? HeaderContainerStyle
		{
			get => _headerContainerStyle;
			set => Set(ref _headerContainerStyle, value);
		}

		public bool HidesIfEmpty
		{
			get => _hidesIfEmpty;
			set => Set(ref _hidesIfEmpty, value);
		}

		public event PropertyChangedEventHandler? PropertyChanged;

		private void Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
		{
			if (!Equals(field, value))
			{
				field = value;
				PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
			}
		}
	}
}
