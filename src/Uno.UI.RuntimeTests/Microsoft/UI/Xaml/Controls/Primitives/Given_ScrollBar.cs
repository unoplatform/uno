using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.Xaml.Controls.Primitives;
using Windows.Foundation;
using Microsoft.UI;
using Windows.UI;
using Windows.UI.Input.Preview.Injection;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls_Primitives
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_ScrollBar
	{
		[TestMethod]
		public void When_Value_Changed()
		{
			var sb = new ScrollBar() { Maximum = 30 };
			var timesCalled = 0;
			var newValue = double.NaN;
			sb.ValueChanged += (o, e) =>
			{
				timesCalled++;
				newValue = e.NewValue;
			};

			sb.Value = 22;

			Assert.AreEqual(1, timesCalled);
			Assert.AreEqual(22, newValue);
		}

		[TestMethod]
		[DataRow(Orientation.Vertical)]
		[DataRow(Orientation.Horizontal)]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Touch_Drags_Thumb_Then_Value_Changes(Orientation orientation)
		{
			var isVertical = orientation == Orientation.Vertical;
			var SUT = new ScrollBar
			{
				Orientation = orientation,
				Minimum = 0,
				Maximum = 100,
				ViewportSize = 100,
				Width = isVertical ? 24 : 200,
				Height = isVertical ? 200 : 24,
			};

			SUT.SetIsTouchThumbDragEnabled(true);

			var scrollEvents = new List<ScrollEventType>();
			SUT.Scroll += (_, e) => scrollEvents.Add(e.ScrollEventType);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger();

			try
			{
				await UITestHelper.Load(SUT);

				var thumb = FindTemplateChild<Thumb>(SUT, isVertical ? "VerticalThumb" : "HorizontalThumb");
				Assert.IsNotNull(thumb, "The thumb should be part of the ScrollBar template.");

				var bounds = thumb.GetAbsoluteBounds();
				Assert.IsTrue(bounds is { Width: > 0, Height: > 0 }, $"The thumb should be laid out and visible, but its bounds were {bounds}.");

				finger.Press(Center(bounds));
				finger.MoveBy(isVertical ? 0 : 50, isVertical ? 50 : 0, steps: 50);
				finger.Release();
				await TestServices.WindowHelper.WaitForIdle();

				Assert.IsTrue(SUT.Value > 0, $"A finger drag on the thumb should change the Value, but it stayed at {SUT.Value}.");
				CollectionAssert.Contains(scrollEvents, ScrollEventType.ThumbTrack, "A touch thumb drag should raise ScrollEventType.ThumbTrack.");
				CollectionAssert.Contains(scrollEvents, ScrollEventType.EndScroll, "Releasing a touch thumb drag should raise ScrollEventType.EndScroll.");
			}
			finally
			{
				finger.Release();
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Touch_Drags_Thumb_Without_OptIn_Then_Value_Is_Unchanged()
		{
			// WinUI has the ScrollBar parts ignore touch on purpose, so the default must stay that way.
			var SUT = new ScrollBar
			{
				Orientation = Orientation.Vertical,
				Minimum = 0,
				Maximum = 100,
				ViewportSize = 100,
				IndicatorMode = ScrollingIndicatorMode.MouseIndicator,
				Width = 24,
				Height = 200,
			};

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger();

			try
			{
				await UITestHelper.Load(SUT);

				var thumb = FindTemplateChild<Thumb>(SUT, "VerticalThumb");
				Assert.IsNotNull(thumb, "The vertical thumb should be part of the ScrollBar template.");

				finger.Press(Center(thumb.GetAbsoluteBounds()));
				finger.MoveBy(0, 50, steps: 50);
				finger.Release();
				await TestServices.WindowHelper.WaitForIdle();

				Assert.AreEqual(0, SUT.Value, "Without opting in, a touch drag on the thumb must not move the ScrollBar.");
			}
			finally
			{
				finger.Release();
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Touch_Drags_Standalone_Thumb_Then_Value_Changes()
		{
			// A ScrollBar not hosted by a ScrollViewer -- the shape DataGrid uses -- has nothing to
			// raise its indicator, so the extension has to hold it interactive on its own.
			var SUT = new ScrollBar
			{
				Orientation = Orientation.Vertical,
				Minimum = 0,
				Maximum = 100,
				ViewportSize = 100,
				Width = 24,
				Height = 200,
			};

			SUT.SetIsTouchThumbDragEnabled(true);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger();

			try
			{
				await UITestHelper.Load(SUT);

				var thumb = FindTemplateChild<Thumb>(SUT, "VerticalThumb");
				Assert.IsNotNull(thumb, "The vertical thumb should be part of the ScrollBar template.");

				var bounds = thumb.GetAbsoluteBounds();
				finger.Press(Center(bounds));
				finger.MoveBy(0, 50, steps: 50);
				finger.Release();
				await TestServices.WindowHelper.WaitForIdle();

				Assert.IsTrue(SUT.Value > 0, $"A finger drag should change the Value of a standalone ScrollBar (IndicatorMode={SUT.IndicatorMode}), but it stayed at {SUT.Value}.");
			}
			finally
			{
				finger.Release();
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		// Auto is not just a variation: the template defers the bars (x:Load="False") and only realizes them
		// once an axis overflows, so the opt-in has to hold for a bar which appears after everything else.
		[DataRow(ScrollBarVisibility.Visible)]
		[DataRow(ScrollBarVisibility.Auto)]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Touch_Drags_ScrollViewer_Thumb_Then_Scrolls(ScrollBarVisibility verticalScrollBarVisibility)
		{
			var SUT = CreateScrollViewer(verticalScrollBarVisibility);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger();

			try
			{
				await UITestHelper.Load(SUT);

				var scrollBar = FindTemplateChild<ScrollBar>(SUT, "VerticalScrollBar");
				Assert.IsNotNull(scrollBar, "The ScrollViewer template should contain a VerticalScrollBar.");

				scrollBar.SetIsTouchThumbDragEnabled(true);
				await TestServices.WindowHelper.WaitForIdle();

				var thumb = FindTemplateChild<Thumb>(scrollBar, "VerticalThumb");
				Assert.IsNotNull(thumb, "The vertical thumb should be part of the ScrollBar template.");

				var bounds = thumb.GetAbsoluteBounds();
				Assert.IsTrue(bounds is { Width: > 0, Height: > 0 }, $"The thumb should be laid out and hit-testable, but its bounds were {bounds}.");

				finger.Press(Center(bounds));
				finger.MoveBy(0, 60, steps: 50);
				finger.Release();
				await TestServices.WindowHelper.WaitForIdle();

				Assert.IsTrue(
					SUT.VerticalOffset > 0,
					$"A finger drag on the scrollbar thumb should scroll the ScrollViewer, but VerticalOffset stayed at {SUT.VerticalOffset} "
					+ $"(IndicatorMode={scrollBar.IndicatorMode}, thumb bounds={bounds}).");
			}
			finally
			{
				finger.Release();
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		// Auto is not just a variation: the template defers the bars (x:Load="False") and only realizes them
		// once an axis overflows, so the opt-in has to hold for a bar which appears after everything else.
		[DataRow(ScrollBarVisibility.Visible)]
		[DataRow(ScrollBarVisibility.Auto)]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Touch_Panned_Then_Thumb_Is_Still_Draggable(ScrollBarVisibility verticalScrollBarVisibility)
		{
			// A finger pan drives the ScrollViewer to its TouchIndicator state, where the template collapses
			// the interactive root the thumb lives in. That is the state a tablet is always in, so the opt-in
			// is worthless unless it survives it.
			var SUT = CreateScrollViewer(verticalScrollBarVisibility);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger();

			try
			{
				await UITestHelper.Load(SUT);

				var scrollBar = FindTemplateChild<ScrollBar>(SUT, "VerticalScrollBar");
				Assert.IsNotNull(scrollBar, "The ScrollViewer template should contain a VerticalScrollBar.");

				scrollBar.SetIsTouchThumbDragEnabled(true);
				await TestServices.WindowHelper.WaitForIdle();

				var contentBounds = SUT.GetAbsoluteBounds();
				finger.Press(new Point(contentBounds.Left + 40, contentBounds.Top + 200));
				finger.MoveBy(0, -60, steps: 30);
				finger.Release();
				await TestServices.WindowHelper.WaitForIdle();

				if (scrollBar.IndicatorMode != ScrollingIndicatorMode.TouchIndicator)
				{
					// The pan is the way a device gets there; drive it explicitly if the injected one did not,
					// so the test cannot pass by never reaching the state it is about.
					VisualStateManager.GoToState(SUT, "TouchIndicator", true);
					await TestServices.WindowHelper.WaitForIdle();
				}

				Assert.AreEqual(
					ScrollingIndicatorMode.TouchIndicator,
					scrollBar.IndicatorMode,
					"Test premise: the ScrollViewer should be showing its touch indicator.");

				var offsetAfterPan = SUT.VerticalOffset;

				var thumb = FindTemplateChild<Thumb>(scrollBar, "VerticalThumb");
				Assert.IsNotNull(thumb, "The vertical thumb should be part of the ScrollBar template.");

				var bounds = thumb.GetAbsoluteBounds();
				Assert.IsTrue(
					bounds is { Width: > 0, Height: > 0 },
					$"The thumb should stay laid out and hit-testable while the touch indicator is shown, but its bounds were {bounds}.");

				finger.Press(Center(bounds));
				finger.MoveBy(0, 60, steps: 50);
				finger.Release();
				await TestServices.WindowHelper.WaitForIdle();

				Assert.IsTrue(
					SUT.VerticalOffset > offsetAfterPan,
					$"A finger drag on the thumb should scroll even after a pan, but VerticalOffset stayed at {SUT.VerticalOffset} "
					+ $"(offset after the pan={offsetAfterPan}, IndicatorMode={scrollBar.IndicatorMode}, thumb bounds={bounds}).");
			}
			finally
			{
				finger.Release();
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Reloaded_Then_Touch_Thumb_Drag_Survives()
		{
			// The bar (re)applies IgnoreTouchInput to its parts every time it attaches them, so an opt-in which
			// is applied from the outside once would be undone by the next reload.
			var SUT = CreateScrollViewer();

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger();

			try
			{
				await UITestHelper.Load(SUT);

				var scrollBar = FindTemplateChild<ScrollBar>(SUT, "VerticalScrollBar");
				Assert.IsNotNull(scrollBar, "The ScrollViewer template should contain a VerticalScrollBar.");
				scrollBar.SetIsTouchThumbDragEnabled(true);
				await TestServices.WindowHelper.WaitForIdle();

				TestServices.WindowHelper.WindowContent = null;
				await TestServices.WindowHelper.WaitForIdle();
				await UITestHelper.Load(SUT);

				scrollBar = FindTemplateChild<ScrollBar>(SUT, "VerticalScrollBar");
				Assert.IsNotNull(scrollBar, "The VerticalScrollBar should be back after the reload.");

				var thumb = FindTemplateChild<Thumb>(scrollBar, "VerticalThumb");
				Assert.IsNotNull(thumb, "The vertical thumb should be part of the ScrollBar template.");

				var bounds = thumb.GetAbsoluteBounds();
				finger.Press(Center(bounds));
				finger.MoveBy(0, 60, steps: 50);
				finger.Release();
				await TestServices.WindowHelper.WaitForIdle();

				Assert.IsTrue(
					SUT.VerticalOffset > 0,
					$"A finger drag on the thumb should still scroll after a reload, but VerticalOffset stayed at {SUT.VerticalOffset} "
					+ $"(IndicatorMode={scrollBar.IndicatorMode}, thumb bounds={bounds}).");
			}
			finally
			{
				finger.Release();
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[DataRow(Orientation.Vertical)]
		[DataRow(Orientation.Horizontal)]
		public async Task When_Track_Shorter_Than_Panning_Thumb_MinSize_Then_Layout_Settles(Orientation orientation)
		{
			// The mouse thumb fits but the panning thumb does not, so UpdateIndicatorLengths shows the mouse thumb
			// and then hides every thumb again. An auto-sized bar must not keep growing and shrinking over it.
			var isVertical = orientation == Orientation.Vertical;
			var SUT = new ScrollBar
			{
				Orientation = orientation,
				IndicatorMode = ScrollingIndicatorMode.MouseIndicator,
				Minimum = 0,
				Maximum = 100,
				ViewportSize = 10,
			};
			var host = new StackPanel
			{
				Orientation = isVertical ? Orientation.Horizontal : Orientation.Vertical,
				Children = { SUT },
			};

			try
			{
				await UITestHelper.Load(host, _ => SUT.IsLoaded);

				var panningThumb = FindTemplateChild<FrameworkElement>(SUT, isVertical ? "VerticalPanningThumb" : "HorizontalPanningThumb");
				Assert.IsNotNull(panningThumb, "The panning thumb should be part of the ScrollBar template.");
				if (isVertical)
				{
					panningThumb.MinHeight = 10000;
				}
				else
				{
					panningThumb.MinWidth = 10000;
				}

				var sizeChangedCount = 0;
				SUT.SizeChanged += (_, _) => sizeChangedCount++;

				SUT.Value = 50;
				await TestServices.WindowHelper.WaitForIdle();
				var settledCount = sizeChangedCount;

				for (var i = 0; i < 5; i++)
				{
					await UITestHelper.WaitForRender();
					await TestServices.WindowHelper.WaitForIdle();
				}

				Assert.AreEqual(settledCount, sizeChangedCount, "The ScrollBar should settle instead of resizing on every layout pass.");

				var thumb = FindTemplateChild<Thumb>(SUT, isVertical ? "VerticalThumb" : "HorizontalThumb");
				Assert.AreEqual(Visibility.Collapsed, thumb.Visibility, "Every thumb should be hidden when the panning thumb cannot fit.");
				Assert.AreEqual(Visibility.Collapsed, panningThumb.Visibility, "Every thumb should be hidden when the panning thumb cannot fit.");
			}
			finally
			{
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_Reloaded_Then_SmallIncrease_Raises_Scroll_Once()
		{
			var SUT = new ScrollBar
			{
				Orientation = Orientation.Vertical,
				IndicatorMode = ScrollingIndicatorMode.MouseIndicator,
				Minimum = 0,
				Maximum = 100,
				ViewportSize = 10,
				SmallChange = 1,
				Width = 24,
				Height = 200,
			};

			var scrollEvents = new List<ScrollEventType>();
			SUT.Scroll += (_, e) => scrollEvents.Add(e.ScrollEventType);

			try
			{
				await UITestHelper.Load(SUT);

				TestServices.WindowHelper.WindowContent = null;
				await TestServices.WindowHelper.WaitForIdle();
				await UITestHelper.Load(SUT);

				var smallIncrease = FindTemplateChild<RepeatButton>(SUT, "VerticalSmallIncrease");
				Assert.IsNotNull(smallIncrease, "The small increase button should be part of the ScrollBar template.");

				var invokeProvider = (Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)
					Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(smallIncrease);
				invokeProvider.Invoke();
				await TestServices.WindowHelper.WaitForIdle();

				Assert.AreEqual(1, SUT.Value, "One click on the small increase button should move the Value by one SmallChange.");
				CollectionAssert.AreEqual(new[] { ScrollEventType.SmallIncrement }, scrollEvents, "One click should raise exactly one Scroll event.");
			}
			finally
			{
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24934")]
		[DataRow(false)]
		[DataRow(true)]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Mouse_Drags_ScrollViewer_Thumb_Then_ViewChanged_Is_Intermediate_Until_Released(bool returnToStart)
		{
			// WinUI (ScrollViewer::HandleVerticalScroll) raises intermediate ViewChanged events while the thumb
			// is dragged, and the final one when it is released.
			var SUT = new ScrollViewer
			{
				Width = 200,
				Height = 300,
				VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
				Content = new Border { Width = 180, Height = 2000, Background = new SolidColorBrush(Colors.Blue) },
			};

			var records = new List<bool>();
			SUT.ViewChanged += (_, e) => records.Add(e.IsIntermediate);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			try
			{
				await UITestHelper.Load(SUT);

				var scrollBar = FindTemplateChild<ScrollBar>(SUT, "VerticalScrollBar");
				Assert.IsNotNull(scrollBar, "The ScrollViewer template should contain a VerticalScrollBar.");

				// Hovering expands the bar to its mouse indicator, which is where the draggable thumb lives.
				mouse.MoveTo(Center(scrollBar.GetAbsoluteBounds()));
				await TestServices.WindowHelper.WaitFor(
					() => FindTemplateChild<Thumb>(scrollBar, "VerticalThumb") is { ActualWidth: > 0, ActualHeight: > 0 },
					message: "The vertical thumb should be laid out once the mouse hovers the scrollbar.");

				var thumb = FindTemplateChild<Thumb>(scrollBar, "VerticalThumb");
				var start = Center(thumb.GetAbsoluteBounds());

				mouse.MoveTo(start);
				mouse.Press();
				mouse.MoveTo(new Point(start.X, start.Y + 60), steps: 20);
				await TestServices.WindowHelper.WaitForIdle();
				Assert.IsTrue(SUT.VerticalOffset > 0, $"The thumb drag should scroll, but VerticalOffset is {SUT.VerticalOffset}.");

				if (returnToStart)
				{
					mouse.MoveTo(start, steps: 20);
					await TestServices.WindowHelper.WaitForIdle();
				}

				Assert.IsTrue(records.Count > 0, "Dragging the thumb should raise ViewChanged.");
				CollectionAssert.DoesNotContain(records, false, "ViewChanged must stay intermediate while the thumb is still held.");

				mouse.Release();
				await TestServices.WindowHelper.WaitForIdle();

				Assert.IsFalse(records[^1], "Releasing the thumb should raise a final, non-intermediate ViewChanged.");
				Assert.AreEqual(1, records.Count(isIntermediate => !isIntermediate), $"Expected a single final ViewChanged, got [{string.Join(", ", records)}].");
			}
			finally
			{
				mouse.Release();
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[DataRow(Orientation.Vertical)]
		[DataRow(Orientation.Horizontal)]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Relies on injected input being handled synchronously.
		public async Task When_Mouse_Drags_ListView_Thumb_Then_Items_Fill_Viewport(Orientation orientation)
		{
			var isVertical = orientation == Orientation.Vertical;
			var SUT = new ListView
			{
				Width = 400,
				Height = 400,
				ItemsSource = Enumerable.Range(0, 1000).ToArray(),
				ItemContainerStyle = new Style(typeof(ListViewItem))
				{
					Setters =
					{
						new Setter(FrameworkElement.MinWidthProperty, 0d),
						new Setter(FrameworkElement.MinHeightProperty, 0d),
						new Setter(isVertical ? FrameworkElement.HeightProperty : FrameworkElement.WidthProperty, 40d),
					},
				},
				ItemsPanel = (ItemsPanelTemplate)XamlReader.Load(
					$"""
					<ItemsPanelTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
						<ItemsStackPanel Orientation="{orientation}" />
					</ItemsPanelTemplate>
					"""),
			};
			ScrollViewer.SetVerticalScrollMode(SUT, isVertical ? ScrollMode.Enabled : ScrollMode.Disabled);
			ScrollViewer.SetVerticalScrollBarVisibility(SUT, isVertical ? ScrollBarVisibility.Visible : ScrollBarVisibility.Disabled);
			ScrollViewer.SetHorizontalScrollMode(SUT, isVertical ? ScrollMode.Disabled : ScrollMode.Enabled);
			ScrollViewer.SetHorizontalScrollBarVisibility(SUT, isVertical ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Visible);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			try
			{
				await UITestHelper.Load(SUT);

				var scrollViewer = FindTemplateChild<ScrollViewer>(SUT, "ScrollViewer");
				var scrollBar = FindTemplateChild<ScrollBar>(scrollViewer, $"{orientation}ScrollBar");

				mouse.MoveTo(Center(scrollBar.GetAbsoluteBounds()));
				await TestServices.WindowHelper.WaitFor(
					() => FindTemplateChild<Thumb>(scrollBar, $"{orientation}Thumb") is { ActualWidth: > 0, ActualHeight: > 0 },
					message: "The thumb should be laid out once the mouse hovers the scrollbar.");

				mouse.MoveTo(Center(FindTemplateChild<Thumb>(scrollBar, $"{orientation}Thumb").GetAbsoluteBounds()));
				mouse.Press();

				for (var i = 0; i < 30; i++)
				{
					mouse.MoveBy(isVertical ? 0 : 3, isVertical ? 3 : 0);

					// Same as the next frame: layout runs, but no other dispatcher item has to.
					SUT.UpdateLayout();

					var blank = GetBlankLength();
					Assert.IsTrue(blank < 1, $"{blank:F0}px of the viewport is blank after move #{i + 1}.");

					await TestServices.WindowHelper.WaitForIdle();
				}

				Assert.IsTrue(
					(isVertical ? scrollViewer.VerticalOffset : scrollViewer.HorizontalOffset) > 400,
					"The thumb drag should scroll by more than a viewport.");

				double GetBlankLength()
				{
					var viewport = isVertical ? scrollViewer.ViewportHeight : scrollViewer.ViewportWidth;
					var covered = 0d;
					var blank = 0d;
					foreach (var (start, end) in SUT.ItemsPanelRoot.Children
						.Select(child => child.TransformToVisual(scrollViewer).TransformBounds(new Rect(default, child.RenderSize)))
						.Select(bounds => isVertical ? (bounds.Top, bounds.Bottom) : (bounds.Left, bounds.Right))
						.OrderBy(range => range.Item1))
					{
						blank += Math.Max(0, Math.Min(start, viewport) - covered);
						covered = Math.Max(covered, end);
					}

					return blank + Math.Max(0, viewport - covered);
				}
			}
			finally
			{
				mouse.Release();
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		private static ScrollViewer CreateScrollViewer(ScrollBarVisibility verticalScrollBarVisibility = ScrollBarVisibility.Visible)
			=> new ScrollViewer
			{
				Width = 200,
				Height = 300,
				VerticalScrollBarVisibility = verticalScrollBarVisibility,
				IsScrollInertiaEnabled = false,
#if HAS_UNO // ScrollViewerUpdatesMode is Uno-specific
				UpdatesMode = Uno.UI.Xaml.Controls.ScrollViewerUpdatesMode.Synchronous,
#endif
				Content = new Border
				{
					Width = 180,
					Height = 2000,
					Background = new SolidColorBrush(Colors.Blue),
				},
			};

		private static Point Center(Rect rect)
			=> new Point(rect.Left + (rect.Width / 2), rect.Top + (rect.Height / 2));

		private static T FindTemplateChild<T>(DependencyObject root, string name)
			where T : FrameworkElement
		{
			var count = VisualTreeHelper.GetChildrenCount(root);
			for (var i = 0; i < count; i++)
			{
				var child = VisualTreeHelper.GetChild(root, i);
				if (child is T match && match.Name == name)
				{
					return match;
				}

				if (FindTemplateChild<T>(child, name) is { } descendant)
				{
					return descendant;
				}
			}

			return null;
		}
	}
}
