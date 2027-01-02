using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Runtime.CompilerServices;

using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MUXControlsTestApp.Utilities;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Uno.Disposables;
using Uno.Extensions;

using static Private.Infrastructure.TestServices;
using static Microsoft.UI.Xaml.Controls.AutoSuggestionBoxTextChangeReason;
using SamplesApp.UITests;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Combinatorial.MSTest;

#if __SKIA__
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Uno.UI.Extensions;
#endif

#if WINAPPSDK
using Windows.UI.Input.Preview.Injection;
#endif

#if __APPLE_UIKIT__
using UIKit;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_AutoSuggestBox
	{
#if !WINAPPSDK
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/15662")]
		public async Task When_SymbolIcon_Verify_Size()
		{
			var SUT = new AutoSuggestBox()
			{
				QueryIcon = new SymbolIcon(Symbol.Home),
			};

			await UITestHelper.Load(SUT);

			var expectedGlyph = SymbolIcon.ConvertSymbolValueToGlyph((int)Symbol.Home);

#if __SKIA__
			var tb = SUT.FindChildren<TextBlock>().Single(tb => tb.Text.Length == 1 && tb.Text[0] == expectedGlyph);
#else
			var tb = (TextBlock)SUT.EnumerateRawDescendants().SingleOrDefault(c => c is TextBlock textBlock && textBlock.Text.Length == 1 && textBlock.Text[0] == expectedGlyph);
#endif

			Assert.AreEqual(12, tb.FontSize);

			var tbBounds = tb.GetAbsoluteBounds();

			// 12, 12 is the right behavior here.
			Assert.AreEqual(new Size(12, 12), new Size(tbBounds.Width, tbBounds.Height));
		}
#endif

#if !WINAPPSDK // GetTemplateChild is protected in UWP while public in Uno.
		[TestMethod]
		public async Task When_Text_Changed_Should_Reflect_In_DataTemplate_TextBox()
		{
			var SUT = new AutoSuggestBox();
			SUT.Text = "New text..";
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();
			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			textBox.Text.Should().Be("New text..");
		}

		[TestMethod]
		public async Task When_Text_Changed_And_Not_Focused_Should_Not_Open_Suggestion_List()
		{
			var SUT = new AutoSuggestBox();
			SUT.ItemsSource = new List<string>() { "ab", "abc", "abcde" };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			textBox.IsFocused.Should().BeFalse();
			SUT.Text = "a";
			SUT.IsSuggestionListOpen.Should().BeFalse();
		}

		[TestMethod]
		public async Task When_Text_Changed_And_Focused_Should_Open_Suggestion_List()
		{
			var SUT = new AutoSuggestBox();
			SUT.ItemsSource = new List<string>() { "ab", "abc", "abcde" };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			SUT.Focus(FocusState.Programmatic);
			textBox.IsFocused.Should().BeTrue();
			SUT.Text = "a";
			SUT.IsSuggestionListOpen.Should().BeFalse();
			await WindowHelper.WaitForIdle();
			SUT.IsSuggestionListOpen.Should().BeTrue();
		}

#if __SKIA__
		[TestMethod]
		public async Task When_ItemsSource_Changes_Then_SuggestionsList_Raises_LayoutInvalidated()
		{
			var items = new ObservableCollection<string> { "first" };
			var sut = new AutoSuggestBox { ItemsSource = items };
			var listener = new LayoutInvalidatedListener();
			var previous = AutomationPeer.TestAutomationPeerListener;

			try
			{
				AutomationPeer.TestAutomationPeerListener = listener;

				items.Add("before-template");
				Assert.AreEqual(0, listener.EventCount, "No event should be raised before the suggestions list part exists.");

				await UITestHelper.Load(sut);
				listener.Reset();

				items.Add("after-template");
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(1, listener.EventCount, "The suggestions list should raise one layout invalidation.");
				var suggestionsList = (ListView)sut.GetTemplateChild("SuggestionsList");
				Assert.AreSame(FrameworkElementAutomationPeer.CreatePeerForElement(suggestionsList), listener.LastPeer);
			}
			finally
			{
				AutomationPeer.TestAutomationPeerListener = previous;
				WindowHelper.WindowContent = null;
			}
		}
#endif

		[TestMethod]
		public async Task When_Text_Changed_UserInput()
		{
			var SUT = new AutoSuggestBox();
			SUT.ItemsSource = new List<string>() { "ab", "abc", "abcde" };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();
			bool eventRaised = false;
			AutoSuggestionBoxTextChangeReason? reason = null;
			SUT.TextChanged += (s, e) =>
			{
				reason = e.Reason;
				eventRaised = true;
			};
			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			SUT.Focus(FocusState.Programmatic);
			textBox.ProcessTextInput("something");

			await WindowHelper.WaitFor(() => eventRaised);
			Assert.AreEqual(AutoSuggestionBoxTextChangeReason.UserInput, reason);
		}

		[TestMethod]
#if !__SKIA__
		[Ignore("This test specifically tests the skia-rendered TextBox")]
#endif
		public async Task When_Text_Changed_UserInput_Skia()
		{
			using var _ = Disposable.Create(() =>
			{
				VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot).ForEach(p => p.IsOpen = false);
			});

			var SUT = new AutoSuggestBox();
			SUT.ItemsSource = new List<string>() { "ab", "abc", "abcde" };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();
			bool eventRaised = false;
			AutoSuggestionBoxTextChangeReason? reason = null;
			SUT.TextChanged += (s, e) =>
			{
				reason = e.Reason;
				eventRaised = true;
			};
			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			var popup = (Popup)SUT.GetTemplateChild("SuggestionsPopup");
			textBox.Focus(FocusState.Programmatic);
			await KeyboardHelper.PressKeySequence("$d$_a#$u$_a");

			await WindowHelper.WaitFor(() => eventRaised);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(eventRaised);
			Assert.IsTrue(popup.IsOpen);
			Assert.AreEqual(AutoSuggestionBoxTextChangeReason.UserInput, reason);
		}

		[TestMethod]
#if !__SKIA__
		[Ignore("The test is not playing nicely with KeyboardHelper on non-skia.")]
#endif
		public async Task When_Keyboard_Navigation_Scrolls_SuggestionsList()
		{
			var SUT = new AutoSuggestBox();
			SUT.ItemsSource = Enumerable.Range(0, 20).Select(i => $"a{i}").ToList();

			await UITestHelper.Load(SUT);

			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			var popup = (Popup)SUT.GetTemplateChild("SuggestionsPopup");

			textBox.Focus(FocusState.Programmatic);
			await KeyboardHelper.InputText("a");
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(popup.IsOpen);

			var sv = popup.Child.FindVisualChildByType<ScrollViewer>();
			Assert.AreEqual(0, sv.VerticalOffset);
			for (int i = 0; i < 10; i++)
			{
				await KeyboardHelper.Down();
				await WindowHelper.WaitForIdle();
			}
			Assert.AreNotEqual(0, sv.VerticalOffset);
		}

		[TestMethod]
		public async Task When_Size_Changes_SuggestionsList_Size_Also_Changes()
		{
			var SUT = new AutoSuggestBox();
			SUT.ItemsSource = Enumerable.Range(0, 20).Select(i => $"a{i}").ToList();
			var border = new Border
			{
				Child = SUT,
				Width = 40
			};

			await UITestHelper.Load(border);

			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			var popup = (Popup)SUT.GetTemplateChild("SuggestionsPopup");

			textBox.Focus(FocusState.Programmatic);
#if __SKIA__
			await KeyboardHelper.InputText("a");
#else
			textBox.ProcessTextInput("a");
#endif
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(popup.IsOpen);

			var sv = popup.Child.FindVisualChildByType<ScrollViewer>();
			var initialWidth = sv.ActualWidth;

			border.Width = 100;
			await WindowHelper.WaitForIdle();

			Assert.IsLessThan(sv.ActualWidth, initialWidth);
		}

		[TestMethod]
		// Clipboard is currently not available on skia-WASM
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
		[PlatformSensitive]
		public async Task When_UserInput_Paste()
		{
#if __SKIA__
			if (!Uno.Foundation.Extensibility.ApiExtensibility.IsRegistered<Uno.ApplicationModel.DataTransfer.IClipboardExtension>())
			{
				Assert.Inconclusive("Platform does not support clipboard operations.");
			}
#endif

			using var _ = Disposable.Create(() =>
			{
				VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot).ForEach(p => p.IsOpen = false);
			});

			var SUT = new AutoSuggestBox();
			SUT.ItemsSource = new List<string>() { "ab", "abc", "abcde" };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();
			bool eventRaised = false;
			AutoSuggestionBoxTextChangeReason? reason = null;
			SUT.TextChanged += (s, e) =>
			{
				reason = e.Reason;
				eventRaised = true;
			};
			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			var popup = (Popup)SUT.GetTemplateChild("SuggestionsPopup");
			textBox.Focus(FocusState.Programmatic);
			await KeyboardHelper.PressKeySequence("$d$_a#$u$_a");

			var dataPackage = new DataPackage();
			dataPackage.SetText("a");
			Clipboard.SetContent(dataPackage);

			eventRaised = false;
			textBox.PasteFromClipboard();

			await WindowHelper.WaitFor(() => eventRaised);
			Assert.IsTrue(popup.IsOpen);
			Assert.AreEqual(AutoSuggestionBoxTextChangeReason.UserInput, reason);
		}

		[TestMethod]
		// Clipboard is currently not available on skia-WASM
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
#if !__SKIA__
		[Ignore("This test specifically tests the skia-rendered TextBox")]
