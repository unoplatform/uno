#if HAS_UNO
#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Combinatorial.MSTest;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.DevTools.Input;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Windows.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.DataTransfer.DragDrop;
using Windows.ApplicationModel.DataTransfer.DragDrop.Core;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;

namespace Uno.UI.RuntimeTests.Tests.Microsoft_UI_Xaml;

// Which element a drag is offered to when something covers a drop target.
// WinUI offers a drag to the element its ordinary hit test finds and to that element's ancestors
// (DragDropProcessor::ProcessWinRtDragDrop, CDragDropState::RaiseDragEnterEvents/RaiseDragOverOrDropEvents).
[TestClass]
[RunsOnUIThread]
public class Given_DropTargetSearch
{
	public enum Front
	{
		None,
		DialogSmoke,
		DialogBox,
		Popup,
		LightDismissPopup,
		LightDismissPopupOutside,
		Flyout,
		FlyoutOutside,
		SiblingWithBackground,
		SiblingNotHitTestVisible,
		SiblingWithoutBackground,
	}

	public enum DragKind
	{
		InApp,
		External,
	}

	[TestMethod]
	[CombinatorialData]
	public async Task When_Element_In_Front_Of_Drop_Target(Front front, DragKind kind)
	{
		if (TestServices.WindowHelper.IsXamlIsland)
		{
			Assert.Inconclusive("Drag and drop doesn't work in Uno islands.");
		}

		using var scene = await Scene.Load(front);

		var result = kind is DragKind.InApp
			? await DragInApp(scene.Source, scene.DropPoint)
			: await DragExternal(scene.DropPoint);

		var reachesTarget = front is Front.None
			or Front.LightDismissPopupOutside
			or Front.FlyoutOutside
			or Front.SiblingNotHitTestVisible
			or Front.SiblingWithoutBackground;

		var log = $"target events: [{string.Join(", ", scene.Log)}], result: {result}";
		Assert.AreEqual(reachesTarget ? 1 : 0, scene.Log.Count(e => e == "Drop"), log);
		Assert.AreEqual(reachesTarget ? DataPackageOperation.Copy : DataPackageOperation.None, result, log);
		Assert.AreEqual(scene.Log.Count(e => e == "Enter"), scene.Log.Count(e => e is "Leave" or "Drop"), "Every DragEnter is closed by a DragLeave or a Drop. " + log);
	}

	private static async Task<DataPackageOperation> DragInApp(FrameworkElement source, Point to)
	{
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();

		DataPackageOperation? result = null;
		source.DragStarting += (_, e) =>
		{
			e.Data.SetText("dragged");
			e.Data.RequestedOperation = DataPackageOperation.Copy;
		};
		source.DropCompleted += (_, e) => result = e.DropResult;

		var from = source.GetAbsoluteCenter();
		mouse.MoveTo(from);
		await TestServices.WindowHelper.WaitForIdle();
		mouse.Press();
		await TestServices.WindowHelper.WaitForIdle();
		const int steps = 10;
		for (var i = 1; i <= steps; i++)
		{
			mouse.MoveTo(new Point(from.X + (to.X - from.X) * i / steps, from.Y + (to.Y - from.Y) * i / steps), 1);
			await TestServices.WindowHelper.WaitForIdle();
		}
		mouse.MoveTo(to, 1); // A last move on the same point, as the pointer keeps reporting while the button is held
		await TestServices.WindowHelper.WaitForIdle();
		mouse.Release();
		await TestServices.WindowHelper.WaitForIdle();

		await TestServices.WindowHelper.WaitFor(() => result is not null, message: "The drag didn't complete.");
		return result!.Value;
	}

	private static async Task<DataPackageOperation> DragExternal(Point at)
	{
		var drag = await ExternalDrag.Start(at);
		await drag.MoveTo(at);
		return await drag.Drop(at);
	}

	public enum Container
	{
		Dialog,
		Popup,
		Flyout,
	}

