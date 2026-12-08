using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
#if HAS_UNO
using Uno.UI.DataBinding;
#endif
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// The Text a TextBlock derives from its inlines: what building it costs, and that every reader and every observer
	// sees what it saw when Text was set on each change.
	[TestClass]
	[RunsOnUIThread]
	public class Given_TextBlock_InlinesText
	{
		private const string RunText = "abcdefg ";

		private static Run[] CreateRuns(int count, string text) => Enumerable.Range(0, count).Select(_ => new Run { Text = text }).ToArray();

		private static long AllocatedByAddingRuns(TextBlock textBlock, Run[] runs)
		{
			var before = GC.GetAllocatedBytesForCurrentThread();
			foreach (var run in runs)
			{
				textBlock.Inlines.Add(run);
			}

			return GC.GetAllocatedBytesForCurrentThread() - before;
		}

		private static double BytesPerPairBeyondLinear(Func<TextBlock> create, int n)
		{
			// With bytes(n) = a·n + q·n²/2, bytes(2n) - 2·bytes(n) = q·n², so q is what each pair of inlines costs beyond
			// the linear part.
#if __SKIA__
			// An automation listener, which an earlier accessibility test may leave on, observes Text.
			AutomationPeer.TestAutomationPeerListener = new CapturingListener { Listening = false };
			try
#endif
			{
				AllocatedByAddingRuns(create(), CreateRuns(50, RunText)); // Warm up.
				var single = AllocatedByAddingRuns(create(), CreateRuns(n, RunText));
				var twice = AllocatedByAddingRuns(create(), CreateRuns(2 * n, RunText));
				return (double)(twice - 2 * single) / ((double)n * n);
			}
#if __SKIA__
			finally
			{
				AutomationPeer.TestAutomationPeerListener = null;
			}
#endif
		}

		[TestMethod]
		public void When_Inlines_Added_Allocations_Grow_Linearly()
		{
			// Each add used to build the whole text, 16 bytes per pair of 8-character runs, and to flatten the inline tree
			// into new arrays to look for links, about 40 more. What remains is registering an inline with its parent,
			// which copies the parent's child list (8 bytes per pair), which the bound leaves room for.
			const int N = 1000;
			var perPair = BytesPerPairBeyondLinear(() => new TextBlock(), N);
			Assert.IsTrue(perPair < 12, $"{perPair:0.0} bytes per pair of runs beyond linear growth.");
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Uno's own: on WinUI an add raises no Text change.
		public void When_Text_Observed_Each_Add_Builds_It()
		{
			// With a callback on Text, each add raises its change, which carries the whole text: what that costs beyond an
			// unobserved add is the text's characters, 2 bytes each, so 2 bytes per pair of runs per character of a run.
			const int N = 1000;
			var unobserved = BytesPerPairBeyondLinear(() => new TextBlock(), N);
			var observed = BytesPerPairBeyondLinear(
				() =>
				{
					var textBlock = new TextBlock();
					textBlock.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => { });
					return textBlock;
				},
				N);

			var text = 2.0 * RunText.Length;
			var extra = observed - unobserved;
			Assert.IsTrue(extra > 0.75 * text && extra < 2 * text, $"Observed: {observed:0.0} bytes per pair of runs beyond linear growth, unobserved: {unobserved:0.0}; the text alone is {text:0.0}.");
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Uno's own: on WinUI an add raises no Text change.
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

		private static TextBlock CreateWithTwoRuns()
		{
			var textBlock = new TextBlock();
			textBlock.Inlines.Add(new Run { Text = "a" });
			textBlock.Inlines.Add(new Run { Text = "b" });
			return textBlock;
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Uno's own: on WinUI an add writes no local Text.
		public async Task When_Inlines_Added_Every_Reader_Sees_The_Text()
		{
			var SUT = CreateWithTwoRuns();
			Assert.AreEqual("ab", SUT.GetValue(TextBlock.TextProperty));

			SUT = CreateWithTwoRuns();
			Assert.AreEqual("ab", SUT.ReadLocalValue(TextBlock.TextProperty));

			SUT = CreateWithTwoRuns();
			Assert.AreEqual("ab", SUT.GetAnimationBaseValue(TextBlock.TextProperty));

			SUT = CreateWithTwoRuns();
			Assert.AreEqual("ab", SUT.Text);

			SUT = CreateWithTwoRuns();
			var target = new TextBlock();
			target.SetBinding(TextBlock.TextProperty, new Binding { Source = SUT, Path = new PropertyPath(nameof(TextBlock.Text)) });
			Assert.AreEqual("ab", target.Text, "A binding made after the adds");
			SUT.Inlines.Add(new Run { Text = "c" });
			Assert.AreEqual("abc", target.Text, "A binding made after the adds, then an add");

			SUT = CreateWithTwoRuns();
			try
			{
				await UITestHelper.Load(SUT);
				SUT.Inlines.Add(new Run { Text = "c" });
				var peer = FrameworkElementAutomationPeer.CreatePeerForElement(SUT);
				Assert.AreEqual("abc", peer.GetName(), "The automation peer's name");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Uno's own: on WinUI an add raises no Text change.
		public void When_Observer_Attaches_After_Adds_Its_First_Change_Starts_From_The_Current_Text()
		{
			var SUT = CreateWithTwoRuns();
			var values = new List<object>();
			SUT.RegisterPropertyChangedCallback(TextBlock.TextProperty, (s, dp) => values.Add(s.GetValue(dp)));
			SUT.Inlines.Add(new Run { Text = "c" });
			SUT.Inlines.RemoveAt(2);

			CollectionAssert.AreEqual(new[] { "abc", "ab" }, values.ToArray());

#if HAS_UNO
			// The old value too, through the callback Uno's bindings use.
			SUT = CreateWithTwoRuns();
			var detailed = new List<(object Old, object New)>();
			using var registration = SUT.RegisterPropertyChangedCallback(TextBlock.TextProperty, (PropertyChangedCallback)((s, e) => detailed.Add((e.OldValue, e.NewValue))));
			SUT.Inlines.Add(new Run { Text = "c" });
			SUT.Inlines.Add(new Run { Text = "d" });
			CollectionAssert.AreEqual(new[] { ((object)"ab", (object)"abc"), ("abc", "abcd") }, detailed.ToArray());

			// A callback on every property.
			SUT = CreateWithTwoRuns();
			var all = new List<(object Old, object New)>();
			using var allRegistration = SUT.RegisterPropertyChangedCallback(
				(ExplicitPropertyChangedCallback)((_, property, e) =>
				{
					if (property == TextBlock.TextProperty)
					{
						all.Add((e.OldValue, e.NewValue));
					}
				}));
			SUT.Inlines.Add(new Run { Text = "c" });
			CollectionAssert.AreEqual(new[] { ((object)"ab", (object)"abc") }, all.ToArray());
#endif
		}

		// Each sequence, then the Text, the number of inlines and the local value it leaves, as when Text was set on each
		// change of the inlines.
		public static IEnumerable<object[]> Sequences()
		{
			// These leave the same on WinUI.
			yield return new object[] { "set Text x, add a", "xa", 2, "xa" };
			yield return new object[] { "add a, add b, set Text y", "y", 1, "y" };
			yield return new object[] { "style s, add a, add b, clear Text", "s", 1, null! };
		}

		public static IEnumerable<object[]> UnoSequences()
		{
			yield return new object[] { "add a, add b", "ab", 2, "ab" };
			yield return new object[] { "add a, add b, clear Text", "", 0, null! };
			yield return new object[] { "add a, add b, set Text ab", "ab", 2, "ab" };
			yield return new object[] { "style s, add a, add b", "sab", 3, "sab" };
			yield return new object[] { "add a, add b, style s", "ab", 2, "ab" };
			yield return new object[] { "add a, add b, remove first", "b", 1, "b" };
			yield return new object[] { "add a, add span b, add c to span", "abc", 2, "abc" };
		}

		[TestMethod]
		[DynamicData(nameof(Sequences))]
		public void When_Inlines_And_Text_Change_In_Sequence(string sequence, string text, int inlineCount, string? localValue)
			=> RunSequence(sequence, text, inlineCount, localValue);

		[TestMethod]
		[DynamicData(nameof(UnoSequences))]
		// Uno's own: on WinUI an add writes no local Text, and a set, clear or style of Text after adds always replaces the inlines.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public void When_Inlines_And_Text_Change_In_Sequence_Uno(string sequence, string text, int inlineCount, string? localValue)
			=> RunSequence(sequence, text, inlineCount, localValue);

		private static void RunSequence(string sequence, string text, int inlineCount, string? localValue)
		{
			var SUT = new TextBlock();
			Span? span = null;
			foreach (var step in sequence.Split(", "))
			{
				switch (step)
				{
					case "add a": SUT.Inlines.Add(new Run { Text = "a" }); break;
					case "add b": SUT.Inlines.Add(new Run { Text = "b" }); break;
					case "add span b":
						span = new Span();
						span.Inlines.Add(new Run { Text = "b" });
						SUT.Inlines.Add(span);
						break;
					case "add c to span": span!.Inlines.Add(new Run { Text = "c" }); break;
					case "remove first": SUT.Inlines.RemoveAt(0); break;
					case "clear Text": SUT.ClearValue(TextBlock.TextProperty); break;
					case "set Text x": SUT.Text = "x"; break;
					case "set Text y": SUT.Text = "y"; break;
					case "set Text ab": SUT.Text = "ab"; break;
					case "style s":
						var style = new Style(typeof(TextBlock));
						style.Setters.Add(new Setter(TextBlock.TextProperty, "s"));
						SUT.Style = style;
						break;
					default: throw new InvalidOperationException(step);
				}
			}

			Assert.AreEqual(inlineCount, SUT.Inlines.Count, "Inlines.Count");
			var local = SUT.ReadLocalValue(TextBlock.TextProperty);
			Assert.AreEqual(localValue ?? DependencyProperty.UnsetValue, local, "ReadLocalValue");
			Assert.AreEqual(text, SUT.Text, "Text");
		}

#if HAS_UNO
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)] // No second thread to read from.
		public async Task When_Text_Read_Off_The_UI_Thread_It_Gets_The_Last_Written_Text()
		{
			// Off the UI thread, a read doesn't build the text from inlines the UI thread may be changing, and doesn't write
			// Text: it gets the value last written, and Text stays pending. (WinUI throws for any access off the UI thread.)
#if __SKIA__
			AutomationPeer.TestAutomationPeerListener = new CapturingListener { Listening = false };
			try
#endif
			{
				var SUT = CreateWithTwoRuns(); // The first run sets Text to "a"; the second is deferred.
				var offThread = await Task.Run(() => (SUT.Text, SUT.ReadLocalValue(TextBlock.TextProperty)));

				Assert.AreEqual(("a", (object)"a"), offThread);
				Assert.AreEqual("ab", SUT.Text);
			}
#if __SKIA__
			finally
			{
				AutomationPeer.TestAutomationPeerListener = null;
			}
#endif
		}

		[TestMethod]
		public async Task When_Text_Has_A_Theme_Resource_It_Is_Observed()
		{
			// Setting Text locally drops its theme resource reference, so an add can't defer the set: a later theme change
			// would otherwise bring the resource back over the inlines.
			var SUT = (TextBlock)Microsoft.UI.Xaml.Markup.XamlReader.Load(
				"""
				<TextBlock xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
						   xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
						   Text="{ThemeResource Label}">
					<TextBlock.Resources>
						<ResourceDictionary>
							<ResourceDictionary.ThemeDictionaries>
								<ResourceDictionary x:Key="Light"><x:String x:Key="Label">Light</x:String></ResourceDictionary>
								<ResourceDictionary x:Key="Dark"><x:String x:Key="Label">Dark</x:String></ResourceDictionary>
							</ResourceDictionary.ThemeDictionaries>
						</ResourceDictionary>
					</TextBlock.Resources>
				</TextBlock>
				""");
			try
			{
				await UITestHelper.Load(SUT);
				Assert.AreEqual("Light", SUT.Text);
				Assert.IsTrue(SUT.HasPropertyObservers(TextBlock.TextProperty), "A theme resource on Text observes it");

				SUT.Inlines.Add(new Run { Text = "a" });
				SUT.Inlines.Add(new Run { Text = "b" });
				using (ThemeHelper.UseDarkTheme())
				{
					await WindowHelper.WaitForIdle();
					Assert.AreEqual("Lightab", SUT.Text);
					Assert.AreEqual(3, SUT.Inlines.Count);
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public void When_Selection_Made_After_Adds_Next_Change_Resets_It()
		{
			// Removing the second run brings the text back to the first one's: still a change from "ab".
			var SUT = new TextBlock { IsTextSelectionEnabled = true };
			SUT.Inlines.Add(new Run { Text = "a" });
			SUT.Inlines.Add(new Run { Text = "b" });
			SUT.Selection = new TextBlock.Range(0, 1);
			SUT.Inlines.RemoveAt(1);

			Assert.AreEqual(new TextBlock.Range(0, 0), SUT.Selection);
			Assert.AreEqual("a", SUT.Text);
		}
#endif

#if __SKIA__
		[TestMethod]
		public async Task When_Automation_Listens_Each_Add_Raises_Its_Events()
		{
			var listener = new CapturingListener();
			AutomationPeer.TestAutomationPeerListener = listener;
			var SUT = new TextBlock { Width = 100, Height = 20 };
			AutomationProperties.SetLiveSetting(SUT, AutomationLiveSetting.Polite);
			try
			{
				// Empty, it is 0 wide whatever its Width (WinUI's ActualWidth is the text's own).
				await UITestHelper.Load(SUT, x => x.IsLoaded);
				var peer = FrameworkElementAutomationPeer.CreatePeerForElement(SUT);
				SUT.Inlines.Add(new Run { Text = "a" });
				SUT.Inlines.Add(new Run { Text = "b" });
				SUT.Inlines.Add(new Run { Text = "c" });

				var names = listener.Changes.Where(c => c.Property == AutomationElementIdentifiers.NameProperty).Select(c => ((string)c.OldValue, (string)c.NewValue)).ToArray();
				CollectionAssert.AreEqual(new[] { ("", "a"), ("a", "ab"), ("ab", "abc") }, names);
				Assert.AreEqual(3, listener.LiveRegionChanges);
			}
			finally
			{
				AutomationPeer.TestAutomationPeerListener = null;
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_Automation_Starts_Listening_After_Adds_Next_Add_Raises_Its_Name_Change()
		{
			// The client could only know the name by reading it, which builds the text; without that, the old value of
			// the event is the last text anything read.
			var SUT = new TextBlock { Width = 100, Height = 20 };
			var listener = new CapturingListener { Listening = false };
			AutomationPeer.TestAutomationPeerListener = listener;
			try
			{
				// Empty, it is 0 wide whatever its Width (WinUI's ActualWidth is the text's own).
				await UITestHelper.Load(SUT, x => x.IsLoaded);
				SUT.Inlines.Add(new Run { Text = "a" });
				SUT.Inlines.Add(new Run { Text = "b" });
				listener.Listening = true;
				SUT.Inlines.Add(new Run { Text = "c" });

				var names = listener.Changes.Where(c => c.Property == AutomationElementIdentifiers.NameProperty).Select(c => (string)c.NewValue).ToArray();
				CollectionAssert.AreEqual(new[] { "abc" }, names);
			}
			finally
			{
				AutomationPeer.TestAutomationPeerListener = null;
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public void When_LiveSetting_Set_After_Adds_Next_Change_Raises_LiveRegionChanged()
		{
			// Removing the second run brings the text back to the first one's: still a change from "ab".
			var SUT = CreateWithTwoRuns();
			var listener = new CapturingListener { Listening = false };
			AutomationPeer.TestAutomationPeerListener = listener;
			try
			{
				AutomationProperties.SetLiveSetting(SUT, AutomationLiveSetting.Polite);
				listener.Listening = true;
				SUT.Inlines.RemoveAt(1);

				Assert.AreEqual(1, listener.LiveRegionChanges);
				Assert.AreEqual("a", SUT.Text);
			}
			finally
			{
				AutomationPeer.TestAutomationPeerListener = null;
			}
		}

		[TestMethod]
		public void When_LiveSetting_Cleared_Then_Set_Again_After_Adds_Next_Change_Raises_LiveRegionChanged()
		{
			// Cleared, the block defers again, so "abc" is pending when the setting comes back. Removing "c" returns to the
			// "ab" the first setting wrote: still a change from "abc".
			var SUT = CreateWithTwoRuns();
			var listener = new CapturingListener { Listening = false };
			AutomationPeer.TestAutomationPeerListener = listener;
			try
			{
				AutomationProperties.SetLiveSetting(SUT, AutomationLiveSetting.Polite);
				SUT.ClearValue(AutomationProperties.LiveSettingProperty);
				SUT.Inlines.Add(new Run { Text = "c" });
				AutomationProperties.SetLiveSetting(SUT, AutomationLiveSetting.Assertive);
				listener.Listening = true;
				SUT.Inlines.RemoveAt(2);

				Assert.AreEqual(1, listener.LiveRegionChanges);
				Assert.AreEqual("ab", SUT.Text);
			}
			finally
			{
				AutomationPeer.TestAutomationPeerListener = null;
			}
		}

		private sealed class CapturingListener : IAutomationPeerListener
		{
			public bool Listening { get; set; } = true;

			public List<(AutomationPeer Peer, AutomationProperty Property, object OldValue, object NewValue)> Changes { get; } = new();

			public int LiveRegionChanges { get; private set; }

			public bool ListenerExistsHelper(AutomationEvents eventId) => Listening;

			public void OnAutomationEvent(AutomationPeer peer, AutomationEvents eventId) => Count(eventId);

			public void NotifyAutomationEvent(AutomationPeer peer, AutomationEvents eventId) => Count(eventId);

			private void Count(AutomationEvents eventId)
			{
				if (eventId == AutomationEvents.LiveRegionChanged)
				{
					LiveRegionChanges++;
				}
			}

			public void NotifyStructureChangedEvent(AutomationPeer peer, AutomationStructureChangeType structureChangeType, AutomationPeer? child) { }

			public void NotifyInvalidatePeer(AutomationPeer peer) { }

			public void NotifyPropertyChangedEvent(AutomationPeer peer, AutomationProperty automationProperty, object oldValue, object newValue)
				=> Changes.Add((peer, automationProperty, oldValue, newValue));

			public void NotifyNotificationEvent(AutomationPeer peer, AutomationNotificationKind notificationKind, AutomationNotificationProcessing notificationProcessing, string displayString, string activityId) { }

			public void NotifyTextEditTextChangedEvent(AutomationPeer peer, AutomationTextEditChangeType changeType, IReadOnlyList<string> changedData) { }
		}
#endif
	}
}
