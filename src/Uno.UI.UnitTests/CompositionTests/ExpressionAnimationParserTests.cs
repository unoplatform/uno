using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.UI;

namespace Uno.UI.Tests.CompositionTests;

[UITestClass]
public class ExpressionAnimationParserTests
{
	[TestMethod]
	public void TestUnaryMinusExpressionWithMemberAccess()
	{
		var compositor = Compositor.GetSharedCompositor();
		var expressionAnimation = compositor.CreateExpressionAnimation("-test.Offset.X");
		var visual = compositor.CreateShapeVisual();
		visual.Offset = new Vector3(5, -10, 0);
		expressionAnimation.SetReferenceParameter("test", visual);
		var parser = new ExpressionAnimationParser(expressionAnimation.Expression);
		var expression = parser.Parse();
		var result = expression.Evaluate(expressionAnimation);
		Assert.AreEqual(-5.0f, result);
	}

	[TestMethod]
	public void TestTernaryExpression_Simple_When_True()
	{
		var compositor = Compositor.GetSharedCompositor();
		var expressionAnimation = compositor.CreateExpressionAnimation("true ? 5 : 4");
		var parser = new ExpressionAnimationParser(expressionAnimation.Expression);
		var expression = parser.Parse();
		var result = expression.Evaluate(expressionAnimation);
		Assert.AreEqual(5.0f, result);
	}

	[TestMethod]
	public void TestTernaryExpression_Simple_When_False()
	{
		var compositor = Compositor.GetSharedCompositor();
		var expressionAnimation = compositor.CreateExpressionAnimation("false ? 5 : 4");
		var parser = new ExpressionAnimationParser(expressionAnimation.Expression);
		var expression = parser.Parse();
		var result = expression.Evaluate(expressionAnimation);
		Assert.AreEqual(4.0f, result);
	}

	[TestMethod]
	public void TestTernaryExpression_Condition_Is_Binary_When_True()
	{
		var compositor = Compositor.GetSharedCompositor();
		var expressionAnimation = compositor.CreateExpressionAnimation("5 > 4 ? 8.0f : 9.0f");
		var parser = new ExpressionAnimationParser(expressionAnimation.Expression);
		var expression = parser.Parse();
		var result = expression.Evaluate(expressionAnimation);
		Assert.AreEqual(8.0f, result);
	}

	[TestMethod]
	public void TestTernaryExpression_Condition_Is_Binary_When_False()
	{
		var compositor = Compositor.GetSharedCompositor();
		var expressionAnimation = compositor.CreateExpressionAnimation("5 <= 4 ? 8.0f : 9.0f");
		var parser = new ExpressionAnimationParser(expressionAnimation.Expression);
		var expression = parser.Parse();
		var result = expression.Evaluate(expressionAnimation);
		Assert.AreEqual(9.0f, result);
	}

	[TestMethod]
	[DataRow("1 == 1 && 2 != 3", true)]
	[DataRow("1 == 2 || 2 > 1", true)]
	[DataRow("!(1 == 1)", false)]
	[DataRow("!true || true", true)]
	[DataRow("true || false && false", true)]
	[DataRow("1 + 1 == 2", true)]
	[DataRow("1 < 2 == true", true)]
	[DataRow("true == false", false)]
	[DataRow("Vector2(1, 2) == Vector2(1, 2)", true)]
	public void TestLogicalOperators(string expression, bool expected)
		=> Assert.AreEqual(expected, Evaluate(expression));

	[TestMethod]
	[DataRow("7 % 4", 3f)]
	[DataRow("1 + 7 % 4 * 2", 7f)]
	[DataRow(".5 + 1", 1.5f)]
	[DataRow("1.5E+2", 150f)]
	[DataRow("25e-2", 0.25f)]
	[DataRow("Vector3(1, 2, 3).Y", 2f)]
	[DataRow("(Vector2(1, 2) + Vector2(3, 4)).X", 4f)]
	[DataRow("(Vector3(2, 4, 8) / 2).Z", 4f)]
	[DataRow("Lerp(10, 20, 0.25)", 12.5f)]
	[DataRow("Lerp(Vector2(0, 0), Vector2(8, 4), 0.5).X", 4f)]
	[DataRow("Clamp(5, 0, 3)", 3f)]
	[DataRow("Clamp(5, 3, 0)", 0f)]
	[DataRow("Clamp(Vector2(5, -5), Vector2(0, 0), Vector2(3, 3)).Y", 0f)]
	[DataRow("Max(Vector3(1, 5, 2), Vector3(4, 3, 9)).Y", 5f)]
	[DataRow("Min(Vector2(1, 5), Vector2(4, 3)).Y", 3f)]
	[DataRow("Abs(Vector2(-1, 5)).X", 1f)]
	[DataRow("Length(Vector2(3, 4))", 5f)]
	[DataRow("LengthSquared(Vector3(1, 2, 2))", 9f)]
	[DataRow("Distance(Vector2(1, 1), Vector2(4, 5))", 5f)]
	[DataRow("DistanceSquared(Vector2(1, 1), Vector2(4, 5))", 25f)]
	[DataRow("Normalize(Vector2(0, 7)).Y", 1f)]
	[DataRow("Scale(Vector2(3, 4), 2).Y", 8f)]
	[DataRow("Transform(Vector2(1, 1), matrix3x2.createtranslation(Vector2(5, 6))).Y", 7f)]
	[DataRow("Ln(1)", 0f)]
	[DataRow("ToDegrees(Pi)", 180f)]
	[DataRow("ToRadians(180)", (float)Math.PI)]
	[DataRow("Quaternion(0, 0, 3, 4).Z", 3f)]
	[DataRow("Length(Quaternion(0, 0, 3, 4))", 5f)]
	public void TestOperatorsAndFunctions(string expression, float expected)
		=> Assert.AreEqual(expected, (float)Evaluate(expression), 0.0001f);

	[TestMethod]
	public void TestColorFunctions()
	{
		// WinUI goes through HSL unless told otherwise.
		Assert.AreEqual(Color.FromArgb(255, 75, 38, 25), Evaluate("ColorLerp(ColorRgb(255, 0, 0, 0), ColorRgb(255, 200, 100, 0), 0.5)"));
		Assert.AreEqual(Color.FromArgb(255, 100, 50, 0), Evaluate("ColorLerpRGB(ColorRgb(255, 0, 0, 0), ColorRgb(255, 200, 100, 0), 0.5)"));
		Assert.AreEqual(Color.FromArgb(255, 255, 0, 0), Evaluate("ColorHsl(0, 1, 0.5)"));
	}

	[TestMethod]
	public void TestLogicalOperators_Do_Not_Evaluate_Right_Side_Without_Need()
	{
		Assert.AreEqual(false, Evaluate("false && unknown"));
		Assert.AreEqual(true, Evaluate("true || unknown"));
	}

	[TestMethod]
	[DataRow("1 && true")]
	[DataRow("!1")]
	[DataRow("1 == true")]
	[DataRow("Length(1)")]
	[DataRow("1 = 1")]
	[DataRow("true & false")]
	public void TestInvalidExpressions(string expression)
		=> Assert.ThrowsExactly<ArgumentException>(() => Evaluate(expression));

	private static object Evaluate(string expression)
		=> new ExpressionAnimationParser(expression).Parse().Evaluate(Compositor.GetSharedCompositor().CreateExpressionAnimation(expression));
}
