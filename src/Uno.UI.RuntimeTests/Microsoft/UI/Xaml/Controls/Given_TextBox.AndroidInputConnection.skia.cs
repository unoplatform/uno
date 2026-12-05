#if HAS_UNO
#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// Drives Android's input connection the way a keyboard does (through the BaseInputConnection entry points) and
// records what it tells its listeners: the IME extension and the TextBox see nothing else. The connection is a
// standalone one, so the system keyboard can't interleave its own edits.
[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaAndroid)]
public class Given_TextBox_AndroidInputConnection
{
	[TestMethod]
	public void When_Key_Committed()
	{
		var probe = InputConnectionProbe.Create("hello", 5);

		probe.Call("CommitText", "s", 1);

		probe.AssertLog(
			"composition -1..-1 'hellos' textChanged",
			"state text sel 'hellos' sel 6..6 comp -1..-1");
	}

	[TestMethod]
	public void When_Key_Deleted()
	{
		var probe = InputConnectionProbe.Create("hello", 5);

		probe.Call("DeleteSurroundingText", 1, 0);

		probe.AssertLog(
			"composition -1..-1 'hell' textChanged",
			"state text sel 'hell' sel 4..4 comp -1..-1");
	}

	[TestMethod]
	public void When_Composition_Set_Updated_And_Committed()
	{
		var probe = InputConnectionProbe.Create("go ", 3);

		probe.Call("SetComposingText", "w", 1);
		probe.Call("SetComposingText", "wo", 1);
		probe.Call("CommitText", "word", 1);

		probe.AssertLog(
			"composition 3..4 'go w' textChanged",
			"state text sel comp 'go w' sel 4..4 comp 3..4",
			"composition 3..5 'go wo' textChanged",
			"state text sel comp 'go wo' sel 5..5 comp 3..5",
			"composition -1..-1 'go word' textChanged",
			"state text sel comp 'go word' sel 7..7 comp -1..-1");
	}

	[TestMethod]
	public void When_Composition_Finished()
	{
		var probe = InputConnectionProbe.Create("go ", 3);

		probe.Call("SetComposingText", "wo", 1);
		probe.Call("FinishComposingText");

		probe.AssertLog(
			"composition 3..5 'go wo' textChanged",
			"state text sel comp 'go wo' sel 5..5 comp 3..5",
			"composition -1..-1 'go wo' unchanged",
			"state comp 'go wo' sel 5..5 comp -1..-1");
	}

	[TestMethod]
	public void When_Composition_Canceled()
	{
		var probe = InputConnectionProbe.Create("go ", 3);

		probe.Call("SetComposingText", "wo", 1);
		probe.Call("SetComposingText", "", 1);

		probe.AssertLog(
			"composition 3..5 'go wo' textChanged",
			"state text sel comp 'go wo' sel 5..5 comp 3..5",
			"composition -1..-1 'go ' textChanged",
			"state text sel comp 'go ' sel 3..3 comp -1..-1");
	}

	[TestMethod]
	public void When_Text_Pasted_Over_Selection()
	{
		var probe = InputConnectionProbe.Create("one two three", 4, 7);

		probe.Call("CommitText", "pasted words", 1);

		probe.AssertLog(
			"composition -1..-1 'one pasted words three' textChanged",
			"state text sel 'one pasted words three' sel 16..16 comp -1..-1");
	}

	[TestMethod]
	public void When_Word_Autocorrected()
	{
		var probe = InputConnectionProbe.Create("", 0);
		probe.Call("SetComposingText", "teh", 1);
		probe.ClearLog();

		// A keyboard replaces the composed word with its correction, then commits the space, in one batch.
		probe.Call("BeginBatchEdit");
		probe.Call("CommitText", "the", 1);
		probe.Call("CommitText", " ", 1);
		probe.Call("EndBatchEdit");

		probe.AssertLog(
			"composition -1..-1 'the ' textChanged",
			"state text sel comp 'the ' sel 4..4 comp -1..-1");
	}

	[TestMethod]
	public void When_Suggestion_Picked_For_Existing_Word()
	{
		var probe = InputConnectionProbe.Create("helo world", 4);

		probe.Call("BeginBatchEdit");
		probe.Call("SetComposingRegion", 0, 4);
		probe.Call("CommitText", "hello", 1);
		probe.Call("EndBatchEdit");

		probe.AssertLog(
			"composition -1..-1 'hello world' textChanged",
			"state text sel 'hello world' sel 5..5 comp -1..-1");
	}

