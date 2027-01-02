#if __SKIA__ || WINAPPSDK
using System;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media;

[TestClass]
[RunsOnUIThread]
public class Given_PlaneProjection
{
	[TestMethod]
	public void When_Default_Values()
	{
		var projection = new PlaneProjection();

		// CenterOfRotationX and CenterOfRotationY default to 0.5 (center of element)
		Assert.AreEqual(0.5, projection.CenterOfRotationX);
		Assert.AreEqual(0.5, projection.CenterOfRotationY);
		Assert.AreEqual(0.0, projection.CenterOfRotationZ);

		// All rotations default to 0
		Assert.AreEqual(0.0, projection.RotationX);
		Assert.AreEqual(0.0, projection.RotationY);
		Assert.AreEqual(0.0, projection.RotationZ);

		// All offsets default to 0
		Assert.AreEqual(0.0, projection.LocalOffsetX);
		Assert.AreEqual(0.0, projection.LocalOffsetY);
		Assert.AreEqual(0.0, projection.LocalOffsetZ);
		Assert.AreEqual(0.0, projection.GlobalOffsetX);
		Assert.AreEqual(0.0, projection.GlobalOffsetY);
		Assert.AreEqual(0.0, projection.GlobalOffsetZ);
	}

	[TestMethod]
	public void When_Set_RotationX()
	{
		var projection = new PlaneProjection();
		projection.RotationX = 45;

		Assert.AreEqual(45, projection.RotationX);
	}

	[TestMethod]
	public void When_Set_RotationY()
	{
		var projection = new PlaneProjection();
		projection.RotationY = 90;

		Assert.AreEqual(90, projection.RotationY);
	}

	[TestMethod]
	public void When_Set_RotationZ()
	{
		var projection = new PlaneProjection();
		projection.RotationZ = 180;

		Assert.AreEqual(180, projection.RotationZ);
	}

	[TestMethod]
	public void When_Set_LocalOffset()
	{
		var projection = new PlaneProjection();
		projection.LocalOffsetX = 10;
		projection.LocalOffsetY = 20;
		projection.LocalOffsetZ = 30;

		Assert.AreEqual(10, projection.LocalOffsetX);
		Assert.AreEqual(20, projection.LocalOffsetY);
		Assert.AreEqual(30, projection.LocalOffsetZ);
	}

	[TestMethod]
	public void When_Set_GlobalOffset()
	{
		var projection = new PlaneProjection();
		projection.GlobalOffsetX = 100;
		projection.GlobalOffsetY = 200;
		projection.GlobalOffsetZ = 300;

		Assert.AreEqual(100, projection.GlobalOffsetX);
		Assert.AreEqual(200, projection.GlobalOffsetY);
		Assert.AreEqual(300, projection.GlobalOffsetZ);
	}

	[TestMethod]
	public void When_Set_CenterOfRotation()
	{
		var projection = new PlaneProjection();
		projection.CenterOfRotationX = 0.0; // Left edge
		projection.CenterOfRotationY = 1.0; // Bottom edge
		projection.CenterOfRotationZ = 50;

		Assert.AreEqual(0.0, projection.CenterOfRotationX);
		Assert.AreEqual(1.0, projection.CenterOfRotationY);
		Assert.AreEqual(50, projection.CenterOfRotationZ);
	}

	[TestMethod]
	public async Task When_Applied_To_Element()
	{
		var border = new Border
		{
			Width = 100,
			Height = 100,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Red)
		};

		var projection = new PlaneProjection
		{
			RotationY = 45
		};

		border.Projection = projection;

		await UITestHelper.Load(border);

		Assert.AreEqual(projection, border.Projection);
		Assert.AreEqual(45, ((PlaneProjection)border.Projection).RotationY);
	}

	[TestMethod]
	public async Task When_Projection_Changed_Dynamically()
	{
		var border = new Border
		{
			Width = 100,
			Height = 100,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Blue)
		};

		var projection = new PlaneProjection();
		border.Projection = projection;

		await UITestHelper.Load(border);

		// Change rotation after element is loaded
		projection.RotationX = 30;
		projection.RotationY = 60;

		Assert.AreEqual(30, projection.RotationX);
		Assert.AreEqual(60, projection.RotationY);
	}

	[TestMethod]
	public async Task When_Combined_With_RenderTransform()
	{
		var border = new Border
		{
			Width = 100,
			Height = 100,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Green),
			RenderTransform = new ScaleTransform { ScaleX = 1.5, ScaleY = 1.5 },
			Projection = new PlaneProjection { RotationY = 45 }
		};

		await UITestHelper.Load(border);

		Assert.IsNotNull(border.RenderTransform);
		Assert.IsNotNull(border.Projection);
		Assert.AreEqual(45, ((PlaneProjection)border.Projection).RotationY);
	}

