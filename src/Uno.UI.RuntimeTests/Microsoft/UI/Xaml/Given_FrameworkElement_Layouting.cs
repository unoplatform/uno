using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using AwesomeAssertions.Execution;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.RuntimeTests;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;

namespace Uno.UI.Tests.Windows_UI_Xaml.FrameworkElementTests
{
	[TestClass]
	[RunsOnUIThread]
	public partial class Given_FrameworkElement
	{
		[TestMethod]
		public void When_LayoutUpdated()
		{
			var SUT = new Grid();

			var item1 = new Border();

			var sutLayoutUpdatedCount = 0;

			SUT.LayoutUpdated += delegate
			{
				sutLayoutUpdatedCount++;
			};

			var item1LayoutUpdatedCount = 0;
			item1.LayoutUpdated += delegate
			{
				item1LayoutUpdatedCount++;
			};

			SUT.Children.Add(item1);

			SUT.Measure(new Size(1, 1));
			SUT.Arrange(new Rect(0, 0, 1, 1));

			var sutLayoutUpdate1 = sutLayoutUpdatedCount;

			SUT.Measure(new Size(2, 2));
			SUT.Arrange(new Rect(0, 0, 2, 2));

			var sutLayoutUpdate2 = sutLayoutUpdatedCount;

			SUT.Arrange(new Rect(0, 0, 2, 2));

#if UNO_HAS_ENHANCED_LIFECYCLE || WINAPPSDK
			var sutLayoutUpdate3 = sutLayoutUpdatedCount;
			var item1LayoutUpdate3 = item1LayoutUpdatedCount;

			TestServices.WindowHelper.EmbeddedTestRoot.control.InvalidateMeasure();
			TestServices.WindowHelper.EmbeddedTestRoot.control.UpdateLayout();
			var sutLayoutUpdate4 = sutLayoutUpdatedCount;

			TestServices.WindowHelper.EmbeddedTestRoot.control.UpdateLayout();
			var sutLayoutUpdate5 = sutLayoutUpdatedCount;
#endif

			using (new AssertionScope())
			{
#if UNO_HAS_ENHANCED_LIFECYCLE || WINAPPSDK
				sutLayoutUpdate1.Should().Be(0, "sut-1");
				sutLayoutUpdate2.Should().Be(0, "sut-2");
				sutLayoutUpdate3.Should().Be(0, "sut-3");
				sutLayoutUpdate4.Should().Be(1, "sut-4");
				sutLayoutUpdate5.Should().Be(1, "sut-5");
#else
				sutLayoutUpdate1.Should().Be(1, "sut-before");
				sutLayoutUpdate2.Should().Be(2, "sut-after");
#endif
			}
		}

		[TestMethod]
#if !UNO_HAS_ENHANCED_LIFECYCLE
		[Ignore("Properly works only with enhanced lifecycle")]
#endif
		public async Task When_LayoutUpdated_Not_In_Visual_Tree()
		{
			string s = "";
			var button = new Button();
			button.LayoutUpdated += (sender, args) =>
			{
				Assert.IsNull(sender);
				Assert.IsNull(args);
				s += "button1 ";
			};
			button.LayoutUpdated += (sender, args) =>
			{
				Assert.IsNull(sender);
				Assert.IsNull(args);
				s += "button2 ";
			};

			var border = new Border
			{
				Width = 100,
				Height = 100,
				Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
			};

			border.LayoutUpdated += (sender, args) =>
			{
				Assert.IsNull(sender);
				Assert.IsNull(args);
				s += "border1 ";
			};

			border.LayoutUpdated += (sender, args) =>
			{
				Assert.IsNull(sender);
				Assert.IsNull(args);
				s += "border2 ";
			};

			await UITestHelper.Load(border);

			// On WinUI, running the test randomly produces one of these outputs.
			if (s is not ("button1 button2 border1 border2 " or "border1 border2 button1 button2 "))
			{
				Assert.Fail($"Test failed. Actual: {s}");
			}
		}

		[TestMethod]
		// https://github.com/unoplatform/uno-private/issues/801
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm | RuntimeTestPlatforms.UIKit)]
		public async Task When_LayoutUpdated_Should_Not_Keep_Elements_Alive()
		{
			var wr = GetWeakReference();

			for (int i = 0; i < 10; i++)
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
			}

			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsFalse(wr.TryGetTarget(out _));

			[MethodImpl(MethodImplOptions.NoInlining)]
			static WeakReference<Button> GetWeakReference()
			{
				var x = new Button();
				x.LayoutUpdated += (_, _) => x.Content = "Hello";
				return new(x);
			}
		}

		[TestMethod]
		public void When_MaxWidth_NaN()
		{
			Assert.ThrowsExactly<ArgumentException>(() => new ContentControl
			{
				MaxWidth = double.NaN,
				MaxHeight = double.NaN,
				Content = new Border { Width = 10, Height = 15 }
			});
		}

#if HAS_UNO
		[TestMethod]
		public void When_SuppressIsEnabled()
		{
			var SUT = new MyEnabledTestControl();

			SUT.IsEnabled = true;

			SUT.PublicSuppressIsEnabled(true);
			Assert.IsFalse(SUT.IsEnabled);

			SUT.IsEnabled = false;
			Assert.IsFalse(SUT.IsEnabled);

			SUT.IsEnabled = true;
			Assert.IsFalse(SUT.IsEnabled);

			SUT.PublicSuppressIsEnabled(false);
			Assert.IsTrue(SUT.IsEnabled);
		}
#endif

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/28158")]
		public async Task When_Collapsed_Then_Last_Size_Is_Kept_And_No_SizeChanged_When_Shown_Again()
		{
			var sut = new Border { Width = 100, Height = 50 };
			await UITestHelper.Load(sut);
			var raised = 0;
			sut.SizeChanged += (_, _) => raised++;

			sut.Visibility = Visibility.Collapsed;
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(100, sut.ActualWidth, "ActualWidth while collapsed");
			Assert.AreEqual(50, sut.ActualHeight, "ActualHeight while collapsed");
			Assert.AreEqual(100, sut.RenderSize.Width, "RenderSize.Width while collapsed");
			Assert.AreEqual(50, sut.RenderSize.Height, "RenderSize.Height while collapsed");

			sut.Visibility = Visibility.Visible;
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(0, raised, "SizeChanged");
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public void When_DP_IsEnabled_Null()
		{
			var grid = new UserControl();

			grid.SetValue(Control.IsEnabledProperty, null);
		}
	}

#if HAS_UNO
	public partial class MyEnabledTestControl : ContentControl
	{
		public void PublicSuppressIsEnabled(bool suppress) => SuppressIsEnabled(suppress);
	}
#endif
}