	[TestMethod]
	public void When_Composing_Region_Set_On_Existing_Word()
	{
		var probe = InputConnectionProbe.Create("hello world", 5);

		probe.Call("SetComposingRegion", 0, 5);

		// No text change: the IME extension takes it for a passive (spell-check) region, not a composition.
		probe.AssertLog(
			"composition 0..5 'hello world' unchanged",
			"state comp 'hello world' sel 5..5 comp 0..5");
	}

	[TestMethod]
	public void When_Batch_Changes_Nothing()
	{
		var probe = InputConnectionProbe.Create("hello", 5);

		probe.Call("BeginBatchEdit");
		probe.Call("FinishComposingText");
		probe.Call("CommitText", "", 1);
		probe.Call("EndBatchEdit");

		probe.AssertLog();
	}

	[TestMethod]
	public void When_Batch_Rewrites_Word_With_Same_Text()
	{
		var probe = InputConnectionProbe.Create("hello world", 5);

		// Some keyboards delete the word under the caret and insert it again as composing text.
		probe.Call("BeginBatchEdit");
		probe.Call("DeleteSurroundingText", 5, 0);
		probe.Call("SetComposingText", "hello", 1);
		probe.Call("EndBatchEdit");

		probe.AssertLog(
			"composition 0..5 'hello world' unchanged",
			"state comp 'hello world' sel 5..5 comp 0..5");
	}

	[TestMethod]
	public void When_Batch_Edits_Apart_And_Restores_Text()
	{
		var probe = InputConnectionProbe.Create("abcdef", 3);

		probe.Call("BeginBatchEdit");
		probe.Call("CommitText", "X", 1); // abcXdef
		probe.Call("SetSelection", 1, 1);
		probe.Call("CommitText", "Y", 1); // aYbcXdef
		probe.Call("SetSelection", 8, 8);
		probe.Call("CommitText", "Z", 1); // aYbcXdefZ
		probe.Call("DeleteSurroundingText", 1, 0); // aYbcXdef
		probe.Call("SetSelection", 5, 5);
		probe.Call("DeleteSurroundingText", 1, 0); // aYbcdef
		probe.Call("SetSelection", 2, 2);
		probe.Call("DeleteSurroundingText", 1, 0); // abcdef
		probe.Call("SetSelection", 3, 3);
		probe.Call("EndBatchEdit");

		probe.AssertLog();
	}

	[TestMethod]
	public void When_Batch_Edits_Apart_And_Text_Differs()
	{
		var probe = InputConnectionProbe.Create("abcdef", 3);

		probe.Call("BeginBatchEdit");
		probe.Call("CommitText", "X", 1); // abcXdef
		probe.Call("SetSelection", 1, 1);
		probe.Call("CommitText", "Y", 1); // aYbcXdef
		probe.Call("SetSelection", 5, 5);
		probe.Call("DeleteSurroundingText", 1, 0); // aYbcdef
		probe.Call("SetSelection", 2, 2);
		probe.Call("DeleteSurroundingText", 1, 0); // abcdef
		probe.Call("SetSelection", 2, 2);
		probe.Call("DeleteSurroundingText", 1, 0); // acdef
		probe.Call("CommitText", "Q", 1); // aQcdef: the same length, another text
		probe.Call("SetSelection", 3, 3);
		probe.Call("EndBatchEdit");

		probe.AssertLog(
			"composition -1..-1 'aQcdef' textChanged",
			"state text 'aQcdef' sel 3..3 comp -1..-1");
	}

	[TestMethod]
	public void When_Batch_Replaces_Same_Length_Text()
	{
		var probe = InputConnectionProbe.Create("cat", 3);

		probe.Call("BeginBatchEdit");
		probe.Call("DeleteSurroundingText", 1, 0);
		probe.Call("CommitText", "r", 1);
		probe.Call("EndBatchEdit");

		probe.AssertLog(
			"composition -1..-1 'car' textChanged",
			"state text 'car' sel 3..3 comp -1..-1");
	}

