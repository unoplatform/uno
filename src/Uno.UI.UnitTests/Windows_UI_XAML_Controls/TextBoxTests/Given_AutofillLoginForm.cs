#nullable enable

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Xaml.Controls;
using Windows.Foundation;
using Field = Uno.UI.Xaml.Controls.AutofillLoginForm.Field;

namespace Uno.UI.Tests.TextBoxTests;

[UITestClass]
public class Given_AutofillLoginForm
{
	private static Field Text(double x, double y, double width = 200, bool isVisible = true, bool acceptsReturn = false)
		=> new(IsPassword: false, acceptsReturn, new Rect(x, y, width, 32), isVisible);

	private static Field Password(double x, double y, double width = 200)
		=> new(IsPassword: true, AcceptsReturn: false, new Rect(x, y, width, 32), IsVisible: true);

	[TestMethod]
	public void When_Text_Right_Above_Password()
	{
		var pairs = AutofillLoginForm.GetLoginPairs([Text(0, 0), Password(0, 40)]);

		CollectionAssert.AreEqual(new[] { (0, 1) }, pairs);
	}

	[TestMethod]
	public void When_Other_Inputs_Are_Further_Above_Or_Below()
	{
		var pairs = AutofillLoginForm.GetLoginPairs([Text(0, 0), Text(0, 100), Password(0, 200), Text(0, 300)]);

		CollectionAssert.AreEqual(new[] { (1, 2) }, pairs);
	}

	[TestMethod]
	public void When_Text_Above_Is_Hidden_Then_The_Visible_One_Above_It()
	{
		var pairs = AutofillLoginForm.GetLoginPairs([Text(0, 0), Text(0, 100, isVisible: false), Password(0, 200)]);

		CollectionAssert.AreEqual(new[] { (0, 2) }, pairs);
	}

	[TestMethod]
	public void When_Text_Above_Shares_Its_Row()
	{
		// First name | last name above the password of a sign-up form.
		var pairs = AutofillLoginForm.GetLoginPairs([Text(0, 0, width: 100), Text(110, 0, width: 90), Password(0, 40)]);

		Assert.AreEqual(0, pairs.Count);
	}

	[TestMethod]
	public void When_Input_Beside_The_Form_Shares_Its_Row()
	{
		// A search box in another pane, at the height of the username.
		var pairs = AutofillLoginForm.GetLoginPairs([Text(300, 0, width: 100), Text(0, 0), Password(0, 40)]);

		CollectionAssert.AreEqual(new[] { (1, 2) }, pairs);
	}

	[TestMethod]
	public void When_Password_Above_Then_Only_The_First_Password_Pairs()
	{
		// A password and its confirmation.
		var pairs = AutofillLoginForm.GetLoginPairs([Text(0, 0), Password(0, 40), Password(0, 80)]);

		CollectionAssert.AreEqual(new[] { (0, 1) }, pairs);
	}

	[TestMethod]
	public void When_Multiline_Text_Above()
	{
		var pairs = AutofillLoginForm.GetLoginPairs([Text(0, 0, acceptsReturn: true), Password(0, 40)]);

		Assert.AreEqual(0, pairs.Count);
	}

	[TestMethod]
	public void When_Text_Above_Does_Not_Overlap_Horizontally()
	{
		var pairs = AutofillLoginForm.GetLoginPairs([Text(0, 0, width: 100), Password(150, 40, width: 100)]);

		Assert.AreEqual(0, pairs.Count);
	}

	[TestMethod]
	public void When_Bounds_Overlap_By_Rounding()
	{
		var pairs = AutofillLoginForm.GetLoginPairs([Text(0, 0.5), Password(0, 32)]);

		CollectionAssert.AreEqual(new[] { (0, 1) }, pairs);
	}
}
