using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Uno.UI.Samples.Controls;

namespace UITests.Windows_UI_Input.PointersTests;

[Sample("Pointers", Name = "MousePointer", IsManualTest = true,
	Description = "Checks a mouse end to end: hover, buttons, right-click, wheel, key modifiers and cursors. On iPad, connect a mouse or a trackpad.")]
public sealed partial class MousePointer : Page
{
	private const int MaxLogLines = 60;

	private readonly LinkedList<string> _lines = new();

	public MousePointer()
	{
		this.InitializeComponent();

		ScrollItems.ItemsSource = Enumerable.Range(0, 200).Select(i => $"Item {i}").ToList();
		Cursors.ItemsSource = Enum.GetValues<InputSystemCursorShape>().Select(shape => new CursorTile(shape)).Append(new CursorTile(null)).ToList();

		Surface.PointerEntered += (_, e) => OnPointer("Entered", e);
		Surface.PointerExited += (_, e) => OnPointer("Exited", e);
		Surface.PointerMoved += (_, e) => OnPointer("Moved", e);
		Surface.PointerPressed += (_, e) => OnPointer("Pressed", e);
		Surface.PointerReleased += (_, e) => OnPointer("Released", e);
		Surface.PointerCanceled += (_, e) => OnPointer("Canceled", e);
		Surface.PointerWheelChanged += (_, e) => OnPointer("Wheel", e);
		Surface.Tapped += (_, e) => Log($"Tapped ({e.PointerDeviceType})");
		Surface.DoubleTapped += (_, e) => Log($"DoubleTapped ({e.PointerDeviceType})");
		Surface.RightTapped += (_, e) => Log($"RightTapped ({e.PointerDeviceType})");
		Scroller.ViewChanged += (_, _) => Log(string.Create(CultureInfo.InvariantCulture, $"ViewChanged x={Scroller.HorizontalOffset:F1} y={Scroller.VerticalOffset:F1} zoom={Scroller.ZoomFactor:F2}"));
	}

	private void OnPointer(string name, PointerRoutedEventArgs e)
	{
		var point = e.GetCurrentPoint(Surface);
		var properties = point.Properties;
		var buttons = string.Concat(
			properties.IsLeftButtonPressed ? "L" : "",
			properties.IsMiddleButtonPressed ? "M" : "",
			properties.IsRightButtonPressed ? "R" : "",
			properties.IsXButton1Pressed ? "1" : "",
			properties.IsXButton2Pressed ? "2" : "");

		var description = string.Create(
			CultureInfo.InvariantCulture,
			$"{name} {e.Pointer.PointerDeviceType} #{point.PointerId} ({point.Position.X:F2}, {point.Position.Y:F2}) buttons=[{buttons}] contact={point.IsInContact} kind={properties.PointerUpdateKind} wheel={properties.MouseWheelDelta}{(properties.IsHorizontalMouseWheel ? "h" : "")} keys={e.KeyModifiers}");

		SurfaceState.Text = description;
		Log(description);
	}

	private void Log(string line)
	{
		_lines.AddFirst(line);
		if (_lines.Count > MaxLogLines)
		{
			_lines.RemoveLast();
		}

		EventLog.Text = string.Join('\n', _lines);
	}

	private sealed partial class CursorTile : ContentControl
	{
		public CursorTile(InputSystemCursorShape? shape)
		{
			var cursor = InputSystemCursor.Create(shape ?? InputSystemCursorShape.Arrow);
			ProtectedCursor = cursor;
			if (shape is null)
			{
				// A disposed cursor hides the pointer.
				cursor.Dispose();
			}

			Content = new Border
			{
				Width = 184,
				Height = 48,
				Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemControlBackgroundBaseLowBrush"],
				Child = new TextBlock
				{
					Text = shape?.ToString() ?? "Hidden",
					HorizontalAlignment = HorizontalAlignment.Center,
					VerticalAlignment = VerticalAlignment.Center,
				},
			};
		}
	}
}
