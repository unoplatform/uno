#if __SKIA__
#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Composition.Drawing;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Uno_UI_NativeElementHosting;

// Each native element's own visible area, as a host that masks every element on its own (macOS) gets it: its clip minus
// the XAML painted after it, and nothing of another native element drawn over it.
[TestClass]
[RunsOnUIThread]
public class Given_NativeElementRegions
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23657")]
	public async Task When_Xaml_Is_Painted_Between_Two_Native_Hosts()
	{
		var lower = new Border { Width = 200, Height = 200 };
		var upper = new Border { Width = 100, Height = 100 };
		var between = new Border { Width = 120, Height = 120, Background = new SolidColorBrush(Colors.Black), Child = upper };

		await AssertRegions(new Grid { Children = { lower, between } }, [lower, upper], (bounds, isVisible) =>
		{
			// Both are centered: the black border covers 40 to 160 of the lower host, the upper host 50 to 150.
			Assert.IsFalse(isVisible(lower, bounds.X + 110, bounds.Y + 110), "The XAML between must hide the lower host under the upper one.");
			Assert.IsFalse(isVisible(lower, bounds.X + 45, bounds.Y + 45), "The XAML between must hide the lower host.");
			Assert.IsTrue(isVisible(lower, bounds.X + 20, bounds.Y + 20), "The lower host must show beside the XAML between.");
			Assert.IsTrue(isVisible(upper, bounds.X + 110, bounds.Y + 110), "The upper host must show.");
		});
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23657")]
	public async Task When_Native_Host_Is_Over_Another_Without_Xaml_Between()
	{
		var lower = new Border { Width = 200, Height = 200 };
		var upper = new Border { Width = 100, Height = 100, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

		await AssertRegions(new Grid { Width = 200, Height = 200, Children = { lower, upper } }, [lower, upper], (bounds, isVisible) =>
		{
			// Nothing opaque lies between them, so whatever the upper one doesn't paint shows the lower one, as for XAML.
			Assert.IsTrue(isVisible(lower, bounds.X + 50, bounds.Y + 50), "The lower host must stay visible under the upper one.");
			Assert.IsTrue(isVisible(upper, bounds.X + 50, bounds.Y + 50), "The upper host must show.");
			Assert.IsFalse(isVisible(upper, bounds.X + 150, bounds.Y + 150), "The upper host's area must stay its own.");
		});
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23657")]
	public async Task When_Upper_Native_Host_Is_Clipped_By_Its_Ancestor()
	{
		var lower = new Border { Width = 200, Height = 200 };
		var upper = new Border { Width = 100, Height = 100 };
		// Only the top half of the upper host is inside its parent's clip.
		var clipping = new Grid
		{
			Width = 100,
			Height = 100,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Clip = new RectangleGeometry { Rect = new Rect(0, 0, 100, 50) },
			Children = { upper },
		};

		await AssertRegions(new Grid { Width = 200, Height = 200, Children = { lower, clipping } }, [lower, upper], (bounds, isVisible) =>
		{
			Assert.IsTrue(isVisible(upper, bounds.X + 50, bounds.Y + 25), "The upper host must show inside its parent's clip.");
			Assert.IsFalse(isVisible(upper, bounds.X + 50, bounds.Y + 75), "The upper host must not show outside its parent's clip.");
			Assert.IsTrue(isVisible(lower, bounds.X + 50, bounds.Y + 75), "The lower host must show where the upper one is clipped away.");
		});
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23657")]
	public async Task When_Native_Hosts_Are_Side_By_Side_Under_Xaml()
	{
		var left = new Border { Width = 100, Height = 100 };
		var right = new Border { Width = 100, Height = 100 };
		var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { left, right } };
		var cover = new Border { Width = 50, Height = 100, Background = new SolidColorBrush(Colors.Red) };

		await AssertRegions(new Grid { Width = 200, Height = 100, Children = { row, cover } }, [left, right], (bounds, isVisible) =>
		{
			// The cover is centered: from 75 to 125, over both hosts.
			Assert.IsTrue(isVisible(left, bounds.X + 50, bounds.Y + 50), "The left host must show.");
			Assert.IsFalse(isVisible(left, bounds.X + 150, bounds.Y + 50), "The left host's area must not include the right one.");
			Assert.IsFalse(isVisible(left, bounds.X + 90, bounds.Y + 50), "XAML over both must hide the left host.");
			Assert.IsFalse(isVisible(right, bounds.X + 110, bounds.Y + 50), "XAML over both must hide the right host.");
			Assert.IsTrue(isVisible(right, bounds.X + 150, bounds.Y + 50), "The right host must show.");
		});
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23657")]
	public async Task When_Regions_Are_Not_Requested_Then_The_Clip_Is_The_Same()
	{
		var lower = new Border { Width = 200, Height = 200 };
		var upper = new Border { Width = 100, Height = 100 };
		var between = new Border { Width = 120, Height = 120, Background = new SolidColorBrush(Colors.Black), Child = upper };
		var root = new Grid { Children = { lower, between } };

		await UITestHelper.Load(root);
		lower.Visual.SetAsNativeHostVisual(true);
		upper.Visual.SetAsNativeHostVisual(true);
		try
		{
			await UITestHelper.WaitForIdle();
			var bounds = lower.GetAbsoluteBoundsRect();
			var (without, _, _) = Walk(requestRegions: false);
			var (with, order, regions) = Walk(requestRegions: true);
			try
			{
				Assert.AreEqual(2, regions!.Count);
				Assert.AreEqual(order.Count, regions.Count);
				for (var i = 0; i < order.Count; i++)
				{
					Assert.AreSame(order[i], regions[i].Visual);
				}

				for (var x = 0; x <= 200; x += 10)
				{
					for (var y = 0; y <= 200; y += 10)
					{
						var point = new Vector2((float)(bounds.X + x), (float)(bounds.Y + y));
						Assert.AreEqual(without.FillContains(point), with.FillContains(point), $"The clip differs at ({x}, {y}).");
					}
				}
			}
			finally
			{
				without.Release();
				with.Release();
				foreach (var (_, region) in regions!)
				{
					region.Release();
				}
			}
		}
		finally
		{
			lower.Visual.SetAsNativeHostVisual(null);
			upper.Visual.SetAsNativeHostVisual(null);
		}
	}

	private static (IGeometry Clip, List<Visual> Order, List<(Visual Visual, IGeometry Region)>? Regions) Walk(bool requestRegions)
	{
		var rootVisual = WindowHelper.XamlRoot!.VisualTree.RootElement!.Visual;
		using var parentClip = GeometryFactory.Current.CreateRectangleGeometry(new Rect(0, 0, 10000, 10000));
		var seed = GeometryFactory.Current.CreateRectangleGeometry(default);
		var order = new List<Visual>();
		var regions = requestRegions ? new List<(Visual Visual, IGeometry Region)>() : null;
		var clip = rootVisual.GetNativeViewPathAndZOrder(parentClip, seed, order, regions);
		if (!ReferenceEquals(clip, seed))
		{
			seed.Release();
		}

		return (clip, order, regions);
	}

	// Each host's area is checked in window coordinates; `bounds` are those of the first host.
	private static async Task AssertRegions(FrameworkElement root, FrameworkElement[] hosts, System.Action<Rect, System.Func<FrameworkElement, double, double, bool>> assert)
	{
		await UITestHelper.Load(root);
		foreach (var host in hosts)
		{
			host.Visual.SetAsNativeHostVisual(true);
		}

		try
		{
			await UITestHelper.WaitForIdle();
			var (clip, _, regions) = Walk(requestRegions: true);
			try
			{
				Assert.AreEqual(hosts.Length, regions!.Count, "Each host must have its own area.");
				bool IsVisible(FrameworkElement host, double x, double y)
				{
					foreach (var (visual, region) in regions)
					{
						if (visual == host.Visual)
						{
							return region.FillContains(new Vector2((float)x, (float)y));
						}
					}

					Assert.Fail($"No area for {host}.");
					return false;
				}

				assert(hosts[0].GetAbsoluteBoundsRect(), IsVisible);
			}
			finally
			{
				clip.Release();
				foreach (var (_, region) in regions!)
				{
					region.Release();
				}
			}
		}
		finally
		{
			foreach (var host in hosts)
			{
				host.Visual.SetAsNativeHostVisual(null);
			}
		}
	}
}
#endif