#endif
		public async Task When_UserInput_Undo_Redo()
		{
			using var _ = Disposable.Create(() =>
			{
				VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot).ForEach(p => p.IsOpen = false);
			});

			var SUT = new AutoSuggestBox();
			SUT.ItemsSource = new List<string>() { "ab", "abc", "abcde" };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();
			bool eventRaised = false;
			AutoSuggestionBoxTextChangeReason? reason = null;
			SUT.TextChanged += (s, e) =>
			{
				reason = e.Reason;
				eventRaised = true;
			};
			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			var popup = (Popup)SUT.GetTemplateChild("SuggestionsPopup");
			textBox.Focus(FocusState.Programmatic);
			await KeyboardHelper.PressKeySequence("$d$_a#$u$_a");

			var dataPackage = new DataPackage();
			dataPackage.SetText("a");
			Clipboard.SetContent(dataPackage);

			await KeyboardHelper.PressKeySequence("$d$_a#$u$_a");
			await WindowHelper.WaitForIdle();

			await KeyboardHelper.Escape(); // close the popup
			await WindowHelper.WaitForIdle();
			Assert.IsFalse(popup.IsOpen);

			eventRaised = false;
			textBox.Undo();

			await WindowHelper.WaitFor(() => eventRaised);
			Assert.IsTrue(popup.IsOpen);
			Assert.AreEqual(AutoSuggestionBoxTextChangeReason.UserInput, reason);

			eventRaised = default;
			reason = default;

			await KeyboardHelper.Escape(); // close the popup
			await WindowHelper.WaitForIdle();
			Assert.IsFalse(popup.IsOpen);

			textBox.Redo();

			await WindowHelper.WaitFor(() => eventRaised);
			Assert.IsTrue(popup.IsOpen);
			Assert.AreEqual(AutoSuggestionBoxTextChangeReason.UserInput, reason);
		}

		[TestMethod]
		public async Task When_Text_Changed_Programmatic()
		{
			var SUT = new AutoSuggestBox();
			SUT.ItemsSource = new List<string>() { "ab", "abc", "abcde" };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();
			bool eventRaised = false;
			AutoSuggestionBoxTextChangeReason? reason = null;
			SUT.TextChanged += (s, e) =>
			{
				reason = e.Reason;
				eventRaised = true;
			};
			SUT.Focus(FocusState.Programmatic);
			SUT.Text = "stuff";

			await WindowHelper.WaitFor(() => eventRaised);
			Assert.AreEqual(AutoSuggestionBoxTextChangeReason.ProgrammaticChange, reason);
		}

		[TestMethod]
		public async Task When_Text_Changed_SuggestionChosen()
		{
			var SUT = new AutoSuggestBox();
			SUT.ItemsSource = new List<string>() { "ab", "abc", "abcde" };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();
			bool eventRaised = false;
			AutoSuggestionBoxTextChangeReason? reason = null;
			SUT.TextChanged += (s, e) =>
			{
				reason = e.Reason;
				eventRaised = true;
			};
			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			SUT.Focus(FocusState.Programmatic);

			// Simulate choosing a suggestion by selecting an item in the suggestion list.
			// The old pre-port API had ChoseItem("ab") which no longer exists.
			var suggestionsList = (ListView)SUT.GetTemplateChild("SuggestionsList");
			suggestionsList.SelectedIndex = 0; // selects "ab"

			await WindowHelper.WaitFor(() => eventRaised);
			Assert.AreEqual(AutoSuggestionBoxTextChangeReason.SuggestionChosen, reason);
		}

		[TestMethod]
		public async Task When_Text_Changed_Sequence()
		{
			var SUT = new AutoSuggestBox()
			{
				ItemsSource = new List<string>() { "ab", "abc", "abcde" }
			};
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			var suggestionsList = (ListView)SUT.GetTemplateChild("SuggestionsList");

			var expectations = new List<AutoSuggestionBoxTextChangeReason>();
			var reasons = new List<AutoSuggestionBoxTextChangeReason>();
			SUT.TextChanged += (s, e) =>
			{
				if (e.Reason != UserInput || reasons.Count == 0 || reasons[^1] != UserInput)
				{
					reasons.Add(e.Reason);
				}
			};

			// Simulate choosing a suggestion by selecting an item in the suggestion list.
			// The old pre-port API had ChoseItem("ab") which no longer exists.
			expectations.Add(SuggestionChosen);
			SUT.Focus(FocusState.Programmatic);
			suggestionsList.SelectedIndex = -1;
			suggestionsList.SelectedIndex = 0; // selects "ab"
			await WindowHelper.WaitFor(() => reasons.Count == expectations.Count);

			expectations.Add(ProgrammaticChange);
			SUT.Text = "other";
			await WindowHelper.WaitFor(() => reasons.Count == expectations.Count);

			expectations.Add(UserInput);
			SUT.Focus(FocusState.Programmatic);
#if __SKIA__
			await InputUserText(textBox, "manual");
#else
			textBox.ProcessTextInput("manual");
#endif
			await WindowHelper.WaitFor(() => reasons.Count == expectations.Count);

			expectations.Add(SuggestionChosen);
			suggestionsList.SelectedIndex = -1;
			suggestionsList.SelectedIndex = 0; // selects "ab"
			await WindowHelper.WaitFor(() => reasons.Count == expectations.Count);

			expectations.Add(UserInput);
			SUT.Focus(FocusState.Programmatic);
#if __SKIA__
			await InputUserText(textBox, "manual");
#else
			textBox.ProcessTextInput("manual");
#endif
			await WindowHelper.WaitFor(() => reasons.Count == expectations.Count);

			expectations.Add(ProgrammaticChange);
			SUT.Focus(FocusState.Programmatic);
			SUT.Text = "other";
			await WindowHelper.WaitFor(() => reasons.Count == expectations.Count);

			expectations.Add(SuggestionChosen);
			suggestionsList.SelectedIndex = -1;
			suggestionsList.SelectedIndex = 0; // selects "ab"
			await WindowHelper.WaitFor(() => reasons.Count == expectations.Count);

			CollectionAssert.AreEqual(expectations, reasons, string.Join("; ",
				$"expectations[{expectations.Count}]: {string.Join(",", expectations)}",
				$"actual[{reasons.Count}]: {string.Join(",", reasons)}"
			));

#if __SKIA__
			static async Task InputUserText(TextBox textBox, string text)
			{
				if (OperatingSystem.IsIOS())
				{
					textBox.ProcessTextInput(text);
					return;
				}

				foreach (var character in text)
				{
					await KeyboardHelper.InputText(character.ToString());
					await Task.Delay(250);
				}
			}
#endif
		}

		[TestMethod]
#if !__SKIA__
		[Ignore("KeyboardHelper navigation only works on Skia.")]
