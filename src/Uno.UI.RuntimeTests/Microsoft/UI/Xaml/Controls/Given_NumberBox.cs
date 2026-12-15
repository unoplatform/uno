using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Globalization.NumberFormatting;
using static Private.Infrastructure.TestServices;

using Uno.UI.Extensions;

namespace Uno.UI.RuntimeTests.Tests.Microsoft_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_NumberBox
{
#if HAS_UNO
	[TestMethod]
	public async Task When_NB_Fluent_And_Theme_Changed()
	{
		var textBox = new NumberBox
		{
			PlaceholderText = "Enter..."
		};

		WindowHelper.WindowContent = textBox;
		await WindowHelper.WaitForLoaded(textBox);

		var placeholderTextContentPresenter = textBox.FindFirstDescendant<TextBlock>(tb => tb.Name == "PlaceholderTextContentPresenter");
		Assert.IsNotNull(placeholderTextContentPresenter);

		var lightThemeForeground = TestsColorHelper.ToColor("#9E000000");
		var darkThemeForeground = TestsColorHelper.ToColor("#C5FFFFFF");

		Assert.AreEqual(lightThemeForeground, (placeholderTextContentPresenter.Foreground as SolidColorBrush)?.Color);

		using (ThemeHelper.UseDarkTheme())
		{
			Assert.AreEqual(darkThemeForeground, (placeholderTextContentPresenter.Foreground as SolidColorBrush)?.Color);
		}

		Assert.AreEqual(lightThemeForeground, (placeholderTextContentPresenter.Foreground as SolidColorBrush)?.Color);
	}

	[TestMethod]
	public async Task NumberBox_Should_Apply_CustomFormatter()
	{
		var numberBox = new NumberBox();

		WindowHelper.WindowContent = numberBox;
		await WindowHelper.WaitForLoaded(numberBox);

		var customFormatter = new CustomNumberFormatter();
		numberBox.NumberFormatter = customFormatter;

		numberBox.Value = 123.456;
		var formattedText = numberBox.Text;

		Assert.AreEqual("123.46 units", formattedText);
	}
#endif

	[TestMethod]
	[RequiresFullWindow]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/20396")]
	public async Task When_Compact_SpinButtons_Open_And_Parent_ScrollViewer_Scrolls()
	{
		var SUT = new NumberBox
		{
			Width = 150,
			SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
			Value = 10,
		};
		var button = new Button { Content = "Unfocus" };
		var sv = new ScrollViewer
		{
			Content = new StackPanel { Children = { button, new Border { Height = 200 }, SUT, new Border { Height = 2000 } } },
		};

		try
		{
			await UITestHelper.Load(sv);

			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitFor(() => VisualTreeHelper.GetOpenPopupsForXamlRoot(SUT.XamlRoot).Count == 1, message: "The spin buttons popup should open when the NumberBox gets focus.");
			var popupChild = (FrameworkElement)VisualTreeHelper.GetOpenPopupsForXamlRoot(SUT.XamlRoot)[0].Child;
			await WindowHelper.WaitFor(() => popupChild.ActualHeight > 0);
			await WindowHelper.WaitForIdle();

			double GetOffsetFromBox() =>
				popupChild.TransformToVisual(null).TransformPoint(default).Y - SUT.TransformToVisual(null).TransformPoint(default).Y;

			var boxYBefore = SUT.TransformToVisual(null).TransformPoint(default).Y;
			var expected = GetOffsetFromBox();

			sv.ChangeView(null, 100, null, disableAnimation: true);
			await WindowHelper.WaitFor(() => Math.Abs(sv.VerticalOffset - 100) < 1, message: "The ScrollViewer should reach VerticalOffset 100.");
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(boxYBefore - 100, SUT.TransformToVisual(null).TransformPoint(default).Y, 1, "The NumberBox itself should have scrolled up by 100px.");
			Assert.AreEqual(expected, GetOffsetFromBox(), 1, "The spin buttons should stay anchored to the NumberBox while the parent scrolls.");
		}
		finally
		{
			button.Focus(FocusState.Programmatic);
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}
}

internal class CustomNumberFormatter : INumberFormatter2, INumberParser
{
	public string FormatDouble(double value) => value.ToString("0.00") + " units";
	// NumberBox parses its text back when it loses focus, which a later test moving the focus triggers.
	public double? ParseDouble(string text) => double.TryParse(text.Replace(" units", "", StringComparison.Ordinal), out var value) ? value : null;

	public string FormatInt(long value) => throw new NotImplementedException();
	public string FormatUInt(ulong value) => throw new NotImplementedException();

	public long? ParseInt(string text) => throw new NotImplementedException();
	public ulong? ParseUInt(string text) => throw new NotImplementedException();
}
