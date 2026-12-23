using System;
using System.Linq;
using Microsoft.UI.Windowing;
using Windows.Graphics;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Microsoft_UI_Windowing;

[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)]
public class Given_DisplayArea
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25453")]
	public void When_Primary_Then_Holds_Its_Work_Area()
	{
		var primary = DisplayArea.Primary;

		Assert.IsTrue(primary.IsPrimary);
		// Windows places the primary display at the origin.
		Assert.AreEqual(0, primary.OuterBounds.X);
		Assert.AreEqual(0, primary.OuterBounds.Y);
		Assert.IsTrue(primary.WorkArea.Width > 0 && primary.WorkArea.Width <= primary.OuterBounds.Width);
		Assert.IsTrue(primary.WorkArea.Height > 0 && primary.WorkArea.Height <= primary.OuterBounds.Height);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25453")]
	public void When_FindAll_Then_One_Is_Primary()
	{
		var all = DisplayArea.FindAll();

		// By index, as enumerating the list fails in WinAppSDK.
		var primaries = Enumerable.Range(0, all.Count).Select(i => all[i]).Where(area => area.IsPrimary).ToList();
		Assert.AreEqual(1, primaries.Count);
		Assert.AreEqual(DisplayArea.Primary.DisplayId, primaries[0].DisplayId);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25453")]
	public void When_From_Window_Then_Contains_It()
	{
		var window = WindowHelper.CurrentTestWindow.AppWindow;
		PointInt32 center = new(window.Position.X + (window.Size.Width / 2), window.Position.Y + (window.Size.Height / 2));

		var area = DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Nearest);

		Assert.IsNotNull(area);
		Assert.AreEqual(DisplayArea.GetFromPoint(center, DisplayAreaFallback.Nearest).DisplayId, area.DisplayId);
		Assert.AreEqual(area.OuterBounds, DisplayArea.GetFromDisplayId(area.DisplayId).OuterBounds);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25453")]
	public void When_Outside_All_Then_Fallback_Decides()
	{
		PointInt32 point = new(-1_000_000, -1_000_000);
		RectInt32 rect = new(point.X, point.Y, 10, 10);

		Assert.IsNull(DisplayArea.GetFromPoint(point, DisplayAreaFallback.None));
		Assert.IsNull(DisplayArea.GetFromRect(rect, DisplayAreaFallback.None));
		Assert.IsTrue(DisplayArea.GetFromPoint(point, DisplayAreaFallback.Primary).IsPrimary);
		Assert.IsTrue(DisplayArea.GetFromRect(rect, DisplayAreaFallback.Primary).IsPrimary);
		Assert.IsNotNull(DisplayArea.GetFromPoint(point, DisplayAreaFallback.Nearest));
	}
}
