using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Automation.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// A TextBlock that has never been measured, detached or collapsed in a loaded tree (layout skips it), holds the empty
	// placeholder layout. BaselineOffset is 0 and the selection is null, as no layout exists yet; GetCharacterRect and the
	// text pattern are answered by the text view, which has no position to give before a measure, without asking the layout.
	[TestClass]
	[RunsOnUIThread]
	public class Given_TextBlock_BeforeMeasure
	{
		public enum NeverMeasured
		{
			Detached,
			Collapsed,
		}

		// As WinUI (CTextBlock::GetBaselineOffset: no text layout yet and m_hasBeenMeasured false).
		[TestMethod]
		[DataRow(NeverMeasured.Detached)]
		[DataRow(NeverMeasured.Collapsed)]
		public async Task When_Never_Measured_BaselineOffset_Is_Zero(NeverMeasured state)
		{
			var sut = await Create(state);
			try
			{
				// Whatever the font size and padding.
				Assert.AreEqual(0d, sut.BaselineOffset);
				Assert.AreEqual(0d, new TextBlock().BaselineOffset, "An empty block");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		public enum MeasuredThen
		{
			Read,
			Collapsed,
			Detached,
		}

		// A measured block keeps its layout, so its first line's baseline (below the top padding, as BaselineOffset counts it),
		// collapsed or detached, as WinUI keeps its text layout.
		[TestMethod]
		[DataRow(MeasuredThen.Read)]
		[DataRow(MeasuredThen.Collapsed)]
		[DataRow(MeasuredThen.Detached)]
		public async Task When_Measured_BaselineOffset_Is_The_First_Line_Baseline(MeasuredThen then)
		{
			var sut = new TextBlock
			{
				Text = "Hello",
				FontSize = 48,
				Padding = new Thickness(10, 7, 0, 0),
			};
			var root = new StackPanel { Width = 300, Height = 100, Children = { sut } };
			try
			{
				await UITestHelper.Load(root);

				var measured = sut.BaselineOffset;
				Assert.IsTrue(sut.HasTextLayout, "The block has a layout of its own.");
				Assert.AreEqual(sut.LayoutView.FirstLineBaseline, measured, 0.001);
				Assert.IsTrue(measured > 20, $"The 48 px line's baseline, not a default line's: {measured}");

				if (then == MeasuredThen.Collapsed)
				{
					sut.Visibility = Visibility.Collapsed;
				}
				else if (then == MeasuredThen.Detached)
				{
					root.Children.Remove(sut);
				}
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(measured, sut.BaselineOffset);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// The selection edges exist only once the block has a layout of its own.
		[TestMethod]
		[DataRow(NeverMeasured.Detached)]
		[DataRow(NeverMeasured.Collapsed)]
		public async Task When_Never_Measured_Selection_Is_Null(NeverMeasured state)
		{
			var sut = await Create(state);
			try
			{
				sut.IsTextSelectionEnabled = true;

				Assert.IsNull(sut.SelectionStart);
				Assert.IsNull(sut.SelectionEnd);
				Assert.AreEqual(string.Empty, sut.SelectedText);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_Never_Measured_GetCharacterRect_Is_Empty()
		{
			var sut = await Create(NeverMeasured.Detached);

			// Padding included: no position has a place yet.
			var inside = sut.ContentStart.GetPositionAtOffset(2, LogicalDirection.Forward)!;
			foreach (var (pointer, name) in new[] { (sut.ContentStart, "start"), (inside, "inside"), (sut.ContentEnd, "end") })
			{
				Assert.AreEqual(default(Rect), pointer.GetCharacterRect(LogicalDirection.Forward), $"{name}, forward");
				Assert.AreEqual(default(Rect), pointer.GetCharacterRect(LogicalDirection.Backward), $"{name}, backward");
			}
		}

		// A collapsed block in a loaded page is what an automation client meets.
		[TestMethod]
		public async Task When_Never_Measured_TextPattern_Has_No_Bounds_And_Hits_The_Start()
		{
			var sut = await Create(NeverMeasured.Collapsed);
			try
			{
				// CreatePeerForElement gives no peer for a collapsed element.
				var peer = new TextBlockAutomationPeer(sut);
				var provider = peer.GetPattern(PatternInterface.Text) as ITextProvider;
				Assert.IsNotNull(provider);

				Assert.AreEqual("Hello", provider.DocumentRange.GetText(-1));
				provider.DocumentRange.GetBoundingRectangles(out var bounds);
				Assert.IsEmpty(bounds, "The document has no bounds yet.");

				foreach (var point in new[] { new Point(3, 5), new Point(500, 500) })
				{
					var hit = provider.RangeFromPoint(point);
					Assert.AreEqual(string.Empty, hit.GetText(-1), $"{point} is a point");
					Assert.AreEqual(0, hit.CompareEndpoints(TextPatternRangeEndpoint.Start, provider.DocumentRange, TextPatternRangeEndpoint.Start), $"{point} hits the start");
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		private static async Task<TextBlock> Create(NeverMeasured state)
		{
			var sut = new TextBlock
			{
				Text = "Hello",
				FontSize = 48,
				Padding = new Thickness(10, 7, 0, 0),
			};

			if (state == NeverMeasured.Collapsed)
			{
				sut.Visibility = Visibility.Collapsed;
				var root = new StackPanel { Width = 300, Height = 100, Children = { sut } };
				await UITestHelper.Load(root);
				Assert.IsTrue(sut.IsLoaded, "The collapsed block is in the loaded tree.");
			}

			Assert.IsFalse(sut.HasTextLayout, "The block holds the placeholder layout.");
			return sut;
		}
	}
}
