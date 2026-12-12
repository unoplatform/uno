using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Uno.UI.Samples.Controls;
using System.Collections.Generic;
using System;
using Windows.Foundation;

// Pour en savoir plus sur le modèle d'élément Contrôle utilisateur, consultez la page https://go.microsoft.com/fwlink/?LinkId=234236

namespace SamplesApp.Wasm.Windows_UI_Core
{
	[Sample("Windows.UI.Core", Name = "SetCursor", IsManualTest = true, Description = "Demonstrates use of UIElement.ProtectedCursor / InputSystemCursor / InputSystemCursorShape")]
	public sealed partial class SetCursor : Page
	{
		public SetCursor()
		{
			this.InitializeComponent();
			Box.Loaded += OnLoaded;
			Box.Unloaded += OnUnLoaded;
			this.DataContext = this;
		}

		private void OnLoaded(object sender, RoutedEventArgs e)
		{
			Box.Loaded -= OnLoaded;
			InitList();
		}

		private void OnUnLoaded(object sender, RoutedEventArgs e)
		{
#if !__ANDROID__ && !__APPLE_UIKIT__
			Box.SelectionChanged -= HandleSelection;
#endif
		}

		private void InitList()
		{
#if !__ANDROID__ && !__APPLE_UIKIT__
			var _enumval = Enum.GetValues<InputSystemCursorShape>();
			Box.ItemsSource = _enumval;
			Box.SelectedIndex = 0;



			Box.SelectionChanged += HandleSelection;
#endif
		}

		private void HandleSelection(object sender, object args)
		{
			if (Box.SelectedItem is not InputSystemCursorShape shape)
			{
				return;
			}

			Txt.Text = "Current selection : " + shape.ToString();

			// Window.Current and Window.CoreWindow are null in a WinUI 3 desktop app, the cursor is set per element instead.
			ProtectedCursor = InputSystemCursor.Create(shape);
		}

		private void ResetTapped(object sender, TappedRoutedEventArgs e)
		{
#if !__ANDROID__ && !__APPLE_UIKIT__
			Txt.Text = "";

			ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Arrow);
#endif
		}
	}
}
