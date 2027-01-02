#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Input.Preview.Injection;

using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public partial class Given_SemanticZoom
{
	private const int ViewChangeTimeout = 5000;

	private const string GroupHeaderTemplateXaml =
		"""
		<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
			<TextBlock Text="{Binding Key}" />
		</DataTemplate>
		""";

	private const string ZoomedOutItemTemplateXaml =
		"""
		<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
			<Border Width="60" Height="40">
				<TextBlock Text="{Binding Group.Key}" />
			</Border>
		</DataTemplate>
		""";

	[TestMethod]
	public async Task When_Created_DefaultValues()
	{
		var sut = new SemanticZoom { Width = 300, Height = 300 };

		Assert.IsTrue(sut.CanChangeViews);
		Assert.IsTrue(sut.IsZoomedInViewActive);
		Assert.IsNull(sut.ZoomedInView);
		Assert.IsNull(sut.ZoomedOutView);

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);

			// The IsZoomOutButtonEnabled DP defaults to true, but the default style turns it off,
			// along with zooming on the ScrollViewer template part.
			Assert.IsFalse(sut.IsZoomOutButtonEnabled);
			Assert.AreEqual(ZoomMode.Disabled, ScrollViewer.GetZoomMode(sut));
			Assert.IsFalse(sut.IsTabStop);

			Assert.IsNotNull(FindTemplatePart<ScrollViewer>(sut, "ScrollViewer"));
			Assert.IsNotNull(FindTemplatePart<Button>(sut, "ZoomOutButton"));
			Assert.IsNotNull(FindTemplatePart<FrameworkElement>(sut, "ZoomedInPresenter"));
			Assert.IsNotNull(FindTemplatePart<FrameworkElement>(sut, "ZoomedOutPresenter"));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public void When_LocationAndEventArgsCreated_DefaultsAndSetters()
	{
		var location = new SemanticZoomLocation();

		Assert.IsNull(location.Item);
		Assert.AreEqual(0d, location.Bounds.X);
		Assert.AreEqual(0d, location.Bounds.Y);
		Assert.AreEqual(-1d, location.Bounds.Width);
		Assert.AreEqual(-1d, location.Bounds.Height);

		location.Item = "item";
		location.Bounds = new Rect(1, 2, 3, 4);

		Assert.AreEqual("item", location.Item);
		Assert.AreEqual(new Rect(1, 2, 3, 4), location.Bounds);

		var args = new SemanticZoomViewChangedEventArgs();

		Assert.IsFalse(args.IsSourceZoomedInView);
		Assert.IsNull(args.SourceItem);
		Assert.IsNull(args.DestinationItem);

		var destination = new SemanticZoomLocation { Item = "destination" };
		args.IsSourceZoomedInView = true;
		args.SourceItem = location;
		args.DestinationItem = destination;

		Assert.IsTrue(args.IsSourceZoomedInView);
		Assert.AreSame(location, args.SourceItem);
		Assert.AreSame(destination, args.DestinationItem);
	}

	[TestMethod]
	public void When_ViewsAssigned_InformationPropertiesAreSetInOrder()
	{
		var calls = new List<string>();
		var zoomedInView = new TestSemanticZoomView("in", calls);
		var zoomedOutView = new TestSemanticZoomView("out", calls);
		var replacement = new TestSemanticZoomView("replacement", calls);
		var sut = new SemanticZoom();

		sut.ZoomedInView = zoomedInView;
		sut.ZoomedOutView = zoomedOutView;

		CollectionAssert.AreEqual(
			new[]
			{
				"in.SemanticZoomOwner=set",
				"in.IsZoomedInView=True",
				"in.IsActiveView=True",
				"out.SemanticZoomOwner=set",
				"out.IsZoomedInView=False",
				"out.IsActiveView=False",
			},
			calls);
		Assert.AreSame(sut, zoomedInView.SemanticZoomOwner);
		Assert.AreSame(sut, zoomedOutView.SemanticZoomOwner);

		calls.Clear();
		sut.ZoomedOutView = replacement;

		CollectionAssert.AreEqual(
			new[]
			{
				"out.SemanticZoomOwner=null",
				"out.IsActiveView=False",
				"out.IsZoomedInView=True",
				"replacement.SemanticZoomOwner=set",
				"replacement.IsZoomedInView=False",
				"replacement.IsActiveView=False",
			},
			calls);
		Assert.IsNull(zoomedOutView.SemanticZoomOwner);
		Assert.AreSame(sut, replacement.SemanticZoomOwner);

		calls.Clear();
		sut.ClearValue(SemanticZoom.ZoomedInViewProperty);

		CollectionAssert.AreEqual(
			new[]
			{
				"in.SemanticZoomOwner=null",
				"in.IsActiveView=False",
				"in.IsZoomedInView=True",
			},
			calls);
	}

	[TestMethod]
	public async Task When_ListViewBaseViews_RolesFollowActiveView()
	{
		var zoomedInView = new ListView { ItemsSource = new[] { "A1", "A2", "B1", "B2" } };
		var zoomedOutView = new GridView { ItemsSource = new[] { "A", "B" } };

		Assert.IsNull(zoomedInView.SemanticZoomOwner);
		Assert.IsNull(zoomedOutView.SemanticZoomOwner);

		var sut = new SemanticZoom
		{
			Width = 300,
			Height = 300,
			ZoomedInView = zoomedInView,
			ZoomedOutView = zoomedOutView,
		};
		var recorder = new ViewChangeRecorder(sut);

		Assert.AreSame(sut, zoomedInView.SemanticZoomOwner);
		Assert.AreSame(sut, zoomedOutView.SemanticZoomOwner);
		Assert.IsTrue(zoomedInView.IsZoomedInView);
		Assert.IsFalse(zoomedOutView.IsZoomedInView);
		Assert.IsTrue(zoomedInView.IsActiveView);
		Assert.IsFalse(zoomedOutView.IsActiveView);

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);

			sut.ToggleActiveView();
			await WindowHelper.WaitFor(() => recorder.Completed.Count == 1, ViewChangeTimeout);

			Assert.IsFalse(zoomedInView.IsActiveView);
			Assert.IsTrue(zoomedOutView.IsActiveView);
			Assert.IsTrue(zoomedInView.IsZoomedInView);
			Assert.IsFalse(zoomedOutView.IsZoomedInView);

			sut.ClearValue(SemanticZoom.ZoomedOutViewProperty);

			Assert.IsNull(zoomedOutView.SemanticZoomOwner);
			Assert.IsFalse(zoomedOutView.IsActiveView);
			Assert.IsTrue(zoomedOutView.IsZoomedInView);
			Assert.AreSame(sut, zoomedInView.SemanticZoomOwner);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_ActiveViewChanged_ViewChangeEventsAreRaised(bool useToggleActiveView)
	{
		var calls = new List<string>();
		var zoomedInView = new TestSemanticZoomView("in", calls);
		var zoomedOutView = new TestSemanticZoomView("out", calls);
		var sut = CreateSemanticZoom(zoomedInView, zoomedOutView);
		var events = new List<string>();
		var recorder = new ViewChangeRecorder(sut, events);

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);
			await WindowHelper.WaitForIdle();

			ChangeActiveView(zoomIn: false);
			await WindowHelper.WaitFor(() => recorder.Completed.Count == 1, ViewChangeTimeout);

			Assert.IsFalse(sut.IsZoomedInViewActive);
			Assert.IsFalse(zoomedInView.IsActiveView);
			Assert.IsTrue(zoomedOutView.IsActiveView);
			Assert.IsTrue(recorder.Started[0].IsSourceZoomedInView);
			Assert.IsTrue(recorder.Completed[0].IsSourceZoomedInView);

			ChangeActiveView(zoomIn: true);
			await WindowHelper.WaitFor(() => recorder.Completed.Count == 2, ViewChangeTimeout);

			Assert.IsTrue(sut.IsZoomedInViewActive);
			Assert.IsTrue(zoomedInView.IsActiveView);
			Assert.IsFalse(zoomedOutView.IsActiveView);
			Assert.IsFalse(recorder.Started[1].IsSourceZoomedInView);
			Assert.IsFalse(recorder.Completed[1].IsSourceZoomedInView);

			// Setting the current value again is not a view change.
			sut.IsZoomedInViewActive = true;
			await WindowHelper.WaitForIdle();

			CollectionAssert.AreEqual(
				new[] { "ViewChangeStarted", "ViewChangeCompleted", "ViewChangeStarted", "ViewChangeCompleted" },
				events);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}

		void ChangeActiveView(bool zoomIn)
		{
			if (useToggleActiveView)
			{
				sut.ToggleActiveView();
			}
			else
			{
				sut.IsZoomedInViewActive = zoomIn;
			}
		}
	}

	[TestMethod]
	public async Task When_ViewChanged_InformationMethodsAreCalledInOrder()
	{
		var calls = new List<string>();
		var zoomedInView = new TestSemanticZoomView("in", calls)
		{
			OnStartViewChangeFrom = (source, destination) =>
			{
				source.Item = "in source";
				destination.Item = "out default";
			},
		};
		var zoomedOutView = new TestSemanticZoomView("out", calls)
		{
			OnStartViewChangeFrom = (source, destination) =>
			{
				source.Item = "out source";
				destination.Item = "in default";
			},
		};
		var sut = CreateSemanticZoom(zoomedInView, zoomedOutView);

		// The destination picked by the source view can be replaced by a ViewChangeStarted handler.
		sut.ViewChangeStarted += (_, args) => args.DestinationItem!.Item = args.IsSourceZoomedInView ? "out mapped" : "in mapped";

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);
			await WindowHelper.WaitForIdle();

			// WinUI doesn't call CompleteViewChange for the first view change, so start with a round trip.
			sut.ToggleActiveView();
			await WindowHelper.WaitFor(() => calls.Contains("in.CompleteViewChangeFrom(in source)"), ViewChangeTimeout);
			await Task.Delay(1000); // Nothing signals the end of that animation.
			calls.Clear();
			sut.ToggleActiveView();
			await WindowHelper.WaitFor(() => calls.Contains("in.CompleteViewChange"), ViewChangeTimeout);
			await WindowHelper.WaitForIdle();

			var recorder = new ViewChangeRecorder(sut, calls);
			calls.Clear();

			sut.ToggleActiveView();
			await WindowHelper.WaitFor(() => calls.Contains("out.CompleteViewChange"), ViewChangeTimeout);

			CollectionAssert.AreEqual(
				new[]
				{
					"in.InitializeViewChange",
					"out.InitializeViewChange",
					"in.StartViewChangeFrom",
					"out.StartViewChangeTo(out default)",
					"ViewChangeStarted",
					"in.IsActiveView=False",
					"out.IsActiveView=True",
					"out.MakeVisible(out mapped)",
					"in.CompleteViewChangeFrom(in source)",
					"out.CompleteViewChangeTo(out mapped)",
					"ViewChangeCompleted",
					"in.CompleteViewChange",
					"out.CompleteViewChange",
				},
				calls,
				string.Join(", ", calls));

			AssertViewChange(recorder.Started[0], isSourceZoomedInView: true, "in source", "out mapped");
			AssertViewChange(recorder.Completed[0], isSourceZoomedInView: true, "in source", "out mapped");
			Assert.AreEqual("out mapped", zoomedOutView.LastMadeVisibleItem);

			calls.Clear();

			sut.ToggleActiveView();
			await WindowHelper.WaitFor(() => calls.Contains("in.CompleteViewChange"), ViewChangeTimeout);

			CollectionAssert.AreEqual(
				new[]
				{
					"out.InitializeViewChange",
					"in.InitializeViewChange",
					"out.StartViewChangeFrom",
					"in.StartViewChangeTo(in default)",
					"ViewChangeStarted",
					"out.IsActiveView=False",
					"in.IsActiveView=True",
					"in.MakeVisible(in mapped)",
					"out.CompleteViewChangeFrom(out source)",
					"in.CompleteViewChangeTo(in mapped)",
					"ViewChangeCompleted",
					"out.CompleteViewChange",
					"in.CompleteViewChange",
				},
				calls,
				string.Join(", ", calls));

			AssertViewChange(recorder.Started[1], isSourceZoomedInView: false, "out source", "in mapped");
			AssertViewChange(recorder.Completed[1], isSourceZoomedInView: false, "out source", "in mapped");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(1)]
	[DataRow(2)]
	public async Task When_ActiveViewChangedBeforeTemplateApplied_ChangeIsAppliedOnLoad(int toggleCount)
	{
		var calls = new List<string>();
		var zoomedInView = new TestSemanticZoomView("in", calls)
		{
			OnStartViewChangeFrom = (source, destination) =>
			{
				source.Item = "in source";
				destination.Item = "out default";
			},
		};
		var zoomedOutView = new TestSemanticZoomView("out", calls);
		var sut = CreateSemanticZoom(zoomedInView, zoomedOutView);
		sut.ViewChangeStarted += (_, args) => args.DestinationItem!.Item = "out mapped";
		var recorder = new ViewChangeRecorder(sut, calls);
		calls.Clear();

		for (var i = 0; i < toggleCount; i++)
		{
			sut.ToggleActiveView();
		}

		var expectZoomedIn = toggleCount % 2 == 0;

		// The view change is deferred until the template is applied.
		Assert.AreEqual(expectZoomedIn, sut.IsZoomedInViewActive);
		Assert.IsEmpty(calls, string.Join(", ", calls));

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(expectZoomedIn, sut.IsZoomedInViewActive);
			Assert.AreEqual(expectZoomedIn, zoomedInView.IsActiveView);
			Assert.AreEqual(!expectZoomedIn, zoomedOutView.IsActiveView);

			if (expectZoomedIn)
			{
				// The two pending changes cancel each other out.
				Assert.IsEmpty(calls, string.Join(", ", calls));
			}
			else
			{
				// Applied without the InitializeViewChange/CompleteViewChange pair, and completed synchronously.
				CollectionAssert.AreEqual(
					new[]
					{
						"in.StartViewChangeFrom",
						"out.StartViewChangeTo(out default)",
						"ViewChangeStarted",
						"in.IsActiveView=False",
						"out.IsActiveView=True",
						"out.MakeVisible(out mapped)",
						"in.CompleteViewChangeFrom(in source)",
						"out.CompleteViewChangeTo(out mapped)",
						"ViewChangeCompleted",
					},
					calls,
					string.Join(", ", calls));

				AssertViewChange(recorder.Completed.Single(), isSourceZoomedInView: true, "in source", "out mapped");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	public async Task When_CanChangeViewsIsFalse_ActiveViewDoesNotChange()
	{
		var calls = new List<string>();
		var zoomedInView = new TestSemanticZoomView("in", calls);
		var zoomedOutView = new TestSemanticZoomView("out", calls);
		var sut = CreateSemanticZoom(zoomedInView, zoomedOutView);
		var recorder = new ViewChangeRecorder(sut);

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);

			sut.CanChangeViews = false;

			// The automation Toggle, the zoom-out button and the keyboard are ignored.
			GetToggleProvider(sut).Toggle();

			var zoomOutButton = GetTemplatePart<Button>(sut, "ZoomOutButton");
			new ButtonAutomationPeer(zoomOutButton).Invoke();

			Assert.IsTrue(zoomedInView.Focus(FocusState.Keyboard));
			await SendKeysAsync(zoomedInView, ("ctrl", VirtualKey.Control, true), ("-", VirtualKey.Subtract, true), ("-", VirtualKey.Subtract, false), ("ctrl", VirtualKey.Control, false));

			await WindowHelper.WaitForIdle();
			AssertNoViewChange();

			// The API rejects the change.
			Assert.Throws<Exception>(() => sut.ToggleActiveView());
			AssertNoViewChange();

			Assert.Throws<Exception>(() => sut.IsZoomedInViewActive = false);
			await WindowHelper.WaitForIdle();
			Assert.IsEmpty(recorder.Started);
			Assert.IsTrue(zoomedInView.IsActiveView);
			Assert.IsFalse(zoomedOutView.IsActiveView);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}

		void AssertNoViewChange()
		{
			Assert.IsTrue(sut.IsZoomedInViewActive);
			Assert.IsEmpty(recorder.Started);
			Assert.IsEmpty(recorder.Completed);
			Assert.IsTrue(zoomedInView.IsActiveView);
			Assert.IsFalse(zoomedOutView.IsActiveView);
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_PointerMoved_ZoomOutButtonFollowsIsZoomOutButtonEnabled(bool isZoomOutButtonEnabled)
	{
		var calls = new List<string>();
		var sut = CreateSemanticZoom(new TestSemanticZoomView("in", calls), new TestSemanticZoomView("out", calls));
		sut.IsZoomOutButtonEnabled = isZoomOutButtonEnabled;
		var recorder = new ViewChangeRecorder(sut);

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);

			var zoomOutButton = GetTemplatePart<Button>(sut, "ZoomOutButton");
			await WindowHelper.WaitFor(() => !zoomOutButton.IsHitTestVisible, message: "The zoom-out button should start hidden.");

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			var center = sut.GetAbsoluteCenter();
			mouse.MoveTo(center);
			mouse.MoveTo(new Point(center.X + 5, center.Y + 5));

			if (isZoomOutButtonEnabled)
			{
				await WindowHelper.WaitFor(() => zoomOutButton.IsHitTestVisible, message: "The zoom-out button should be shown on mouse move.");

				mouse.Tap(zoomOutButton.GetAbsoluteCenter());
				await WindowHelper.WaitFor(() => recorder.Completed.Count == 1, ViewChangeTimeout);

				Assert.IsFalse(sut.IsZoomedInViewActive);
				await WindowHelper.WaitFor(() => !zoomOutButton.IsHitTestVisible, message: "The zoom-out button should be hidden after the view change.");
			}
			else
			{
				await WindowHelper.WaitForIdle();

				Assert.IsFalse(zoomOutButton.IsHitTestVisible);
				Assert.IsTrue(sut.IsZoomedInViewActive);
				Assert.IsEmpty(recorder.Started);
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_ToggleActiveView_GroupedViews_MapItemsAndGroups()
	{
		var (sut, zoomedInView, zoomedOutView, groups) = CreateGroupedSemanticZoom(groupCount: 4, itemsPerGroup: 3, height: 300);
		var recorder = new ViewChangeRecorder(sut);

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);

			// Without a gesture or a requesting header, the zoomed-in view starts from its first item.
			sut.ToggleActiveView();
			await WindowHelper.WaitFor(() => recorder.Completed.Count == 1, ViewChangeTimeout);

			var zoomOut = recorder.Started[0];
			Assert.IsTrue(zoomOut.IsSourceZoomedInView);
			Assert.AreEqual("A1", zoomOut.SourceItem);
			Assert.AreSame(groups[0], (zoomOut.DestinationItem as ICollectionViewGroup)?.Group);
			Assert.IsFalse(zoomedInView.IsActiveView);
			Assert.IsTrue(zoomedOutView.IsActiveView);

			// The focused group of the zoomed-out view becomes the source of the next change.
			Control? groupBContainer = null;
			await WindowHelper.WaitFor(() => (groupBContainer = zoomedOutView.ContainerFromIndex(1) as Control) is not null);
			Assert.IsTrue(groupBContainer!.Focus(FocusState.Programmatic));

			// GotFocus is raised asynchronously: let the GridView record its focused item before the view change reads it.
			await WindowHelper.WaitForIdle();

			sut.ToggleActiveView();
			await WindowHelper.WaitFor(() => recorder.Completed.Count == 2, ViewChangeTimeout);

			var zoomIn = recorder.Started[1];
			Assert.IsFalse(zoomIn.IsSourceZoomedInView);
			Assert.AreSame(groups[1], (zoomIn.SourceItem as ICollectionViewGroup)?.Group);
			Assert.AreSame(groups[1], zoomIn.DestinationItem);
			Assert.IsTrue(zoomedInView.IsActiveView);
			Assert.IsFalse(zoomedOutView.IsActiveView);

			// The SemanticZoom had focus, so the first item of the destination group gets it.
			await WindowHelper.WaitFor(() => zoomedInView.ContainerFromItem("B1") is FrameworkElement);
			var b1Container = zoomedInView.ContainerFromItem("B1");
			await WindowHelper.WaitFor(
				() => ReferenceEquals(b1Container, FocusManager.GetFocusedElement(WindowHelper.XamlRoot)),
				message: $"Focused element: {FocusManager.GetFocusedElement(WindowHelper.XamlRoot)}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_ViewToggled_ActiveViewFillsControl()
	{
		var sut = new SemanticZoom
		{
			Width = 300,
			Height = 300,
			ZoomedInView = new ListView { ItemsSource = Enumerable.Range(0, 50).ToList() },
			ZoomedOutView = new ListView { ItemsSource = Enumerable.Range(0, 5).ToList() },
		};
		var recorder = new ViewChangeRecorder(sut);

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);

			for (var i = 0; i < 2; i++)
			{
				sut.ToggleActiveView();
				await WindowHelper.WaitFor(() => recorder.Completed.Count == i + 1, ViewChangeTimeout);
				var view = (FrameworkElement)(sut.IsZoomedInViewActive ? sut.ZoomedInView : sut.ZoomedOutView);
				Rect Bounds() => view.TransformToVisual(sut).TransformBounds(new Rect(0, 0, view.ActualWidth, view.ActualHeight));
				await WindowHelper.WaitFor(
					() => Bounds() is var b && Math.Abs(b.X) <= 1 && Math.Abs(b.Y) <= 1 && Math.Abs(b.Width - 300) <= 1 && Math.Abs(b.Height - 300) <= 1,
					timeoutMS: 3000,
					message: $"Bounds of {(sut.IsZoomedInViewActive ? "zoomed-in" : "zoomed-out")} view: {Bounds()}");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(ListViewSelectionMode.Single)]
	[DataRow(ListViewSelectionMode.None)]
	public async Task When_ZoomedOutGroupClicked_ZoomsInScrolledToGroup(ListViewSelectionMode selectionMode)
	{
		var (sut, zoomedInView, zoomedOutView, groups) = CreateGroupedSemanticZoom(groupCount: 10, itemsPerGroup: 8, height: 300);
		zoomedOutView.SelectionMode = selectionMode;
		var recorder = new ViewChangeRecorder(sut);

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);

			sut.ToggleActiveView();
			await WindowHelper.WaitFor(() => recorder.Completed.Count == 1, ViewChangeTimeout);

			FrameworkElement? groupFContainer = null;
			await WindowHelper.WaitFor(() => (groupFContainer = zoomedOutView.ContainerFromIndex(5) as FrameworkElement) is not null);
			await WaitForStableBounds(groupFContainer!);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			mouse.Tap(groupFContainer!.GetAbsoluteCenter());

			await WindowHelper.WaitFor(() => recorder.Completed.Count == 2, ViewChangeTimeout);

			var zoomIn = recorder.Started[1];
			Assert.IsFalse(zoomIn.IsSourceZoomedInView);
			Assert.AreSame(groups[5], (zoomIn.SourceItem as ICollectionViewGroup)?.Group);
			Assert.AreSame(groups[5], zoomIn.DestinationItem);
			Assert.IsTrue(sut.IsZoomedInViewActive);
			Assert.IsTrue(zoomedInView.IsActiveView);

			FrameworkElement? f1Container = null;
			await WindowHelper.WaitFor(() => (f1Container = zoomedInView.ContainerFromItem("F1") as FrameworkElement) is not null);
			await WaitForStableBounds(f1Container!);

			var f1Top = f1Container!.TransformToVisual(zoomedInView).TransformPoint(new Point(0, 0)).Y;
			Assert.IsTrue(f1Top >= -0.5 && f1Top < zoomedInView.ActualHeight, $"F1 should be in the viewport (top: {f1Top}, viewport height: {zoomedInView.ActualHeight}).");

			if (zoomedInView.ContainerFromItem("A1") is FrameworkElement a1Container)
			{
				var a1Bottom = a1Container.TransformToVisual(zoomedInView).TransformPoint(new Point(0, a1Container.ActualHeight)).Y;
				Assert.IsTrue(a1Bottom <= 0.5, $"A1 should be scrolled out of view (bottom: {a1Bottom}).");
			}

			await WindowHelper.WaitFor(
				() => ReferenceEquals(f1Container, FocusManager.GetFocusedElement(WindowHelper.XamlRoot)),
				message: $"Focused element: {FocusManager.GetFocusedElement(WindowHelper.XamlRoot)}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	// Uno's ListView does not create group header containers yet: https://github.com/unoplatform/uno/issues/21019
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_GroupHeaderClicked_ZoomsOutToGroup()
	{
		var (sut, zoomedInView, _, groups) = CreateGroupedSemanticZoom(groupCount: 4, itemsPerGroup: 2, height: 400);
		var recorder = new ViewChangeRecorder(sut);

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);

			ListViewBaseHeaderItem? header = null;
			await WindowHelper.WaitFor(
				() => (header = FindDescendant<ListViewBaseHeaderItem>(zoomedInView, h => ReferenceEquals(h.Content, groups[1]) || ReferenceEquals(h.DataContext, groups[1]))) is not null,
				message: "The header of group B should be realized.");
			await WaitForStableBounds(header!);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			mouse.Tap(header!.GetAbsoluteCenter());

			await WindowHelper.WaitFor(() => recorder.Completed.Count == 1, ViewChangeTimeout);

			// The requesting header's group is the source, instead of the first group.
			var zoomOut = recorder.Started[0];
			Assert.IsTrue(zoomOut.IsSourceZoomedInView);
			Assert.AreEqual("B1", zoomOut.SourceItem);
			Assert.AreSame(groups[1], (zoomOut.DestinationItem as ICollectionViewGroup)?.Group);
			Assert.IsFalse(sut.IsZoomedInViewActive);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	public async Task When_CtrlMinusAndCtrlPlusPressed_ActiveViewChanges()
	{
		var calls = new List<string>();
		var zoomedInView = new TestSemanticZoomView("in", calls);
		var zoomedOutView = new TestSemanticZoomView("out", calls);
		var sut = CreateSemanticZoom(zoomedInView, zoomedOutView);
		var recorder = new ViewChangeRecorder(sut);

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);
			Assert.IsTrue(zoomedInView.Focus(FocusState.Keyboard));

			// Ctrl+plus only zooms in, so it does nothing in the zoomed-in view.
			await SendKeysAsync(zoomedInView, ("ctrl", VirtualKey.Control, true), ("+", VirtualKey.Add, true), ("+", VirtualKey.Add, false), ("ctrl", VirtualKey.Control, false));
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(sut.IsZoomedInViewActive);
			Assert.IsEmpty(recorder.Started);

			await SendKeysAsync(zoomedInView, ("ctrl", VirtualKey.Control, true), ("-", VirtualKey.Subtract, true), ("-", VirtualKey.Subtract, false), ("ctrl", VirtualKey.Control, false));
			await WindowHelper.WaitFor(() => recorder.Completed.Count == 1, ViewChangeTimeout);
			Assert.IsFalse(sut.IsZoomedInViewActive);
			Assert.IsTrue(recorder.Started[0].IsSourceZoomedInView);

			await WindowHelper.WaitFor(() => zoomedOutView.Focus(FocusState.Keyboard), ViewChangeTimeout);
			await SendKeysAsync(zoomedOutView, ("ctrl", VirtualKey.Control, true), ("+", VirtualKey.Add, true), ("+", VirtualKey.Add, false), ("ctrl", VirtualKey.Control, false));
			await WindowHelper.WaitFor(() => recorder.Completed.Count == 2, ViewChangeTimeout);
			Assert.IsTrue(sut.IsZoomedInViewActive);
			Assert.IsFalse(recorder.Started[1].IsSourceZoomedInView);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Injected Ctrl+wheel is not delivered reliably on WinAppSDK
	[PlatformSensitive]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_CtrlMouseWheel_ActiveViewChangesOnlyWithZoomModeEnabled(bool isZoomModeEnabled)
	{
		var calls = new List<string>();
		var zoomedInView = new TestSemanticZoomView("in", calls);
		var zoomedOutView = new TestSemanticZoomView("out", calls);
		var sut = CreateSemanticZoom(zoomedInView, zoomedOutView);
		if (isZoomModeEnabled)
		{
			// Mouse zooming is off unless zooming is enabled on the ScrollViewer template part.
			ScrollViewer.SetZoomMode(sut, ZoomMode.Enabled);
		}

		var recorder = new ViewChangeRecorder(sut);
		var wheelEvents = 0;
		sut.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, _) => wheelEvents++), handledEventsToo: true);

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);
			Assert.IsTrue(zoomedInView.Focus(FocusState.Keyboard));

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			mouse.MoveTo(zoomedInView.GetAbsoluteCenter());

			await SendKeysAsync(zoomedInView, ("ctrl", VirtualKey.Control, true));
			try
			{
				mouse.WheelDown();

				if (isZoomModeEnabled)
				{
					await WindowHelper.WaitFor(() => recorder.Completed.Count == 1, ViewChangeTimeout);
					Assert.IsFalse(sut.IsZoomedInViewActive);
					Assert.IsTrue(recorder.Started[0].IsSourceZoomedInView);

					mouse.WheelUp();
					await WindowHelper.WaitFor(() => recorder.Completed.Count == 2, ViewChangeTimeout);
					Assert.IsTrue(sut.IsZoomedInViewActive);
					Assert.IsFalse(recorder.Started[1].IsSourceZoomedInView);
				}
				else
				{
					await WindowHelper.WaitFor(() => wheelEvents > 0);
					await WindowHelper.WaitForIdle();

					Assert.IsTrue(sut.IsZoomedInViewActive);
					Assert.IsEmpty(recorder.Started);
				}
			}
			finally
			{
				await SendKeysAsync(zoomedInView, ("ctrl", VirtualKey.Control, false));
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	public async Task When_AutomationPeer_TogglePatternSwitchesActiveView()
	{
		var zoomedInView = new ListView { ItemsSource = new[] { "in 1", "in 2" } };
		var zoomedOutView = new GridView { ItemsSource = new[] { "out 1", "out 2" } };
		AutomationProperties.SetName(zoomedInView, "Zoomed in");
		AutomationProperties.SetName(zoomedOutView, "Zoomed out");
		var sut = new SemanticZoom
		{
			Width = 300,
			Height = 300,
			ZoomedInView = zoomedInView,
			ZoomedOutView = zoomedOutView,
		};
		var recorder = new ViewChangeRecorder(sut);

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			Assert.IsInstanceOfType(peer, typeof(SemanticZoomAutomationPeer));
			Assert.AreEqual("SemanticZoom", peer.GetClassName());
			Assert.AreEqual(AutomationControlType.SemanticZoom, peer.GetAutomationControlType());

			var toggleProvider = GetToggleProvider(sut);
			Assert.AreEqual(ToggleState.On, toggleProvider.ToggleState);

			// Only the active view is exposed as a child.
			await WindowHelper.WaitFor(() => HasChild("Zoomed in") && !HasChild("Zoomed out"), message: "Children should be those of the zoomed-in view.");

			toggleProvider.Toggle();
			await WindowHelper.WaitFor(() => recorder.Completed.Count == 1, ViewChangeTimeout);

			Assert.IsFalse(sut.IsZoomedInViewActive);
			Assert.AreEqual(ToggleState.Off, toggleProvider.ToggleState);
			await WindowHelper.WaitFor(() => HasChild("Zoomed out") && !HasChild("Zoomed in"), message: "Children should be those of the zoomed-out view.");

			toggleProvider.Toggle();
			await WindowHelper.WaitFor(() => recorder.Completed.Count == 2, ViewChangeTimeout);

			Assert.IsTrue(sut.IsZoomedInViewActive);
			Assert.AreEqual(ToggleState.On, toggleProvider.ToggleState);

			sut.IsEnabled = false;
			Assert.Throws<Exception>(() => toggleProvider.Toggle());
			Assert.IsTrue(sut.IsZoomedInViewActive);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}

		bool HasChild(string name)
			=> FrameworkElementAutomationPeer.CreatePeerForElement(sut).GetChildren()?.Any(child => child.GetName() == name) == true;
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[PlatformSensitive]
	public async Task When_ToggleActiveView_RaisesToggleStatePropertyChanged()
	{
#if HAS_UNO
		var calls = new List<string>();
		var sut = CreateSemanticZoom(new TestSemanticZoomView("in", calls), new TestSemanticZoomView("out", calls));
		var recorder = new ViewChangeRecorder(sut);
		var listener = new CapturingAutomationListener();

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			AutomationPeer.TestAutomationPeerListener = listener;

			sut.ToggleActiveView();
			await WindowHelper.WaitFor(() => recorder.Completed.Count == 1, ViewChangeTimeout);

			var change = listener.PropertyChanges.Single(c => c.Property == TogglePatternIdentifiers.ToggleStateProperty);
			Assert.AreSame(peer, change.Peer);

			// SemanticZoom::ToggleActiveViewImpl passes the inverse of the new IsZoomedInViewActive to
			// SemanticZoomAutomationPeer::RaiseToggleStatePropertyChangedEvent.
			Assert.AreEqual(ToggleState.Off, change.OldValue);
			Assert.AreEqual(ToggleState.On, change.NewValue);
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = null;
			WindowHelper.WindowContent = null;
		}
#endif
	}

	[TestMethod]
	public async Task When_UnloadedAndReloaded_SingleViewChangePerToggle()
	{
		var calls = new List<string>();
		var sut = CreateSemanticZoom(new TestSemanticZoomView("in", calls), new TestSemanticZoomView("out", calls));
		var recorder = new ViewChangeRecorder(sut);

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitFor(() => !sut.IsLoaded);
			await UITestHelper.Load(sut, x => x.IsLoaded);

			sut.ToggleActiveView();
			await WindowHelper.WaitFor(() => recorder.Completed.Count == 1, ViewChangeTimeout);
			await WindowHelper.WaitForIdle();

			Assert.HasCount(1, recorder.Started);
			Assert.HasCount(1, recorder.Completed);
			Assert.IsFalse(sut.IsZoomedInViewActive);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Retemplated_SingleViewChangePerToggle()
	{
		var calls = new List<string>();
		var sut = CreateSemanticZoom(new TestSemanticZoomView("in", calls), new TestSemanticZoomView("out", calls));
		var recorder = new ViewChangeRecorder(sut);

		try
		{
			await UITestHelper.Load(sut, x => x.IsLoaded);
			var template = sut.Template;
			Assert.IsNotNull(template);

			sut.Template = null;
			sut.Template = template;
			sut.ApplyTemplate();
			await WindowHelper.WaitForIdle();

			var zoomOutButton = GetTemplatePart<Button>(sut, "ZoomOutButton");
			new ButtonAutomationPeer(zoomOutButton).Invoke();

			await WindowHelper.WaitFor(() => recorder.Completed.Count == 1, ViewChangeTimeout);
			await WindowHelper.WaitForIdle();

			Assert.HasCount(1, recorder.Started);
			Assert.HasCount(1, recorder.Completed);
			Assert.IsFalse(sut.IsZoomedInViewActive);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static SemanticZoom CreateSemanticZoom(TestSemanticZoomView zoomedInView, TestSemanticZoomView zoomedOutView)
		=> new()
		{
			Width = 300,
			Height = 300,
			ZoomedInView = zoomedInView,
			ZoomedOutView = zoomedOutView,
		};

	private static GroupedSemanticZoom CreateGroupedSemanticZoom(int groupCount, int itemsPerGroup, double height)
	{
		var groups = Enumerable.Range(0, groupCount)
			.Select(groupIndex =>
			{
				var key = ((char)('A' + groupIndex)).ToString();
				return new SemanticZoomTestGroup(key, Enumerable.Range(1, itemsPerGroup).Select(itemIndex => key + itemIndex));
			})
			.ToList();

		var source = new CollectionViewSource
		{
			IsSourceGrouped = true,
			Source = groups,
		};

		var zoomedInView = new ListView { ItemsSource = source.View };
		zoomedInView.GroupStyle.Add(new GroupStyle { HeaderTemplate = (DataTemplate)XamlReader.Load(GroupHeaderTemplateXaml) });

		var zoomedOutView = new GridView
		{
			ItemsSource = source.View.CollectionGroups,
			ItemTemplate = (DataTemplate)XamlReader.Load(ZoomedOutItemTemplateXaml),
		};

		var semanticZoom = new SemanticZoom
		{
			Width = 300,
			Height = height,
			ZoomedInView = zoomedInView,
			ZoomedOutView = zoomedOutView,
		};

		return new(semanticZoom, zoomedInView, zoomedOutView, groups);
	}

	private static void AssertViewChange(ViewChange change, bool isSourceZoomedInView, object sourceItem, object destinationItem)
	{
		Assert.AreEqual(isSourceZoomedInView, change.IsSourceZoomedInView);
		Assert.AreEqual(sourceItem, change.SourceItem);
		Assert.AreEqual(destinationItem, change.DestinationItem);
	}

	private static async Task WaitForStableBounds(FrameworkElement element)
	{
		var previous = element.GetAbsoluteBounds();
		var stableCount = 0;
		await WindowHelper.WaitFor(
			() =>
			{
				var current = element.GetAbsoluteBounds();
				stableCount = current == previous ? stableCount + 1 : 0;
				previous = current;
				return stableCount >= 3;
			},
			ViewChangeTimeout,
			message: "The element should stop moving.");
	}

	/// <summary>
	/// Sends key presses to the focused element. On WinAppSDK this injects real input, so <paramref name="target"/> must have focus.
	/// </summary>
	private static async Task SendKeysAsync(Control target, params (string Name, VirtualKey Key, bool IsDown)[] keys)
	{
#if WINAPPSDK
		Assert.AreNotEqual(FocusState.Unfocused, target.FocusState, "Injected keys go to the focused element.");

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		injector.InjectKeyboardInput(keys
			.Select(key => new InjectedInputKeyboardInfo
			{
				VirtualKey = (ushort)key.Key,
				KeyOptions = key.IsDown ? InjectedInputKeyOptions.None : InjectedInputKeyOptions.KeyUp,
			})
			.ToArray());
		await WindowHelper.WaitForIdle();
#else
		await KeyboardHelper.PressKeySequence(
			string.Join("#", keys.Select(key => (key.IsDown ? "$d$_" : "$u$_") + key.Name)),
			target);
#endif
	}

	private static IToggleProvider GetToggleProvider(SemanticZoom semanticZoom)
		=> FrameworkElementAutomationPeer.CreatePeerForElement(semanticZoom).GetPattern(PatternInterface.Toggle) as IToggleProvider
			?? throw new AssertFailedException("The SemanticZoom automation peer should provide the Toggle pattern.");

	private static T GetTemplatePart<T>(SemanticZoom semanticZoom, string name)
		where T : FrameworkElement
		=> FindTemplatePart<T>(semanticZoom, name) ?? throw new AssertFailedException($"Template part '{name}' ({typeof(T).Name}) was not found.");

	private static T? FindTemplatePart<T>(SemanticZoom semanticZoom, string name)
		where T : FrameworkElement
		=> FindDescendant<T>(semanticZoom, element => element.Name == name);

	private static T? FindDescendant<T>(DependencyObject root, Func<T, bool> predicate)
		where T : DependencyObject
	{
		var childCount = VisualTreeHelper.GetChildrenCount(root);
		for (var index = 0; index < childCount; index++)
		{
			var child = VisualTreeHelper.GetChild(root, index);
			if (child is T match && predicate(match))
			{
				return match;
			}

			if (FindDescendant(child, predicate) is { } descendant)
			{
				return descendant;
			}
		}

		return null;
	}

	public sealed class SemanticZoomTestGroup : List<string>
	{
		public SemanticZoomTestGroup(string key, IEnumerable<string> items)
			: base(items)
		{
			Key = key;
		}

		public string Key { get; }
	}

	private sealed record GroupedSemanticZoom(SemanticZoom SemanticZoom, ListView ZoomedInView, GridView ZoomedOutView, IReadOnlyList<SemanticZoomTestGroup> Groups);

	private sealed record ViewChange(bool IsSourceZoomedInView, object? SourceItem, object? DestinationItem);

	/// <summary>
	/// Snapshots the arguments of both events when they are raised, and optionally logs them in a shared call list.
	/// </summary>
	private sealed class ViewChangeRecorder
	{
		public ViewChangeRecorder(SemanticZoom semanticZoom, List<string>? calls = null)
		{
			semanticZoom.ViewChangeStarted += (_, args) =>
			{
				calls?.Add("ViewChangeStarted");
				Started.Add(Snapshot(args));
			};
			semanticZoom.ViewChangeCompleted += (_, args) =>
			{
				calls?.Add("ViewChangeCompleted");
				Completed.Add(Snapshot(args));
			};
		}

		public List<ViewChange> Started { get; } = new();

		public List<ViewChange> Completed { get; } = new();

		private static ViewChange Snapshot(SemanticZoomViewChangedEventArgs args)
			=> new(args.IsSourceZoomedInView, args.SourceItem?.Item, args.DestinationItem?.Item);
	}

	/// <summary>
	/// A view that is not a ListViewBase: logs every ISemanticZoomInformation call the SemanticZoom makes.
	/// </summary>
	private sealed partial class TestSemanticZoomView : ContentControl, ISemanticZoomInformation
	{
		private readonly string _name;
		private readonly List<string> _calls;
		private bool _isActiveView;
		private bool _isZoomedInView;
		private SemanticZoom? _semanticZoomOwner;

		public TestSemanticZoomView(string name, List<string> calls)
		{
			_name = name;
			_calls = calls;
			Width = 200;
			Height = 200;
			IsTabStop = true;
			Content = name;
		}

		public Action<SemanticZoomLocation, SemanticZoomLocation>? OnStartViewChangeFrom { get; set; }

		public object? LastMadeVisibleItem { get; private set; }

		public bool IsActiveView
		{
			get => _isActiveView;
			set
			{
				_calls.Add($"{_name}.IsActiveView={value}");
				_isActiveView = value;
			}
		}

		public bool IsZoomedInView
		{
			get => _isZoomedInView;
			set
			{
				_calls.Add($"{_name}.IsZoomedInView={value}");
				_isZoomedInView = value;
			}
		}

		public SemanticZoom? SemanticZoomOwner
		{
			get => _semanticZoomOwner;
			set
			{
				_calls.Add($"{_name}.SemanticZoomOwner={(value is null ? "null" : "set")}");
				_semanticZoomOwner = value;
			}
		}

		public void InitializeViewChange() => _calls.Add($"{_name}.InitializeViewChange");

		public void CompleteViewChange() => _calls.Add($"{_name}.CompleteViewChange");

		public void MakeVisible(SemanticZoomLocation item)
		{
			_calls.Add($"{_name}.MakeVisible({item.Item})");
			LastMadeVisibleItem = item.Item;
		}

		public void StartViewChangeFrom(SemanticZoomLocation source, SemanticZoomLocation destination)
		{
			_calls.Add($"{_name}.StartViewChangeFrom");
			OnStartViewChangeFrom?.Invoke(source, destination);
		}

		public void StartViewChangeTo(SemanticZoomLocation source, SemanticZoomLocation destination)
			=> _calls.Add($"{_name}.StartViewChangeTo({destination.Item})");

		public void CompleteViewChangeFrom(SemanticZoomLocation source, SemanticZoomLocation destination)
			=> _calls.Add($"{_name}.CompleteViewChangeFrom({source.Item})");

		public void CompleteViewChangeTo(SemanticZoomLocation source, SemanticZoomLocation destination)
			=> _calls.Add($"{_name}.CompleteViewChangeTo({destination.Item})");
	}

#if HAS_UNO
	private sealed class CapturingAutomationListener : IAutomationPeerListener
	{
		public List<(AutomationPeer Peer, AutomationProperty Property, object OldValue, object NewValue)> PropertyChanges { get; } = new();

		public bool ListenerExistsHelper(AutomationEvents eventId) => true;

		public void NotifyPropertyChangedEvent(AutomationPeer peer, AutomationProperty automationProperty, object oldValue, object newValue)
			=> PropertyChanges.Add((peer, automationProperty, oldValue, newValue));

		public void NotifyAutomationEvent(AutomationPeer peer, AutomationEvents eventId)
		{
		}

		public void NotifyStructureChangedEvent(AutomationPeer peer, AutomationStructureChangeType structureChangeType, AutomationPeer? child)
		{
		}

		public void NotifyInvalidatePeer(AutomationPeer peer)
		{
		}

		public void NotifyNotificationEvent(AutomationPeer peer, AutomationNotificationKind notificationKind, AutomationNotificationProcessing notificationProcessing, string displayString, string activityId)
		{
		}

		public void NotifyTextEditTextChangedEvent(AutomationPeer peer, AutomationTextEditChangeType changeType, IReadOnlyList<string> changedData)
		{
		}

		public void OnAutomationEvent(AutomationPeer peer, AutomationEvents eventId)
		{
		}
	}
#endif
}
