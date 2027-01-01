#nullable enable

using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.Tests.Hosting;

/// <summary>
/// A package can bring the Skia assemblies into an app without libSkiaSharp. The host builder skips a default whose
/// factory throws, so each factory has to fail then, rather than hand out an implementation that fails when used.
/// </summary>
[UITestClass]
public class Given_SkiaBackend_MissingNative
{
	[TestMethod]
	[DataRow("CreateFontProvider")]
	[DataRow("CreateImageDecoder")]
	[DataRow("CreateGeometryFactory")]
	[DataRow("CreateLottieRenderer")]
	public void When_Native_Library_Is_Missing_Then_Factory_Throws(string factoryName)
	{
		var context = new NoNativeLibrariesContext();
		try
		{
			var factory = context
				.LoadFromAssemblyName(new AssemblyName("Uno.UI.Composition.Skia"))
				.GetType("Uno.UI.Composition.Skia.SkiaBackend", throwOnError: true)!
				.GetMethod(factoryName, BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes)!;

			var exception = Assert.ThrowsExactly<TargetInvocationException>(() => factory.Invoke(null, null));
			Assert.IsInstanceOfType<DllNotFoundException>(exception.GetBaseException());
		}
		finally
		{
			context.Unload();
		}
	}

	// Its own copies of the Skia assemblies, in which no P/Invoke resolves. The rest is shared with the test.
	private sealed class NoNativeLibrariesContext : AssemblyLoadContext
	{
		public NoNativeLibrariesContext() : base(isCollectible: true)
		{
		}

		protected override Assembly? Load(AssemblyName assemblyName)
			=> assemblyName.Name is "Uno.UI.Composition.Skia" or "SkiaSharp"
				? LoadFromAssemblyPath(Path.Join(AppContext.BaseDirectory, assemblyName.Name + ".dll"))
				: null;

		protected override IntPtr LoadUnmanagedDll(string unmanagedDllName) => throw new DllNotFoundException(unmanagedDllName);
	}
}