	[TestMethod]
	public void When_Batches_Nest()
	{
		var probe = InputConnectionProbe.Create("ab", 2);

		probe.Call("BeginBatchEdit");
		probe.Call("BeginBatchEdit");
		probe.Call("CommitText", "c", 1);
		probe.Call("EndBatchEdit");
		probe.AssertLog();

		probe.Call("CommitText", "d", 1);
		probe.Call("EndBatchEdit");

		probe.AssertLog(
			"composition -1..-1 'abcd' textChanged",
			"state text sel 'abcd' sel 4..4 comp -1..-1");
	}

	[TestMethod]
	public void When_Nested_Batch_Restores_Text_Changed_By_Outer()
	{
		var probe = InputConnectionProbe.Create("ab", 2);

		probe.Call("BeginBatchEdit");
		probe.Call("CommitText", "c", 1);
		probe.Call("BeginBatchEdit");
		probe.Call("DeleteSurroundingText", 1, 0);
		probe.Call("EndBatchEdit");
		probe.Call("EndBatchEdit");

		probe.AssertLog();
	}

	[TestMethod]
	public void When_Hardware_Key_Typed()
	{
		var probe = InputConnectionProbe.Create("ab", 2);

		probe.PressKey(KeyCodeC);
		probe.PressKey(KeyCodeDel);
		probe.PressKey(KeyCodeDel);

		probe.AssertLog(
			"composition -1..-1 'abc' textChanged",
			"state text sel 'abc' sel 3..3 comp -1..-1",
			"composition -1..-1 'ab' textChanged",
			"state text sel 'ab' sel 2..2 comp -1..-1",
			"composition -1..-1 'a' textChanged",
			"state text sel 'a' sel 1..1 comp -1..-1");
	}

	[TestMethod]
	public void When_Text_Written_From_TextBox()
	{
		var probe = InputConnectionProbe.Create("abc", 3);

		// What the connection does when the TextBox's own text changes (a hardware key handled by the
		// TextBox, a paste, an app setting Text): the whole text is written outside of any batch.
		probe.CallEditable("Clear");
		probe.CallEditable("Append", "abXc");

		probe.AssertLog(
			"composition -1..-1 '' textChanged",
			"state text sel '' sel 0..0 comp -1..-1",
			"composition -1..-1 'abXc' textChanged",
			"state text sel 'abXc' sel 4..4 comp -1..-1");
	}

	[TestMethod]
	public void When_Batch_Edits_Apart_And_Changes_Text_After_Undone_Edit()
	{
		var probe = InputConnectionProbe.Create("abcdef", 1);

		probe.Call("BeginBatchEdit");
		probe.Call("CommitText", "X", 1); // aXbcdef
		probe.Call("DeleteSurroundingText", 1, 0); // abcdef: the first edit undone
		probe.Call("SetSelection", 5, 5);
		probe.Call("DeleteSurroundingText", 1, 0); // abcdf
		probe.Call("CommitText", "E", 1); // abcdEf: a change after the first edit's place
		probe.Call("SetSelection", 1, 1);
		probe.Call("EndBatchEdit");

		probe.AssertLog(
			"composition -1..-1 'abcdEf' textChanged",
			"state text 'abcdEf' sel 1..1 comp -1..-1");
	}

	[TestMethod]
	public void When_Random_Batches_Then_Text_Change_Matches_Text()
	{
		var random = new Random(26934);
		var probe = InputConnectionProbe.Create("", 0, recordText: false);

		for (var batch = 0; batch < 300; batch++)
		{
			var before = probe.Text;
			probe.ResetTextChanged();
			probe.CallEditable("BeginBatchEdit");
			var edits = random.Next(7);
			var nested = edits >= 2 && random.Next(3) == 0;
			for (var edit = edits; edit > 0; edit--)
			{
				if (nested && edit == 2)
				{
					probe.CallEditable("BeginBatchEdit");
				}

				var text = probe.Text;
				var start = random.Next(text.Length + 1);
				var end = start + random.Next(Math.Min(3, text.Length - start) + 1);
				var inserted = random.Next(5) == 0
					? text.Substring(start, end - start) // the same text again
					: new string("ab"[random.Next(2)], random.Next(3));
				if (text.Length - (end - start) + inserted.Length > 8)
				{
					inserted = "";
				}

				probe.CallEditable("Replace", start, end, inserted);

				if (nested && edit == 1)
				{
					probe.CallEditable("EndBatchEdit");
				}
			}

			probe.CallEditable("EndBatchEdit");

			Assert.AreEqual(
				!string.Equals(before, probe.Text, StringComparison.Ordinal),
				probe.LastTextChanged ?? false,
				$"Batch {batch}: '{before}' -> '{probe.Text}'");
		}
	}

