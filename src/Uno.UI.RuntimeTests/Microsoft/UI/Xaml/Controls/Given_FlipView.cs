using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls.FlipViewPages;
using Windows.Foundation.Metadata;
using Microsoft.UI;
using Windows.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using static Private.Infrastructure.TestServices;
using Windows.UI.Input.Preview.Injection;
using Uno.Extensions;
using Windows.Foundation;
using Uno.UI.DevTools.Input;
using Uno.UI.Extensions;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_FlipView
	{
		[TestMethod]
		public async Task When_Observable_ItemsSource_And_Added()
		{
			var itemsSource = new ObservableCollection<string>();
			AddItem(itemsSource);
			AddItem(itemsSource);
			AddItem(itemsSource);

			var flipView = new FlipView
			{
				ItemsSource = itemsSource
			};

			WindowHelper.WindowContent = flipView;

			await WindowHelper.WaitForLoaded(flipView);

			Assert.AreEqual(0, flipView.SelectedIndex);

			flipView.SelectedIndex = 1;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, flipView.SelectedIndex);

			AddItem(itemsSource);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, flipView.SelectedIndex);
		}

		[TestMethod]
		[PlatformSensitive]
		[RequiresFullWindow]
		public async Task When_Given_Infinite_Width()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive(); // "System.NotImplementedException: RenderTargetBitmap is not supported on this platform.";
			}

			var stackPanel = new StackPanel()
			{
				Children =
				{
					new FlipView()
					{
						Height = 100,
						Items =
						{
							new Grid
							{
								Background = new SolidColorBrush(Colors.Red),
							},
							new Grid
							{
								Background = new SolidColorBrush(Colors.Green),
							},
							new Grid
							{
								Background = new SolidColorBrush(Colors.Blue),
							},
						}
					}
				},
			};

			await UITestHelper.Load(stackPanel);
			var bitmap = await UITestHelper.ScreenShot(stackPanel);
			var redBounds = ImageAssert.GetColorBounds(bitmap, Microsoft.UI.Colors.Red);
			Assert.AreEqual(redBounds.Width, bitmap.Width - 1);
			ImageAssert.DoesNotHaveColorInRectangle(bitmap, new(default, new(bitmap.Width, bitmap.Height)), Microsoft.UI.Colors.Green);
			ImageAssert.DoesNotHaveColorInRectangle(bitmap, new(default, new(bitmap.Width, bitmap.Height)), Microsoft.UI.Colors.Blue);
		}

		[TestMethod]
		[PlatformSensitive]
		public async Task When_Background_Color()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.
			}

			var parent = new Border()
			{
				Width = 300,
				Height = 300,
				Background = new SolidColorBrush(Colors.Green)
			};
			var SUT = new FlipView
			{
				Background = new SolidColorBrush(Colors.Red),
				Width = 200,
				Height = 200
			};
			parent.Child = SUT;

			WindowHelper.WindowContent = parent;
			await WindowHelper.WaitForLoaded(parent);

			var snapshot = await TakeScreenshot(parent);

			var coords = parent.GetRelativeCoords(SUT); // logical
			var center = new Point(coords.CenterX, coords.CenterY); // logical

			ImageAssert.HasPixels(snapshot, ExpectedPixels
				.At((int)center.X, (int)center.Y)
				.Named("center with color")
				.Pixel(Colors.Red)
			);
		}

		[TestMethod]
		public async Task When_Inline_Items_SelectedIndex()
		{
			var flipView = new FlipView
			{
				Items =
				{
					new FlipViewItem {Content = "Inline item 1"},
					new FlipViewItem {Content = "Inline item 2"},
				}
			};

			WindowHelper.WindowContent = flipView;

			await WindowHelper.WaitForLoaded(flipView);

			Assert.AreEqual(0, flipView.SelectedIndex);

			flipView.SelectedIndex = 1;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, flipView.SelectedIndex);
		}

		private static void AddItem(ObservableCollection<string> items)
		{
			items.Add($"Item {items.Count + 1}");
		}



		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Flipview_Items_Modified()
		{
			var itemsSource = new ObservableCollection<string>();
			AddItem(itemsSource);
			AddItem(itemsSource);
			AddItem(itemsSource);

			var flipView = new FlipView
			{
				ItemsSource = itemsSource
			};

			WindowHelper.WindowContent = flipView;

			await WindowHelper.WaitForLoaded(flipView);

			await WindowHelper.WaitForResultEqual(0, () => flipView.SelectedIndex);

			flipView.SelectedItem = itemsSource[2];

			await WindowHelper.WaitForResultEqual(2, () => flipView.SelectedIndex);

			itemsSource.RemoveAt(2);

			await WindowHelper.WaitForResultEqual(0, () => flipView.SelectedIndex);

			itemsSource.Clear();

			await WindowHelper.WaitForResultEqual(-1, () => flipView.SelectedIndex);

		}

		private async Task<RawBitmap> TakeScreenshot(FrameworkElement SUT)
		{
			var renderer = new RenderTargetBitmap();
			await WindowHelper.WaitForIdle();
			await renderer.RenderAsync(SUT);
			var result = await RawBitmap.From(renderer, SUT);
			await WindowHelper.WaitForIdle();
			return result;
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Flipview_DataTemplateSelector()
		{
			var dataContext = new When_Flipview_DataTemplateSelector_DataContext();

			var page = new FlipView_TemplateSelectorPage();
			page.DataContext = dataContext;

			WindowHelper.WindowContent = page;
			await WindowHelper.WaitForLoaded(page);
			FlipView SUT = page.MyFlipView;

			static string GetTextBlockName(object item)
			{
				return Convert.ToInt32(item) % 2 == 0 ? "TextEven" : "TextOdd";
			}

			static void AssertTextBlock(TextBlock textblock, object item)
			{
				Assert.IsNotNull(textblock, "The Template applied wasn't the expected");
				Assert.AreEqual(item.ToString(), textblock?.Text, "The TextBlock doesn't have the expected value");
			}


#if __SKIA__
			var flipViewItems = (SUT as FrameworkElement)?.FindChildren<FlipViewItem>()?.ToArray() ?? new FlipViewItem[0];

			for (var i = 0; i < SUT.Items.Count; i++)
			{
				if (SUT.SelectedIndex != i)
				{
					SUT.SelectedIndex = i;
					await WindowHelper.WaitForIdle();
				}

				var item = SUT.Items[i];
				Assert.AreEqual(SUT.SelectedIndex, i, "SelectedIndex isn't the expected value");

				var textBlockName = GetTextBlockName(item);

				var textblock = flipViewItems[i].FindName(textBlockName) as TextBlock;
				AssertTextBlock(textblock, item);
			}
#else
			for (var i = 0; i < SUT.Items.Count; i++)
			{
				if (SUT.SelectedIndex != i)
				{
					SUT.SelectedIndex = i;
					await WindowHelper.WaitForIdle();
				}

				var item = SUT.Items[i];
				Assert.AreEqual(SUT.SelectedIndex, i, "SelectedIndex isn't the expected value");

				var textBlockName = GetTextBlockName(item);

				var textblock = SUT.FindName(textBlockName) as TextBlock;
				AssertTextBlock(textblock, item);
			}
#endif
		}

		private sealed class FlipViewVM : INotifyPropertyChanged
		{
			private int _index = 0;

			public event PropertyChangedEventHandler PropertyChanged;

			public int Index
			{
				get => _index;
				set
				{
					if (_index != value)
					{
						_index = value;
						OnPropertyChanged(nameof(Index));
					}
				}
			}
			private void OnPropertyChanged(string propertyName)
			{
				PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
			}

		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/20571")]
		public async Task When_Decimal_Size()
		{
			var flipView = new FlipView
			{
				Width = 301.333,
				Items =
				{
					new FlipViewItem
					{
						Content = new Grid
						{
							Background = new SolidColorBrush(Colors.LightCoral),
							Children =
							{
								new TextBlock
								{
									Text = "First item",
									Foreground = new SolidColorBrush(Colors.White)
								}
							}
						}
					},
					new FlipViewItem
					{
						Content = new Grid
						{
							Background = new SolidColorBrush(Colors.LightSeaGreen),
							Children =
							{
								new TextBlock
								{
									Text = "Second item",
									Foreground = new SolidColorBrush(Colors.White)
								}
							}
						}
					},
					new FlipViewItem
					{
						Content = new Grid
						{
							Background = new SolidColorBrush(Colors.Gold),
							Children =
							{
								new TextBlock
								{
									Text = "Third item",
									Foreground = new SolidColorBrush(Colors.Black)
								}
							}
						}
					}
				}
			};

			WindowHelper.WindowContent = flipView;
			await WindowHelper.WaitForLoaded(flipView);

			flipView.SelectedIndex = 2;

			// Selecting a page scrolls the inner ScrollViewer, and the FlipView re-derives SelectedIndex
			// from the settled offset via OnScrollViewerViewChanged. With a decimal Width the offset settles
			// across several asynchronous layout/scroll passes, which can take longer than a fixed delay on
			// slower hosts. Poll until the final offset->index mapping lands on the requested page.
			await UITestHelper.WaitFor(() => flipView.SelectedIndex == 2, timeoutMS: 2000, "FlipView did not settle on the selected index");

			Assert.AreEqual(2, flipView.SelectedIndex);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Navigate_Skips_An_Item()
		{
			var flipView = new FlipView
			{
				Width = 500,
				Height = 500,
				Items =
				{
					new Grid
					{
						Background = new SolidColorBrush(Colors.Azure),
					},
					new Grid
					{
						Background = new SolidColorBrush(Colors.Blue),
					},
					new Grid
					{
						Background = new SolidColorBrush(Colors.Yellow),
					},
					new Grid
					{
						Background = new SolidColorBrush(Colors.Fuchsia),
					},
				}
			};

			var horizontalPanel = new StackPanel
			{
				Orientation = Orientation.Horizontal,
				HorizontalAlignment = HorizontalAlignment.Center,
				Children =
				{
					new RadioButton()
					{
						Content = "Page 1",
						Tag = 0,
					},
					new RadioButton()
					{
						Content = "Page 2",
						Tag = 1,
					},
					new RadioButton()
					{
						Content = "Page 3",
						Tag = 2,
					},
					new RadioButton()
					{
						Content = "Page 4",
						Tag = 3,
					},
				}
			};

			flipView.SelectionChanged += FlipView_SelectionChanged;
			flipView.DataContext = new FlipViewVM();
			flipView.SetBinding(FlipView.SelectedIndexProperty, new Binding() { Path = new("Index"), Mode = BindingMode.TwoWay });

			foreach (RadioButton b in horizontalPanel.Children)
			{
				b.Checked += RadioButton_Checked;
			}

			var panel = new StackPanel
			{
				Children =
				{
					flipView,
					horizontalPanel,
				},
			};
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(panel);

			Assert.AreEqual(0, flipView.SelectedIndex);
			Assert.IsTrue(((RadioButton)horizontalPanel.Children[0]).IsChecked);

			((RadioButton)horizontalPanel.Children[2]).IsChecked = true;

			// Using WaitForIdle wouldn't make the test fail when the bug occurs.
			// The bug being tested is related to native scrolling event that breaks things.
			// So, we have to wait long enough to ensure FlipView is working correctly.
			await Task.Delay(1000);

			Assert.AreEqual(2, flipView.SelectedIndex);
			Assert.IsTrue(((RadioButton)horizontalPanel.Children[2]).IsChecked);

			void RadioButton_Checked(object sender, RoutedEventArgs e)
			{
				if (sender is RadioButton rb)
				{
					if (int.TryParse(rb!.Tag.ToString(), out var result))
					{
						flipView.SelectedIndex = result;
					}
				}
			}

			void FlipView_SelectionChanged(object sender, SelectionChangedEventArgs e)
			{
				UpdateRadioButtonSelection(flipView.SelectedIndex);
			}

			void UpdateRadioButtonSelection(int selectedIndex)
			{
				if (selectedIndex < 0)
				{
					return;
				}

				var radioButton = (RadioButton)horizontalPanel.Children[selectedIndex];
				radioButton.IsChecked = true;
			}

		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26373")]
		// Native WinUI's FlipView does not scroll its ScrollingHost by pixel offset, so the offset check below only applies to Uno's FlipView.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		[DataRow(false, false)]
		[DataRow(false, true)]
		[DataRow(true, false)]
		[DataRow(true, true)]
		public async Task When_Detached_And_ItemsSource_Mutated(bool explicitWidth, bool insertAtStart)
		{
			var items = new ObservableCollection<string>(Enumerable.Range(0, 5).Select(i => "i" + i));
			var root = new ContentControl();
			WindowHelper.WindowContent = root;
			await WindowHelper.WaitForIdle();

			var flipView = new FlipView { ItemsSource = items };
			if (explicitWidth)
			{
				flipView.Width = 300;
			}

			root.Content = flipView;
			await WindowHelper.WaitForLoaded(flipView);
			flipView.SelectedIndex = 2;
			await WindowHelper.WaitForIdle();

			root.Content = null;
			await WindowHelper.WaitForIdle();

			if (insertAtStart)
			{
				items.Insert(0, "new");
			}
			else
			{
				items.Add("new");
			}

			Assert.AreEqual("i2", flipView.SelectedItem);

			// Once back in the tree, the view must be scrolled to the selected item.
			root.Content = flipView;
			await WindowHelper.WaitForLoaded(flipView);

			var scrollViewer = flipView.FindFirstDescendant<ScrollViewer>("ScrollingHost");
			Assert.IsNotNull(scrollViewer);
			await UITestHelper.WaitFor(
				() => scrollViewer.ViewportWidth > 0 && Math.Abs(scrollViewer.HorizontalOffset - flipView.SelectedIndex * scrollViewer.ViewportWidth) < 1,
				timeoutMS: 2000,
				"FlipView did not scroll to the selected item after being re-attached");
			Assert.AreEqual("i2", flipView.SelectedItem);
		}

#if HAS_UNO
		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		// Skia-WASM: wheel notches are dropped so the index never reaches the last item, see https://github.com/unoplatform/uno/issues/24145
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
		[PlatformSensitive]
		public async Task When_ScrollWheel()
		{
			var flipView = new FlipView()
			{
				Width = 100,
				Height = 100,
				Items =
				{
					new Border
					{
						Width = 100,
						Height = 100,
						Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
					},
					new Border
					{
						Width = 100,
						Height = 100,
						Background = new SolidColorBrush(Microsoft.UI.Colors.Green),
					},
					new Border
					{
						Width = 100,
						Height = 100,
						Background = new SolidColorBrush(Microsoft.UI.Colors.Blue),
					},
				}
			};

			var rect = await UITestHelper.Load(flipView);

			Assert.AreEqual(0, flipView.SelectedIndex);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			var mouse = injector.GetMouse();
			mouse.MoveTo(rect.GetCenter().X, rect.GetCenter().Y);
			const int FLIP_VIEW_DISTINCT_SCROLL_WHEEL_DELAY_MS = 200 + 50; // 50ms margin to reduce flakiness
			await Task.Delay(FLIP_VIEW_DISTINCT_SCROLL_WHEEL_DELAY_MS);
			mouse.WheelDown();
			// SelectedIndex updates asynchronously once the wheel delta is processed; wait for the
			// expected value rather than asserting synchronously (which raced on slower runtimes, e.g. WASM).
			await UITestHelper.WaitFor(() => flipView.SelectedIndex == 1, timeoutMS: 5000, message: "WheelDown should advance SelectedIndex to 1");
			await Task.Delay(FLIP_VIEW_DISTINCT_SCROLL_WHEEL_DELAY_MS);
			mouse.WheelDown();
			await UITestHelper.WaitFor(() => flipView.SelectedIndex == 2, timeoutMS: 5000, message: "WheelDown should advance SelectedIndex to 2");
			await Task.Delay(FLIP_VIEW_DISTINCT_SCROLL_WHEEL_DELAY_MS);
			mouse.WheelDown();
			// FlipView.managed.cs:561 gates the offset recompute on !m_animateNewIndex, which is set at :1487
			// because UseTouchAnimationsForAllNavigation defaults to true (FlipView.cs:30), so two non-intermediate
			// ViewChanged events are needed before the index settles.
			await WindowHelper.WaitFor(() => flipView.SelectedIndex, 2, messageBuilder: index => $"SelectedIndex should settle back on the last item, was {index}", timeoutMS: 5000);
			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
			await WindowHelper.WaitFor(() => flipView.SelectedIndex, 2, messageBuilder: index => $"SelectedIndex should not advance past the last item, was {index} after settling", timeoutMS: 5000);
			Assert.AreEqual(2, flipView.SelectedIndex, "SelectedIndex should not advance past the last item");
			await Task.Delay(FLIP_VIEW_DISTINCT_SCROLL_WHEEL_DELAY_MS);
			mouse.WheelUp();
			await UITestHelper.WaitFor(() => flipView.SelectedIndex == 1, timeoutMS: 5000, message: "WheelUp should move SelectedIndex to 1");
			await Task.Delay(FLIP_VIEW_DISTINCT_SCROLL_WHEEL_DELAY_MS);
			mouse.WheelUp();
			await UITestHelper.WaitFor(() => flipView.SelectedIndex == 0, timeoutMS: 5000, message: "WheelUp should move SelectedIndex to 0");
			await Task.Delay(FLIP_VIEW_DISTINCT_SCROLL_WHEEL_DELAY_MS);
			mouse.WheelUp();
			await WindowHelper.WaitFor(() => flipView.SelectedIndex, 0, messageBuilder: index => $"SelectedIndex should settle back on the first item, was {index}", timeoutMS: 5000);
			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
			await WindowHelper.WaitFor(() => flipView.SelectedIndex, 0, messageBuilder: index => $"SelectedIndex should not move before the first item, was {index} after settling", timeoutMS: 5000);
			Assert.AreEqual(0, flipView.SelectedIndex, "SelectedIndex should not move before the first item");
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26373")]
		public async Task When_Detached_While_Navigation_Buttons_Shown()
		{
			var flipView = new FlipView
			{
				Width = 100,
				Height = 100,
				Items = { new Border(), new Border(), new Border() },
			};
			var root = new Border { Width = 200, Height = 200, Child = flipView };
			var rect = await UITestHelper.Load(root);

			var nextButton = flipView.FindFirstDescendant<Button>("NextButtonHorizontal");
			Assert.IsNotNull(nextButton);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			var mouse = injector.GetMouse();
			mouse.MoveTo(rect.X + 50, rect.Y + 50);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(Visibility.Visible, nextButton.Visibility, "Hovering should show the navigation buttons");

			mouse.MoveTo(rect.X + 150, rect.Y + 150);
			await WindowHelper.WaitForIdle();

			root.Child = null;
			await WindowHelper.WaitForIdle();
			root.Child = flipView;
			await WindowHelper.WaitForLoaded(flipView);

			// The buttons must start hidden again, so that the next hover creates and starts a new fade-out timer.
			Assert.AreEqual(Visibility.Collapsed, nextButton.Visibility, "Navigation buttons should be hidden after re-attach");

			mouse.MoveTo(rect.X + 50, rect.Y + 50);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(Visibility.Visible, nextButton.Visibility, "Hovering after re-attach should show the navigation buttons");
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_TouchMoveLessThanHalfItem_Then_DoNotFlip()
		{
			var flipView = new FlipView()
			{
				Width = 100,
				Height = 100,
				Items =
				{
					new Border
					{
						Width = 100,
						Height = 100,
						Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
					},
					new Border
					{
						Width = 100,
						Height = 100,
						Background = new SolidColorBrush(Microsoft.UI.Colors.Green),
					},
					new Border
					{
						Width = 100,
						Height = 100,
						Background = new SolidColorBrush(Microsoft.UI.Colors.Blue),
					},
				}
			};

			var rect = await UITestHelper.Load(flipView);

			Assert.AreEqual(0, flipView.SelectedIndex);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			var finger = injector.GetFinger();

			finger.Drag(
				from: new(rect.Right - 10, rect.GetCenter().Y),
				to: new(rect.Right - 30 /* less than center */, rect.GetCenter().Y),
				steps: 5,
				stepOffsetInMilliseconds: 500);

			await UITestHelper.WaitForIdle();

			Assert.AreEqual(0, flipView.SelectedIndex);
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#elif __SKIA__
		[Ignore("Changes on the ScrollCrontentPresenter made this test to fail. We will look in a separate issue: uno-private#1410")]
#endif
		public async Task When_TouchMoveMoreThanHalfItem_Then_FlipOneItem()
		{
			var flipView = new FlipView()
			{
				Width = 100,
				Height = 100,
				Items =
				{
					new Border
					{
						Width = 100,
						Height = 100,
						Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
					},
					new Border
					{
						Width = 100,
						Height = 100,
						Background = new SolidColorBrush(Microsoft.UI.Colors.Green),
					},
					new Border
					{
						Width = 100,
						Height = 100,
						Background = new SolidColorBrush(Microsoft.UI.Colors.Blue),
					},
				}
			};

			var rect = await UITestHelper.Load(flipView);

			Assert.AreEqual(0, flipView.SelectedIndex);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			var finger = injector.GetFinger();

			finger.Drag(
				from: new(rect.Right - 10, rect.GetCenter().Y),
				to: new(rect.Left - 10, rect.GetCenter().Y),
				steps: 5,
				stepOffsetInMilliseconds: 500);

			await UITestHelper.WaitForIdle();

			Assert.AreEqual(1, flipView.SelectedIndex);
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		// The injected touch flick relies on the ScrollContentPresenter velocity-based snap, which is not
		// reproducible on Skia-WASM (the flick never advances the page there). The matching native-Wasm head
		// already documents that injection-driven scrolling is unsupported, and the deterministic
		// When_TouchMoveMoreThanHalfItem_Then_FlipOneItem counterpart is likewise disabled on Skia.
		// The same velocity-based snap is flaky on Skia macOS in CI, so it is excluded there too.
		// See https://github.com/unoplatform/uno/issues/9080.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm | RuntimeTestPlatforms.MacOS)]
		// The same flakiness shows on the GPU-less WebGPU CI agents.
		[BackendCondition(ConditionMode.Exclude, RuntimeTestBackends.WebGpu)]
		[PlatformSensitive]
		public async Task When_TouchFlick_Then_FlipOneItem()
		{
			var flipView = new FlipView()
			{
				Width = 100,
				Height = 100,
				Items =
				{
					new Border
					{
						Width = 100,
						Height = 100,
						Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
					},
					new Border
					{
						Width = 100,
						Height = 100,
						Background = new SolidColorBrush(Microsoft.UI.Colors.Green),
					},
					new Border
					{
						Width = 100,
						Height = 100,
						Background = new SolidColorBrush(Microsoft.UI.Colors.Blue),
					},
				}
			};

			var rect = await UITestHelper.Load(flipView);

			// Sizing arms a deferred offset fix. A flick starting before it ran postpones it to the end of the
			// manipulation, where it suppresses the snap's selection change and scrolls back (as in WinUI).
			await UITestHelper.WaitFor(() => !flipView.IsFixOffsetPending);

			Assert.AreEqual(0, flipView.SelectedIndex);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			var finger = injector.GetFinger();

			finger.Drag(
				from: new(rect.Right - 10, rect.GetCenter().Y),
				to: new(rect.Right - 30 /* less than center */, rect.GetCenter().Y),
				steps: 5,
				stepOffsetInMilliseconds: 1);

			await UITestHelper.WaitForIdle();

			// Wait for the snap animation rather than a fixed time: it runs on the UI thread, which is slow on a GPU-less agent.
			await UITestHelper.WaitFor(() => flipView.SelectedIndex == 1, timeoutMS: 10000);
		}
#endif

		[TestMethod]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Item_Replaced_Then_SelectedIndex_Kept(bool useItemsSource)
		{
			var source = new ObservableCollection<string> { "a", "b", "c" };
			var flipView = new FlipView();
			if (useItemsSource)
			{
				flipView.ItemsSource = source;
			}
			else
			{
				foreach (var item in source)
				{
					flipView.Items.Add(item);
				}
			}

			void Replace(int index, string item)
			{
				if (useItemsSource)
				{
					source[index] = item;
				}
				else
				{
					flipView.Items[index] = item;
				}
			}

			try
			{
				WindowHelper.WindowContent = flipView;
				await WindowHelper.WaitForLoaded(flipView);

				flipView.SelectedIndex = 1;
				await WindowHelper.WaitForIdle();

				var selectionChanges = new List<string>();
				flipView.SelectionChanged += (_, e) => selectionChanges.Add($"-[{string.Join(",", e.RemovedItems)}]+[{string.Join(",", e.AddedItems)}]");

				Replace(2, "y");
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(1, flipView.SelectedIndex);
				Assert.AreEqual("b", flipView.SelectedItem);
				Assert.AreEqual("", string.Join(" ", selectionChanges));

				Replace(1, "x");
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(1, flipView.SelectedIndex);
				Assert.AreEqual("x", flipView.SelectedItem);
				Assert.AreEqual("-[b]+[] -[]+[x]", string.Join(" ", selectionChanges));
				await WindowHelper.WaitFor(() => flipView.ContainerFromIndex(1) is FlipViewItem { Content: "x" }, timeoutMS: 5000, message: "Expected the selected container to show the new item.");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}
	}

#if __SKIA__
	static class Extensions
	{
		internal static IEnumerable<T> FindChildren<T>(this FrameworkElement root) where T : FrameworkElement
		{
			return root.GetDescendants().OfType<T>().ToArray();
		}

		private static IEnumerable<FrameworkElement> GetDescendants(this FrameworkElement root)
		{
			foreach (var child in root._children)
			{
				yield return child as FrameworkElement;

				foreach (var descendant in (child as FrameworkElement).GetDescendants())
				{
					yield return descendant;
				}
			}
		}
	}
#endif

	public class When_Flipview_DataTemplateSelector_DataContext
	{
		public IEnumerable<int> Items { get; set; } = Enumerable.Range(1, 6);
	}
}