#endif
		public async Task When_Selecting_Suggest_With_UpDown_Key()
		{
			AutoSuggestBox SUT = new AutoSuggestBox();
			string[] suggestions = { "a1", "a2", "b1", "b2" };
			string userInputText = null;
			SUT.TextChanged += (s, e) =>
			{
				if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
				{
					s.ItemsSource = suggestions.Where(i => i.StartsWith(s.Text));
					userInputText = s.Text;
				}
			};
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			SUT.Focus(FocusState.Programmatic);

			// Type "a" to trigger TextChanged which filters suggestions and opens popup.
			userInputText = null;
			await KeyboardHelper.InputText("a", textBox);
			await WindowHelper.WaitFor(() => userInputText == "a");
			await WindowHelper.WaitForIdle();

			// Navigate down through filtered suggestions (a1, a2).
			await KeyboardHelper.Down(textBox);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("a1", SUT.Text);
			await KeyboardHelper.Down(textBox);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("a2", SUT.Text);

			// Type "b" to get new filtered suggestions (b1, b2).
			userInputText = null;
			textBox.SelectAll();
			await KeyboardHelper.InputText("b", textBox);
			await WindowHelper.WaitFor(() => userInputText == "b");
			await WindowHelper.WaitForIdle();

			// Navigate down through new filtered suggestions.
			await KeyboardHelper.Down(textBox);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("b1", SUT.Text);
			await KeyboardHelper.Down(textBox);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("b2", SUT.Text);
		}

		[TestMethod]
		public async Task When_Submitting_After_Typing_Text()
		{
			var SUT = new AutoSuggestBox();
			SUT.QuerySubmitted += (s, e) =>
			{
				Assert.IsNull(e.ChosenSuggestion);
			};
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();
			SUT.ItemsSource = new List<string>() { "ab", "abc", "abcde" };
			await WindowHelper.WaitForIdle();
			SUT.Focus(FocusState.Programmatic);
			SUT.Text = "abc";
			await WindowHelper.WaitForIdle();
			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
		}

		[TestMethod]
		public async Task When_Using_Custom_ItemContainerStyle()
		{
			AutoSuggestBox SUT = new AutoSuggestBox
			{
				ItemContainerStyle = new Style(typeof(ListViewItem))
				{
					Setters =
								{
									new Setter(Control.HorizontalAlignmentProperty, HorizontalAlignment.Stretch),
								},
				}
			};
			string[] suggestions = { "a1", "a2", "b1", "b2" };
			SUT.TextChanged += (s, e) =>
			{
				if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
				{
					s.ItemsSource = suggestions.Where(i => i.StartsWith(s.Text));
				}
			};
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();
			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			var listView = (ListView)SUT.GetTemplateChild("SuggestionsList");
			SUT.Focus(FocusState.Programmatic);
			textBox.ProcessTextInput("a");
			await WindowHelper.WaitForIdle();
			await WindowHelper.WaitFor(() => SUT.IsSuggestionListOpen);
			Assert.HasCount(2, listView.Items);
			Assert.AreEqual("a1", listView.Items[0].ToString());
			Assert.AreEqual("a2", listView.Items[1].ToString());
		}
#endif

		[TestMethod]
#if WINAPPSDK
		[Ignore("KeyboardHelper doesn't work on Windows")]
#endif
		public async Task When_Keyboard_Handled()
		{
			var SUT = new AutoSuggestBox();

			static void AutoSuggestBox_TextChanged(AutoSuggestBox s, AutoSuggestBoxTextChangedEventArgs e)
			{
				var items = new List<string>
				{
					"A0",
					"A1",
					"A2",
					"B0",
					"B1",
					"B2",
					"C0",
					"C1",
					"C2"
				};

				if (e.Reason != AutoSuggestionBoxTextChangeReason.SuggestionChosen)
				{
					s.ItemsSource = items.Where(a => a.StartsWith(s.Text.Trim())).ToArray();
				}
			}

			Button button = null;
			try
			{
				button = new Button();
				var stack = new StackPanel()
				{
					Children =
					{
						button,
						SUT
					}
				};

				var keyDownHandled = 0;
				var keyDownNotHandled = 0;
				SUT.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, a) =>
				{
					if (a.Handled)
					{
						keyDownHandled++;
					}
					else
					{
						keyDownNotHandled++;
					}
				}), true);

				SUT.TextChanged += AutoSuggestBox_TextChanged;
				WindowHelper.WindowContent = stack;
				await WindowHelper.WaitForIdle();

				var tb = SUT.FindVisualChildByType<TextBox>();
				var popup = SUT.FindVisualChildByType<Popup>();

				SUT.Focus(FocusState.Programmatic);
				SUT.Text = "A";
				await WindowHelper.WaitFor(() => popup.IsOpen);
				tb.Select(1, 0);
				await WindowHelper.WaitForIdle();

				var lv = popup.Child.FindVisualChildByType<ListView>();

				Assert.AreEqual(-1, lv.SelectedIndex);
				Assert.IsTrue(popup.IsOpen);

				await KeyboardHelper.Down();
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(0, lv.SelectedIndex);
				Assert.IsTrue(popup.IsOpen);
				Assert.AreEqual(1, keyDownHandled);
				Assert.AreEqual(0, keyDownNotHandled);

				await KeyboardHelper.Down();
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(1, lv.SelectedIndex);
				Assert.IsTrue(popup.IsOpen);
				Assert.AreEqual(2, keyDownHandled);
				Assert.AreEqual(0, keyDownNotHandled);

				await KeyboardHelper.Right();
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(1, lv.SelectedIndex);
				Assert.IsTrue(popup.IsOpen);
				Assert.AreEqual(2, keyDownHandled);
				Assert.AreEqual(1, keyDownNotHandled);

				await KeyboardHelper.Left();
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(1, lv.SelectedIndex);
				Assert.IsTrue(popup.IsOpen);
				Assert.AreEqual(3, keyDownHandled); // actually handled in textbox
				Assert.AreEqual(1, keyDownNotHandled);

				await KeyboardHelper.Up();
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(0, lv.SelectedIndex);
				Assert.IsTrue(popup.IsOpen);
				Assert.AreEqual(4, keyDownHandled);
				Assert.AreEqual(1, keyDownNotHandled);
			}
			finally
			{
				button?.Focus(FocusState.Programmatic); // Unfocus the AutoSuggestBox to ensure popup is closed.
				await WindowHelper.WaitForIdle();
			}
		}

		[TestMethod]
#if WINAPPSDK
		[Ignore("KeyboardHelper doesn't work on Windows")]
#endif
		public async Task When_ArrowKeys_Handled()
		{
			var SUT = new AutoSuggestBox();

			static void AutoSuggestBox_TextChanged(AutoSuggestBox s, AutoSuggestBoxTextChangedEventArgs e)
			{
				var items = new List<string>
				{
					"A0",
					"A1",
					"A2",
					"B0",
					"B1",
					"B2",
					"C0",
					"C1",
					"C2"
				};

				if (e.Reason != AutoSuggestionBoxTextChangeReason.SuggestionChosen)
				{
					s.ItemsSource = items.Where(a => a.StartsWith(s.Text.Trim())).ToArray();
				}
			}

			Button button = null;
			try
			{
				button = new Button();
				var stack = new StackPanel()
				{
					Children =
					{
						button,
						SUT
					}
				};

				var keyDownHandled = 0;
				var keyDownNotHandled = 0;
				SUT.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, a) =>
				{
					if (a.Handled)
					{
						keyDownHandled++;
					}
					else
					{
						keyDownNotHandled++;
					}
				}), true);

				SUT.TextChanged += AutoSuggestBox_TextChanged;
				WindowHelper.WindowContent = stack;
				await WindowHelper.WaitForIdle();

				var tb = SUT.FindVisualChildByType<TextBox>();
				var popup = SUT.FindVisualChildByType<Popup>();

				SUT.Focus(FocusState.Programmatic);
				SUT.Text = "A";
				await WindowHelper.WaitFor(() => popup.IsOpen);
				tb.Select(1, 0);
				await WindowHelper.WaitForIdle();

				var lv = popup.Child.FindVisualChildByType<ListView>();

				Assert.AreEqual(-1, lv.SelectedIndex);
				Assert.IsTrue(popup.IsOpen);

				await KeyboardHelper.Down();
				await WindowHelper.WaitForIdle();
				await KeyboardHelper.Down();
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(1, lv.SelectedIndex);
				Assert.IsTrue(popup.IsOpen);
				Assert.AreEqual(2, keyDownHandled);
				Assert.AreEqual(0, keyDownNotHandled);

				await KeyboardHelper.Enter();
				Assert.AreEqual(3, keyDownHandled);
				Assert.AreEqual(0, keyDownNotHandled);
			}
			finally
			{
				button?.Focus(FocusState.Programmatic); // Unfocus the AutoSuggestBox to ensure popup is closed.
				await WindowHelper.WaitForIdle();
			}
		}

		[TestMethod]
#if WINAPPSDK
		[Ignore("KeyboardHelper doesn't work on Windows")]
