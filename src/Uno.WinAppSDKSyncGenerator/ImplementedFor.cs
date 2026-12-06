using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Uno.WinAppSDKSyncGenerator
{
	/// <summary>
	/// The builds the generator loads a compilation for. Which targets each one stands for depends on the layer:
	/// see <see cref="UnoTargetsMapping"/>.
	/// </summary>
	[Flags]
	public enum ImplementedFor
	{
		None = 0,
		Android = 1,
		iOS = 2,
		NetStdReference = 16,
		WASM = 32,
		Skia = 64,
		UAP = 128,
		tvOS = 256,
	}
}
