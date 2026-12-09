#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.AnimatedVisuals;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI;

namespace Uno.UI.RuntimeTests.Tests.Microsoft_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public partial class Given_AnimatedIcon
{
	[TestMethod]
	[PlatformSensitive]
	[DataRow(nameof(AnimatedAcceptVisualSource))]
	[DataRow(nameof(AnimatedBackVisualSource))]
	[DataRow(nameof(AnimatedChevronDownSmallVisualSource))]
	[DataRow(nameof(AnimatedChevronRightDownSmallVisualSource))]
	[DataRow(nameof(AnimatedChevronUpDownSmallVisualSource))]
	[DataRow(nameof(AnimatedFindVisualSource))]
	[DataRow(nameof(AnimatedGlobalNavigationButtonVisualSource))]
	[DataRow(nameof(AnimatedSettingsVisualSource))]
	public async Task When_Builtin_Source_Then_Renders_Foreground(string sourceName)
	{
		IAnimatedVisualSource2 source = sourceName switch
		{
			nameof(AnimatedAcceptVisualSource) => new AnimatedAcceptVisualSource(),
			nameof(AnimatedBackVisualSource) => new AnimatedBackVisualSource(),
			nameof(AnimatedChevronDownSmallVisualSource) => new AnimatedChevronDownSmallVisualSource(),
			nameof(AnimatedChevronRightDownSmallVisualSource) => new AnimatedChevronRightDownSmallVisualSource(),
			nameof(AnimatedChevronUpDownSmallVisualSource) => new AnimatedChevronUpDownSmallVisualSource(),
			nameof(AnimatedFindVisualSource) => new AnimatedFindVisualSource(),
			nameof(AnimatedGlobalNavigationButtonVisualSource) => new AnimatedGlobalNavigationButtonVisualSource(),
			nameof(AnimatedSettingsVisualSource) => new AnimatedSettingsVisualSource(),
			_ => throw new ArgumentOutOfRangeException(nameof(sourceName)),
		};

		var icon = new AnimatedIcon
		{
			Width = 48,
			Height = 48,
			Foreground = new SolidColorBrush(Colors.Red),
			Source = source,
		};
		var host = new Border
		{
			Background = new SolidColorBrush(Colors.White),
			Child = icon,
		};

		await UITestHelper.Load(host);

		// Each state shows different layers, so every container's transform gets rendered.
		foreach (var state in new[] { "Normal", "PointerOver", "Pressed", "Normal" })
		{
			AnimatedIcon.SetState(icon, state);
			await Task.Delay(1000);
			await TestServices.WindowHelper.WaitForIdle();

			var screenshot = await UITestHelper.ScreenShot(host);
			ImageAssert.HasColorInRectangle(
				screenshot,
				new System.Drawing.Rectangle(0, 0, screenshot.Width, screenshot.Height),
				Colors.Red,
				tolerance: 10);
		}
	}

	[TestMethod]
	public async Task When_FallbackIconSource_Changes_Then_Single_Fallback_Shown()
	{
		var icon = new AnimatedIcon { FallbackIconSource = new SymbolIconSource { Symbol = Symbol.Home } };

		await UITestHelper.Load(icon, x => x.IsLoaded);

		// Index 0 is the collapsed Path WinUI's AnimatedIcon inherits from PathIcon, the fallback goes at index 1.
		var panel = (Panel)VisualTreeHelper.GetChild(icon, 0);
		Assert.AreEqual(2, panel.Children.Count);

		icon.FallbackIconSource = new SymbolIconSource { Symbol = Symbol.Add };
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(2, panel.Children.Count);
		Assert.AreEqual(Symbol.Add, ((SymbolIcon)panel.Children[1]).Symbol);

		icon.Source = new AnimatedBackVisualSource();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(1, panel.Children.Count);
	}