#endif
		[CombinatorialData]
		public async Task When_Enter_Escape_Handled(bool escape)
		{
			var SUT = new AutoSuggestBox();

			static void AutoSuggestBox_TextChanged(AutoSuggestBox s, AutoSuggestBoxTextChangedEventArgs e)
			{
				var items = new List<string>
				{
					"A0",
					"A1",
					"A2",
					"B0",
					"B1",
					"B2",
					"C0",
					"C1",
					"C2"
				};

				if (e.Reason != AutoSuggestionBoxTextChangeReason.SuggestionChosen)
				{
					s.ItemsSource = items.Where(a => a.StartsWith(s.Text.Trim())).ToArray();
				}
			}

			Button button = null;
			try
			{
				button = new Button();
				var stack = new StackPanel()
				{
					Children =
					{
						button,
						SUT
					}
				};

				var keyDownHandled = 0;
				var keyDownNotHandled = 0;
				SUT.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, a) =>
				{
					if (a.Handled)
					{
						keyDownHandled++;
					}
					else
					{
						keyDownNotHandled++;
					}
				}), true);

				SUT.TextChanged += AutoSuggestBox_TextChanged;
				WindowHelper.WindowContent = stack;
				await WindowHelper.WaitForIdle();

				var tb = SUT.FindVisualChildByType<TextBox>();
				var popup = SUT.FindVisualChildByType<Popup>();

				SUT.Focus(FocusState.Programmatic);
				SUT.Text = "A";
				await WindowHelper.WaitFor(() => popup.IsOpen);
				tb.Select(1, 0);
				await WindowHelper.WaitForIdle();

				var lv = popup.Child.FindVisualChildByType<ListView>();

				Assert.AreEqual(-1, lv.SelectedIndex);
				Assert.IsTrue(popup.IsOpen);

				await KeyboardHelper.Down();
				await WindowHelper.WaitForIdle();
				await KeyboardHelper.Down();
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(1, lv.SelectedIndex);
				Assert.IsTrue(popup.IsOpen);
				Assert.AreEqual(2, keyDownHandled);
				Assert.AreEqual(0, keyDownNotHandled);

				if (escape)
				{
					await KeyboardHelper.Escape();
				}
				else
				{
					await KeyboardHelper.Enter();
				}
				Assert.AreEqual(3, keyDownHandled);
				Assert.AreEqual(0, keyDownNotHandled);
			}
			finally
			{
				button?.Focus(FocusState.Programmatic); // Unfocus the AutoSuggestBox to ensure popup is closed.
				await WindowHelper.WaitForIdle();
			}
		}

		[TestMethod]
#if WINAPPSDK
		[Ignore("KeyboardHelper doesn't work on Windows")]
#endif
		public async Task When_SuggestionChosen_TextBox_Moves_To_The_End()
		{
			var SUT = new AutoSuggestBox();

			static void AutoSuggestBox_TextChanged(AutoSuggestBox s, AutoSuggestBoxTextChangedEventArgs e)
			{
				var items = new List<string>
				{
					"0",
					"01",
					"012",
					"0123",
					"01234",
					"012345",
					"0123456"
				};

				if (e.Reason != AutoSuggestionBoxTextChangeReason.SuggestionChosen)
				{
					s.ItemsSource = items.Where(a => a.StartsWith(s.Text.Trim())).ToArray();
				}
			}

			Button button = null;
			try
			{
				button = new Button();
				var stack = new StackPanel()
				{
					Children =
					{
						button,
						SUT
					}
				};

				SUT.TextChanged += AutoSuggestBox_TextChanged;
				WindowHelper.WindowContent = stack;
				await WindowHelper.WaitForIdle();

				var tb = SUT.FindVisualChildByType<TextBox>();
				var popup = SUT.FindVisualChildByType<Popup>();

				SUT.Focus(FocusState.Programmatic);
				SUT.Text = "0";
				await WindowHelper.WaitFor(() => popup.IsOpen);
				tb.Select(1, 0);
				await WindowHelper.WaitForIdle();

				var lv = popup.Child.FindVisualChildByType<ListView>();

				Assert.AreEqual(-1, lv.SelectedIndex);
				Assert.IsTrue(popup.IsOpen);

				await KeyboardHelper.Down();
				await WindowHelper.WaitForIdle();
				await KeyboardHelper.Down();
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(1, lv.SelectedIndex);
				Assert.IsTrue(popup.IsOpen);
				Assert.AreEqual(tb.Text.Length, tb.SelectionStart);

				await KeyboardHelper.Up();
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(0, lv.SelectedIndex);
				Assert.IsTrue(popup.IsOpen);
				Assert.AreEqual(tb.Text.Length, tb.SelectionStart);
			}
			finally
			{
				button?.Focus(FocusState.Programmatic); // Unfocus the AutoSuggestBox to ensure popup is closed.
				await WindowHelper.WaitForIdle();
			}
		}

		[TestMethod]
		// Crashes WinAppSDK on text-control focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Typing_Should_Keep_Focus()
		{
			static void GettingFocus(object sender, GettingFocusEventArgs e)
			{
				if (e.NewFocusedElement is Popup)
				{
					Assert.Fail();
				}
			}
			Button button = null;
			try
			{
				var SUT = new AutoSuggestBox();
				button = new Button();
				var stack = new StackPanel()
				{
					Children =
					{
						button,
						SUT
					}
				};
				SUT.ItemsSource = new List<string>() { "ab", "abc", "abcde" };
				WindowHelper.WindowContent = stack;
				await WindowHelper.WaitForIdle();

				SUT.Focus(FocusState.Programmatic);
				FocusManager.GettingFocus += GettingFocus;
				SUT.Text = "a";
				await WindowHelper.WaitForIdle();
			}
			finally
			{
				FocusManager.GettingFocus -= GettingFocus;
				button?.Focus(FocusState.Programmatic); // Unfocus the AutoSuggestBox to ensure popup is closed.
				await WindowHelper.WaitForIdle();
			}
		}

		[TestMethod]
		// Crashes WinAppSDK on text-control focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Choose_Selection()
		{
			var SUT = new AutoSuggestBox();

			static void QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
			{
				if (args.ChosenSuggestion is null)
				{
					Assert.Fail();
				}
			}
			Button button = null;
			try
			{


				button = new Button();
				var stack = new StackPanel()
				{
					Children =
					{
						button,
						SUT
					}
				};

				SUT.QuerySubmitted += QuerySubmitted;
				SUT.ItemsSource = new List<string>() { "ab", "abc", "abcde" };
				WindowHelper.WindowContent = stack;
				await WindowHelper.WaitForIdle();


				SUT.Focus(FocusState.Programmatic);
				SUT.Text = "ab";
				await WindowHelper.WaitForIdle();
			}
			finally
			{
				button?.Focus(FocusState.Programmatic); // Unfocus the AutoSuggestBox to ensure popup is closed.
				await WindowHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[RequiresFullWindow]
		// Flaky on Android Skia: placement is asserted before the suggestion list settles on its final height, so
		// the popup is positioned for a shorter child. https://github.com/unoplatform/uno/issues/24480
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Android)]
#if RUNTIME_NATIVE_AOT
		[Ignore("TODO: figure out why this fails, how to fix")]
#endif  // RUNTIME_NATIVE_AOT
		public async Task When_Popup_Above()
		{
			await When_Popup_Position(VerticalAlignment.Bottom, (SUT, popup) =>
			{
				var popupPoint = popup.Child.TransformToVisual(WindowHelper.WindowContent).TransformPoint(default);

				// The suggestion list is aligned to the TextBox's ScrollViewer, not to the AutoSuggestBox
				// edge, so its bottom lands inside the TextBox border.
				var textBox = FindVisualChildByName<TextBox>(SUT, "TextBox");
				Assert.IsNotNull(textBox);
				var contentElement = FindVisualChildByName<FrameworkElement>(textBox, "ContentElement");
				Assert.IsNotNull(contentElement);
				var contentPoint = contentElement.TransformToVisual(WindowHelper.WindowContent).TransformPoint(default);

				Assert.IsLessThanOrEqualTo(
					contentPoint.Y + 1,
					popupPoint.Y + popup.Child.ActualSize.Y,
					$"Expected `{popupPoint.Y} + {popup.Child.ActualSize.Y}`={popupPoint.Y + popup.Child.ActualSize.Y} <= {contentPoint.Y + 1}");
			});
		}

#if !WINAPPSDK // GetTemplateChild is protected in UWP while public in Uno.
		[TestMethod]
		[RequiresFullWindow]
#if RUNTIME_NATIVE_AOT
		[Ignore("TODO: figure out why this fails, how to fix")]
#endif  // RUNTIME_NATIVE_AOT
		public async Task When_Popup_Above_With_Header_Should_Overlap_Header()
		{
			var SUT = new AutoSuggestBox
			{
				Header = "Test Header",
				VerticalAlignment = VerticalAlignment.Bottom
			};

			Button button = null;
			try
			{
				button = new Button();
				var rootGrid = new Grid();
				var stack = new StackPanel()
				{
					Children =
					{
						button,
						SUT
					},
					VerticalAlignment = VerticalAlignment.Bottom
				};

				SUT.ItemsSource = Enumerable.Range(0, 10).ToArray();
				rootGrid.Children.Add(stack);
				WindowHelper.WindowContent = rootGrid;
				await WindowHelper.WaitForIdle();

				var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
				var headerPresenter = textBox.GetTemplateChild("HeaderContentPresenter") as FrameworkElement;
				Assert.IsNotNull(headerPresenter);
				Assert.IsTrue(headerPresenter.ActualHeight > 0);

				SUT.Focus(FocusState.Programmatic);
				SUT.Text = "1";
				await WindowHelper.WaitForIdle();

				var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(SUT.XamlRoot);
				Assert.AreEqual(1, popups.Count);
				var popup = popups[0];

				Assert.IsNotNull(popup.Child);
				await WindowHelper.WaitFor(() => popup.Child.ActualSize.Y > 0);

				// Get positions relative to window content
				var popupChild = popup.Child as FrameworkElement;
				var popupPoint = popupChild.TransformToVisual(WindowHelper.WindowContent).TransformPoint(default);
				var popupBottom = popupPoint.Y + popupChild.ActualHeight;

				var textBoxPoint = textBox.TransformToVisual(WindowHelper.WindowContent).TransformPoint(default);
				var headerPoint = headerPresenter.TransformToVisual(WindowHelper.WindowContent).TransformPoint(default);

				var gapBetweenPopupAndTextBox = textBoxPoint.Y - popupBottom;

				Assert.IsTrue(
					gapBetweenPopupAndTextBox < headerPresenter.ActualHeight / 2,
					$"Popup should overlap header area. Gap: {gapBetweenPopupAndTextBox}px, Header height: {headerPresenter.ActualHeight}px. " +
					$"PopupBottom: {popupBottom}, TextBoxTop: {textBoxPoint.Y}, HeaderTop: {headerPoint.Y}");
			}
			finally
			{
				button?.Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();
			}
		}
