#nullable enable

using System;
using System.Reflection;
using Microsoft.UI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.Foundation.Extensibility;
using Uno.Helpers.Theming;
using Windows.UI.ViewManagement;

namespace Uno.UI.Tests.Windows_UI;

[UITestClass]
public class Given_UISettings_ColorValuesChanged
{
	[TestMethod]
	public void When_Subscribed_Before_Host_Registers_Extension_Then_Observation_Not_Latched()
	{
		if (ApiExtensibility.IsRegistered<ISystemThemeHelperExtension>())
		{
			Assert.Inconclusive("A system theme extension is registered.");
		}

		var settings = new UISettings();
		settings.ColorValuesChanged += (s, e) => { };

		var field = typeof(SystemThemeHelper).GetField("_changesObserved", BindingFlags.Static | BindingFlags.NonPublic);
		Assert.IsNotNull(field);
		Assert.AreEqual(0, (int)field.GetValue(null)!, "Observation must not be latched without a platform subscription.");
	}

	[TestMethod]
	public void When_SystemTheme_Changes_With_Application_Then_Raised_Once()
	{
		UnitTestsApp.App.EnsureApplication();

		AssertRaisedOnce(() => SystemThemeHelper.SystemThemeOverride = OtherTheme(), restore: () => SystemThemeHelper.SystemThemeOverride = null);
	}

	[TestMethod]
	public void When_AccentColor_Changes_With_Application_Then_Raised_Once()
	{
		UnitTestsApp.App.EnsureApplication();

		AssertRaisedOnce(() => AccentColorHelper.SetOverrideAccentColor(Colors.Red), restore: () => AccentColorHelper.SetOverrideAccentColor(null));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25256")]
	public void When_SystemTheme_Changes_Without_Application_Then_Raised_Once()
	{
		UnitTestsApp.App.EnsureApplication();

		using (DetachApplicationHandlers())
		{
			AssertRaisedOnce(() => SystemThemeHelper.SystemThemeOverride = OtherTheme());
		}

		SystemThemeHelper.SystemThemeOverride = null;
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25256")]
	public void When_AccentColor_Changes_Without_Application_Then_Raised_Once()
	{
		UnitTestsApp.App.EnsureApplication();

		using (DetachApplicationHandlers())
		{
			AssertRaisedOnce(() => AccentColorHelper.SetOverrideAccentColor(Colors.Red));
		}

		AccentColorHelper.SetOverrideAccentColor(null);
	}

	private static SystemTheme OtherTheme() =>
		SystemThemeHelper.SystemTheme == SystemTheme.Dark ? SystemTheme.Light : SystemTheme.Dark;

	private static void AssertRaisedOnce(Action change, Action? restore = null)
	{
		var settings = new UISettings();
		var count = 0;
		settings.ColorValuesChanged += (s, e) => count++;

		try
		{
			change();

			Assert.AreEqual(1, count);
		}
		finally
		{
			restore?.Invoke();
			GC.KeepAlive(settings);
		}
	}

	// Simulates code running without an Application: Application.InitializationCompleted is the only
	// subscriber to these internal events, and it raises ColorValuesChanged itself.
	private static IDisposable DetachApplicationHandlers()
	{
		var systemTheme = Detach(typeof(SystemThemeHelper), "_systemThemeChanged");
		var accent = Detach(typeof(AccentColorHelper), "_accentColorChanged");

		return new DisposableAction(() =>
		{
			systemTheme();
			accent();
		});
	}

	private static Action Detach(Type type, string fieldName)
	{
		var field = type.GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic);
		Assert.IsNotNull(field, $"{type.Name}.{fieldName} not found");

		var handlers = field.GetValue(null);
		field.SetValue(null, null);

		return () => field.SetValue(null, handlers);
	}
}