	[TestMethod]
	public void When_Long_Text_Edited_Then_Each_Change_Copies_It_Once()
	{
		// The composition listener receives the whole text after every change, as the IME extension does: that one copy
		// per change is needed. A 100,000-character copy is 200 KB.
		var probe = InputConnectionProbe.Create(new string('a', 100_000), 50_000, recordText: false);
		var written = new string('b', 100_000);

		probe.CallEditable("BeginBatchEdit"); // Warms up the reflection paths.
		probe.CallEditable("Replace", 50_000, 50_001, "c");
		probe.CallEditable("EndBatchEdit");

		var before = GC.GetAllocatedBytesForCurrentThread();

		// A keyboard's batch of two edits (DeleteSurroundingText on both sides of the caret) and its caret: one change.
		probe.CallEditable("BeginBatchEdit");
		probe.CallEditable("Replace", 50_001, 50_002, "");
		probe.CallEditable("Replace", 49_999, 50_000, "");
		probe.SetCaret(49_999);
		probe.CallEditable("EndBatchEdit");

		// The TextBox writing its whole text, as after a key it handled: two changes, the first of an empty text.
		probe.CallEditable("Clear");
		probe.CallEditable("Append", written);

		var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

		Assert.IsTrue(allocated < 500_000, $"Two changes of a long text allocated {allocated} bytes (two copies are 400 KB).");
	}

	private const int KeyCodeC = 31;
	private const int KeyCodeDel = 67;

	private sealed class InputConnectionProbe
	{
		private const BindingFlags AnyInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

		private readonly object _connection;
		private readonly object _editable;
		private readonly bool _recordText;
		private readonly List<string> _log = new();

		private InputConnectionProbe(object connection, object editable, bool recordText)
		{
			_connection = connection;
			_editable = editable;
			_recordText = recordText;
		}

