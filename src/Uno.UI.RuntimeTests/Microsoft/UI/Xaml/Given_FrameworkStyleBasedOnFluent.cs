using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml
{
	/// <summary>
	/// Built-in styles that are BasedOn a keyed style XamlControlsResources redefines take Fluent's, as on WinUI.
	/// </summary>
	[TestClass]
	[RunsOnUIThread]
	public class Given_FrameworkStyleBasedOnFluent
	{
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26831")]
		public async Task When_MenuFlyout_Has_Long_Item()
		{
			// The built-in MenuFlyoutPresenter style is BasedOn DefaultMenuFlyoutPresenterStyle: Fluent's sets no MaxWidth (456 before).
			var anchor = new Button { Content = "anchor" };
			await UITestHelper.Load(anchor);

			var menu = new MenuFlyout();
			menu.Items.Add(new MenuFlyoutItem { Text = new string('W', 120) });
			menu.ShowAt(anchor);
			try
			{
				await WindowHelper.WaitForIdle();

				var presenter = VisualTreeHelper.GetOpenPopupsForXamlRoot(anchor.XamlRoot)
					.Select(p => p.Child as MenuFlyoutPresenter ?? Find<MenuFlyoutPresenter>(p.Child))
					.First(p => p is not null);

				Assert.AreEqual(double.PositiveInfinity, presenter.MaxWidth);
				Assert.IsGreaterThan(456d, presenter.ActualWidth);
			}
			finally
			{
				menu.Hide();
				await WindowHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26831")]
		public async Task When_AppBar_Shows_Ellipsis_Button()
		{
			// The AppBar template's ExpandButton uses {StaticResource EllipsisButton}, which XamlControlsResources redefines.
			var SUT = new AppBar { ClosedDisplayMode = AppBarClosedDisplayMode.Compact, Content = new TextBlock { Text = "bar" }, Width = 300 };
			await UITestHelper.Load(SUT);

			var expand = Find<Button>(SUT, "ExpandButton");

			Assert.AreEqual(HorizontalAlignment.Center, expand.HorizontalContentAlignment);
			Assert.AreEqual(VerticalAlignment.Center, expand.VerticalContentAlignment);
			Assert.AreEqual(new CornerRadius(4), expand.CornerRadius);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26831")]
		public async Task When_Template_Resources_Read_Key_App_Defines()
		{
			// The MediaTransportControls template has its own AppBarButtonStyle, BasedOn {StaticResource AppBarButtonRevealStyle}.
			const string Key = "AppBarButtonRevealStyle";
			var app = Application.Current.Resources;
			var style = new Style(typeof(AppBarButton));
			style.Setters.Add(new Setter(FrameworkElement.TagProperty, "app"));
			app[Key] = style;
			try
			{
				// An empty style, so that the built-in template is used instead of Fluent's.
				var SUT = new MediaTransportControls { Style = new Style(typeof(MediaTransportControls)) };
				await UITestHelper.Load(SUT);

				Assert.AreEqual("app", Find<AppBarButton>(SUT).Tag);
			}
			finally
			{
				app.Remove(Key);
			}
		}

		private static T Find<T>(DependencyObject root, string name = null) where T : FrameworkElement
		{
			if (root is T t && (name is null || t.Name == name))
			{
				return t;
			}

			for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
			{
				if (Find<T>(VisualTreeHelper.GetChild(root, i), name) is { } found)
				{
					return found;
				}
			}

			return null;
		}
	}
}