#if __SKIA__
	[TestMethod]
	public void When_ProjectionMatrix_Is_Computed()
	{
		var projection = new PlaneProjection
		{
			RotationY = 45
		};

		// Trigger matrix computation by getting the projection matrix
		var matrix = projection.GetProjectionMatrix(new Windows.Foundation.Size(100, 100));

		// The matrix should not be identity when rotation is applied
		Assert.IsFalse(matrix.IsIdentity);
	}

	[TestMethod]
	public void When_No_Rotation_Matrix_Is_Identity()
	{
		var projection = new PlaneProjection();

		// With all defaults (no rotation, no offsets), Is2DAligned() returns true
		// and the projection matrix is identity (no 3D effect applied).
		var matrix = projection.GetProjectionMatrix(new Windows.Foundation.Size(100, 100));

		Assert.IsTrue(matrix.IsIdentity);
	}
#endif

	[TestMethod]
	public async Task When_Projection_Set_To_Null()
	{
		var border = new Border
		{
			Width = 100,
			Height = 100,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Yellow),
			Projection = new PlaneProjection { RotationZ = 45 }
		};

		await UITestHelper.Load(border);

		Assert.IsNotNull(border.Projection);

		// Remove projection
		border.Projection = null;

		Assert.IsNull(border.Projection);
	}

	[TestMethod]
	public void When_Projection_Then_RenderTransform_Set()
	{
		var border = new Border { Width = 100, Height = 100 };
		border.Projection = new PlaneProjection { RotationX = 30 };

		// The projection alone creates a render transform adapter without a transform; replacing it must not throw.
		border.RenderTransform = new CompositeTransform { ScaleX = 2 };

		Assert.IsInstanceOfType<CompositeTransform>(border.RenderTransform);
	}

	[TestMethod]
	[DataRow("RotationY")]
	[DataRow("(UIElement.Projection).(PlaneProjection.RotationY)")]
	public async Task When_RotationY_Animated(string targetProperty)
	{
		// PlaneProjection animations are independent, so they run without EnableDependentAnimation.
		var projection = new PlaneProjection();
		var border = new Border { Width = 100, Height = 100, Projection = projection };

		await UITestHelper.Load(border);

		var animation = new DoubleAnimationUsingKeyFrames();
		animation.KeyFrames.Add(new LinearDoubleKeyFrame { Value = 0, KeyTime = TimeSpan.Zero });
		animation.KeyFrames.Add(new LinearDoubleKeyFrame { Value = 50, KeyTime = TimeSpan.FromMilliseconds(100) });
		Storyboard.SetTarget(animation, targetProperty == "RotationY" ? projection : border);
		Storyboard.SetTargetProperty(animation, targetProperty);

		var storyboard = new Storyboard { Children = { animation } };
		var completed = false;
		storyboard.Completed += (_, _) => completed = true;
		storyboard.Begin();

		await TestServices.WindowHelper.WaitFor(() => completed);

		Assert.AreEqual(50, projection.RotationY, 1e-9);

		storyboard.Stop();
	}

	[TestMethod]
	[PlatformSensitive]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_RotationY_Changes_Rendering()
	{
#if HAS_UNO
		var target = new Border { Width = 200, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var host = new Border { Width = 200, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = target };

		await UITestHelper.Load(host);

		var before = await UITestHelper.ScreenShot(host);

		// The CommonNavigationTransitionInfo turnstile start values.
		target.Projection = new PlaneProjection
		{
			RotationY = -80,
			CenterOfRotationX = -0.1,
			CenterOfRotationZ = -100,
		};
		await TestServices.WindowHelper.WaitForIdle();

		var after = await UITestHelper.ScreenShot(host);

		var redBefore = CountRedPixels(before);
		var redAfter = CountRedPixels(after);

		Assert.IsGreaterThan(0, redBefore);
		Assert.IsLessThan(redBefore / 2, redAfter, $"Red pixels before: {redBefore}, after: {redAfter}");
#endif
	}

	private static int CountRedPixels(RawBitmap bitmap)
	{
		var count = 0;
		for (var x = 0; x < bitmap.Width; x++)
		{
			for (var y = 0; y < bitmap.Height; y++)
			{
				var pixel = bitmap.GetPixel(x, y);
				if (pixel.R > 200 && pixel.G < 60 && pixel.B < 60)
				{
					count++;
				}
			}
		}

		return count;
	}
}
#endif
