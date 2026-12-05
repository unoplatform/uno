using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Private.Infrastructure;
using Windows.Foundation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_LayoutPerformance
{
	private const int BlockCount = 64;

	private static readonly string[] Words =
	[
		"the", "quick", "brown", "fox", "jumps", "over", "lazy", "dog", "typography", "isn't", "only", "about", "letters",
		"spaces", "punctuation", "and", "way", "words", "fit", "together", "yesterday", "Tom", "wrote", "we'll", "ship",
		"on", "Friday", "after", "review", "AVATAR", "Wavy", "Toyota", "fly", "to", "Taiwan", "Vietnam", "or", "Yemen",
		"settings", "account", "privacy", "network", "download", "update", "available", "storage", "almost", "full",
	];

	// The first layout of new TextBlocks, as a list or a page creates them: the same short or long label in each, labels of
	// recurring words in distinct orders, or wrapped paragraphs of them.
	[TestMethod]
	[DataRow("repeated-short-label")]
	[DataRow("repeated-long-label")]
	[DataRow("distinct-labels")]
	[DataRow("distinct-paragraphs")]
	public async Task When_First_Laying_Out_TextBlocks(string content)
	{
		const int warmupCount = 4;
		const int sampleCount = 15;
		const double width = 300;
		var host = new Grid { MinHeight = 1, MinWidth = 1 };
		var elapsed = new double[sampleCount];
		var allocated = new long[sampleCount];

		try
		{
			TestServices.WindowHelper.WindowContent = host;
			await TestServices.WindowHelper.WaitForLoaded(host);
			await TestServices.WindowHelper.WaitForIdle();

			for (var i = -warmupCount; i < sampleCount; i++)
			{
				var panel = new StackPanel { Width = width };
				for (var block = 0; block < BlockCount; block++)
				{
					panel.Children.Add(new TextBlock
					{
						FontSize = 16,
						TextWrapping = TextWrapping.Wrap,
						Text = GetText(content, (i + warmupCount) * BlockCount + block),
					});
				}
				host.Children.Add(panel);

				var bytesBefore = GC.GetAllocatedBytesForCurrentThread();
				var started = Stopwatch.GetTimestamp();
				panel.Measure(new Size(width, double.PositiveInfinity));
				panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
				var time = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
				var bytes = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;

				Assert.IsTrue(panel.DesiredSize.Height > BlockCount * 8, "Each block should have a line.");
				host.Children.Remove(panel);
				if (i >= 0)
				{
					elapsed[i] = time;
					allocated[i] = bytes;
				}
			}

			Array.Sort(elapsed);
			Array.Sort(allocated);
			Console.WriteLine(FormattableString.Invariant(
				$"TextBlock first measure and arrange, blocks={BlockCount}, content={content}: median={elapsed[sampleCount / 2]:F3} ms, managed UI-thread allocation={allocated[sampleCount / 2]} B"));
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	private static string GetText(string content, int index)
		=> content switch
		{
			"repeated-short-label" => "Save changes",
			"repeated-long-label" => "Save the changes to this document, then close.",
			"distinct-labels" => Sentence(index, 7),
			_ => Sentence(index, 60),
		};

	// Words in an order that differs for each index, with punctuation between some of them.
	private static string Sentence(int index, int wordCount)
		=> string.Concat(Enumerable.Range(0, wordCount).Select(word =>
		{
			var hash = unchecked((uint)index * 0x9E3779B1u ^ (uint)word * 0x85EBCA6Bu);
			hash = unchecked((hash ^ hash >> 15) * 0x2C1B3C6Du);
			hash ^= hash >> 12;
			var value = Words[(int)(hash % (uint)Words.Length)];
			var separator = word == wordCount - 1 ? "." : hash % 5 == 0 ? ", " : " ";
			return word == 0 ? char.ToUpperInvariant(value[0]) + value[1..] + separator : value + separator;
		}));
}