	// Foreground is usually a ThemeResource on an app-lifetime brush: the brush must not root the icon (and its DataContext).
	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	public async Task When_Foreground_Set_While_Never_Loaded_Then_Not_Rooted_By_Brush(bool withSource)
	{
		var brush = new SolidColorBrush(Colors.Red);
		// A brush with a single parent keeps that parent alive on its own; a theme brush always has several.
		var otherOwner = new Border { Background = brush };
		var weakRef = CreateNeverLoadedIcon(brush, withSource);

		Assert.IsTrue(await TestHelper.TryWaitUntilCollected(weakRef), "A never-loaded AnimatedIcon is still rooted by its Foreground brush.");

		GC.KeepAlive(brush);
		GC.KeepAlive(otherOwner);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	public async Task When_Foreground_Changes_After_Unload_Then_Not_Rooted_By_Brush(bool withSource)
	{
		var brush = new SolidColorBrush(Colors.Red);
		// A brush with a single parent keeps that parent alive on its own; a theme brush always has several.
		var otherOwner = new Border { Background = brush };
		var host = new Border { Width = 50, Height = 50 };
		await UITestHelper.Load(host);

		var weakRef = Attach(host, brush, withSource);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.IsTrue(((AnimatedIcon)host.Child).IsLoaded);

		DetachAndChangeForeground(host, brush);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.IsTrue(await TestHelper.TryWaitUntilCollected(weakRef), "An AnimatedIcon whose Foreground changed after unloading is still rooted by its brush.");

		GC.KeepAlive(brush);
		GC.KeepAlive(otherOwner);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	public async Task When_Unloaded_From_Ancestor_With_State_Then_Not_Rooted_By_Ancestor()
	{
		var host = new Border { Width = 50, Height = 50 };
		AnimatedIcon.SetState(host, "Normal");
		await UITestHelper.Load(host);

		var weakRef = Attach(host, new SolidColorBrush(Colors.Red), withSource: false);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual("Normal", AnimatedIcon.GetState((AnimatedIcon)host.Child));

		host.Child = null;
		await TestServices.WindowHelper.WaitForIdle();

		Assert.IsTrue(await TestHelper.TryWaitUntilCollected(weakRef), "An unloaded AnimatedIcon is still rooted by the ancestor it copies State from.");
	}

	[TestMethod]
	public async Task When_Ancestor_State_Changes_Then_Icon_State_Follows()
	{
		var icon = new AnimatedIcon { Width = 20, Height = 20 };
		var host = new Border { Width = 50, Height = 50, Child = icon };
		AnimatedIcon.SetState(host, "Normal");
		await UITestHelper.Load(host);
		Assert.AreEqual("Normal", AnimatedIcon.GetState(icon));

		// The subscription to the ancestor must survive a GC while the icon is alive.
		GC.Collect();
		GC.WaitForPendingFinalizers();

		AnimatedIcon.SetState(host, "PointerOver");
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual("PointerOver", AnimatedIcon.GetState(icon));
	}

	[TestMethod]
	public async Task When_Loaded_Then_Brush_Color_Change_Reaches_Source()
	{
		var brush = new SolidColorBrush(Colors.Red);
		var source = new ColorSpySource();
		var icon = new AnimatedIcon { Width = 20, Height = 20, Foreground = brush, Source = source };
		await UITestHelper.Load(icon);
		Assert.AreEqual(Colors.Red, source.Foreground);

		// The subscription to the brush must survive a GC while the icon is alive.
		GC.Collect();
		GC.WaitForPendingFinalizers();

		brush.Color = Colors.Blue;
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual(Colors.Blue, source.Foreground);
	}

	[TestMethod]
	public async Task When_Foreground_Brush_Swapped_While_Loaded_Then_New_Brush_Is_Tracked()
	{
		var oldBrush = new SolidColorBrush(Colors.Red);
		var newBrush = new SolidColorBrush(Colors.Green);
		var source = new ColorSpySource();
		var icon = new AnimatedIcon { Width = 20, Height = 20, Foreground = oldBrush, Source = source };
		await UITestHelper.Load(icon);

		icon.Foreground = newBrush;
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual(Colors.Green, source.Foreground);

		newBrush.Color = Colors.Blue;
		oldBrush.Color = Colors.Yellow;
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual(Colors.Blue, source.Foreground);
	}

	[TestMethod]
	public async Task When_Reloaded_Then_Current_Color_Applied_And_Brush_Tracked()
	{
		var brush = new SolidColorBrush(Colors.Red);
		var source = new ColorSpySource();
		var icon = new AnimatedIcon { Width = 20, Height = 20, Foreground = brush, Source = source };
		var host = new Border { Width = 50, Height = 50, Child = icon };
		await UITestHelper.Load(host);

		host.Child = null;
		await TestServices.WindowHelper.WaitForIdle();
		Assert.IsFalse(icon.IsLoaded);
		brush.Color = Colors.Green;

		host.Child = icon;
		await TestServices.WindowHelper.WaitFor(() => icon.IsLoaded, message: "The icon was not reloaded.");
		Assert.AreEqual(Colors.Green, source.Foreground);

		brush.Color = Colors.Blue;
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual(Colors.Blue, source.Foreground);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference CreateNeverLoadedIcon(SolidColorBrush brush, bool withSource)
	{
		var icon = new AnimatedIcon { DataContext = new object(), Foreground = brush };
		if (withSource)
		{
			icon.Source = new AnimatedAcceptVisualSource();
		}

		return new WeakReference(icon);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference Attach(Border host, SolidColorBrush brush, bool withSource)
	{
		var icon = new AnimatedIcon { Width = 20, Height = 20, Foreground = brush };
		if (withSource)
		{
			icon.Source = new AnimatedAcceptVisualSource();
		}
		host.Child = icon;
		return new WeakReference(icon);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void DetachAndChangeForeground(Border host, SolidColorBrush brush)
	{
		var icon = (AnimatedIcon)host.Child;
		host.Child = null;
		icon.Foreground = new SolidColorBrush(Colors.Blue);
		icon.Foreground = brush;
	}

	// Records the color AnimatedIcon pushes to its source; no visual, so the icon shows its (empty) fallback.
	private sealed partial class ColorSpySource : IAnimatedVisualSource2
	{
		public Color? Foreground { get; private set; }

		public IReadOnlyDictionary<string, double> Markers { get; } = new Dictionary<string, double>();

		public void SetColorProperty(string propertyName, Color value)
		{
			if (propertyName == "Foreground")
			{
				Foreground = value;
			}
		}

		public IAnimatedVisual? TryCreateAnimatedVisual(Compositor compositor, out object? diagnostics)
		{
			diagnostics = null;
			return null;
		}
	}
}
