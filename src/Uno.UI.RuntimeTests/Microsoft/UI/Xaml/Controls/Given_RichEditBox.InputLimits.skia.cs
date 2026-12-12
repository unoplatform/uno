#nullable enable

using System;
using System.Linq;
using System.Xml.Linq;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_RichEditBox
{
	[TestMethod]
	[RunsOnUIThread]
	[DataRow(10, 10)]
	[DataRow(200, 0)]
	public void When_UnicodeMath_Radicals_Are_Nested_Then_The_Depth_Limit_Applies(int radicals, int expectedSquareRoots)
	{
		var richEditBox = new RichEditBox();
		richEditBox.Document.SetMathMode(RichEditMathMode.MathOnly);

		richEditBox.Document.Selection.TypeText(new string('√', radicals) + "x ");

		richEditBox.Document.GetMathML(out var mathMl);
		var squareRoots = XDocument.Parse(mathMl).Descendants().Count(element => element.Name.LocalName == "msqrt");
		Assert.AreEqual(expectedSquareRoots, squareRoots);
	}

	[TestMethod]
	public void When_UnicodeMath_Radical_Chain_Is_Very_Long_Then_Conversion_Is_Refused()
	{
		Assert.IsFalse(MathDocument.TryConvertUnicodeMath(new string('√', 200_000) + "x ", out _));
	}

	[TestMethod]
	[RunsOnUIThread]
	public void When_Rtf_Groups_Are_Nested_Too_Deep_Then_It_Is_Rejected_Before_Allocating()
	{
		var document = new RichEditBox().Document;
		var rtf = @"{\rtf1" + new string('{', 1_000_000);

		var before = GC.GetAllocatedBytesForCurrentThread();
		Assert.ThrowsExactly<ArgumentException>(() => document.SetText(TextSetOptions.FormatRtf, rtf));
		var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

		// Closing the open groups would copy the 2 MB input before the depth limit rejected it.
		Assert.IsLessThan(512 * 1024, allocated);
	}
}
