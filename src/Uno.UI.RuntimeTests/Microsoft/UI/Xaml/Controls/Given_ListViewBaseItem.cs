using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;
using Uno.UI.DevTools.Input;
using Uno.UI.Extensions;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

/// <summary>Records every state name the VSM routes to the item template root, in order.</summary>
public partial class ListViewBaseItem_StateRecorder : Grid
{
	public List<string> States { get; } = new();

	protected override bool GoToElementStateCore(string stateName, bool useTransitions)
	{
		States.Add(stateName);
		return false;
	}
}

[TestClass]
[RunsOnUIThread]
public class Given_ListViewBaseItem
{
	private static readonly string[] CommonStates = { "Normal", "PointerOver", "Pressed", "Selected", "PointerOverSelected", "PressedSelected" };

	private static async Task<(ListView List, ListViewItem Item, ListViewBaseItem_StateRecorder Recorder)> Setup(
		ListViewSelectionMode selectionMode = ListViewSelectionMode.Single,
		bool isItemClickEnabled = false,
		object itemsSource = null)
	{
		var list = new ListView
		{
			Width = 200,
			Height = 300,
			SelectionMode = selectionMode,
			IsItemClickEnabled = isItemClickEnabled,
			ItemContainerStyle = (Style)new TestsResources()["ListViewBaseItemStateRecorderStyle"],
			ItemsSource = itemsSource ?? new[] { "A", "B", "C" },
		};

		WindowHelper.WindowContent = list;
		await WindowHelper.WaitForLoaded(list);
		await UITestHelper.WaitFor(() => list.ContainerFromIndex(0) is ListViewItem { IsLoaded: true }, timeoutMS: 3000);
		await WindowHelper.WaitForIdle();

		var item = (ListViewItem)list.ContainerFromIndex(0);
		var recorder = (ListViewBaseItem_StateRecorder)VisualTreeHelper.GetChild(item, 0);

		return (list, item, recorder);
	}

	private static string LastCommonState(ListViewBaseItem_StateRecorder recorder)
		=> recorder.States.LastOrDefault(s => CommonStates.Contains(s));

	private static Point Center(FrameworkElement element)
	{
		var bounds = element.TransformToVisual(null).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
		return new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
	}

