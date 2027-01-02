using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;
#if HAS_UNO_WINUI
using PointerDeviceType = Microsoft.UI.Input.PointerDeviceType;
#else
using PointerDeviceType = Windows.Devices.Input.PointerDeviceType;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_ToggleSwitch
{
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task Knob_Translation()
	{
		var toggleSwitch = new ToggleSwitch() { IsOn = true };
		WindowHelper.WindowContent = toggleSwitch;
		await WindowHelper.WaitForLoaded(toggleSwitch);
		await WindowHelper.WaitForIdle();
		var minKnobTranslation = (double)typeof(ToggleSwitch).GetField("_minKnobTranslation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(toggleSwitch);
		var maxKnobTranslation = (double)typeof(ToggleSwitch).GetField("_maxKnobTranslation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(toggleSwitch);
		Assert.AreEqual(0, minKnobTranslation);
		Assert.AreEqual(20, maxKnobTranslation);
	}

	// Two quick taps on the switch are a double-tap: the first toggles it, the second raises DoubleTapped instead of Tapped, and the switch toggles
	// from its thumb's Tapped only, as on WinUI (ToggleSwitch::TapHandler). A third quick tap is a new single tap, so it toggles the switch again.
	// Without a DoubleTapped listener is the case IsDoubleTapEnabled changes: a listener already made the taps pair before.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Input injection only
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse, 2, false, "Toggled:True")]
	[DataRow(PointerDeviceType.Touch, 2, false, "Toggled:True")]
	[DataRow(PointerDeviceType.Mouse, 3, false, "Toggled:True Toggled:False")]
	[DataRow(PointerDeviceType.Touch, 3, false, "Toggled:True Toggled:False")]
	[DataRow(PointerDeviceType.Mouse, 2, true, "Toggled:True DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, 2, true, "Toggled:True DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, 3, true, "Toggled:True DoubleTapped Toggled:False")]
	[DataRow(PointerDeviceType.Touch, 3, true, "Toggled:True DoubleTapped Toggled:False")]
	public async Task When_Tapped_Quickly(PointerDeviceType type, int presses, bool listenToDoubleTapped, string expected)
	{
		var log = new List<string>();
		// With its content the switch's thumb spans its center; without, the thumb is narrower than the control's minimum width.
		var toggleSwitch = new ToggleSwitch { OnContent = "On Content", OffContent = "Off Content" };
		toggleSwitch.Toggled += (_, _) => log.Add($"Toggled:{toggleSwitch.IsOn}");
		if (listenToDoubleTapped)
		{
			toggleSwitch.AddHandler(UIElement.DoubleTappedEvent, new DoubleTappedEventHandler((_, _) => log.Add("DoubleTapped")), handledEventsToo: true);
		}

		await UITestHelper.Load(toggleSwitch);
		var center = toggleSwitch.GetAbsoluteCenter();
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			for (var i = 0; i < presses; i++)
			{
				pointer.Tap(center);
			}
		}
		await WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}
}
