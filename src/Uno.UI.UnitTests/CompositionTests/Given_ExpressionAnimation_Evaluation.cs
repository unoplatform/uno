using System;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.Tests.CompositionTests;

[UITestClass]
public class Given_ExpressionAnimation_Evaluation
{
	/// <summary>Counts how often an expression reads it, which is how often the expression is evaluated.</summary>
	private sealed class Counter(Compositor compositor) : CompositionObject(compositor)
	{
		public int Reads { get; set; }

		internal override object GetAnimatableProperty(string propertyName, string subPropertyName)
		{
			Reads++;
			return 0f;
		}
	}

	private static ExpressionAnimation Expression(string text, params (string Name, CompositionObject Value)[] references)
	{
		var expression = Compositor.GetSharedCompositor().CreateExpressionAnimation(text);
		foreach (var (name, value) in references)
		{
			expression.SetReferenceParameter(name, value);
		}

		return expression;
	}

	private static CompositionPropertySet PropertySet(params string[] scalars)
	{
		var set = Compositor.GetSharedCompositor().CreatePropertySet();
		foreach (var name in scalars)
		{
			set.InsertScalar(name, 0);
		}

		return set;
	}

	private static float Scalar(CompositionPropertySet set, string name)
	{
		Assert.AreEqual(CompositionGetValueStatus.Succeeded, set.TryGetScalar(name, out var value));
		return value;
	}

	[TestMethod]
	public void When_Inputs_Depend_On_Each_Other_Then_Evaluated_Once_With_Final_Values()
	{
		Counter counter = new(Compositor.GetSharedCompositor());
		var input = PropertySet("x", "twice", "triple");
		var output = PropertySet("sum");
		output.StartAnimation("sum", Expression("i.x + i.twice + i.triple + c.Any", ("i", input), ("c", counter)));
		input.StartAnimation("twice", Expression("i.x * 2", ("i", input)));
		input.StartAnimation("triple", Expression("i.twice + i.x", ("i", input)));

		// The order the expressions depend on each other in is learned from the first change.
		input.InsertScalar("x", 1);
		Assert.AreEqual(6, Scalar(output, "sum"));

		counter.Reads = 0;
		input.InsertScalar("x", 2);

		Assert.AreEqual(12, Scalar(output, "sum"));
		Assert.AreEqual(1, counter.Reads);
	}

	[TestMethod]
	public void When_Another_Property_Of_The_Set_Changes_Then_Not_Evaluated()
	{
		Counter counter = new(Compositor.GetSharedCompositor());
		var input = PropertySet("used", "unused");
		var output = PropertySet("value");
		output.StartAnimation("value", Expression("i.Used + c.Any", ("i", input), ("c", counter)));

		counter.Reads = 0;
		input.InsertScalar("unused", 5);
		Assert.AreEqual(0, counter.Reads);

		input.InsertScalar("used", 5);
		Assert.AreEqual(1, counter.Reads);
		Assert.AreEqual(5, Scalar(output, "value"));
	}

	[TestMethod]
	public void When_Property_Is_Read_Through_The_Owner_Of_The_Set()
	{
		var visual = Compositor.GetSharedCompositor().CreateContainerVisual();
		visual.Properties.InsertScalar("Progress", 0);
		var output = PropertySet("value");
		output.StartAnimation("value", Expression("v.Progress * 2", ("v", visual)));

		visual.Properties.InsertScalar("Progress", 4);

		Assert.AreEqual(8, Scalar(output, "value"));
	}

	[TestMethod]
	public void When_Other_Branch_Of_A_Condition_Is_Taken_Then_Its_Inputs_Are_Followed()
	{
		var input = PropertySet("which", "a", "b");
		var output = PropertySet("value");
		output.StartAnimation("value", Expression("i.which > 0 ? i.a : i.b", ("i", input)));

		input.InsertScalar("which", 1);
		input.InsertScalar("a", 3);

		Assert.AreEqual(3, Scalar(output, "value"));
	}

	[TestMethod]
	public void When_Property_Of_This_Target_Changes()
	{
		var visual = Compositor.GetSharedCompositor().CreateContainerVisual();
		visual.StartAnimation("Scale", Expression("Vector3(this.Target.Offset.Z, this.Target.Offset.Z, 1)"));

		visual.Offset = new Vector3(0, 0, 2);

		Assert.AreEqual(new Vector3(2, 2, 1), visual.Scale);
	}

	[TestMethod]
	public void When_Derived_Property_Is_Read()
	{
		var visual = Compositor.GetSharedCompositor().CreateContainerVisual();
		var output = PropertySet("value");
		output.StartAnimation("value", Expression("v.RotationAngleInDegrees", ("v", visual)));

		visual.RotationAngle = MathF.PI;

		Assert.AreEqual(180, Scalar(output, "value"), 0.001f);
	}

	[TestMethod]
	[Timeout(10000)]
	public void When_Expressions_Form_A_Cycle_Then_Evaluation_Ends()
	{
		var a = PropertySet("x", "start");
		var b = PropertySet("y");
		a.StartAnimation("x", Expression("b.y + a.start + 1", ("a", a), ("b", b)));
		b.StartAnimation("y", Expression("a.x + 1", ("a", a)));

		a.InsertScalar("start", 1);

		Assert.IsTrue(float.IsFinite(Scalar(a, "x")));
	}

	[TestMethod]
	[DataRow("-r.x")]
	[DataRow("(r.x)")]
	[DataRow("1 + r.x")]
	[DataRow("Max(1, r.x)")]
	[DataRow("r.x > 1 ? 2 : 3")]
	public void When_Stopped_Then_References_Are_Released(string text)
	{
		var input = PropertySet("x");
		var output = PropertySet("value");
		output.StartAnimation("value", Expression(text, ("r", input)));
		Assert.AreEqual(1, input.ContextEntriesCount);

		output.StopAnimation("value");

		Assert.AreEqual(0, input.ContextEntriesCount);
	}
}
