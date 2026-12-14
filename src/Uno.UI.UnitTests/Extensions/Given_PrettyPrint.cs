using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Extensions;
using Windows.UI;

namespace Uno.UI.Tests.Extensions
{
	[UITestClass]
	public class Given_PrettyPrint
	{
		private CultureInfo _originalCulture;

		[TestInitialize]
		public void Init() => _originalCulture = CultureInfo.CurrentCulture;

		[TestCleanup]
		public void Cleanup() => CultureInfo.CurrentCulture = _originalCulture;

		[TestMethod]
		public void When_CultureUsesCommaDecimals_Then_NumbersAreInvariant()
		{
			CultureInfo.CurrentCulture = new CultureInfo("fr-FR");

			PrettyPrint.FormatSize(1.5, 2.5).Should().Be("1.5x2.5");
			PrettyPrint.FormatPoint(1.5, 2.5).Should().Be("1.5,2.5");
			PrettyPrint.FormatValue(1.5).Should().Be("1.5");
			PrettyPrint.FormatThickness(new Thickness(1.5)).Should().Be("1.5");
			PrettyPrint.FormatTransform(new RotateTransform { Angle = 1.5 }).Should().Be("Rotate(1.5°)");
		}

		[TestMethod]
		public void When_Zero_Then_NotEmpty()
		{
			PrettyPrint.FormatGridLength(0, GridUnitType.Pixel).Should().Be("0");
			PrettyPrint.FormatGridLength(0, GridUnitType.Star).Should().Be("0*");
			PrettyPrint.FormatBrush(new SolidColorBrush(Colors.Red) { Opacity = 0 }).Should().Be("Red*0");
		}

		[TestMethod]
		public void When_Null_Then_NullText()
		{
			PrettyPrint.FormatType(null).Should().Be("null");
			PrettyPrint.FormatValue(null).Should().Be("null");
			PrettyPrint.FormatBrush(null).Should().Be("null");
			PrettyPrint.FormatTransform(null).Should().Be("null");
		}

		[TestMethod]
		public void When_FormatType()
		{
			PrettyPrint.FormatType(new Border()).Should().Be("Border");
			PrettyPrint.FormatType(new Border { Name = "Root" }).Should().Be("Border#Root");
			PrettyPrint.FormatType("text").Should().Be("String");
		}

		[TestMethod]
		public void When_FormatBrush()
		{
			PrettyPrint.FormatBrush(new SolidColorBrush(Colors.Red)).Should().Be("Red");
			PrettyPrint.FormatBrush(new SolidColorBrush(Color.FromArgb(0x80, 1, 2, 3))).Should().Be("#80010203");
			PrettyPrint.FormatBrush(new SolidColorBrush(Colors.Red) { Opacity = 0.5 }).Should().Be("Red*0.5");
			PrettyPrint.FormatBrush(new LinearGradientBrush()).Should().Be("LinearGradientBrush");
		}

		[TestMethod]
		public void When_FormatGridDefinition()
		{
			PrettyPrint.FormatGridDefinition(new ColumnDefinition { Width = GridLength.Auto }).Should().Be("A");
			PrettyPrint.FormatGridDefinition(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) }).Should().Be("2*");
			PrettyPrint.FormatGridDefinition(new RowDefinition { Height = new GridLength(50) }).Should().Be("50");
			PrettyPrint.FormatGridDefinition(new RowDefinition { Height = new GridLength(50), MinHeight = 10, MaxHeight = 100 }).Should().Be("[10~50~100]");
			PrettyPrint.FormatGridDefinition(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 10 }).Should().Be("[10~A~Infinity]");
		}

		[TestMethod]
		public void When_FormatTransform_Identity()
		{
			PrettyPrint.FormatTransform(new TranslateTransform()).Should().Be("Translate(identity)");
			PrettyPrint.FormatTransform(new ScaleTransform()).Should().Be("Scale(identity)");
			PrettyPrint.FormatTransform(new RotateTransform()).Should().Be("Rotate(identity)");
			PrettyPrint.FormatTransform(new SkewTransform()).Should().Be("Skew(identity)");
			PrettyPrint.FormatTransform(new CompositeTransform()).Should().Be("Composite(identity)");
			PrettyPrint.FormatTransform(new MatrixTransform()).Should().Be("Matrix(identity)");
		}

		[TestMethod]
		public void When_FormatTransform_WithCenter()
		{
			PrettyPrint.FormatTransform(new TranslateTransform { X = 10, Y = 20 }).Should().Be("Translate(10,20)");
			PrettyPrint.FormatTransform(new ScaleTransform { ScaleX = 2, ScaleY = 2 }).Should().Be("Scale(2x,2x)");
			PrettyPrint.FormatTransform(new RotateTransform { Angle = 45, CenterX = 10, CenterY = 10 }).Should().Be("Rotate(45°)@10,10");
		}

		[TestMethod]
		public void When_FormatTransform_Composite()
		{
			PrettyPrint.FormatTransform(new CompositeTransform { ScaleX = 2, ScaleY = 2, Rotation = 45, CenterX = 10, CenterY = 10 })
				.Should().Be("Scale(2x,2x)Rotate(45°)@10,10");
			PrettyPrint.FormatTransform(new CompositeTransform { TranslateX = 1 })
				.Should().Be("Translate(1,0)");
		}

		[TestMethod]
		public void When_FormatTransform_Group()
		{
			var group = new TransformGroup();
			group.Children.Add(new TranslateTransform { X = 1, Y = 2 });
			group.Children.Add(new RotateTransform { Angle = 45 });

			PrettyPrint.FormatTransform(group).Should().Be("Translate(1,2)|Rotate(45°)");
		}
	}
}