		[DynamicDependency(DynamicallyAccessedMemberTypes.All, "Uno.UI.Runtime.Android.TextInputConnection", "Uno.UI.Runtime.Android")]
		[DynamicDependency(DynamicallyAccessedMemberTypes.All, "Uno.UI.Runtime.Android.ObservableEditingState", "Uno.UI.Runtime.Android")]
		[DynamicDependency("get_Context", "Android.App.Application", "Mono.Android")]
		[DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, "Android.Views.View", "Mono.Android")]
		[DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, "Android.Views.InputMethods.EditorInfo", "Mono.Android")]
		[DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, "Android.Views.KeyEvent", "Mono.Android")]
		[DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, "Java.Lang.String", "Mono.Android")]
		[DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, "Android.Text.SpannableStringBuilder", "Mono.Android")]
		[DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, "Android.Text.Selection", "Mono.Android")]
		[DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, "Android.Views.InputMethods.BaseInputConnection", "Mono.Android")]
		[UnconditionalSuppressMessage("Trimming", "IL2035", Justification = "Both assemblies only exist on Android, the only platform these tests run on.")]
		public static InputConnectionProbe Create(string text, int selectionStart, int? selectionEnd = null, bool recordText = true)
		{
			var context = AndroidType("Android.App.Application").GetProperty("Context")!.GetValue(null);
			var view = Activator.CreateInstance(AndroidType("Android.Views.View"), context)!;
			var editorInfo = Activator.CreateInstance(AndroidType("Android.Views.InputMethods.EditorInfo"))!;

			var connectionType = Type.GetType("Uno.UI.Runtime.Android.TextInputConnection, Uno.UI.Runtime.Android", throwOnError: true)!;
			var connection = connectionType.GetConstructors(AnyInstance).Single().Invoke(new[] { view, editorInfo, null });
			var editable = connectionType.GetProperty("Editable")!.GetValue(connection)!;

			var probe = new InputConnectionProbe(connection, editable, recordText);
			probe.CallEditable("Append", text);
			probe.Call("SetSelection", selectionStart, selectionEnd ?? selectionStart);

			var addListener = editable.GetType().GetMethod("AddEditingStateListener")!;
			var handlerType = addListener.GetParameters()[0].ParameterType;
			var onChanged = typeof(InputConnectionProbe).GetMethod(nameof(OnEditingStateChanged), AnyInstance)!;
			addListener.Invoke(editable, new object[] { Delegate.CreateDelegate(handlerType, probe, onChanged) });

			connectionType
				.GetProperty("CompositionStateChanged", AnyInstance)!
				.SetValue(connection, new Action<int, int, string?, string, bool>(probe.OnCompositionStateChanged));

			// The listener the connection registers on construction ran during the setup above; only what
			// follows is recorded.
			probe.ClearLog();
			return probe;
		}

		public void Call(string name, params object[] args) => Invoke(_connection, name, args);

		public void CallEditable(string name, params object[] args) => Invoke(_editable, name, args);

		public void SetCaret(int index)
			=> AndroidType("Android.Text.Selection")
				.GetMethods(BindingFlags.Public | BindingFlags.Static)
				.Single(m => m.Name == "SetSelection" && m.GetParameters() is { Length: 2 } p && p[1].ParameterType == typeof(int))
				.Invoke(null, new[] { _editable, index });

		public void PressKey(int keyCode)
		{
			var keyEventType = AndroidType("Android.Views.KeyEvent");
			var constructor = keyEventType
				.GetConstructors()
				.Single(c => c.GetParameters() is { Length: 2 } p && p[0].ParameterType.IsEnum && p[1].ParameterType.IsEnum);
			var parameters = constructor.GetParameters();
			var keyEvent = constructor.Invoke(new[]
			{
				Enum.ToObject(parameters[0].ParameterType, 0 /* ACTION_DOWN */),
				Enum.ToObject(parameters[1].ParameterType, keyCode),
			});

			_connection.GetType().GetMethod("handleKeyEvent")!.Invoke(_connection, new[] { keyEvent });
		}

		public void ClearLog() => _log.Clear();

		public string Text => _editable.ToString()!;

		public bool? LastTextChanged { get; private set; }

		public void ResetTextChanged() => LastTextChanged = null;

		public void AssertLog(params string[] expected)
		{
			var actual = string.Join(Environment.NewLine, _log);
			Assert.AreEqual(string.Join(Environment.NewLine, expected), actual, $"Recorded:{Environment.NewLine}{actual}");
			_log.Clear();
		}

		private void OnEditingStateChanged(bool textChanged, bool selectionChanged, bool composingRegionChanged)
		{
			LastTextChanged = textChanged;
			if (!_recordText)
			{
				return;
			}

			var flags = (textChanged ? " text" : "") + (selectionChanged ? " sel" : "") + (composingRegionChanged ? " comp" : "");
			_log.Add($"state{flags} '{_editable}' sel {Get("SelectionStart")}..{Get("SelectionEnd")} comp {Get("ComposingStart")}..{Get("ComposingEnd")}");
		}

		private void OnCompositionStateChanged(int composingStart, int composingEnd, string? composingText, string fullText, bool textChanged)
		{
			if (!_recordText)
			{
				return;
			}

			_log.Add($"composition {composingStart}..{composingEnd} '{fullText}' {(textChanged ? "textChanged" : "unchanged")}");
		}

		private object? Get(string property) => _editable.GetType().GetProperty(property)!.GetValue(_editable);

		private static void Invoke(object target, string name, object[] args)
		{
			var method = target
				.GetType()
				.GetMethods(BindingFlags.Public | BindingFlags.Instance)
				.Where(m => m.Name == name && m.GetParameters().Length == args.Length)
				.OrderBy(m => m.GetParameters().Any(p => p.ParameterType == typeof(string)) ? 1 : 0)
				.First(m => m.GetParameters().Select((p, i) => Accepts(p.ParameterType, args[i])).All(x => x));

			var converted = method
				.GetParameters()
				.Select((p, i) => args[i] is string s && p.ParameterType != typeof(string) ? JavaString(s) : args[i])
				.ToArray();

			method.Invoke(target, converted);
		}

		private static bool Accepts(Type parameterType, object argument)
			=> argument is string
				? parameterType == typeof(string) || parameterType.Name == "ICharSequence"
				: parameterType.IsInstanceOfType(argument);

		private static object JavaString(string value) => Activator.CreateInstance(AndroidType("Java.Lang.String"), value)!;

		private static Type AndroidType(string name) => Type.GetType(name + ", Mono.Android", throwOnError: true)!;
	}
}
#endif
