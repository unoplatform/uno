using System;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Extensions;

namespace Uno.UI.Tests.Extensions
{
	[UITestClass]
	public class Given_VisualTreeExtensions
	{
		[TestMethod]
		public void When_TryGetDpValue_TypeMatches_Then_True()
		{
			VisualTreeExtensions.TryGetDpValue<double>(new Border { Opacity = 0.5 }, "Opacity", out var opacity).Should().BeTrue();
			opacity.Should().Be(0.5);
		}

		[TestMethod]
		public void When_TryGetDpValue_TypeMismatch_Then_FalseWithoutThrowing()
		{
			VisualTreeExtensions.TryGetDpValue<string>(new Border(), "Opacity", out var value).Should().BeFalse();
			value.Should().BeNull();
		}

		[TestMethod]
		public void When_TryGetDpValue_MissingOrNotDependencyObject_Then_False()
		{
			VisualTreeExtensions.TryGetDpValue<double>(new Border(), "NoSuchProperty", out _).Should().BeFalse();
			VisualTreeExtensions.TryGetDpValue<double>("not a dependency object", "Opacity", out _).Should().BeFalse();
		}

		[TestMethod]
		public void When_TryGetDpValue_ValueIsNull_Then_False()
		{
			VisualTreeExtensions.TryGetDpValue<Brush>(new Border(), "Background", out _).Should().BeFalse();
		}

		[TestMethod]
		public void When_DescribeLayout_AllDefaults_Then_OnlyActualSize()
		{
			VisualTreeExtensions.DescribeLayout(new Border()).Should().Equal("Actual=0x0");
		}

		[TestMethod]
		public void When_DescribeLayout_NonDefaults_Then_Listed()
		{
			var border = new Border
			{
				Margin = new Thickness(1, 2, 3, 4),
				Padding = new Thickness(5),
				Opacity = 0.5,
				Visibility = Visibility.Collapsed,
				HorizontalAlignment = HorizontalAlignment.Left,
				Width = 100,
			};

			VisualTreeExtensions.DescribeLayout(border).Should().Equal(
				"Actual=0x0",
				"Constraints=[0,100,Infinity]x[0,NaN,Infinity]",
				"HV=Left/Stretch",
				"Margin=[1,2,3,4]",
				"Padding=5",
				"Opacity=0.5",
				"Collapsed");
		}

		[TestMethod]
		public void When_DescribeLayout_Grid_Then_DefinitionsAndCell()
		{
			var cell = new Border();
			Grid.SetRow(cell, 1);
			var grid = new Grid
			{
				ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } },
				RowDefinitions = { new RowDefinition(), new RowDefinition() },
				Children = { cell },
			};

			VisualTreeExtensions.DescribeLayout(grid).Should().Contain("Columns=*,A").And.Contain("Rows=*,*");
			VisualTreeExtensions.DescribeLayout(cell).Should().Contain("R1C0");
		}

		[TestMethod]
		public void When_DescribeVisual_Then_BorderAndBackgroundListed()
		{
			var border = new Border { Background = new SolidColorBrush(Colors.Red), BorderBrush = new SolidColorBrush(Colors.Blue), BorderThickness = new Thickness(1) };

			VisualTreeExtensions.DescribeVisual(border).Should().Equal(
				"Actual=0x0",
				"BorderThickness=1",
				"BorderBrush=Blue",
				"Background=Red");
		}

		[TestMethod]
		public void When_TreeGraph_Then_IndentedByDepth()
		{
			var root = new Border { Name = "Root", Child = new Border { Name = "Inner" } };

			root.TreeGraph(_ => Array.Empty<string>()).Should().Be(
				"Border#Root" + Environment.NewLine +
				"    Border#Inner" + Environment.NewLine);
		}

		[TestMethod]
		public void When_TreeGraph_DescriberThrows_Then_ReportedAfterASpace()
		{
			new Border().TreeGraph(_ => throw new InvalidOperationException("boom"))
				.Should().StartWith("Border // threw InvalidOperationException: boom");
		}
	}
}
