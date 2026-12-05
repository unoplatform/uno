#nullable enable

using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Private.Infrastructure;
using Windows.Foundation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_RichTextBlock_LayoutPerformance
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26833")]
	[DataRow(16, false, false, false)]
	[DataRow(512, false, false, false)]
	[DataRow(512, true, false, false)]
	[DataRow(512, false, true, false)]
	[DataRow(512, true, true, false)]
	[DataRow(512, true, false, true)]
	[DataRow(512, true, true, true)]
	public async Task When_Measuring_And_Arranging_Warm_Layout(int runCount, bool mixedDirection, bool resize, bool distinctRuns)
	{
		var block = new RichTextBlock { FontSize = 16, TextWrapping = TextWrapping.Wrap };
		var paragraph = new Paragraph();
		var text = mixedDirection ? "Uno Platform שלום مرحبا 123 " : "Uno Platform rich text layout 123 ";
		for (var i = 0; i < runCount; i++)
		{
			var runText = distinctRuns
				? $"Uno Platform {(char)('A' + i / 26)}{(char)('A' + i % 26)} שלום{(char)('א' + i / 23)}{(char)('א' + i % 23)} مرحبا{(char)('س' + i / 16)}{(char)('س' + i % 16)} "
				: text;
			paragraph.Inlines.Add(new Run { Text = runText });
		}
		block.Blocks.Add(paragraph);

		await MeasureWarm(block, resize, FormattableString.Invariant($"runs={runCount}, mixedDirection={mixedDirection}, resize={resize}, distinctRuns={distinctRuns}"));
	}

	// Hebrew and Arabic in a right-to-left block: each line reads in one direction.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26833")]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Measuring_And_Arranging_Warm_Right_To_Left_Layout(bool resize)
	{
		var block = new RichTextBlock { FontSize = 16, TextWrapping = TextWrapping.Wrap, FlowDirection = FlowDirection.RightToLeft };
		var paragraph = new Paragraph();
		for (var i = 0; i < 512; i++)
		{
			paragraph.Inlines.Add(new Run { Text = "שלום עולם مرحبا بالعالم " });
		}
		block.Blocks.Add(paragraph);

		await MeasureWarm(block, resize, FormattableString.Invariant($"runs=512, rightToLeft=True, resize={resize}"));
	}

	private static async Task MeasureWarm(RichTextBlock block, bool resize, string description)
	{
		const int warmupCount = 12;
		const int sampleCount = 31;
		var host = new Grid();
		host.Children.Add(block);
		try
		{
			TestServices.WindowHelper.WindowContent = host;
			await TestServices.WindowHelper.WaitForLoaded(host);
			await TestServices.WindowHelper.WaitForIdle();

			for (var i = 0; i < warmupCount; i++)
			{
				MeasureAndArrange(block, i, resize);
			}

			var elapsed = new double[sampleCount];
			var allocated = new long[sampleCount];
			for (var i = 0; i < sampleCount; i++)
			{
				var bytesBefore = GC.GetAllocatedBytesForCurrentThread();
				var started = Stopwatch.GetTimestamp();
				MeasureAndArrange(block, i + warmupCount, resize);
				elapsed[i] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
				allocated[i] = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
			}

			Array.Sort(elapsed);
			Array.Sort(allocated);
			Assert.IsTrue(block.DesiredSize.Height > block.FontSize);
			Console.WriteLine(FormattableString.Invariant(
				$"RichTextBlock warm measure and arrange, {description}: median={elapsed[sampleCount / 2]:F3} ms, managed UI-thread allocation={allocated[sampleCount / 2]} B"));
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26833")]
	[DataRow(16, TextTrimming.None)]
	[DataRow(16, TextTrimming.CharacterEllipsis)]
	[DataRow(64, TextTrimming.None)]
	[DataRow(64, TextTrimming.CharacterEllipsis)]
	[DataRow(64, TextTrimming.WordEllipsis)]
	public async Task When_First_Laying_Out_Hard_Break_Lines(int lineCount, TextTrimming trimming)
	{
		const int warmupCount = 4;
		const int sampleCount = 15;
		const double width = 120;
		var host = new Grid { MinHeight = 1, MinWidth = 1 };
		var elapsed = new double[sampleCount];
		var allocated = new long[sampleCount];
		var trimmedSamples = 0;

		try
		{
			TestServices.WindowHelper.WindowContent = host;
			await TestServices.WindowHelper.WaitForLoaded(host);
			await TestServices.WindowHelper.WaitForIdle();

			for (var i = -warmupCount; i < sampleCount; i++)
			{
				var block = new RichTextBlock
				{
					Width = width,
					FontSize = 16,
					TextWrapping = TextWrapping.NoWrap,
					TextTrimming = trimming,
				};
				var paragraph = new Paragraph();
				for (var line = 0; line < lineCount; line++)
				{
					if (line > 0)
					{
						paragraph.Inlines.Add(new LineBreak());
					}
					paragraph.Inlines.Add(new Run { Text = "Uno Platform rich text layout 123 שלום مرحبا" });
				}
				block.Blocks.Add(paragraph);
				host.Children.Add(block);

				var bytesBefore = GC.GetAllocatedBytesForCurrentThread();
				var started = Stopwatch.GetTimestamp();
				block.Measure(new Size(width, double.PositiveInfinity));
				block.Arrange(new Rect(0, 0, width, block.DesiredSize.Height));
				var time = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
				var bytes = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;

				Assert.IsTrue(block.ActualHeight > lineCount * 8, "The block should have a multiline layout.");
				var isTrimmed = block.IsTextTrimmed;
				host.Children.Remove(block);
				if (i >= 0)
				{
					elapsed[i] = time;
					allocated[i] = bytes;
					trimmedSamples += isTrimmed ? 1 : 0;
				}
			}

			Array.Sort(elapsed);
			Array.Sort(allocated);
			// WinUI and Uno can report different trimming states immediately after explicit layout.
			Console.WriteLine(FormattableString.Invariant(
				$"RichTextBlock first measure and arrange, lines={lineCount}, trimming={trimming}: median={elapsed[sampleCount / 2]:F3} ms, managed UI-thread allocation={allocated[sampleCount / 2]} B, trimmed samples={trimmedSamples}/{sampleCount}"));
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	private static void MeasureAndArrange(RichTextBlock block, int iteration, bool resize)
	{
		// Vary the layout constraint while keeping the document and fonts warm.
		var width = resize ? 400d + iteration * 9 : iteration % 2 == 0 ? 480d : 520d;
		block.Measure(new Size(width, double.PositiveInfinity));
		block.Arrange(new Rect(0, 0, width, block.DesiredSize.Height));
	}
}
