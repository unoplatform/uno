#nullable enable

using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices.JavaScript;
using Uno.Foundation.Runtime.WebAssembly.Interop;

namespace WebAssembly
{
	[Obfuscation(Feature = "renaming", Exclude = true)]
	internal sealed partial class Runtime
	{
		/// <summary>
		/// Invokes Javascript code in the hosting environment
		/// </summary>
		[JSImport("globalThis.Uno.UI.Interop.Runtime.InvokeJS")]
		internal static partial string InvokeJS(string value);
	}
}
