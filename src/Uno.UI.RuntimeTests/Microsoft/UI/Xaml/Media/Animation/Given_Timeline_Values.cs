using System;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media.Animation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

/// <summary>Edge cases of the value types that timelines use, validated on native WinUI too.</summary>
[TestClass]
[RunsOnUIThread]
public class Given_Timeline_Values
{
	private const string Namespaces = """xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" """;

	[TestMethod]
	public void When_Animation_Values_Are_Parsed_Then_They_Are_Set()
	{
		var storyboard = (Storyboard)XamlReader.Load($"""
			<Storyboard {Namespaces}>
				<ColorAnimation From="Red" To="#FF0000FF" By="Yellow" />
				<PointAnimation From="1,2" To="3,4" By="5,6" />
				<DoubleAnimation From="1" To="2" By="3" />
			</Storyboard>
			""");

		var color = (ColorAnimation)storyboard.Children[0];
		Assert.AreEqual(Microsoft.UI.Colors.Red, color.From);
		Assert.AreEqual(Microsoft.UI.Colors.Blue, color.To);
		Assert.AreEqual(Microsoft.UI.Colors.Yellow, color.By);
		var point = (PointAnimation)storyboard.Children[1];
		Assert.AreEqual(new Windows.Foundation.Point(1, 2), point.From);
		Assert.AreEqual(new Windows.Foundation.Point(3, 4), point.To);
		Assert.AreEqual(new Windows.Foundation.Point(5, 6), point.By);
		var number = (DoubleAnimation)storyboard.Children[2];
		Assert.AreEqual((1d, 2d, 3d), (number.From, number.To, number.By));
	}

	[TestMethod]
	public void When_KeyTime_Is_Negative_Then_It_Throws()
		=> Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => KeyTime.FromTimeSpan(TimeSpan.FromSeconds(-1)));

	[TestMethod]
	public void When_RepeatBehaviors_Are_Compared_Then_Only_The_Relevant_Field_Counts()
	{
		RepeatBehavior forever = new() { Type = RepeatBehaviorType.Forever, Count = 1 };
		Assert.IsTrue(forever == RepeatBehavior.Forever);
		Assert.AreEqual(RepeatBehavior.Forever, forever);

		RepeatBehavior twice = new(2) { Duration = TimeSpan.FromSeconds(1) };
		Assert.IsTrue(twice == new RepeatBehavior(2));
		Assert.IsFalse(twice == new RepeatBehavior(3));
		Assert.IsFalse(twice == RepeatBehavior.Forever);

		RepeatBehavior second = new(TimeSpan.FromSeconds(1)) { Count = 5 };
		Assert.IsTrue(second == new RepeatBehavior(TimeSpan.FromSeconds(1)));
		Assert.IsFalse(second == new RepeatBehavior(TimeSpan.FromSeconds(2)));
	}

	[TestMethod]
	[DataRow("0.1,0.2 0.3,0.4")]
	[DataRow("0.1 0.2 0.3 0.4")]
	[DataRow("0.1,0.2&#x0A;0.3,0.4")]
	[DataRow("  0.1 ,&#x09;0.2   0.3,0.4 ")]
	public void When_KeySpline_Is_Parsed_Then_Any_Whitespace_Separates(string value)
	{
		var frame = (SplineDoubleKeyFrame)XamlReader.Load($"""<SplineDoubleKeyFrame {Namespaces} KeySpline="{value}" />""");
		Assert.AreEqual(0.1, frame.KeySpline.ControlPoint1.X, 0.0001);
		Assert.AreEqual(0.2, frame.KeySpline.ControlPoint1.Y, 0.0001);
		Assert.AreEqual(0.3, frame.KeySpline.ControlPoint2.X, 0.0001);
		Assert.AreEqual(0.4, frame.KeySpline.ControlPoint2.Y, 0.0001);
	}

	[TestMethod]
	[DataRow("Forever")]
	[DataRow("Automatic")]
	[DataRow(" forever ")]
	[DataRow("AUTOMATIC")]
	[DataRow("0:0:2")]
	public void When_Duration_Is_Parsed(string value)
	{
		var animation = (DoubleAnimation)XamlReader.Load($"""<DoubleAnimation {Namespaces} Duration="{value}" />""");
		var expected = value.Trim().ToLowerInvariant() switch
		{
			"forever" => Microsoft.UI.Xaml.Duration.Forever,
			"automatic" => Microsoft.UI.Xaml.Duration.Automatic,
			_ => new Microsoft.UI.Xaml.Duration(TimeSpan.FromSeconds(2)),
		};
		Assert.AreEqual(expected, animation.Duration);
	}

	[TestMethod]
	public void When_Duration_Is_Named_In_Compiled_Xaml()
	{
		var storyboard = (Storyboard)new TestPages.AnimationIssuesControl().Resources["NamedDurationsStoryboard"];
		Assert.AreEqual(Microsoft.UI.Xaml.Duration.Forever, storyboard.Children[0].Duration);
		Assert.AreEqual(Microsoft.UI.Xaml.Duration.Automatic, storyboard.Children[1].Duration);
		Assert.AreEqual(new Microsoft.UI.Xaml.Duration(TimeSpan.FromSeconds(2)), storyboard.Children[2].Duration);
	}

	[TestMethod]
	public void When_RepeatBehavior_Is_Parsed_From_Zero_Then_It_Is_A_Duration()
	{
		var animation = (DoubleAnimation)XamlReader.Load($"""<DoubleAnimation {Namespaces} RepeatBehavior="0:0:0" />""");
		Assert.AreEqual(RepeatBehaviorType.Duration, animation.RepeatBehavior.Type);
		Assert.AreEqual(TimeSpan.Zero, animation.RepeatBehavior.Duration);
	}
}
