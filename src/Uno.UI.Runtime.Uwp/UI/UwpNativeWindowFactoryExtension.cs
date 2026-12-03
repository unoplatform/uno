#nullable enable

using System;
using Microsoft.UI.Xaml;
using Uno.UI.Hosting;
using Uno.UI.Xaml.Controls;

namespace Uno.UI.Runtime.Uwp.UI;

internal sealed class UwpNativeWindowFactoryExtension : INativeWindowFactoryExtension
{
	private readonly UwpHostBuilder _builder;
	private UwpWindowWrapper? _window;

	public UwpNativeWindowFactoryExtension(UwpHostBuilder builder)
	{
		_builder = builder;
	}

	// A UWP view has exactly one CoreWindow, and closing it can't be cancelled.
	public bool SupportsMultipleWindows => false;

	public bool SupportsClosingCancellation => false;

	public INativeWindowWrapper CreateWindow(Window window, XamlRoot xamlRoot)
	{
		if (_window is not null)
		{
			throw new InvalidOperationException("The UWP host supports a single window.");
		}

		return _window = new UwpWindowWrapper(window, xamlRoot, _builder);
	}
}
