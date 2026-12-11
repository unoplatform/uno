#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_TextBox
{
	// A TextBox maps a pointer through its own text view, not through RichEditBox's text object model: a click in a
	// scrolled box lands on the text under the pointer.
	[TestMethod]
	public async Task When_Scrolled_Click_Puts_The_Caret_In_The_Text_Under_The_Pointer()
	{
		var textBox = new TextBox
		{
			Width = 240,
			Height = 100,
			AcceptsReturn = true,
			TextWrapping = TextWrapping.NoWrap,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Text = string.Join("\r", Enumerable.Range(0, 20).Select(i => $"Line {i:D2} with a long horizontal tail that runs past the viewport")),
		};
		try
		{
			WindowHelper.WindowContent = textBox;
			await WindowHelper.WaitForLoaded(textBox);
			await WindowHelper.WaitForIdle();

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			var bounds = textBox.GetAbsoluteBounds();
			var point = new Point(bounds.X + 40, bounds.Y + 30);

			// Before scrolling, the text 30 right of and 40 below the point; after scrolling by that much, at the point.
			await ClickScrolledTextBox(mouse, new Point(point.X + 30, point.Y + 40));
			var expected = textBox.SelectionStart;

			var viewer = FindScrolledTextBoxViewer(textBox);
			viewer.ChangeView(30, 40, null, disableAnimation: true);
			await WindowHelper.WaitFor(() => Math.Abs(viewer.HorizontalOffset - 30) < 0.5 && Math.Abs(viewer.VerticalOffset - 40) < 0.5);
			await WindowHelper.WaitForIdle();
			await ClickScrolledTextBox(mouse, point);

			Assert.AreEqual(expected, textBox.SelectionStart);
			Assert.AreEqual(30, viewer.HorizontalOffset, 0.5, "the click should not scroll");
			Assert.AreEqual(40, viewer.VerticalOffset, 0.5, "the click should not scroll");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static async Task ClickScrolledTextBox(Mouse mouse, Point point)
	{
		mouse.MoveTo(point);
		await WindowHelper.WaitForIdle();
		mouse.Press();
		mouse.Release();
		await WindowHelper.WaitForIdle();
	}

	private static ScrollViewer FindScrolledTextBoxViewer(DependencyObject root)
		=> FindScrolledTextBoxViewerOrNull(root) ?? throw new AssertFailedException("The TextBox ContentElement was not found.");

	private static ScrollViewer? FindScrolledTextBoxViewerOrNull(DependencyObject root)
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = VisualTreeHelper.GetChild(root, i);
			if (child is ScrollViewer { Name: "ContentElement" } viewer)
			{
				return viewer;
			}

			if (FindScrolledTextBoxViewerOrNull(child) is { } found)
			{
				return found;
			}
		}

		return null;
	}
}