	[TestMethod]
	[CombinatorialData]
	public async Task When_Drop_Target_Inside_Dialog_Popup_Or_Flyout(Container container, DragKind kind)
	{
		var target = new Border { AllowDrop = true, Background = new SolidColorBrush(Colors.LightGray) };
		var page = new Grid { Width = 450, Height = 450, Children = { target } };
		var pageLog = Track(target);
		await UITestHelper.Load(page);
		var targetBounds = target.GetAbsoluteBounds();

		var (content, source, pad) = CreateFrontContent();
		pad.AllowDrop = true;
		var padLog = Track(pad);
		Action close;
		switch (container)
		{
			case Container.Dialog:
				var dialog = new ContentDialog { XamlRoot = target.XamlRoot, Content = content };
				close = dialog.Hide;
				_ = dialog.ShowAsync();
				break;
			case Container.Popup:
				var popup = new Popup { XamlRoot = target.XamlRoot, Child = content, HorizontalOffset = targetBounds.Left + 20, VerticalOffset = targetBounds.Top + 20, IsLightDismissEnabled = true };
				close = () => popup.IsOpen = false;
				popup.IsOpen = true;
				break;
			default:
				var flyout = new Flyout { Content = content };
				close = flyout.Hide;
				flyout.ShowAt(target, new FlyoutShowOptions { Position = new Point(20, 20) });
				break;
		}

		try
		{
			await TestServices.WindowHelper.WaitForLoaded(content);
			await TestServices.WindowHelper.WaitForIdle();

			var at = pad.GetAbsoluteCenter();
			var result = kind is DragKind.InApp ? await DragInApp(source, at) : await DragExternal(at);

			Assert.AreEqual(DataPackageOperation.Copy, result, $"pad: [{string.Join(", ", padLog)}]");
			Assert.AreEqual("Enter, Over, Drop", string.Join(", ", padLog));
			Assert.AreEqual(0, pageLog.Count(e => e == "Drop"), $"page: [{string.Join(", ", pageLog)}]");
		}
		finally
		{
			close();
			UITestHelper.CloseAllPopups();
		}
	}

