using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

/// <summary>
/// A popup's child inherits property values from the Popup, not from the PopupRoot it is shown in, and only while the
/// popup is open. The expected values were measured on WinUI.
/// </summary>
[TestClass]
[RunsOnUIThread]
[RequiresFullWindow]
public class Given_Popup_PropertyInheritance
{
	private const string Font = "Georgia";

	private static (ContentControl host, Popup popup) CreateHost(UIElement child)
	{
		var popup = new Popup { Child = child };
		// A Grid has no text properties, so it only forwards them.
		var grid = new Grid();
		grid.Children.Add(popup);

		var host = new ContentControl
		{
			Content = grid,
			Width = 100,
			Height = 100,
			FontFamily = new FontFamily(Font),
			FontSize = 30,
			Foreground = new SolidColorBrush(Colors.Red),
		};
		return (host, popup);
	}

	private static Color GetForeground(TextBlock textBlock) => ((SolidColorBrush)textBlock.Foreground).Color;

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/588")]
	public async Task When_Open_Then_Child_Inherits_From_Popup()
	{
		var text = new TextBlock { Text = "text" };
		var (host, popup) = CreateHost(new Border { Child = text });
		await UITestHelper.Load(host);
		try
		{
			popup.IsOpen = true;
			await UITestHelper.WaitForLoaded(text);

			Assert.AreEqual(Font, text.FontFamily.Source);
			Assert.AreEqual(30, text.FontSize);
			Assert.AreEqual(Colors.Red, GetForeground(text));

			host.FontSize = 40;
			host.Foreground = new SolidColorBrush(Colors.Lime);

			Assert.AreEqual(40, text.FontSize);
			Assert.AreEqual(Colors.Lime, GetForeground(text));
		}
		finally
		{
			popup.IsOpen = false;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/588")]
	public async Task When_Closed_Then_Child_Does_Not_Inherit()
	{
		var text = new TextBlock { Text = "text" };
		var (host, popup) = CreateHost(new Border { Child = text });
		await UITestHelper.Load(host);
		try
		{
			Assert.AreEqual(14, text.FontSize, "Never opened");

			popup.IsOpen = true;
			await UITestHelper.WaitForLoaded(text);
			Assert.AreEqual(30, text.FontSize, "Open");

			popup.IsOpen = false;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(14, text.FontSize, "Closed again");

			popup.IsOpen = true;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(30, text.FontSize, "Open again");
		}
		finally
		{
			popup.IsOpen = false;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/588")]
	public async Task When_Child_Replaced_While_Open_Then_New_Child_Inherits()
	{
		var first = new Border { Width = 10, Height = 10 };
		var (host, popup) = CreateHost(first);
		await UITestHelper.Load(host);
		try
		{
			popup.IsOpen = true;
			await UITestHelper.WaitForLoaded(first);

			var text = new TextBlock { Text = "text" };
			popup.Child = text;
			await UITestHelper.WaitForLoaded(text);

			Assert.AreEqual(Font, text.FontFamily.Source);
			Assert.AreEqual(30, text.FontSize);
		}
		finally
		{
			popup.IsOpen = false;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/588")]
	public async Task When_Host_Is_RightToLeft_Then_Child_Is_RightToLeft()
	{
		var child = new Border { Width = 10, Height = 10 };
		var (host, popup) = CreateHost(child);
		host.FlowDirection = FlowDirection.RightToLeft;
		await UITestHelper.Load(host);
		try
		{
			popup.IsOpen = true;
			await UITestHelper.WaitForLoaded(child);

			Assert.AreEqual(FlowDirection.RightToLeft, child.FlowDirection);
#if HAS_UNO
			Assert.AreEqual(FlowDirection.LeftToRight, popup.PopupPanel.FlowDirection, "The panel covers the whole window, and must not be mirrored.");
#endif
		}
		finally
		{
			popup.IsOpen = false;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/588")]
	public async Task When_Host_Disabled_While_Open_Then_Child_Stays_Enabled()
	{
		var button = new Button { Content = "button" };
		var (host, popup) = CreateHost(new Border { Child = button });
		await UITestHelper.Load(host);
		try
		{
			popup.IsOpen = true;
			await UITestHelper.WaitForLoaded(button);

			host.IsEnabled = false;
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(button.IsEnabled);
		}
		finally
		{
			popup.IsOpen = false;
		}
	}

#if HAS_UNO
	// CInputServices::UpdateCursor walks the visual parents, and those of a popup's child lead to the PopupRoot.
	[TestMethod]
	public async Task When_Host_Has_ProtectedCursor_Then_Child_Does_Not_Use_It()
	{
		var text = new TextBlock { Text = "text" };
		var child = new Border { Child = text };
		var (host, popup) = CreateHost(child);
		await UITestHelper.Load(host);
		try
		{
			popup.IsOpen = true;
			await UITestHelper.WaitForLoaded(text);

			host.SetProtectedCursor(InputSystemCursor.Create(InputSystemCursorShape.Hand));
			Assert.AreEqual(InputSystemCursorShape.Hand, popup.CalculatedFinalCursor);
			Assert.AreEqual(InputSystemCursorShape.Arrow, text.CalculatedFinalCursor);

			child.SetProtectedCursor(InputSystemCursor.Create(InputSystemCursorShape.IBeam));
			Assert.AreEqual(InputSystemCursorShape.IBeam, text.CalculatedFinalCursor);
		}
		finally
		{
			popup.IsOpen = false;
		}
	}
#endif

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/588")]
	public async Task When_ComboBoxItem_Has_Empty_Style_Then_Uses_ComboBox_Font()
	{
		// The ComboBox style sets ContentControlThemeFontFamily. No ComboBoxItem style sets a font, so the items inherit it.
		var app = Application.Current.Resources;
		app["ContentControlThemeFontFamily"] = new FontFamily(Font);
		var styled = new ComboBoxItem { Content = "styled", Style = new Style(typeof(ComboBoxItem)) };
		var stock = new ComboBoxItem { Content = "stock" };
		var comboBox = new ComboBox { Items = { styled, stock } };
		try
		{
			await UITestHelper.Load(comboBox);
			comboBox.IsDropDownOpen = true;
			await UITestHelper.WaitForLoaded(stock);

			Assert.AreEqual(Font, comboBox.FontFamily.Source);
			Assert.AreEqual(Font, styled.FontFamily.Source);
			Assert.AreEqual(Font, stock.FontFamily.Source);
		}
		finally
		{
			comboBox.IsDropDownOpen = false;
			app.Remove("ContentControlThemeFontFamily");
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25472")]
	[DataRow(ElementTheme.Light, ElementTheme.Dark)]
	[DataRow(ElementTheme.Dark, ElementTheme.Light)]
	public async Task When_Popup_Is_In_Themed_Subtree_Then_Child_Foreground_Follows(ElementTheme first, ElementTheme second)
	{
		static bool IsLightText(TextBlock textBlock) => GetForeground(textBlock).R > 0x80;

		var direct = new TextBlock { Text = "direct" };
		var nested = new TextBlock { Text = "nested" };
		var directPopup = new Popup { Child = direct };
		var nestedPopup = new Popup { Child = new Border { Child = new ContentControl { Content = nested } } };
		var root = new Grid { Width = 100, Height = 100, RequestedTheme = first };
		root.Children.Add(directPopup);
		root.Children.Add(nestedPopup);
		await UITestHelper.Load(root);
		try
		{
			directPopup.IsOpen = true;
			nestedPopup.IsOpen = true;
			await UITestHelper.WaitForLoaded(nested);

			Assert.AreEqual(first == ElementTheme.Dark, IsLightText(direct), $"{first}, direct child: {GetForeground(direct)}");
			Assert.AreEqual(first == ElementTheme.Dark, IsLightText(nested), $"{first}, nested child: {GetForeground(nested)}");

			root.RequestedTheme = second;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(second == ElementTheme.Dark, IsLightText(direct), $"{second}, direct child: {GetForeground(direct)}");
			Assert.AreEqual(second == ElementTheme.Dark, IsLightText(nested), $"{second}, nested child: {GetForeground(nested)}");
		}
		finally
		{
			directPopup.IsOpen = false;
			nestedPopup.IsOpen = false;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/588")]
	public async Task When_Flyout_Then_Content_Does_Not_Inherit_From_Target()
	{
		var text = new TextBlock { Text = "text" };
		var flyout = new Flyout { Content = text };
		var target = new Button { Content = "target", FontFamily = new FontFamily(Font), FontSize = 30 };
		await UITestHelper.Load(target);
		try
		{
			flyout.ShowAt(target);
			await UITestHelper.WaitForLoaded(text);

			Assert.AreNotEqual(Font, text.FontFamily.Source);
			Assert.AreEqual(14, text.FontSize);
		}
		finally
		{
			flyout.Hide();
		}
	}

#if HAS_UNO
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/588")]
	public async Task When_Opened_And_Closed_Then_Child_DataContext_Is_Not_Reset()
	{
		var child = new Border { Width = 10, Height = 10 };
		var (host, popup) = CreateHost(child);
		host.DataContext = "context";
		await UITestHelper.Load(host);
		var changes = 0;
		child.DataContextChanged += (_, _) => changes++;
		try
		{
			popup.IsOpen = true;
			await UITestHelper.WaitForLoaded(child);
			popup.IsOpen = false;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("context", child.DataContext);
			Assert.AreEqual(0, changes);
		}
		finally
		{
			popup.IsOpen = false;
		}
	}
#endif
}