#endif

		[TestMethod]
		[RequiresFullWindow]
		// Crashes WinAppSDK on text-control focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Popup_Below()
		{
			await When_Popup_Position(VerticalAlignment.Top, (SUT, popup) =>
			{
				var popupPoint = popup.Child.TransformToVisual(WindowHelper.WindowContent).TransformPoint(default);
				var suggestBoxPoint = SUT.TransformToVisual(WindowHelper.WindowContent).TransformPoint(default);
				Assert.IsGreaterThanOrEqualTo(suggestBoxPoint.Y + SUT.ActualHeight, popupPoint.Y + 1); // Added 1 to adjust for border on Windows
			});
		}

		[TestMethod]
		[RequiresFullWindow]
		// Crashes WinAppSDK on text-control focus: https://github.com/unoplatform/uno/issues/27020
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_ScrollViewer_Starts_Low_In_Window_Then_Suggestions_Fit_Window()
		{
			var SUT = new AutoSuggestBox
			{
				ItemsSource = Enumerable.Range(0, 30).Select(i => $"Suggestion {i}").ToList(),
				MaxSuggestionListHeight = 2000,
			};

			// Close to the top of its ScrollViewer, but in the lower part of the window.
			var scrollViewer = new ScrollViewer
			{
				Margin = new Thickness(0, WindowHelper.XamlRoot.Size.Height * 0.6, 0, 0),
				Content = new StackPanel { Children = { SUT, new Border { Height = 2000 } } },
			};

			try
			{
				await UITestHelper.Load(scrollViewer);
				SUT.Focus(FocusState.Programmatic);
				SUT.IsSuggestionListOpen = true;

				FrameworkElement list = null;
				await WindowHelper.WaitFor(() =>
				{
					list = VisualTreeHelper.GetOpenPopupsForXamlRoot(SUT.XamlRoot).FirstOrDefault()?.Child as FrameworkElement;
					return list?.ActualHeight > 100;
				}, message: "The suggestion list did not open with its items.");
				await WindowHelper.WaitForIdle();

				var listTop = list.TransformToVisual(null).TransformPoint(default).Y;
				var listBottom = listTop + list.ActualHeight;
				var boxTop = SUT.TransformToVisual(null).TransformPoint(default).Y;
				Assert.IsTrue(listTop >= -0.5, $"The suggestion list (top {listTop:F1}) starts above the window.");
				Assert.IsTrue(
					listBottom <= WindowHelper.XamlRoot.Size.Height + 0.5,
					$"The suggestion list (bottom {listBottom:F1}) ends below the window ({WindowHelper.XamlRoot.Size.Height:F1}).");
				Assert.IsTrue(listTop < boxTop, $"The suggestion list (top {listTop:F1}) should open above the field (top {boxTop:F1}), where there is more room.");
			}
			finally
			{
				SUT.IsSuggestionListOpen = false;
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		private async Task When_Popup_Position(VerticalAlignment verticalAlignment, Action<AutoSuggestBox, Popup> assert)
		{
			var SUT = new AutoSuggestBox();

			Button button = null;
			try
			{
				button = new Button();
				var rootGrid = new Grid();
				var stack = new StackPanel()
				{
					Children =
					{
						button,
						SUT
					},
					VerticalAlignment = verticalAlignment
				};

				SUT.ItemsSource = Enumerable.Range(0, 10).ToArray();
				rootGrid.Children.Add(stack);
				WindowHelper.WindowContent = rootGrid;
				await WindowHelper.WaitForIdle();

				SUT.Focus(FocusState.Programmatic);
				SUT.Text = "1";
				await WindowHelper.WaitForIdle();

				var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(SUT.XamlRoot);
				var popup = popups[0];

				Assert.IsNotNull(popup);
				var child = popup.Child;
				Assert.IsNotNull(child);
				await WindowHelper.WaitFor(() => child.ActualSize.Y > 0);

				assert(SUT, popup);
			}
			finally
			{
				button?.Focus(FocusState.Programmatic); // Unfocus the AutoSuggestBox to ensure popup is closed.
				await WindowHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[RequiresFullWindow]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/20479")]
		public async Task When_Popup_Open_And_Parent_ScrollViewer_Scrolls()
		{
			var SUT = new AutoSuggestBox
			{
				ItemsSource = Enumerable.Range(0, 10).ToArray(),
				Margin = new Thickness(0, 200, 0, 0),
			};
			var button = new Button { Content = "Unfocus" };
			var sv = new ScrollViewer
			{
				Content = new StackPanel
				{
					Children =
					{
						button,
						SUT,
						new Border { Height = 2000 },
					},
				},
			};

			try
			{
				await UITestHelper.Load(sv);

				SUT.Focus(FocusState.Programmatic);
				SUT.Text = "1";
				await WindowHelper.WaitForIdle();

				var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(SUT.XamlRoot);
				Assert.HasCount(1, popups);
				var popupChild = (FrameworkElement)popups[0].Child;
				await WindowHelper.WaitFor(() => popupChild.ActualHeight > 0);

				double GetOffsetFromBox() =>
					popupChild.TransformToVisual(null).TransformPoint(default).Y - SUT.TransformToVisual(null).TransformPoint(default).Y;

				var boxYBefore = SUT.TransformToVisual(null).TransformPoint(default).Y;
				var offsetBefore = GetOffsetFromBox();

				sv.ChangeView(null, 100, null, disableAnimation: true);
				await WindowHelper.WaitFor(() => Math.Abs(sv.VerticalOffset - 100) < 1, message: "The ScrollViewer should reach VerticalOffset 100.");
				await WindowHelper.WaitForIdle();

				var boxYAfter = SUT.TransformToVisual(null).TransformPoint(default).Y;
				Assert.AreEqual(boxYBefore - 100, boxYAfter, 1, "The AutoSuggestBox itself should have scrolled up by 100px.");
				Assert.HasCount(1, VisualTreeHelper.GetOpenPopupsForXamlRoot(SUT.XamlRoot), "Suggestion list should still be open after scrolling.");

				var offsetAfter = GetOffsetFromBox();
				Assert.AreEqual(
					offsetBefore,
					offsetAfter,
					1,
					$"Suggestion list should stay anchored to the AutoSuggestBox while the parent scrolls. " +
					$"Popup-to-box offset before scroll: {offsetBefore}, after: {offsetAfter} (box moved {boxYBefore} -> {boxYAfter}).");
			}
			finally
			{
				SUT.IsSuggestionListOpen = false;
				button.Focus(FocusState.Programmatic);
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

#if !WINAPPSDK // GetTemplateChild is protected in UWP while public in Uno.
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/ziidms-private/issues/54")]
		public async Task When_Loaded_Unloaded()
		{
			var SUT = new AutoSuggestBox();
			var suggestions = new List<string> { "ab", "abc", "abcde" };
			SUT.ItemsSource = suggestions;

			SUT.TextChanged += (sender, args) =>
			{
				if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
				{
					var filteredSuggestions =
						suggestions.Where(s => s.StartsWith(sender.Text, StringComparison.OrdinalIgnoreCase)).ToList();
					sender.ItemsSource = filteredSuggestions;
				}
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			SUT.Focus(FocusState.Programmatic);
			textBox.ProcessTextInput("a");

			await WindowHelper.WaitForIdle();
			Assert.HasCount(1, VisualTreeHelper.GetOpenPopupsForXamlRoot(SUT.XamlRoot));
		}
#endif

#if !WINAPPSDK // GetTemplateChild is protected in UWP while public in Uno.
		[TestMethod]
		public async Task When_Popup_Above_AutoSuggestBox_And_SuggestionsList_changes()
		{
			// Setup an AutoSuggestBox near the bottom of page (covered by description bar),
			// so its suggestion list only opens from above. Enter "a" (3 matches) then "ab" (2 matches),
			// and compare the Y-position(top) of the popup before and after, which should increase (given that bottom is fixed).

			var suggestions = new List<string> { "ab1", "ab2", "ac" };

			var SUT = new AutoSuggestBox()
			{
				VerticalAlignment = VerticalAlignment.Bottom
			};
			SUT.ItemsSource = suggestions;
			SUT.TextChanged += (sender, args) =>
			{
				if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
				{
					var filteredSuggestions = suggestions
						.Where(s => s.StartsWith(sender.Text, StringComparison.OrdinalIgnoreCase))
						.ToList();
					sender.ItemsSource = filteredSuggestions;
				}
			};

			WindowHelper.WindowContent = new Border()
			{
				Height = WindowHelper.XamlRoot.Content.ActualSize.Y - 100,
				Child = SUT
			};
			await WindowHelper.WaitForIdle();

			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			textBox.ProcessTextInput("a");
			await WindowHelper.WaitForIdle();

			Assert.HasCount(1, VisualTreeHelper.GetOpenPopupsForXamlRoot(SUT.XamlRoot));
			var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(SUT.XamlRoot)[0];
			var oldPopupRect = (popup.Child as FrameworkElement).GetAbsoluteBoundsRect();

			textBox.ProcessTextInput("ab");
			await WindowHelper.WaitFor(() => SUT.Items.Count == 2);

			Assert.HasCount(1, VisualTreeHelper.GetOpenPopupsForXamlRoot(SUT.XamlRoot));
			var newPopupRect = (popup.Child as FrameworkElement).GetAbsoluteBoundsRect();

			oldPopupRect.Y.Should().BeLessThan(
				newPopupRect.Y,
				$"the popup should shrink upward after filtering; old bounds: {oldPopupRect}, new bounds: {newPopupRect}, list count: {SUT.Items.Count}");
		}
#endif

#if __SKIA__
#nullable enable annotations
		private sealed class LayoutInvalidatedListener : IAutomationPeerListener
		{
			public int EventCount { get; private set; }
			public AutomationPeer? LastPeer { get; private set; }

			public bool ListenerExistsHelper(AutomationEvents eventId) => eventId == AutomationEvents.LayoutInvalidated;

			public void OnAutomationEvent(AutomationPeer peer, AutomationEvents eventId)
			{
				if (eventId == AutomationEvents.LayoutInvalidated)
				{
					EventCount++;
					LastPeer = peer;
				}
			}

			public void Reset()
			{
				EventCount = 0;
				LastPeer = null;
			}

			public void NotifyAutomationEvent(AutomationPeer peer, AutomationEvents eventId) { }
			public void NotifyStructureChangedEvent(AutomationPeer peer, AutomationStructureChangeType structureChangeType, AutomationPeer? child) { }
			public void NotifyInvalidatePeer(AutomationPeer peer) { }
			public void NotifyPropertyChangedEvent(AutomationPeer peer, AutomationProperty automationProperty, object oldValue, object newValue) { }
			public void NotifyNotificationEvent(AutomationPeer peer, AutomationNotificationKind notificationKind, AutomationNotificationProcessing notificationProcessing, string displayString, string activityId) { }
			public void NotifyTextEditTextChangedEvent(AutomationPeer peer, AutomationTextEditChangeType changeType, IReadOnlyList<string> changedData) { }
		}
#nullable restore annotations
#endif

#if !WINAPPSDK // GetTemplateChild is protected in UWP while public in Uno.
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_AutoSuggestBox_CornerRadius_With_Helper()
		{
			// This test verifies that AutoSuggestBoxHelper.KeepInteriorCornersSquare works correctly
			// When the popup opens, interior corners should be squared off
			var SUT = new AutoSuggestBox
			{
				CornerRadius = new CornerRadius(8),
				Width = 400,
				ItemsSource = new List<string> { "Item 1", "Item 2", "Item 3" }
			};

			await UITestHelper.Load(SUT);

			SUT.Focus(FocusState.Keyboard);
			SUT.Text = "Item";
			SUT.MaxHeight = 32;

			await WindowHelper.WaitForIdle();
			await WindowHelper.WaitFor(() => SUT.IsSuggestionListOpen);

			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			Assert.IsNotNull(textBox, "TextBox template child should exist");

			// When popup is open, interior corners should be squared off
			// The flyout might open up or down, so we check for either configuration
			static bool IsZero(double value) => Math.Abs(value) < 0.0001;

			var textBoxCornerRadius = textBox.CornerRadius;
			var isOpenDown = IsZero(textBoxCornerRadius.BottomLeft) && IsZero(textBoxCornerRadius.BottomRight);
			var isOpenUp = IsZero(textBoxCornerRadius.TopLeft) && IsZero(textBoxCornerRadius.TopRight);

			Assert.IsTrue(isOpenDown || isOpenUp,
				$"TextBox corner radius should have squared interior corners. Actual: TL={textBoxCornerRadius.TopLeft}, TR={textBoxCornerRadius.TopRight}, BL={textBoxCornerRadius.BottomLeft}, BR={textBoxCornerRadius.BottomRight}");

			// Get the popup border and verify its corners are also adjusted
			var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(SUT.XamlRoot);
			Assert.IsTrue(popups.Count > 0, "Popup should be open");

			var popup = popups.Last();
			var popupBorder = popup.Child as Border;
			if (popupBorder != null)
			{
				var popupCornerRadius = popupBorder.CornerRadius;
				// Popup corners opposite to textbox should be squared
				if (isOpenDown)
				{
					Assert.IsTrue(IsZero(popupCornerRadius.TopLeft) && IsZero(popupCornerRadius.TopRight),
						$"Popup border should have squared top corners when opening down. Actual: TL={popupCornerRadius.TopLeft}, TR={popupCornerRadius.TopRight}");
				}
				else
				{
					Assert.IsTrue(IsZero(popupCornerRadius.BottomLeft) && IsZero(popupCornerRadius.BottomRight),
						$"Popup border should have squared bottom corners when opening up. Actual: BL={popupCornerRadius.BottomLeft}, BR={popupCornerRadius.BottomRight}");
				}
			}
		}
#endif

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public void When_ItemsSource_Changes_Uses_Single_Items_Callback()
		{
#if HAS_UNO
			var source = new ObservableCollection<string>();
			var SUT = new CountingAutoSuggestBox();

			SUT.ItemsSource = source;
			Assert.AreEqual(1, SUT.ItemsChangedCount);

			source.Add("item");
			Assert.AreEqual(2, SUT.ItemsChangedCount);
#endif
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public void When_ReversedVector_Source_Changes_Indexes_Are_Reversed()
		{
#if HAS_UNO
			var source = new ItemCollection
			{
				"first",
				"last",
			};
			var reversed = new ReversedVector(source);
			var changes = new List<(CollectionChange Change, uint Index)>();
			reversed.VectorChanged += (_, args) => changes.Add((args.CollectionChange, args.Index));

			try
			{
				source.Insert(0, "inserted");

				CollectionAssert.AreEqual(
					new[] { "last", "first", "inserted" },
					reversed.ToArray());
				Assert.AreEqual((CollectionChange.ItemInserted, 2u), changes[0]);

				source.RemoveAt(0);

				CollectionAssert.AreEqual(
					new[] { "last", "first" },
					reversed.ToArray());
				Assert.AreEqual((CollectionChange.ItemRemoved, 2u), changes[1]);
			}
			finally
			{
				reversed.Detach();
			}
#endif
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public void When_ReversedVector_Source_Changes_By_Range_Listeners_Stay_In_Sync()
		{
#if HAS_UNO
			var source = new RangeObservableCollection { "first", "last" };
			var items = new ItemCollection();
			items.SetItemsSource(source);
			var reversed = new ReversedVector(items);
			var mirror = reversed.ToList();

			// Applies what the change says, as a list does with its containers.
			reversed.VectorChanged += (_, args) =>
			{
				var change = args.ToNotifyCollectionChangedEventArgs();
				switch (change.Action)
				{
					case NotifyCollectionChangedAction.Add:
						mirror.InsertRange(change.NewStartingIndex, reversed.Skip(change.NewStartingIndex).Take(change.NewItems.Count));
						break;
					case NotifyCollectionChangedAction.Remove:
						mirror.RemoveRange(change.OldStartingIndex, change.OldItems.Count);
						break;
					default:
						mirror = reversed.ToList();
						break;
				}
			};

			try
			{
				source.InsertRange(1, "a", "b");
				CollectionAssert.AreEqual(new[] { "last", "b", "a", "first" }, reversed.ToArray());
				CollectionAssert.AreEqual(reversed.ToArray(), mirror);

				source.RemoveRange(1, 2);
				CollectionAssert.AreEqual(new[] { "last", "first" }, reversed.ToArray());
				CollectionAssert.AreEqual(reversed.ToArray(), mirror);
			}
			finally
			{
				reversed.Detach();
			}
#endif
		}

#if HAS_UNO
		private class RangeObservableCollection : ObservableCollection<object>
		{
			public void InsertRange(int index, params object[] items)
			{
				for (var i = 0; i < items.Length; i++)
				{
					Items.Insert(index + i, items[i]);
				}

				OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, items, index));
			}

			public void RemoveRange(int index, int count)
			{
				var items = Items.Skip(index).Take(count).ToArray();
				for (var i = 0; i < count; i++)
				{
					Items.RemoveAt(index);
				}

				OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, items, index));
			}
		}
#endif

		[TestMethod]
		[RequiresFullWindow]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Window_Has_Top_Inset_Then_List_Opens_Where_Room_Is()
		{
#if HAS_UNO
			const double Inset = 200;
			using var _ = ScreenHelper.OverrideVisibleBounds(new Thickness(0, Inset, 0, 0), skipIfHasNativeUnsafeArea: false);

			var SUT = new AutoSuggestBox
			{
				ItemsSource = Enumerable.Range(0, 30).Select(i => $"Suggestion {i}").ToList(),
				VerticalAlignment = VerticalAlignment.Top,
			};
			try
			{
				await UITestHelper.Load(new Grid { Children = { SUT } });

				// 100 more below than above, which is less than the inset.
				var windowHeight = WindowHelper.XamlRoot.Size.Height;
				SUT.Margin = new Thickness(0, (windowHeight - SUT.ActualHeight + Inset - 100) / 2, 0, 0);
				await WindowHelper.WaitForIdle();
				var boxTop = SUT.TransformToVisual(null).TransformPoint(default).Y;
				Assert.AreEqual(100, windowHeight - (boxTop + SUT.ActualHeight) - (boxTop - Inset), 1, "Test setup: more room below.");

				SUT.Focus(FocusState.Programmatic);
				SUT.IsSuggestionListOpen = true;
				FrameworkElement list = null;
				await WindowHelper.WaitFor(() =>
				{
					list = VisualTreeHelper.GetOpenPopupsForXamlRoot(SUT.XamlRoot).FirstOrDefault()?.Child as FrameworkElement;
					return list?.ActualHeight > 50;
				}, message: "The suggestion list did not open with its items.");
				await WindowHelper.WaitForIdle();

				var listTop = list.TransformToVisual(null).TransformPoint(default).Y;
				Assert.IsGreaterThanOrEqualTo(boxTop, listTop, "The list should open below.");
				Assert.IsLessThanOrEqualTo(windowHeight + 0.5, listTop + list.ActualHeight, "The list should end inside the window.");
			}
			finally
			{
				SUT.IsSuggestionListOpen = false;
				WindowHelper.WindowContent = null;
			}
#endif
		}

		[TestMethod]
		public void When_TextChangedEventArgs_Created_Reason_Is_ProgrammaticChange()
		{
			var args = new AutoSuggestBoxTextChangedEventArgs();

			Assert.AreEqual(ProgrammaticChange, args.Reason);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_TextChangedEventArgs_Is_Retained_Owner_Is_Collected()
		{
#if HAS_UNO
			var ownerReference = CreateTextChangedEventArgs(out var args);

			Assert.IsTrue(await TestHelper.TryWaitUntilCollected(ownerReference));
			Assert.IsFalse(args.CheckCurrent());
			GC.KeepAlive(args);
#endif
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public void When_Header_Is_FrameworkElement_GetPlainText_Uses_Element_Text()
		{
#if HAS_UNO
			var SUT = new AutoSuggestBox
			{
				Header = new TextBlock { Text = "Header text" },
			};

			Assert.AreEqual("Header text", SUT.GetPlainText());
#endif
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public void When_InputPane_Showing_Is_Deferred_Only_Once()
		{
#if HAS_UNO
			Assert.IsTrue(AutoSuggestBox.TryDeferSipShowing(scrollableHeight: 0));
			Assert.IsFalse(AutoSuggestBox.TryDeferSipShowing(scrollableHeight: 0));
			Assert.IsTrue(AutoSuggestBox.TryDeferSipShowing(scrollableHeight: 0));
			Assert.IsFalse(AutoSuggestBox.TryDeferSipShowing(scrollableHeight: 0));
#endif
		}

		[TestMethod]
		[RequiresFullWindow]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_KeepInteriorCornersSquare_Changes_After_Load()
		{
#if HAS_UNO
			var SUT = new AutoSuggestBox
			{
				CornerRadius = new CornerRadius(8),
				Width = 400,
				ItemsSource = new List<string> { "Item 1", "Item 2", "Item 3" },
			};
			AutoSuggestBoxHelper.SetKeepInteriorCornersSquare(SUT, false);

			try
			{
				await UITestHelper.Load(SUT);

				var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
				var popup = (Popup)SUT.GetTemplateChild("SuggestionsPopup");
				var popupBorder = (Border)SUT.GetTemplateChild("SuggestionsContainer");

				SUT.Focus(FocusState.Keyboard);
				SUT.Text = "Item";

				await WindowHelper.WaitFor(() => popup.IsOpen && popupBorder.IsLoaded);
				var originalTextBoxRadius = textBox.CornerRadius;
				var originalPopupRadius = popupBorder.CornerRadius;

				AutoSuggestBoxHelper.SetKeepInteriorCornersSquare(SUT, true);
				await WindowHelper.WaitFor(() =>
					HasSquaredInteriorCorners(textBox.CornerRadius) &&
					HasSquaredInteriorCorners(popupBorder.CornerRadius));
				AssertHasSquaredInteriorCorners(textBox.CornerRadius);
				AssertHasSquaredInteriorCorners(popupBorder.CornerRadius);

				AutoSuggestBoxHelper.SetKeepInteriorCornersSquare(SUT, false);
				await WindowHelper.WaitFor(() =>
					textBox.CornerRadius == originalTextBoxRadius &&
					popupBorder.CornerRadius == originalPopupRadius);
				Assert.AreEqual(originalTextBoxRadius, textBox.CornerRadius);
				Assert.AreEqual(originalPopupRadius, popupBorder.CornerRadius);

				AutoSuggestBoxHelper.SetKeepInteriorCornersSquare(SUT, true);
				await WindowHelper.WaitFor(() =>
					HasSquaredInteriorCorners(textBox.CornerRadius) &&
					HasSquaredInteriorCorners(popupBorder.CornerRadius));
				AssertHasSquaredInteriorCorners(textBox.CornerRadius);
				AssertHasSquaredInteriorCorners(popupBorder.CornerRadius);

				SUT.IsSuggestionListOpen = false;
				await WindowHelper.WaitFor(() => !popup.IsOpen);

				var template = SUT.Template;
				Assert.IsNotNull(template);
				SUT.Template = null;
				SUT.Template = template;
				SUT.ApplyTemplate();
				await WindowHelper.WaitForIdle();

				var reappliedTextBox = (TextBox)SUT.GetTemplateChild("TextBox");
				var reappliedPopup = (Popup)SUT.GetTemplateChild("SuggestionsPopup");
				var reappliedPopupBorder = (Border)SUT.GetTemplateChild("SuggestionsContainer");
				Assert.AreNotSame(popup, reappliedPopup);

				SUT.IsSuggestionListOpen = true;
				await WindowHelper.WaitFor(() => reappliedPopup.IsOpen && reappliedPopupBorder.IsLoaded);
				await WindowHelper.WaitFor(() =>
					HasSquaredInteriorCorners(reappliedTextBox.CornerRadius) &&
					HasSquaredInteriorCorners(reappliedPopupBorder.CornerRadius));

				AssertHasSquaredInteriorCorners(reappliedTextBox.CornerRadius);
				AssertHasSquaredInteriorCorners(reappliedPopupBorder.CornerRadius);
			}
			finally
			{
				VisualTreeHelper.CloseAllPopups(WindowHelper.XamlRoot);
				WindowHelper.WindowContent = null;
			}
#endif
		}

#if !WINAPPSDK // GetTemplateChild is protected in UWP while public in Uno.
		[TestMethod]
		public async Task When_TextBoxStyle_Changes_Then_Old_Setters_Are_Removed()
		{
			static Style CreateStyle(params (DependencyProperty Property, object Value)[] setters)
			{
				var style = new Style(typeof(TextBox));
				foreach (var (property, value) in setters)
				{
					style.Setters.Add(new Setter(property, value));
				}

				return style;
			}

			var unstyled = new AutoSuggestBox { Width = 200 };
			var SUT = new AutoSuggestBox
			{
				Width = 200,
				TextBoxStyle = CreateStyle(
					(Control.BackgroundProperty, new SolidColorBrush(Microsoft.UI.Colors.Green)),
					(FrameworkElement.MarginProperty, new Thickness(5))),
			};
			await UITestHelper.Load(new StackPanel { Children = { unstyled, SUT } });
			var unstyledTextBox = (TextBox)unstyled.GetTemplateChild("TextBox");
			var textBox = (TextBox)SUT.GetTemplateChild("TextBox");
			Assert.AreEqual(Microsoft.UI.Colors.Green, ((SolidColorBrush)textBox.Background).Color);

			SUT.TextBoxStyle = CreateStyle((Control.BackgroundProperty, new SolidColorBrush(Microsoft.UI.Colors.Red)));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(Microsoft.UI.Colors.Red, ((SolidColorBrush)textBox.Background).Color);
			Assert.AreEqual(unstyledTextBox.Margin, textBox.Margin);

			SUT.ClearValue(AutoSuggestBox.TextBoxStyleProperty);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual((unstyledTextBox.Background as SolidColorBrush)?.Color, (textBox.Background as SolidColorBrush)?.Color);
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Template_Reapplied_While_List_Is_Above_Then_List_Has_Items()
		{
			var SUT = new AutoSuggestBox
			{
				VerticalAlignment = VerticalAlignment.Bottom,
				ItemsSource = new List<string> { "a1", "a2", "a3" },
			};

			try
			{
				await UITestHelper.Load(new Border { Height = WindowHelper.XamlRoot.Size.Height - 50, Child = SUT }, b => b.IsLoaded);

				SUT.IsSuggestionListOpen = true;
				await WindowHelper.WaitForIdle();
				var list = (ListView)SUT.GetTemplateChild("SuggestionsList");
				Assert.AreEqual("a3", list.Items[0], "The list should open above, in reverse order");

				SUT.IsSuggestionListOpen = false;
				var template = SUT.Template;
				SUT.Template = null;
				SUT.Template = template;
				SUT.ApplyTemplate();
				await WindowHelper.WaitForIdle();

				var newList = (ListView)SUT.GetTemplateChild("SuggestionsList");
				Assert.AreNotSame(list, newList);
				SUT.IsSuggestionListOpen = true;
				await WindowHelper.WaitForIdle();
				CollectionAssert.AreEqual(new[] { "a3", "a2", "a1" }, newList.Items.ToArray());
			}
			finally
			{
				SUT.IsSuggestionListOpen = false;
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_App_Overrides_OverlayCornerRadius_Then_Popup_Uses_It()
		{
			const string Key = "OverlayCornerRadius";
			var SUT = new AutoSuggestBox { Width = 200, ItemsSource = new List<string> { "a1", "a2" } };
			var resources = Application.Current.Resources;
			var hadOverride = resources.Keys.Contains(Key);
			var previous = hadOverride ? resources[Key] : null;
			resources[Key] = new CornerRadius(3);
			try
			{
				await UITestHelper.Load(SUT);
				AutoSuggestBoxHelper.SetKeepInteriorCornersSquare(SUT, true);
				SUT.IsSuggestionListOpen = true;
				await WindowHelper.WaitForIdle();

				var radius = ((Border)SUT.GetTemplateChild("SuggestionsContainer")).CornerRadius;
				Assert.AreEqual(3, Math.Max(radius.TopLeft, radius.BottomLeft));
			}
			finally
			{
				SUT.IsSuggestionListOpen = false;
				if (hadOverride)
				{
					resources[Key] = previous;
				}
				else
				{
					resources.Remove(Key);
				}
			}
		}
#endif

		[TestMethod]
		[PlatformSensitive]
		[RequiresFullWindow]
		public async Task When_CanTabOutWhileSuggestionListIsOpen_MUX_Parity()
		{
			// MUX Reference dxaml\test\native\external\controls\autosuggestbox\AutoSuggestBoxIntegrationTests.cpp,
			// CanTabOutWhileSuggestionListIsOpen, commit 8463f451.
			var autoSuggestBox = new AutoSuggestBox
			{
				ItemsSource = new List<string> { "item 1", "item 2", "item 3" },
			};
			var button = new Button { Content = "Button" };
			var root = new StackPanel();
			root.Children.Add(autoSuggestBox);
			root.Children.Add(button);

			try
			{
				WindowHelper.WindowContent = root;
				await WindowHelper.WaitForIdle();

				await RunScenario(moveForward: true);
				await RunScenario(moveForward: false);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}

			async Task RunScenario(bool moveForward)
			{
				autoSuggestBox.Text = "";
				autoSuggestBox.Focus(FocusState.Keyboard);
				await WindowHelper.WaitForIdle();

				await PressKey(VirtualKey.S, withShift: true);
				await WindowHelper.WaitFor(() => autoSuggestBox.Text == "S");
				Assert.AreEqual("S", autoSuggestBox.Text);
				await WindowHelper.WaitFor(() => autoSuggestBox.IsSuggestionListOpen);

				await PressKey(VirtualKey.Down);
				await WindowHelper.WaitForIdle();
				await PressKey(VirtualKey.Down);
				await WindowHelper.WaitForIdle();
				Assert.AreEqual("item 2", autoSuggestBox.Text);

				if (moveForward)
				{
					await PressKey(VirtualKey.Tab);
				}
				else
				{
					await PressKey(VirtualKey.Tab, withShift: true);
				}
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(button, FocusManager.GetFocusedElement(root.XamlRoot));
				Assert.IsFalse(autoSuggestBox.IsSuggestionListOpen);
				Assert.AreEqual("S", autoSuggestBox.Text);
			}

			async Task PressKey(VirtualKey key, bool withShift = false)
			{
#if WINAPPSDK
				var injector = InputInjector.TryCreate();
				Assert.IsNotNull(injector);

				var inputs = new List<InjectedInputKeyboardInfo>();
				if (key == VirtualKey.S)
				{
					inputs.Add(new InjectedInputKeyboardInfo
					{
						ScanCode = 'S',
						KeyOptions = InjectedInputKeyOptions.Unicode,
					});
					inputs.Add(new InjectedInputKeyboardInfo
					{
						ScanCode = 'S',
						KeyOptions = InjectedInputKeyOptions.Unicode | InjectedInputKeyOptions.KeyUp,
					});
				}
				else
				{
					if (withShift)
					{
						inputs.Add(new InjectedInputKeyboardInfo { VirtualKey = (ushort)VirtualKey.Shift });
					}
					inputs.Add(new InjectedInputKeyboardInfo { VirtualKey = (ushort)key });
					inputs.Add(new InjectedInputKeyboardInfo { VirtualKey = (ushort)key, KeyOptions = InjectedInputKeyOptions.KeyUp });
					if (withShift)
					{
						inputs.Add(new InjectedInputKeyboardInfo
						{
							VirtualKey = (ushort)VirtualKey.Shift,
							KeyOptions = InjectedInputKeyOptions.KeyUp,
						});
					}
				}

				if (key == VirtualKey.S)
				{
					injector.InjectKeyboardInput(inputs);
				}
				else
				{
					await Task.Run(() => injector.InjectKeyboardInput(inputs));
				}
				await WindowHelper.WaitForIdle();
#else
				if (key == VirtualKey.S)
				{
					await KeyboardHelper.PressKeySequence("S");
				}
				else if (key == VirtualKey.Down)
				{
					await KeyboardHelper.Down();
				}
				else if (withShift)
				{
					await KeyboardHelper.ShiftTab();
				}
				else
				{
					await KeyboardHelper.Tab();
				}
#endif
			}
		}

		private static T FindVisualChildByName<T>(DependencyObject root, string name)
			where T : FrameworkElement
		{
			for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
			{
				var child = VisualTreeHelper.GetChild(root, index);
				if (child is T element && element.Name == name)
				{
					return element;
				}

				if (FindVisualChildByName<T>(child, name) is { } descendant)
				{
					return descendant;
				}
			}

			return null;
		}

#if HAS_UNO
		private static bool HasSquaredInteriorCorners(CornerRadius radius)
			=> (radius.BottomLeft == 0 && radius.BottomRight == 0) ||
				(radius.TopLeft == 0 && radius.TopRight == 0);

		private static void AssertHasSquaredInteriorCorners(CornerRadius radius)
			=> Assert.IsTrue(HasSquaredInteriorCorners(radius));

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static WeakReference CreateTextChangedEventArgs(out AutoSuggestBoxTextChangedEventArgs args)
		{
			var owner = new AutoSuggestBox();
			args = new AutoSuggestBoxTextChangedEventArgs();
			args.SetOwner(owner);
			return new WeakReference(owner);
		}

		private sealed class CountingAutoSuggestBox : AutoSuggestBox
		{
			public int ItemsChangedCount { get; private set; }

			protected override void OnItemsChanged(object e)
			{
				ItemsChangedCount++;
				base.OnItemsChanged(e);
			}
		}
#endif
	}
}
