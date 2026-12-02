#nullable enable

using System;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	public partial class Given_RichEditBox
	{
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public void When_Advanced_Destinations_RoundTrip_Without_Unsafe_Payloads()
		{
			const string rtf = @"{\rtf1"
				+ @"{\header Head {\b nested}}"
				+ @"{\footnote Note}"
				+ @"{\*\bkmkstart mark}body{\*\bkmkend mark}"
				+ @"{\*\vendorx escaped \{brace\}{\*\nested value}\bin3 {\}}"
				+ @"{\*\objdata 010203}{\*\passwordhash secret}}";
			var document = new RichEditBox().Document;

			document.SetText(TextSetOptions.FormatRtf, rtf);
			document.GetText(TextGetOptions.FormatRtf, out var exported);

			StringAssert.Contains(exported, @"{\header Head {\b nested}}");
			StringAssert.Contains(exported, @"{\footnote Note}");
			StringAssert.Contains(exported, @"{\*\bkmkstart mark}");
			StringAssert.Contains(exported, @"{\*\bkmkend mark}");
			Assert.IsFalse(exported.Contains(@"\vendorx", StringComparison.Ordinal));
			Assert.IsFalse(exported.Contains(@"\objdata", StringComparison.Ordinal));
			Assert.IsFalse(exported.Contains(@"\passwordhash", StringComparison.Ordinal));
		}

		[TestMethod]
		public void When_Unsafe_Destination_Is_Nested_The_Outer_Group_Is_Not_Preserved()
		{
			const string rtf = @"{\rtf1{\*\vendorx safe {\*\objdata 010203}{\*\passwordhash secret}}body}";
			var document = new RichEditBox().Document;

			document.SetText(TextSetOptions.FormatRtf, rtf);
			document.GetText(TextGetOptions.FormatRtf, out var exported);

			Assert.IsFalse(exported.Contains(@"\vendorx", StringComparison.Ordinal));
			Assert.IsFalse(exported.Contains(@"\objdata", StringComparison.Ordinal));
			Assert.IsFalse(exported.Contains(@"\passwordhash", StringComparison.Ordinal));
		}

		[TestMethod]
		public void When_Active_External_Destinations_Are_Not_Preserved()
		{
			const string rtf = @"{\rtf1"
				+ @"{\*\template \\attacker\share\evil.dotm}"
				+ @"{\*\formfield{\*\ffentrymcr AutoOpen}}"
				+ @"{\*\mailmerge \\attacker\share\data}"
				+ @"{\*\htmltag <script>alert(1)</script>}"
				+ @"{\*\fontemb payload}body}";
			var document = new RichEditBox().Document;

			document.SetText(TextSetOptions.FormatRtf, rtf);
			document.GetText(TextGetOptions.FormatRtf, out var exported);

			Assert.IsFalse(exported.Contains(@"\template", StringComparison.Ordinal));
			Assert.IsFalse(exported.Contains(@"\formfield", StringComparison.Ordinal));
			Assert.IsFalse(exported.Contains(@"\mailmerge", StringComparison.Ordinal));
			Assert.IsFalse(exported.Contains(@"\htmltag", StringComparison.Ordinal));
			Assert.IsFalse(exported.Contains(@"\fontemb", StringComparison.Ordinal));
		}

		[TestMethod]
		public void When_Active_Field_Is_Nested_The_Outer_Group_Is_Not_Preserved()
		{
			const string rtf = @"{\rtf1{\*\vendorx safe {\field{\*\fldinst DDEAUTO cmd.exe}}}body}";
			var document = new RichEditBox().Document;

			document.SetText(TextSetOptions.FormatRtf, rtf);
			document.GetText(TextGetOptions.FormatRtf, out var exported);

			Assert.IsFalse(exported.Contains(@"\vendorx", StringComparison.Ordinal));
			Assert.IsFalse(exported.Contains(@"\field", StringComparison.Ordinal));
			Assert.IsFalse(exported.Contains("DDEAUTO", StringComparison.OrdinalIgnoreCase));
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public void When_Table_Is_Untouched_Row_And_Cell_Descriptors_RoundTrip()
		{
			const string rtf = @"{\rtf1\trowd\trgaph108\clvertalc\cellx1200"
				+ @"\clvertalb\cellx2400\intbl first\cell second\cell\row tail}";
			var document = new RichEditBox().Document;

			document.SetText(TextSetOptions.FormatRtf, rtf);
			document.GetText(TextGetOptions.None, out var text);
			document.GetText(TextGetOptions.FormatRtf, out var exported);

			StringAssert.StartsWith(text, "first\tsecond\t\rtail");
			StringAssert.Contains(exported, @"\trowd");
			StringAssert.Contains(exported, @"\trgaph108");
			StringAssert.Contains(exported, @"\clvertalc");
			StringAssert.Contains(exported, @"\cellx1200");
			StringAssert.Contains(exported, @"\clvertalb");
			StringAssert.Contains(exported, @"\cellx2400");
			StringAssert.Contains(exported, @"\cell");
			StringAssert.Contains(exported, @"\row");
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public void When_Nested_Table_Is_Untouched_Nested_Boundaries_RoundTrip()
		{
			const string rtf = @"{\rtf1\trowd\cellx3000\intbl outer "
				+ @"{\trowd\itap2\cellx1000 nested\cell\nestrow}"
				+ @" after\cell\row}";
			var document = new RichEditBox().Document;

			document.SetText(TextSetOptions.FormatRtf, rtf);
			document.GetText(TextGetOptions.FormatRtf, out var exported);

			StringAssert.Contains(exported, @"\itap2");
			StringAssert.Contains(exported, @"\nestrow");
			Assert.AreEqual(2, Count(exported, @"\trowd"));
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public void When_Edit_Is_Outside_Table_Preservation_Remains()
		{
			const string rtf = @"{\rtf1\trowd\cellx1000\intbl A\cell\row tail}";
			var document = new RichEditBox().Document;
			document.SetText(TextSetOptions.FormatRtf, rtf);

			var end = document.GetRange(0, int.MaxValue).EndPosition;
			document.GetRange(end, end).SetText(TextSetOptions.None, "!");
			document.GetText(TextGetOptions.FormatRtf, out var exported);

			StringAssert.Contains(exported, @"\trowd");
			StringAssert.Contains(exported, @"\cellx1000");
			StringAssert.Contains(exported, @"\cell");
			StringAssert.Contains(exported, @"\row");
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public void When_Edit_Is_Inside_Table_Preserves_Metadata_And_Content()
		{
			const string rtf = @"{\rtf1\trowd\cellx1000\intbl AB\cell\row tail}";
			var document = new RichEditBox().Document;
			document.SetText(TextSetOptions.FormatRtf, rtf);

			document.GetRange(1, 1).SetText(TextSetOptions.None, "x");
			document.GetText(TextGetOptions.FormatRtf, out var exported);

			StringAssert.Contains(exported, @"\trowd");
			StringAssert.Contains(exported, @"\cellx1000");
			StringAssert.Contains(exported, @"\intbl");
			StringAssert.Contains(exported, "AxB");
			StringAssert.Contains(exported, @"\row");
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public void When_Outer_Table_Is_Edited_Nested_Table_Metadata_Is_Preserved()
		{
			const string rtf = @"{\rtf1\trowd\cellx3000\intbl outer "
				+ @"{\trowd\itap2\cellx1000 nested\cell\nestrow}"
				+ @" after\cell\row}";
			var document = new RichEditBox().Document;
			document.SetText(TextSetOptions.FormatRtf, rtf);

			document.GetRange(1, 1).SetText(TextSetOptions.None, "x");
			document.GetText(TextGetOptions.FormatRtf, out var exported);

			Assert.AreEqual(2, Count(exported, @"\trowd"));
			StringAssert.Contains(exported, @"\itap2");
			StringAssert.Contains(exported, @"\nestrow");
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public void When_Table_Invalidation_Is_Undone_Preserved_Metadata_Is_Restored()
		{
			const string rtf = @"{\rtf1\trowd\cellx1000\intbl AB\cell\row tail}";
			var document = new RichEditBox().Document;
			document.SetText(TextSetOptions.FormatRtf, rtf);
			document.ClearUndoRedoHistory();

			document.GetRange(1, 1).SetText(TextSetOptions.None, "x");
			document.Undo();
			document.GetText(TextGetOptions.FormatRtf, out var undone);
			document.Redo();
			document.GetText(TextGetOptions.FormatRtf, out var redone);

			StringAssert.Contains(undone, @"\trowd");
			StringAssert.Contains(undone, @"\cellx1000");
			StringAssert.Contains(redone, @"\trowd");
			StringAssert.Contains(redone, "AxB");
		}

		[TestMethod]
		public void When_Table_Boundary_Is_Deleted_Invalidated_Metadata_Is_Dropped()
		{
			const string rtf = @"{\rtf1\trowd\cellx1000\intbl AB\cell\row tail}";
			var document = new RichEditBox().Document;
			document.SetText(TextSetOptions.FormatRtf, rtf);
			document.GetText(TextGetOptions.None, out var text);
			var cellBoundary = text.IndexOf('\t');

			document.GetRange(cellBoundary, cellBoundary + 1).SetText(TextSetOptions.None, string.Empty);
			document.GetText(TextGetOptions.FormatRtf, out var exported);

			Assert.IsFalse(exported.Contains(@"\trowd", StringComparison.Ordinal));
			Assert.IsFalse(exported.Contains(@"\cellx", StringComparison.Ordinal));
			Assert.IsFalse(exported.Contains(@"\intbl", StringComparison.Ordinal));
			Assert.IsFalse(exported.Contains(@"\row", StringComparison.Ordinal));
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public void When_Text_Is_Inserted_Into_Empty_Table_Cell_RoundTrip_Preserves_It()
		{
			const string rtf = @"{\rtf1\trowd\cellx1000\cellx2000\intbl\cell B\cell\row}";
			var document = new RichEditBox().Document;
			document.SetText(TextSetOptions.FormatRtf, rtf);

			document.GetRange(0, 0).SetText(TextSetOptions.None, "x");
			document.GetText(TextGetOptions.FormatRtf, out var exported);
			var roundTrip = new RichEditBox().Document;
			roundTrip.SetText(TextSetOptions.FormatRtf, exported);
			roundTrip.GetText(TextGetOptions.None, out var text);

			StringAssert.StartsWith(text, "x\tB\t\r");
			StringAssert.Contains(exported, @"\cell");
			StringAssert.Contains(exported, @"\row");
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public void When_Text_Is_Inserted_At_Table_Start_Metadata_Rebases_After_The_Insert()
		{
			const string rtf = @"{\rtf1\trowd\cellx1000\intbl AB\cell\row tail}";
			var document = new RichEditBox().Document;
			document.SetText(TextSetOptions.FormatRtf, rtf);

			document.GetRange(0, 0).SetText(TextSetOptions.None, "x");
			document.GetText(TextGetOptions.FormatRtf, out var exported);

			StringAssert.Contains(exported, @"\trowd");
			StringAssert.Contains(exported, @"\cellx1000");
			StringAssert.Contains(exported, "xAB");
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public void When_Opaque_Destination_Exceeds_Budget_Import_Is_Rejected()
		{
			var rtf = @"{\rtf1{\header " + new string('x', 256 * 1024 + 1) + "}}";
			var document = new RichEditBox().Document;

			Assert.ThrowsExactly<ArgumentException>(() => document.SetText(TextSetOptions.FormatRtf, rtf));
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public void When_Empty_Objects_Exceed_Text_Object_Budget_Import_Is_Rejected()
		{
			var rtf = @"{\rtf1" + string.Concat(
				System.Linq.Enumerable.Repeat(@"{\object}", 129)) + "}";
			var document = new RichEditBox().Document;

			Assert.ThrowsExactly<ArgumentException>(() => document.SetText(TextSetOptions.FormatRtf, rtf));
		}

		[TestMethod]
		public void When_Control_Word_Is_Followed_By_Non_Ascii_Text_The_Word_Ends()
		{
			// RTF control words and parameters are ASCII only: "\bä" is \b followed by the text "ä".
			var document = new RichEditBox().Document;

			document.SetText(TextSetOptions.FormatRtf, "{\\rtf1 a\\b\u00e4 c}");
			GetTextWithoutFinalEop(document, out var bold);
			Assert.AreEqual("a\u00e4 c", bold);
			Assert.AreEqual(FormatEffect.On, document.GetRange(1, 2).CharacterFormat.Bold);

			document.SetText(TextSetOptions.FormatRtf, "{\\rtf1 a\\fs\u0663 c}");
			GetTextWithoutFinalEop(document, out var digit);
			Assert.AreEqual("a\u0663 c", digit);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public void When_Unsafe_Destination_Is_Followed_By_Non_Ascii_Text_It_Is_Not_Preserved()
		{
			var document = new RichEditBox().Document;

			document.SetText(TextSetOptions.FormatRtf, "{\\rtf1\\ansi{\\header {\\object\u00e4\\objemb{\\*\\objdata\u00e4 0105}}}Body}");
			document.GetText(TextGetOptions.FormatRtf, out var exported);

			Assert.IsFalse(exported.Contains(@"\object", StringComparison.Ordinal));
			Assert.IsFalse(exported.Contains(@"\objdata", StringComparison.Ordinal));
			GetTextWithoutFinalEop(document, out var text);
			Assert.AreEqual("Body", text);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		[DataRow(@"docs/page", true)]
		[DataRow(@"docs/page?ref=1#part", true)]
		[DataRow(@"../payload.hta", false)]
		[DataRow(@"docs/../../payload.hta", false)]
		[DataRow(@"%2e%2e/payload.hta", false)]
		[DataRow(@"docs%23/../../payload.hta", false)]
		[DataRow(@"docs%3f/../../payload.hta", false)]
		[DataRow(@"docs/page.rtf?x=../..#top", true)]
		[DataRow(@".. /payload.hta", false)]
		[DataRow(@"docs\\..\\payload.hta", false)]
		[DataRow(@"/root/payload.hta", false)]
		public void When_Relative_Hyperlink_Is_Exported_Only_Forward_Paths_Are_Kept(string target, bool kept)
		{
			var document = new RichEditBox().Document;
			document.SetText(TextSetOptions.FormatRtf, @"{\rtf1{\field{\*\fldinst HYPERLINK """ + target + @"""}{\fldrslt link}}}");
			Assert.IsFalse(string.IsNullOrEmpty(document.GetRange(0, 1).Link), "The link must be imported for the export check to be meaningful.");

			document.GetText(TextGetOptions.FormatRtf, out var exported);

			Assert.AreEqual(kept, exported.Contains("HYPERLINK", StringComparison.Ordinal));
			Assert.Contains("link", exported);
		}

		private static int Count(string value, string token)
		{
			var count = 0;
			var position = 0;
			while ((position = value.IndexOf(token, position, StringComparison.Ordinal)) >= 0)
			{
				count++;
				position += token.Length;
			}
			return count;
		}
	}
}