	[TestMethod]
	public async Task When_ChangeVisualState_Emits_WinUI_Sequence()
	{
#if HAS_UNO
		using var _ = ListViewChromeHelper.UseNonRoundedChrome();
		const string indicatorState = "SelectionIndicatorDisabled";
#else
		const string indicatorState = "SelectionIndicatorEnabled";
#endif
		var (_, item, recorder) = await Setup();

		recorder.States.Clear();
		item.IsSelected = true;

		CollectionAssert.AreEqual(
			new[] { "DataAvailable", "Unfocused", "MultiSelectDisabled", indicatorState, "Enabled", "Selected", "NoReorderHint", "NotDragging" },
			recorder.States,
			string.Join(", ", recorder.States));
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Rounded_Chrome_Single_Mode_Indicator_Enabled()
	{
#if HAS_UNO
		using var _ = ListViewChromeHelper.UseRoundedChromeResource(true);
#endif
		var (list, item, recorder) = await Setup();

		recorder.States.Clear();
		item.IsSelected = true;
		Assert.IsTrue(recorder.States.Contains("SelectionIndicatorEnabled"), string.Join(", ", recorder.States));

		list.SelectionMode = ListViewSelectionMode.Multiple;
		await WindowHelper.WaitForIdle();
		recorder.States.Clear();
		item.IsSelected = true;
		item.IsSelected = false;

		Assert.IsTrue(recorder.States.Contains("SelectionIndicatorDisabled"), string.Join(", ", recorder.States));
		Assert.IsTrue(recorder.States.Contains("MultiSelectEnabled"), string.Join(", ", recorder.States));
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_Mouse_Hover_PointerOver()
	{
		var (_, item, recorder) = await Setup();
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var mouse = injector.GetMouse();

		mouse.MoveTo(Center(item));
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("PointerOver", LastCommonState(recorder));

		mouse.MoveTo(new Point(Center(item).X, Center(item).Y + 1000));
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("Normal", LastCommonState(recorder));
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_Touch_Press_Pressed_After_Delay()
	{
		var (_, item, recorder) = await Setup(ListViewSelectionMode.None, isItemClickEnabled: true);
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var finger = injector.GetFinger();

		// Injection is synchronous on the UI thread, so the 100 ms touch timer cannot have fired yet.
		finger.Press(Center(item));
		Assert.AreEqual("Normal", LastCommonState(recorder), "Touch must not go to Pressed before the 100 ms delay.");
		Assert.IsFalse(recorder.States.Contains("PointerOver"), "Touch never shows PointerOver.");

		await UITestHelper.WaitFor(() => LastCommonState(recorder) == "Pressed", timeoutMS: 2000, message: "The touch timer must go to Pressed.");

		finger.Release();
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("Normal", LastCommonState(recorder));
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_Touch_Tap_Holds_Pressed()
	{
		var (_, item, recorder) = await Setup(ListViewSelectionMode.None, isItemClickEnabled: true);
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var finger = injector.GetFinger();

		finger.Press(Center(item));
		finger.Release();
		Assert.AreEqual("Pressed", LastCommonState(recorder), "A quick tap shows Pressed for 125 ms.");

		await UITestHelper.WaitFor(() => LastCommonState(recorder) == "Normal", timeoutMS: 2000, message: "The released timer must go back to Normal.");
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_Right_Button_Pressed()
	{
		var (_, item, recorder) = await Setup();
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var mouse = injector.GetMouse();

		mouse.PressRight(Center(item));
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("Pressed", LastCommonState(recorder));

		mouse.ReleaseRight();
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("PointerOver", LastCommonState(recorder));

		mouse.MoveTo(new Point(Center(item).X, Center(item).Y + 1000));
		await WindowHelper.WaitForIdle();
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // KeyboardHelper does not inject keys on WinAppSDK
	public async Task When_GamepadA_Pressed_But_Not_Enter()
	{
		var (_, item, recorder) = await Setup(ListViewSelectionMode.None, isItemClickEnabled: true);
		item.Focus(FocusState.Keyboard);
		await WindowHelper.WaitForIdle();

		await KeyboardHelper.PressKeySequence("$d$_GamepadA", item);
		Assert.AreEqual("Pressed", LastCommonState(recorder));

		await KeyboardHelper.PressKeySequence("$u$_GamepadA", item);
		Assert.AreEqual("Normal", LastCommonState(recorder));

		await KeyboardHelper.PressKeySequence("$d$_enter", item);
		Assert.AreEqual("Normal", LastCommonState(recorder), "Enter does not drive the Pressed state.");
		await KeyboardHelper.PressKeySequence("$u$_enter", item);
	}

	[TestMethod]
	public async Task When_SelectionMode_None_Masks_Selected()
	{
		var (list, item, recorder) = await Setup();

		item.IsSelected = true;
		Assert.AreEqual("Selected", LastCommonState(recorder));

		list.SelectionMode = ListViewSelectionMode.None;
		item.IsSelected = true;
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("Normal", LastCommonState(recorder));
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_ReadOnly_Masks_PointerOver()
	{
		var (list, item, recorder) = await Setup(ListViewSelectionMode.None, isItemClickEnabled: false);
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var mouse = injector.GetMouse();

		mouse.MoveTo(Center(item));
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("Normal", LastCommonState(recorder), "Read-only ListView must not show PointerOver.");

		list.IsItemClickEnabled = true;
		mouse.MoveTo(new Point(Center(item).X, Center(item).Y + 1000));
		mouse.MoveTo(Center(item));
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("PointerOver", LastCommonState(recorder));

		mouse.MoveTo(new Point(Center(item).X, Center(item).Y + 1000));
		await WindowHelper.WaitForIdle();
	}

	[TestMethod]
	// WinUI flyouts size and place themselves for the last input device, and on WinAppSDK the injected touch can't be
	// followed by an injected mouse move to restore it, so later flyout tests (Verify_MenuBarItem_Bounds) would open for touch.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Disabled_Clears_Touch_Flags()
	{
		var (_, item, recorder) = await Setup(ListViewSelectionMode.None, isItemClickEnabled: true);
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var finger = injector.GetFinger();

		finger.Press(Center(item));
		item.IsEnabled = false;
		await WindowHelper.WaitForIdle();
		Assert.IsTrue(recorder.States.Contains("Disabled"), string.Join(", ", recorder.States));

		item.IsEnabled = true;
		await Task.Delay(300);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("Normal", LastCommonState(recorder), "Disabling stops the touch timer, so Pressed never comes.");
		finger.Release();
	}

	private static readonly string[] MultiSelectStates = { "MultiSelectDisabled", "MultiSelectEnabled" };
	private static readonly string[] SelectionIndicatorStates = { "SelectionIndicatorDisabled", "SelectionIndicatorEnabled" };
	private static readonly string[] DragStates =
	{
		"NotDragging", "Dragging", "DraggingTarget", "MultipleDraggingPrimary", "MultipleDraggingSecondary", "DraggedPlaceholder",
		"Reordering", "ReorderingTarget", "MultipleReorderingPrimary", "ReorderedPlaceholder", "DragOver",
	};

	private static string LastState(ListViewBaseItem_StateRecorder recorder, string[] group)
		=> recorder.States.LastOrDefault(s => group.Contains(s));

	private static ListViewBaseItem_StateRecorder RecorderOf(ListViewItem item)
		=> (ListViewBaseItem_StateRecorder)VisualTreeHelper.GetChild(item, 0);

	[TestMethod]
	public async Task When_SelectionMode_And_CheckBox_Change_Refresh_MultiSelect_States()
	{
		var (list, _, recorder) = await Setup();
		var otherRecorder = RecorderOf((ListViewItem)list.ContainerFromIndex(2));

		recorder.States.Clear();
		otherRecorder.States.Clear();
		list.SelectionMode = ListViewSelectionMode.Multiple;
		Assert.AreEqual("MultiSelectEnabled", LastState(recorder, MultiSelectStates), string.Join(", ", recorder.States));
		Assert.AreEqual("MultiSelectEnabled", LastState(otherRecorder, MultiSelectStates), string.Join(", ", otherRecorder.States));

		recorder.States.Clear();
		list.IsMultiSelectCheckBoxEnabled = false;
		Assert.AreEqual("MultiSelectDisabled", LastState(recorder, MultiSelectStates), string.Join(", ", recorder.States));

		recorder.States.Clear();
		list.IsMultiSelectCheckBoxEnabled = true;
		Assert.AreEqual("MultiSelectEnabled", LastState(recorder, MultiSelectStates), string.Join(", ", recorder.States));

		recorder.States.Clear();
		list.SelectionMode = ListViewSelectionMode.Single;
		Assert.AreEqual("MultiSelectDisabled", LastState(recorder, MultiSelectStates), string.Join(", ", recorder.States));
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_SelectionMode_Changes_Refresh_SelectionIndicator_States()
	{
#if HAS_UNO
		using var _ = ListViewChromeHelper.UseRoundedChromeResource(true);
#endif
		var (list, item, recorder) = await Setup();
		item.IsSelected = true;
		Assert.AreEqual("SelectionIndicatorEnabled", LastState(recorder, SelectionIndicatorStates), string.Join(", ", recorder.States));

		recorder.States.Clear();
		list.SelectionMode = ListViewSelectionMode.Multiple;
		Assert.AreEqual("SelectionIndicatorDisabled", LastState(recorder, SelectionIndicatorStates), string.Join(", ", recorder.States));

		recorder.States.Clear();
		list.SelectionMode = ListViewSelectionMode.Extended;
		Assert.AreEqual("SelectionIndicatorEnabled", LastState(recorder, SelectionIndicatorStates), string.Join(", ", recorder.States));
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Recycled_Clears_Interaction_State()
	{
#if HAS_UNO
		var (_, item, recorder) = await Setup();
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var mouse = injector.GetMouse();

		try
		{
			mouse.PressRight(Center(item));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("Pressed", LastCommonState(recorder));

			recorder.States.Clear();
			item.PrepareForRecycle();

			Assert.AreEqual("Normal", LastCommonState(recorder), string.Join(", ", recorder.States));
		}
		finally
		{
			mouse.ReleaseRight();
			mouse.MoveTo(new Point(Center(item).X, Center(item).Y + 1000));
			await WindowHelper.WaitForIdle();
		}

		recorder.States.Clear();
		item.UpdateVisualState(false);
		Assert.AreEqual("Normal", LastCommonState(recorder), "Pointer flags must stay cleared after the recycle.");
#else
		await Task.CompletedTask;
#endif
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Container_Prepared_Clears_Interaction_State()
	{
#if HAS_UNO
		var (list, item, recorder) = await Setup();
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var mouse = injector.GetMouse();

		mouse.MoveTo(Center(item));
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("PointerOver", LastCommonState(recorder));

		try
		{
			recorder.States.Clear();
			((global::DirectUI.IGeneratorHost)list).PrepareItemContainer(item, list.Items[0]);

			Assert.AreEqual("Normal", LastCommonState(recorder), string.Join(", ", recorder.States));
		}
		finally
		{
			mouse.MoveTo(new Point(Center(item).X, Center(item).Y + 1000));
			await WindowHelper.WaitForIdle();
		}
#else
		await Task.CompletedTask;
#endif
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_Reorder_Multiple_Items_DragItemsCount()
	{
		// A reorder writes to the source, so it can't be an array.
		var (list, item, recorder) = await Setup(ListViewSelectionMode.Multiple, itemsSource: new System.Collections.ObjectModel.ObservableCollection<string> { "A", "B", "C" });
		list.AllowDrop = true;
		list.CanDragItems = true;
		list.CanReorderItems = true;
		var secondItem = (ListViewItem)list.ContainerFromIndex(1);
		var secondRecorder = RecorderOf(secondItem);
		list.SelectedItems.Add("A");
		list.SelectedItems.Add("B");
		await WindowHelper.WaitForIdle();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var mouse = injector.GetMouse();

		var from = Center(item);
		var to = new Point(from.X, from.Y + 150);
		recorder.States.Clear();
		secondRecorder.States.Clear();

		mouse.Press(from);
		await WindowHelper.WaitForIdle();
		try
		{
			mouse.MoveTo(to, 5);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(2, item.TemplateSettings.DragItemsCount);
			// The primary item shows MultipleReorderingPrimary until the drag visual is captured, then becomes a placeholder
			// (StartDragAsyncOperation::OnRenderCompleted -> DragDrop::HidePrimaryDraggedItem).
			Assert.IsTrue(recorder.States.Contains("MultipleReorderingPrimary"), string.Join(", ", recorder.States));
			Assert.AreEqual("ReorderedPlaceholder", LastState(recorder, DragStates), string.Join(", ", recorder.States));
			Assert.AreEqual("ReorderingTarget", LastState(secondRecorder, DragStates), string.Join(", ", secondRecorder.States));
		}
		finally
		{
			mouse.Release();
			await WindowHelper.WaitForIdle();
		}

		await UITestHelper.WaitFor(() => LastState(recorder, DragStates) == "NotDragging", timeoutMS: 2000, message: string.Join(", ", recorder.States));
		Assert.AreEqual(0, item.TemplateSettings.DragItemsCount);
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[DataRow(7, false)]
	[DataRow(9, true)]
	public async Task When_Mouse_Moves_Then_Drag_Starts_Past_Twice_SM_CXDRAG(int distanceAt100, bool expectDrag)
	{
		var (list, item, _) = await Setup();
		list.CanDragItems = true;
		var starts = 0;
		list.DragItemsStarting += (s, e) => starts++;
		await WindowHelper.WaitForIdle();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var mouse = injector.GetMouse();

		// ListViewBaseItem::IsOutsideDragRectangle: more than SM_CXDRAG (4 px at 100%) x 2. Only Windows scales it with the DPI.
		var scale = OperatingSystem.IsWindows() ? list.XamlRoot!.RasterizationScale : 1.0;
		var from = Center(item);
		mouse.Press(from);
		await WindowHelper.WaitForIdle();
		try
		{
			mouse.MoveTo(new Point(from.X + Math.Round(distanceAt100 * scale), from.Y), 1);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(expectDrag ? 1 : 0, starts);

			// The item and the drag gesture must not both start a drag.
			mouse.MoveTo(new Point(from.X + 60, from.Y), 6);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, starts);
		}
		finally
		{
			mouse.Release();
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_Dragged_Over_Center_Zone_Enters_DragOver()
	{
		var (list, target, targetRecorder) = await Setup();
		list.AllowDrop = true;
		list.CanDragItems = true;
		// A plain item drag: during an Uno live reorder the dragged container sits under the pointer and skips the DragOver zones.
		target.AllowDrop = true;
		var dragged = (ListViewItem)list.ContainerFromIndex(2);
		await WindowHelper.WaitForIdle();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var mouse = injector.GetMouse();

		// The item is 60 px high: 20/60/20 zones put the DragOver band between 12 and 48 px.
		var targetTop = target.TransformToVisual(null).TransformPoint(default);
		var center = Center(target);
		var edge = new Point(center.X, targetTop.Y + 4);

		mouse.Press(Center(dragged));
		await WindowHelper.WaitForIdle();
		try
		{
			mouse.MoveTo(center, 16);
			await WindowHelper.WaitForIdle();
			// Moves made while the drag operation starts are not routed as drag events.
			await Task.Delay(100);
			mouse.MoveTo(new Point(center.X, center.Y + 1), 2);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("DragOver", LastState(targetRecorder, DragStates), string.Join(", ", targetRecorder.States));

			mouse.MoveTo(edge, 2);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("DraggingTarget", LastState(targetRecorder, DragStates), string.Join(", ", targetRecorder.States));

			mouse.MoveTo(center, 2);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("DragOver", LastState(targetRecorder, DragStates), string.Join(", ", targetRecorder.States));
		}
		finally
		{
			mouse.Release();
			await WindowHelper.WaitForIdle();
		}

		await UITestHelper.WaitFor(() => LastState(targetRecorder, DragStates) == "NotDragging", timeoutMS: 2000);
#if HAS_UNO
		Assert.IsFalse(list.IsDragOverItem(target), "The drop resets the dragged-over item.");
#endif
		mouse.MoveTo(new Point(center.X, center.Y + 1000));
		await WindowHelper.WaitForIdle();
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Touch_Holding_With_Reorder()
	{
#if HAS_UNO
		var (list, item, recorder) = await Setup();
		list.AllowDrop = true;
		list.CanDragItems = true;
		list.CanReorderItems = true;
		await WindowHelper.WaitForIdle();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var finger = injector.GetFinger();

		recorder.States.Clear();
		finger.Press(Center(item));
		try
		{
			await UITestHelper.WaitFor(() => list.GetIsHolding(), timeoutMS: 3000, message: "Touch holding must set the ListViewBase holding state.");
			Assert.AreEqual("Reordering", LastState(recorder, DragStates), string.Join(", ", recorder.States));
		}
		finally
		{
			finger.Release();
			await WindowHelper.WaitForIdle();
		}

		await UITestHelper.WaitFor(() => !list.GetIsHolding(), timeoutMS: 2000, message: "Releasing completes the holding gesture.");
		Assert.AreEqual("NotDragging", LastState(recorder, DragStates), string.Join(", ", recorder.States));
#else
		await Task.CompletedTask;
#endif
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Reordering_Over_Dragged_Item_Center_AutoPans()
	{
#if HAS_UNO
		var (list, _, _) = await Setup(itemsSource: Enumerable.Range(0, 20).Select(i => (object)$"Item {i}").ToArray());
		list.AllowDrop = true;
		list.CanDragItems = true;
		list.CanReorderItems = true;

		// The dragged container stays in its slot during a reorder, so it's only under the pointer in the
		// edge-scroll band when it starts there: this one is the last line of the viewport.
		var item = (ListViewItem)list.ContainerFromIndex(4);
		// Uno raises drag events only on elements that set AllowDrop themselves.
		item.AllowDrop = true;
		await WindowHelper.WaitForIdle();
		var itemDragOvers = 0;
		var swallowedByItem = 0;
		item.AddHandler(UIElement.DragOverEvent, new DragEventHandler((_, e) =>
		{
			var position = e.GetPosition(item);
			if (position.Y > 0 && position.Y < item.ActualHeight)
			{
				itemDragOvers++;
			}

			if (e.Handled || list.IsDragOverItem(item))
			{
				swallowedByItem++;
			}
		}), true);

		var scroller = list.FindFirstDescendant<ScrollViewer>() ?? throw new InvalidOperationException("No ScrollViewer");
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var mouse = injector.GetMouse();

		// 30 px above the bottom edge: inside the edge-scroll band, and the center of the dragged item.
		var listTop = list.TransformToVisual(null).TransformPoint(default);
		var center = Center(item);
		Assert.AreEqual(listTop.Y + list.ActualHeight - 30, center.Y, 1, "The dragged item must be in the edge-scroll band.");

		mouse.Press(center);
		await WindowHelper.WaitForIdle();
		try
		{
			// Only sideways: enough to start the drag while staying over the center of the dragged item.
			mouse.MoveTo(new Point(center.X + 20, center.Y), 4);
			await WindowHelper.WaitForIdle();
			mouse.MoveTo(new Point(center.X + 24, center.Y), 2);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(itemDragOvers > 0, "The dragged container must receive DragOver under the pointer for the test to be meaningful.");
			Assert.AreEqual(0, swallowedByItem, "The dragged container must not handle the reorder DragOver.");

			await UITestHelper.WaitFor(() => scroller.VerticalOffset > 0, timeoutMS: 3000, message: "Edge auto-pan must start while the pointer is over the dragged container.");
		}
		finally
		{
			mouse.Release();
			await WindowHelper.WaitForIdle();
		}
#else
		await Task.CompletedTask;
#endif
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_Container_DragStarting_Deferred_Cancel_Then_Drag_State_Cleared()
	{
		var (list, item, recorder) = await Setup();
		list.CanDragItems = true;
		var dragItemsStarting = false;
		list.DragItemsStarting += (_, _) => dragItemsStarting = true;
		var canceled = false;
		item.DragStarting += async (_, e) =>
		{
			var deferral = e.GetDeferral();
			await Task.Yield();
			e.Cancel = true;
			canceled = true;
			deferral.Complete();
		};
		await WindowHelper.WaitForIdle();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var mouse = injector.GetMouse();

		var from = Center(item);
		mouse.Press(from);
		await WindowHelper.WaitForIdle();
		try
		{
			mouse.MoveTo(new Point(from.X, from.Y + 150), 5);
			await UITestHelper.WaitFor(() => canceled, timeoutMS: 3000, message: "The container drag must start and be canceled.");
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(dragItemsStarting);
			Assert.AreEqual(0, item.TemplateSettings.DragItemsCount, "A canceled drag start resets the dragged items count.");
			Assert.AreEqual("NotDragging", LastState(recorder, DragStates), string.Join(", ", recorder.States));
		}
		finally
		{
			mouse.Release();
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_DragItemsStarting_Canceled_Then_Raised_Once()
	{
		var (list, item, recorder) = await Setup();
		list.CanDragItems = true;
		var starting = 0;
		list.DragItemsStarting += (_, e) =>
		{
			starting++;
			e.Cancel = true;
		};
		await WindowHelper.WaitForIdle();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var mouse = injector.GetMouse();

		var from = Center(item);
		mouse.Press(from);
		await WindowHelper.WaitForIdle();
		try
		{
			mouse.MoveTo(new Point(from.X, from.Y + 150), 5);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, starting, "A canceled drag must not start over for the same press.");
			Assert.AreEqual("NotDragging", LastState(recorder, DragStates), string.Join(", ", recorder.States));
		}
		finally
		{
			mouse.Release();
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_Container_DragStarting_Then_Raised_After_DragItemsStarting()
	{
		var (list, item, _) = await Setup();
		list.CanDragItems = true;
		List<string> events = new();
		list.DragItemsStarting += (_, e) =>
		{
			events.Add("DragItemsStarting");
			e.Cancel = true;
		};
		item.DragStarting += (_, _) => events.Add("DragStarting");
		await WindowHelper.WaitForIdle();

		// Re-enabling the drag prepares the containers again, after the app handler.
		list.CanDragItems = false;
		list.CanDragItems = true;
		await WindowHelper.WaitForIdle();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var mouse = injector.GetMouse();

		var from = Center(item);
		mouse.Press(from);
		await WindowHelper.WaitForIdle();
		try
		{
			mouse.MoveTo(new Point(from.X, from.Y + 150), 5);
			await UITestHelper.WaitFor(() => events.Count >= 2, timeoutMS: 3000, message: "The container drag must start.");

			Assert.AreEqual("DragItemsStarting", events[0], string.Join(", ", events));
		}
		finally
		{
			mouse.Release();
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Touch_Holding_Then_Drag_Canceled_Clears_Holding()
	{
#if HAS_UNO
		var (list, item, _) = await Setup();
		list.AllowDrop = true;
		list.CanDragItems = true;
		list.CanReorderItems = true;
		var dragStarting = false;
		list.DragItemsStarting += (_, e) =>
		{
			dragStarting = true;
			e.Cancel = true;
		};
		await WindowHelper.WaitForIdle();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Pointer injection not available");
		using var finger = injector.GetFinger();

		var from = Center(item);
		finger.Press(from);
		try
		{
			await UITestHelper.WaitFor(() => list.GetIsHolding(), timeoutMS: 3000, message: "Touch holding must set the ListViewBase holding state.");

			// Injected timestamps don't follow wall time: step past the touch drag hold delay explicitly.
			finger.MoveTo(new Point(from.X + 1, from.Y), 1, 400);
			finger.MoveTo(new Point(from.X + 60, from.Y), 8);
			await UITestHelper.WaitFor(() => dragStarting, timeoutMS: 3000, message: "The touch drag must raise DragItemsStarting.");
			await WindowHelper.WaitForIdle();

			Assert.IsFalse(list.GetIsHolding(), "A canceled drag clears the ListViewBase holding state.");
		}
		finally
		{
			finger.Release();
			await WindowHelper.WaitForIdle();
		}
#else
		await Task.CompletedTask;
#endif
	}
}
