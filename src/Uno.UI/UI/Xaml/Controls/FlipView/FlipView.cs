using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Linq;
using Uno.Extensions;
using Uno.Extensions.Specialized;
using Microsoft.UI.Xaml.Controls.Primitives;
using Uno;
using Uno.UI.Helpers.Boxes;

namespace Microsoft.UI.Xaml.Controls
{
	public partial class FlipView : Selector
	{
		public FlipView()
		{
			DefaultStyleKey = typeof(FlipView);

			InitializePartial();
		}

		public bool UseTouchAnimationsForAllNavigation
		{
			get { return (bool)GetValue(UseTouchAnimationsForAllNavigationProperty); }
			set { SetValue(UseTouchAnimationsForAllNavigationProperty, value); }
		}

		// Using a DependencyProperty as the backing store for UseTouchAnimationsForAllNavigation.  This enables animation, styling, binding, etc...
		public static DependencyProperty UseTouchAnimationsForAllNavigationProperty { get; } =
			DependencyProperty.Register("UseTouchAnimationsForAllNavigation", typeof(bool), typeof(FlipView), new FrameworkPropertyMetadata(BoolBoxes.True));

		partial void InitializePartial();

		// The panel's children are read as the flip view items, so they can't be group items.
		private protected override bool SupportsGroupItems => false;

		internal (ButtonBase previousButton, ButtonBase nextButton) GetPreviousAndNextButtons()
		{
			// UNO TODO: Implement GetPreviousAndNextButtons on FlipView
			return (null, null);
		}

		// TODO Uno: This should not be necessary, but it is required as ItemsControl is now different from WinUI.
		protected override (Orientation PhysicalOrientation, Orientation LogicalOrientation) GetItemsHostOrientations() =>
			(Orientation.Horizontal, Orientation.Horizontal);
	}
}
