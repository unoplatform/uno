#nullable enable
using System;
using System.Threading;

namespace Uno.UI.Tests.Windows_UI_Input;

// Injector targets are registered per thread, so each test runs on a fresh thread to start from an empty list.
internal static class InputInjectorTestThread
{
	internal static void Run(Action test)
	{
		Exception? failure = null;
		var thread = new Thread(() =>
		{
			try
			{
				test();
			}
			catch (Exception e)
			{
				failure = e;
			}
		});
		thread.Start();
		thread.Join();

		if (failure is not null)
		{
			System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
		}
	}
}