	[TestMethod]
	public async Task When_Child_Without_AllowDrop_Covers_Point_Then_Ancestor_Target_Gets_Drag()
	{
		var child = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Orange) };
		var target = new Border { Width = 300, Height = 300, AllowDrop = true, Background = new SolidColorBrush(Colors.LightGray), Child = child };
		var log = Track(target);
		await UITestHelper.Load(target);

		var result = await DragExternal(child.GetAbsoluteCenter());

		Assert.AreEqual(DataPackageOperation.Copy, result);
		Assert.AreEqual("Enter, Over, Drop", string.Join(", ", log));
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Nested_Targets_Then_Innermost_First_And_Handled_Stops(bool innerHandles)
	{
		var events = new List<string>();
		var inner = new Border { Width = 100, Height = 100, AllowDrop = true, Background = new SolidColorBrush(Colors.Orange) };
		var outer = new Border { Width = 300, Height = 300, AllowDrop = true, Background = new SolidColorBrush(Colors.LightGray), Child = inner };
		inner.DragEnter += (_, e) => { events.Add("inner:Enter"); e.AcceptedOperation = DataPackageOperation.Copy; e.Handled = innerHandles; };
		inner.DragOver += (_, e) => { events.Add("inner:Over"); e.AcceptedOperation = DataPackageOperation.Copy; e.Handled = innerHandles; };
		inner.Drop += (_, e) => { events.Add("inner:Drop"); e.Handled = innerHandles; };
		outer.DragEnter += (_, e) => events.Add("outer:Enter");
		outer.DragOver += (_, e) => events.Add("outer:Over");
		outer.Drop += (_, e) => events.Add("outer:Drop");
		await UITestHelper.Load(outer);

		var at = inner.GetAbsoluteCenter();
		var drag = await ExternalDrag.Start(at);
		var result = await drag.Drop(at);

		Assert.AreEqual(DataPackageOperation.Copy, result);
		var log = string.Join(", ", events);
		var overs = events.Where(e => e.EndsWith(":Over", StringComparison.Ordinal)).ToList();
		Assert.IsTrue(overs.Count > 0, log);
		Assert.IsTrue(
			innerHandles
				? overs.All(e => e == "inner:Over")
				: overs.Count % 2 == 0 && overs.Select((e, i) => e == (i % 2 == 0 ? "inner:Over" : "outer:Over")).All(ok => ok),
			"DragOver goes to the inner target, then to the outer one unless handled. " + log);
		Assert.AreEqual(
			innerHandles ? "inner:Enter, inner:Drop" : "inner:Enter, outer:Enter, inner:Drop, outer:Drop",
			string.Join(", ", events.Where(e => !e.EndsWith(":Over", StringComparison.Ordinal))),
			log);
	}

	[TestMethod]
	public async Task When_Drag_Moves_Between_Targets_Then_Leave_And_Enter()
	{
		var first = new Border { Width = 150, Height = 150, AllowDrop = true, Background = new SolidColorBrush(Colors.LightGray) };
		var second = new Border { Width = 150, Height = 150, AllowDrop = true, Background = new SolidColorBrush(Colors.Orange) };
		var firstLog = Track(first);
		var secondLog = Track(second);
		await UITestHelper.Load(new StackPanel { Orientation = Orientation.Horizontal, Children = { first, second } });

		var drag = await ExternalDrag.Start(first.GetAbsoluteCenter());
		await drag.MoveTo(second.GetAbsoluteCenter());
		var result = await drag.Drop(second.GetAbsoluteCenter());

		Assert.AreEqual(DataPackageOperation.Copy, result);
		Assert.AreEqual("Enter, Over, Leave", string.Join(", ", firstLog));
		Assert.AreEqual("Enter, Over, Drop", string.Join(", ", secondLog));
	}

	[TestMethod]
	public async Task When_Drag_Moves_From_Target_To_Covering_Element_Then_Leave_And_None()
	{
		using var scene = await Scene.Load(Front.SiblingWithBackground);
		var onTarget = new Point(scene.Target.GetAbsoluteBounds().Right - 30, scene.Target.GetAbsoluteBounds().Top + 30);
		scene.Target.DragOver += (_, e) => e.DragUIOverride.Caption = "On target";

		var drag = await ExternalDrag.Start(onTarget);
		Assert.AreEqual(DataPackageOperation.Copy, await drag.MoveTo(onTarget));
		Assert.AreEqual("On target", GetDragView().Caption);

		Assert.AreEqual(DataPackageOperation.None, await drag.MoveTo(scene.DropPoint), $"target: [{string.Join(", ", scene.Log)}]");
		Assert.AreEqual("Enter, Over, Leave", string.Join(", ", scene.Log));
		Assert.IsTrue(string.IsNullOrEmpty(GetDragView().Caption), "The caption the target set is cleared once the drag leaves it.");

		Assert.AreEqual(DataPackageOperation.Copy, await drag.MoveTo(onTarget));
		Assert.AreEqual(DataPackageOperation.Copy, await drag.Drop(onTarget));
		Assert.AreEqual("Enter, Over, Leave, Enter, Over, Drop", string.Join(", ", scene.Log));
	}

	[TestMethod]
	public async Task When_Drag_Returns_To_Target_Then_Accepted_Operation_Starts_Afresh()
	{
		var target = new Border { AllowDrop = true, Background = new SolidColorBrush(Colors.LightGray) };
		var cover = new Border { Width = 150, Height = 150, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = new SolidColorBrush(Colors.Orange) };
		var enters = 0;
		target.DragEnter += (_, e) =>
		{
			if (++enters == 1)
			{
				e.AcceptedOperation = DataPackageOperation.Copy; // Accepts the first time only
			}
		};
		await UITestHelper.Load(new Grid { Width = 450, Height = 450, Children = { target, cover } });
		var bounds = target.GetAbsoluteBounds();
		var onTarget = new Point(bounds.Right - 30, bounds.Bottom - 30);

		var drag = await ExternalDrag.Start(onTarget);
		Assert.AreEqual(DataPackageOperation.Copy, await drag.MoveTo(onTarget));
		Assert.AreEqual(DataPackageOperation.None, await drag.MoveTo(cover.GetAbsoluteCenter()));

		Assert.AreEqual(DataPackageOperation.None, await drag.MoveTo(onTarget), "The operation accepted before the drag left the target doesn't carry over.");
		Assert.AreEqual(2, enters);
		Assert.AreEqual(DataPackageOperation.None, await drag.Drop(onTarget));
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_CommandBar_Open_Then_Drag_Reaches_Its_Ancestor_Target(bool overBar)
	{
		using var scene = await Scene.Load(Front.None);
		var bar = new CommandBar
		{
			IsSticky = false,
			VerticalAlignment = VerticalAlignment.Top,
			PrimaryCommands = { new AppBarButton { Label = "Primary", Icon = new SymbolIcon(Symbol.Accept) } },
			SecondaryCommands = { new AppBarButton { Label = "Secondary" } },
		};
		scene.Target.Child = bar;
		await TestServices.WindowHelper.WaitForLoaded(bar);
		bar.IsOpen = true;
		await TestServices.WindowHelper.WaitForIdle();
		Assert.IsTrue(VisualTreeHelper.GetOpenPopupsForXamlRoot(scene.Target.XamlRoot).Any(), "The open bar shows its overflow popup.");

		var barBounds = bar.GetAbsoluteBounds();
		var targetBounds = scene.Target.GetAbsoluteBounds();
		var at = overBar
			? new Point(barBounds.Left + 20, barBounds.Top + barBounds.Height / 2)
			: new Point(targetBounds.Left + 30, targetBounds.Bottom - 30);
		var result = await DragExternal(at);

		Assert.AreEqual(DataPackageOperation.Copy, result, $"target: [{string.Join(", ", scene.Log)}]");
		Assert.AreEqual("Enter, Over, Drop", string.Join(", ", scene.Log));
		Assert.IsTrue(bar.IsOpen, "The drag doesn't dismiss the bar.");
	}

	[TestMethod]
	public async Task When_ToolTip_Open_Over_Target_Then_Target_Gets_Drag()
	{
		using var scene = await Scene.Load(Front.None);
		var owner = new Border { Width = 40, Height = 40, Background = new SolidColorBrush(Colors.Orange) };
		scene.Target.Child = owner;
		var tip = new ToolTip { Content = "A tooltip over the drop target", Placement = PlacementMode.Bottom };
		ToolTipService.SetToolTip(owner, tip);
		await TestServices.WindowHelper.WaitForLoaded(owner);
		tip.IsOpen = true;
		await TestServices.WindowHelper.WaitForLoaded(tip);
		await TestServices.WindowHelper.WaitForIdle();

		var at = tip.GetAbsoluteCenter();
		Assert.IsTrue(scene.Target.GetAbsoluteBounds().Contains(at), $"The tooltip at {tip.GetAbsoluteBounds()} is over the target.");
		var result = await DragExternal(at);

		Assert.AreEqual(DataPackageOperation.Copy, result, $"target: [{string.Join(", ", scene.Log)}]");
		Assert.AreEqual("Enter, Over, Drop", string.Join(", ", scene.Log));
		tip.IsOpen = false;
	}

	[TestMethod]
	public async Task When_Popup_Opens_And_Closes_During_Drag_Then_Leave_And_Enter()
	{
		using var scene = await Scene.Load(Front.None);
		var at = scene.DropPoint;

		var drag = await ExternalDrag.Start(at);
		Assert.AreEqual("Enter, Over", string.Join(", ", scene.Log));

		var (content, _, pad) = CreateFrontContent();
		var popup = new Popup { XamlRoot = scene.Target.XamlRoot, Child = content, HorizontalOffset = at.X - 90, VerticalOffset = at.Y - 30 };
		popup.IsOpen = true;
		await TestServices.WindowHelper.WaitForLoaded(content);
		Assert.IsTrue(pad.GetAbsoluteBounds().Contains(at), "The popup covers the drag position.");

		Assert.AreEqual(DataPackageOperation.None, await drag.MoveTo(at));
		Assert.AreEqual("Enter, Over, Leave", string.Join(", ", scene.Log));

		popup.IsOpen = false;
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual(DataPackageOperation.Copy, await drag.MoveTo(at));
		Assert.AreEqual(DataPackageOperation.Copy, await drag.Drop(at));
		Assert.AreEqual("Enter, Over, Leave, Enter, Over, Drop", string.Join(", ", scene.Log));
	}

	[TestMethod]
	public async Task When_SplitView_Pane_Open_Then_Drag_Passes_Light_Dismiss_Layer()
	{
		var target = new Border { AllowDrop = true, Background = new SolidColorBrush(Colors.LightGray) };
		var log = Track(target);
		var (paneContent, _, _) = CreateFrontContent();
		var splitView = new SplitView
		{
			Width = 450,
			Height = 450,
			DisplayMode = SplitViewDisplayMode.Overlay,
			OpenPaneLength = 200,
			Pane = paneContent,
			Content = target,
		};
		await UITestHelper.Load(splitView);
		splitView.IsPaneOpen = true;
		await TestServices.WindowHelper.WaitForIdle();
		Assert.IsNotNull(splitView.FindFirstDescendant<FrameworkElement>("LightDismissLayer"), "The template has a light-dismiss layer.");

		var bounds = target.GetAbsoluteBounds();
		var at = new Point(bounds.Right - 50, bounds.Top + 100); // Right of the pane, over the light-dismiss layer
		var result = await DragExternal(at);

		Assert.AreEqual(DataPackageOperation.Copy, result, $"target: [{string.Join(", ", log)}]");
		Assert.AreEqual(1, log.Count(e => e == "Drop"));
	}

	private static DragView GetDragView()
		=> TestServices.WindowHelper.XamlRoot.VisualTree.RootElement.FindFirstDescendant<DragView>() ?? throw new InvalidOperationException("No drag visual");

	// Records the drag events of an element that accepts copies; repeated DragOver events are logged once.
	private static List<string> Track(UIElement element)
	{
		var log = new List<string>();
		element.DragEnter += (_, e) =>
		{
			log.Add("Enter");
			e.AcceptedOperation = DataPackageOperation.Copy;
		};
		element.DragOver += (_, e) =>
		{
			if (log.LastOrDefault() != "Over")
			{
				log.Add("Over");
			}
			e.AcceptedOperation = DataPackageOperation.Copy;
		};
		element.DragLeave += (_, _) => log.Add("Leave");
		element.Drop += (_, _) => log.Add("Drop");
		return log;
	}

	// A drag that comes from another app, reported as the host extensions (Win32, X11, macOS, WebAssembly) do.
	private sealed class ExternalDrag
	{
		private readonly CoreDragDropManager _manager;
		private DataPackageOperation? _result;

		private ExternalDrag(CoreDragDropManager manager) => _manager = manager;

		public static async Task<ExternalDrag> Start(Point at)
		{
			var drag = new ExternalDrag(XamlRoot.GetCoreDragDropManager(TestServices.WindowHelper.XamlRoot));
			var package = new DataPackage();
			package.SetText("dragged");
			var info = new CoreDragInfo(new ExternalSource(at), package.GetView(), DataPackageOperation.Copy | DataPackageOperation.Move);
			info.RegisterCompletedCallback(r => drag._result = r);

			drag._manager.DragStarted(info);
			drag._manager.ProcessMoved(new ExternalSource(at));
			await TestServices.WindowHelper.WaitForIdle();
			return drag;
		}

		/// <returns>The operation the app accepts at that point.</returns>
		public async Task<DataPackageOperation> MoveTo(Point at)
		{
			_manager.ProcessMoved(new ExternalSource(at));
			await TestServices.WindowHelper.WaitForIdle();
			var accepted = _manager.ProcessMoved(new ExternalSource(at)); // The events are raised async: this reads the result of the previous move
			await TestServices.WindowHelper.WaitForIdle();
			return accepted;
		}

		public async Task<DataPackageOperation> Drop(Point at)
		{
			_manager.ProcessDropped(new ExternalSource(at));
			await TestServices.WindowHelper.WaitFor(() => _result is not null, message: "The drag didn't complete.");
			return _result!.Value;
		}
	}

	internal sealed class Scene : IDisposable
	{
		private readonly List<Action> _cleanup = new();

		private Scene(Grid page, Border target, List<string> log)
		{
			Page = page;
			Target = target;
			Log = log;
		}

		public Grid Page { get; }

		public Border Target { get; }

		public FrameworkElement Source { get; private set; } = null!;

		public Point DropPoint { get; private set; }

		public List<string> Log { get; }

		public static async Task<Scene> Load(Front front)
		{
			var target = new Border { AllowDrop = true, Background = new SolidColorBrush(Colors.LightGray) };
			var page = new Grid { Width = 450, Height = 450, Children = { target } };
			var scene = new Scene(page, target, Track(target));
			// A drag source on the page, away from the overlays, for the cases where the page can be reached.
			var pageSource = CreateSource();
			pageSource.HorizontalAlignment = HorizontalAlignment.Right;
			pageSource.VerticalAlignment = VerticalAlignment.Bottom;
			pageSource.Margin = new Thickness(20);
			page.Children.Add(pageSource);
			scene.Source = pageSource;

			await UITestHelper.Load(page, p => p.IsLoaded && p.ActualWidth > 0);
			var targetBounds = target.GetAbsoluteBounds();
			var outside = new Point(targetBounds.Right - 30, targetBounds.Top + 30); // Over the target, away from the overlays at its left.

			switch (front)
			{
				case Front.None:
					scene.DropPoint = new Point(targetBounds.Left + 100, targetBounds.Top + 100);
					break;

				case Front.DialogSmoke:
				case Front.DialogBox:
					{
						var (content, source, pad) = CreateFrontContent();
						if (front is Front.DialogBox)
						{
							// Tall windows center the dialog below the target: make the box tall enough to reach it.
							content.MinHeight = 600;
						}

						var dialog = new ContentDialog { XamlRoot = target.XamlRoot, Content = content };
						scene._cleanup.Add(dialog.Hide);
						var opened = false;
						dialog.Opened += (_, _) => opened = true;
						_ = dialog.ShowAsync();
						await TestServices.WindowHelper.WaitFor(() => opened, message: "The dialog didn't open.");
						await TestServices.WindowHelper.WaitForIdle();

						scene.Source = source;
						var box = dialog.FindFirstDescendant<Border>("BackgroundElement") ?? throw new InvalidOperationException("No dialog box");
						var boxBounds = box.GetAbsoluteBounds();
						if (front is Front.DialogBox)
						{
							// The dialog is centered in the window, which the test area may not be: aim at the part of the box over the target.
							var overlap = boxBounds;
							overlap.Intersect(targetBounds);
							scene.DropPoint = new Point(overlap.X + overlap.Width / 2, overlap.Y + overlap.Height / 2);
						}
						else
						{
							scene.DropPoint = new[]
								{
									new Point(targetBounds.Left + 20, targetBounds.Top + 20),
									new Point(targetBounds.Right - 20, targetBounds.Bottom - 20),
								}
								.First(p => !boxBounds.Contains(p));
						}
						break;
					}

				case Front.Popup:
				case Front.LightDismissPopup:
				case Front.LightDismissPopupOutside:
					{
						var (content, source, pad) = CreateFrontContent();
						var popup = new Popup
						{
							XamlRoot = target.XamlRoot,
							Child = content,
							HorizontalOffset = targetBounds.Left + 20,
							VerticalOffset = targetBounds.Top + 20,
							IsLightDismissEnabled = front is not Front.Popup,
						};
						scene._cleanup.Add(() => popup.IsOpen = false);
						popup.IsOpen = true;
						await TestServices.WindowHelper.WaitForLoaded(content);
						await TestServices.WindowHelper.WaitForIdle();

						scene.Source = source;
						scene.DropPoint = front is Front.LightDismissPopupOutside ? outside : pad.GetAbsoluteCenter();
						break;
					}

				case Front.Flyout:
				case Front.FlyoutOutside:
					{
						var (content, source, pad) = CreateFrontContent();
						var flyout = new Flyout { Content = content };
						scene._cleanup.Add(flyout.Hide);
						flyout.ShowAt(target, new FlyoutShowOptions { Position = new Point(20, 20), Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
						await TestServices.WindowHelper.WaitForLoaded(content);
						await TestServices.WindowHelper.WaitForIdle();

						scene.Source = source;
						scene.DropPoint = front is Front.FlyoutOutside ? outside : pad.GetAbsoluteCenter();
						break;
					}

				case Front.SiblingWithBackground:
				case Front.SiblingNotHitTestVisible:
				case Front.SiblingWithoutBackground:
					{
						var sibling = new Border
						{
							Width = 150,
							Height = 150,
							Margin = new Thickness(20),
							HorizontalAlignment = HorizontalAlignment.Left,
							VerticalAlignment = VerticalAlignment.Top,
							Background = front is Front.SiblingWithoutBackground ? null : new SolidColorBrush(Colors.Orange),
							IsHitTestVisible = front is not Front.SiblingNotHitTestVisible,
						};
						page.Children.Insert(1, sibling);
						await TestServices.WindowHelper.WaitForIdle();
						scene.DropPoint = sibling.GetAbsoluteCenter();
						break;
					}
			}

			if (!targetBounds.Contains(scene.DropPoint))
			{
				Assert.Fail($"The drop point {scene.DropPoint} isn't over the target {targetBounds} (window {target.XamlRoot!.Size}).");
			}

			return scene;
		}

		public void Dispose()
		{
			foreach (var cleanup in _cleanup)
			{
				cleanup();
			}
			UITestHelper.CloseAllPopups();
		}
	}

	internal static Border CreateSource()
		=> new() { Width = 60, Height = 60, CanDrag = true, Background = new SolidColorBrush(Colors.Green) };

	// A drag source beside a pad: drags start on the source and end on the pad, without leaving the overlay.
	internal static (FrameworkElement content, Border source, Border pad) CreateFrontContent()
	{
		var source = CreateSource();
		var pad = new Border { Width = 120, Height = 60, Background = new SolidColorBrush(Colors.Orange) };
		var content = new StackPanel { Orientation = Orientation.Horizontal, Children = { source, pad } };
		return (content, source, pad);
	}

	private readonly struct ExternalSource(Point location) : IDragEventSource
	{
		private static long _nextFrameId;

		public long Id => 4243;

		public uint FrameId { get; } = (uint)Interlocked.Increment(ref _nextFrameId);

		public (Point location, DragDropModifiers modifier) GetState() => (location, DragDropModifiers.LeftButton);

		public Point GetPosition(object? relativeTo)
			=> relativeTo is UIElement element
				? element.TransformToVisual(null).Inverse.TransformPoint(location)
				: location;
	}
}
#endif
