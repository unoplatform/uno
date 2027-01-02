#nullable enable

#if __SKIA__

using System;
using System.IO;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Uno_UI_Hosting;

// The unit tests cover SkiaBackend's own factories. The SVG add-in's is tested here because only the app references it.
[TestClass]
public class Given_SkiaBackendSvgExtensions_MissingNative
{
	// Only desktop can load the add-in a second time and run it: on iOS the copy fails with InvalidProgramException
	// before it looks for the native library.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Desktop)]
	public void When_Native_Library_Is_Missing_Then_Factory_Throws()
	{
		var context = new NoNativeLibrariesContext();
		try
		{
			var factory = context.LoadFromAssemblyName(new AssemblyName("Uno.UI.Svg"))
				.GetType("Uno.UI.Composition.Skia.SkiaBackendSvgExtensions", throwOnError: true)!
				.GetMethod("CreateSvgRenderer", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes)!;

			var exception = Assert.ThrowsExactly<TargetInvocationException>(() => factory.Invoke(null, null));
			Assert.IsInstanceOfType<DllNotFoundException>(exception.GetBaseException());
		}
		finally
		{
			context.Unload();
		}
	}

	private static string GetAssemblyPath(string name) => Path.Join(AppContext.BaseDirectory, name + ".dll");

	// Its own copies of the add-in and SkiaSharp, in which no P/Invoke resolves. The rest is shared with the app.
	private sealed class NoNativeLibrariesContext : System.Runtime.Loader.AssemblyLoadContext
	{
		public NoNativeLibrariesContext() : base(isCollectible: true)
		{
		}

		protected override Assembly? Load(AssemblyName assemblyName)
			=> assemblyName.Name is "Uno.UI.Svg" or "SkiaSharp" ? LoadFromAssemblyPath(GetAssemblyPath(assemblyName.Name)) : null;

		protected override IntPtr LoadUnmanagedDll(string unmanagedDllName) => throw new DllNotFoundException(unmanagedDllName);
	}
}

#endif
