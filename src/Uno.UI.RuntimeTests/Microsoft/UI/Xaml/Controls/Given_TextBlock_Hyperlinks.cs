using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// What adding inlines to a TextBlock costs, and that Text still follows each change.
	[TestClass]
	[RunsOnUIThread]
	public class Given_TextBlock_Hyperlinks
	{
		private static long AllocatedByAddingRuns(int count)
		{
			// One-character runs keep the Text rebuilt on each add, which grows with the text, small next to the rest.
			var runs = Enumerable.Range(0, count).Select(_ => new Run { Text = "a" }).ToArray();
			var SUT = new TextBlock();

			var before = GC.GetAllocatedBytesForCurrentThread();
			foreach (var run in runs)
			{
				SUT.Inlines.Add(run);
			}

			return GC.GetAllocatedBytesForCurrentThread() - before;
		}

		[TestMethod]
		public void When_Inlines_Added_Allocations_Beyond_Text_Grow_Linearly()
		{
			// Each add used to flatten the whole inline tree into new arrays to look for links, about 40 bytes per pair
			// of inlines: adding N inlines allocated in proportion to N². With bytes(n) = a·n + q·n²/2,
			// bytes(2N) - 2·bytes(N) = q·N², so q is what each pair of inlines costs beyond the linear part. Two parts
			// of q remain, which the bound leaves room for: Text, rebuilt on each add so that it raises each change as
			// before (2 bytes per pair with one-character runs), and registering an inline with its parent, which
			// copies the parent's child list (8 bytes per pair).
			const int N = 1000;
			AllocatedByAddingRuns(50); // Warm up.
			var single = AllocatedByAddingRuns(N);
			var twice = AllocatedByAddingRuns(2 * N);

			var perPair = (double)(twice - 2 * single) / ((double)N * N);
			Assert.IsTrue(perPair < 24, $"Adding {2 * N} runs allocated {twice:N0} bytes against {single:N0} for {N}: {perPair:0.0} bytes per pair of runs beyond linear growth.");
		}

		[TestMethod]
		public async Task When_Inlines_Added_Text_Follows_Each_Change()
		{
			var SUT = new TextBlock();
			var seen = new List<string>();
			SUT.RegisterPropertyChangedCallback(TextBlock.TextProperty, (s, _) => seen.Add(((TextBlock)s).Text));
			var target = new TextBlock();
			target.SetBinding(TextBlock.TextProperty, new Binding { Source = SUT, Path = new PropertyPath(nameof(TextBlock.Text)) });

			var span = new Span();
			try
			{
				SUT.Inlines.Add(new Run { Text = "a" });
				Assert.AreEqual("a", SUT.Text);
				SUT.Inlines.Add(new Run { Text = "b" });
				Assert.AreEqual("ab", SUT.Text);
				Assert.AreEqual("ab", target.Text);

				await UITestHelper.Load(SUT);

				SUT.Inlines.Add(span);
				span.Inlines.Add(new Run { Text = "c" });
				Assert.AreEqual("abc", SUT.Text);
				Assert.AreEqual("abc", target.Text);
				SUT.Inlines.Add(new LineBreak());
				Assert.AreEqual("abc\n", SUT.Text);
				SUT.Inlines.RemoveAt(0);
				Assert.AreEqual("bc\n", SUT.Text);
				Assert.AreEqual("bc\n", target.Text);

				CollectionAssert.AreEqual(new[] { "a", "ab", "abc", "abc\n", "bc\n" }, seen.ToArray());
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}
	}
}
