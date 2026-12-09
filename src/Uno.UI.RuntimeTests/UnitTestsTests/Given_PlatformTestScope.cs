#nullable enable

using System;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls.PlatformTestScopeSamples;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media.PlatformTestScopeSamples;

namespace Uno.UI.RuntimeTests.Tests.UnitTestsTests
{
	[TestClass]
	public class Given_PlatformTestScope
	{
		[TestMethod]
		public void When_Shared_Test_Then_Skipped_Off_Win32()
			=> Assert.IsFalse(RunsOnPlatformTargets(typeof(SharedTests), nameof(SharedTests.Plain)));

		[TestMethod]
		public void When_Method_Is_PlatformSensitive_Then_Runs()
			=> Assert.IsTrue(RunsOnPlatformTargets(typeof(SharedTests), nameof(SharedTests.Sensitive)));

		[TestMethod]
		public void When_Class_Is_PlatformSensitive_Then_Runs()
			=> Assert.IsTrue(RunsOnPlatformTargets(typeof(SensitiveSharedTests), nameof(SensitiveSharedTests.Plain)));

		[TestMethod]
		public void When_Win32_Excluded_Then_Runs()
			=> Assert.IsTrue(RunsOnPlatformTargets(typeof(SharedTests), nameof(SharedTests.NotOnWin32)));

		[TestMethod]
		public void When_Only_Other_Platforms_Included_Then_Runs()
			=> Assert.IsTrue(RunsOnPlatformTargets(typeof(AndroidOnlySharedTests), nameof(AndroidOnlySharedTests.Plain)));

		[TestMethod]
		public void When_Win32_Included_Then_Skipped_Off_Win32()
			=> Assert.IsFalse(RunsOnPlatformTargets(typeof(SharedTests), nameof(SharedTests.DesktopOnly)));

		[TestMethod]
		public void When_Outside_Shared_Namespaces_Then_Runs()
			=> Assert.IsTrue(RunsOnPlatformTargets(typeof(RenderingTests), nameof(RenderingTests.Plain)));

		[TestMethod]
		[DataRow("Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls", true)]
		[DataRow("Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml", true)]
		[DataRow("Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml.Input", true)]
		[DataRow("Microsoft.UI.Xaml.Tests.MUXControls.ApiTests", true)]
		[DataRow("Uno.UI.RuntimeTests.MUX.Input.Focus", true)]
		[DataRow("Uno.UI.Tests.BorderTests", true)]
		[DataRow("Uno.UI.Tests.Windows_UI_XAML_Controls.GridTests", true)]
		[DataRow("Uno.UI.Tests.Windows_Globalization", false)]
		[DataRow("Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media", false)]
		[DataRow("Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Imaging", false)]
		[DataRow("Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Shapes", false)]
		[DataRow("Uno.UI.RuntimeTests.Tests.Windows_UI_Composition", false)]
		[DataRow("Uno.UI.RuntimeTests.Tests.Windows_Storage", false)]
		[DataRow("Uno.UI.RuntimeTests.Tests.Microsoft_UI_Windowing", false)]
		[DataRow("Uno.UI.RuntimeTests.MUXHelpers", false)]
		public void When_Namespace_Is_Classified(string @namespace, bool isShared)
			=> Assert.AreEqual(isShared, PlatformTestScope.IsSharedNamespace(@namespace));

		private static bool RunsOnPlatformTargets(Type type, string method)
			=> PlatformTestScope.RunsOnPlatformTargets(type, type.GetMethod(method, BindingFlags.Public | BindingFlags.Instance)!);
	}
}

// Fixtures read through reflection, not tests.
#pragma warning disable MSTEST0007, MSTEST0041
namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls.PlatformTestScopeSamples
{
	public class SharedTests
	{
		public void Plain() { }

		[PlatformSensitive]
		public void Sensitive() { }

		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWin32)]
		public void NotOnWin32() { }

		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaDesktop)]
		public void DesktopOnly() { }
	}

	[PlatformSensitive]
	public class SensitiveSharedTests
	{
		public void Plain() { }
	}

	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaAndroid)]
	public class AndroidOnlySharedTests
	{
		public void Plain() { }
	}
}

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media.PlatformTestScopeSamples
{
	public class RenderingTests
	{
		public void Plain() { }
	}
}
