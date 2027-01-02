using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Storage;

namespace Uno.UI.RuntimeTests.Tests.Windows_Globalization;

[TestClass]
public class Given_ApplicationLanguages
{
	[TestCleanup]
	public void CleanUp()
	{
		ApplicationLanguages.PrimaryLanguageOverride = string.Empty;
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void Test_Chinese_With_Script_Subtag()
	{
		ApplicationLanguages.PrimaryLanguageOverride = "zh-Hans-CN";
		ApplicationLanguages.Languages[0].Should().Be("zh-Hans-CN");
		ApplicationData.Current.LocalSettings.Values["__Uno.PrimaryLanguageOverride"].Should().Be("zh-Hans-CN");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void Test_French_With_Script_Subtag()
	{
		ApplicationLanguages.PrimaryLanguageOverride = "fr-Latn-CA";
		ApplicationLanguages.Languages[0].Should().Be("fr-Latn-CA");
		ApplicationData.Current.LocalSettings.Values["__Uno.PrimaryLanguageOverride"].Should().Be("fr-Latn-CA");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/13704")]
	public void When_PrimaryLanguageOverride_Then_Culture_Unchanged()
	{
		var culture = CultureInfo.CurrentCulture;
		var uiCulture = CultureInfo.CurrentUICulture;
		var threadCulture = CultureInfo.DefaultThreadCurrentCulture;
		var threadUICulture = CultureInfo.DefaultThreadCurrentUICulture;

		// Picked relative to the ambient culture so the assertion below cannot pass by coincidence.
		var language = culture.Name.StartsWith("fr", StringComparison.OrdinalIgnoreCase) ? "de-DE" : "fr-CA";

		try
		{
			ApplicationLanguages.PrimaryLanguageOverride = language;

			// The override still drives resource resolution immediately...
			ApplicationLanguages.Languages[0].Should().Be(language);

			// ...but the culture only follows on the next app start, as on WinUI.
			CultureInfo.CurrentCulture.Name.Should().Be(culture.Name);
			CultureInfo.CurrentUICulture.Name.Should().Be(uiCulture.Name);
		}
		finally
		{
			ApplicationLanguages.PrimaryLanguageOverride = string.Empty;
			CultureInfo.CurrentCulture = culture;
			CultureInfo.CurrentUICulture = uiCulture;
			CultureInfo.DefaultThreadCurrentCulture = threadCulture;
			CultureInfo.DefaultThreadCurrentUICulture = threadUICulture;
		}
	}

#if HAS_UNO
	// Wasm is excluded because this test starts a Thread, which Wasm does not support.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/28178")]
	public void When_Culture_Picked_In_Async_Method_Then_It_Stays()
	{
		var previousOverride = ApplicationLanguages.PrimaryLanguageOverride;
		var threadCulture = CultureInfo.DefaultThreadCurrentCulture;
		var threadUICulture = CultureInfo.DefaultThreadCurrentUICulture;
		var language = CultureInfo.CurrentCulture.Name.StartsWith("fr", StringComparison.OrdinalIgnoreCase) ? "de-DE" : "fr-CA";
		var picked = language == "fr-CA" ? "de-DE" : "fr-CA";
		string cultureAfterAsync = null;
		string uiCultureAfterAsync = null;
		Exception failure = null;

		try
		{
			ApplicationLanguages.PrimaryLanguageOverride = language;

			// A fresh thread has no explicit culture, like the UI thread at app start.
			var thread = new Thread(() =>
			{
				try
				{
					// What Application does at app start.
					ApplicationLanguages.ApplyCulture();

					async Task PickCultureAsync()
					{
						// What an app (or Uno.Extensions.Localization) does while building
						// its host in an async launch method.
						var culture = new CultureInfo(picked);
						CultureInfo.CurrentCulture = culture;
						CultureInfo.CurrentUICulture = culture;
						CultureInfo.DefaultThreadCurrentCulture = culture;
						CultureInfo.DefaultThreadCurrentUICulture = culture;
						await Task.Yield();
					}

					PickCultureAsync().GetAwaiter().GetResult();
					cultureAfterAsync = CultureInfo.CurrentCulture.Name;
					uiCultureAfterAsync = CultureInfo.CurrentUICulture.Name;
				}
				catch (Exception e)
				{
					failure = e;
				}
			});
			using (ExecutionContext.SuppressFlow())
			{
				thread.Start();
			}

			thread.Join();

			failure.Should().BeNull();
			// As on WinUI, which does not set a culture on the UI thread, the picked
			// culture stays. Setting the explicit culture in ApplyCulture would
			// bring the override back here instead.
			cultureAfterAsync.Should().Be(picked);
			uiCultureAfterAsync.Should().Be(picked);
		}
		finally
		{
			ApplicationLanguages.PrimaryLanguageOverride = previousOverride;
			CultureInfo.DefaultThreadCurrentCulture = threadCulture;
			CultureInfo.DefaultThreadCurrentUICulture = threadUICulture;
		}
	}
#endif
}
