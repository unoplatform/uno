#nullable enable

using System.Collections.Generic;
using Uno.UI.Runtime;
using Uno.UI.Xaml.Controls;
using Microsoft.UI.Xaml;

namespace Uno.UI.Runtime.Headless.UI;

internal sealed class NativeWindowFactoryExtension : INativeWindowFactoryExtension
{
	private readonly HeadlessHostBuilder _builder;
	private readonly List<HeadlessWindowWrapper> _windows = new();
	private int _windowIndex;

	internal NativeWindowFactoryExtension(HeadlessHostBuilder builder)
	{
		_builder = builder;
	}

	public bool SupportsClosingCancellation => true;

	public bool SupportsDispatcherShutdownMode => false;

	public bool SupportsMultipleWindows => true;

	public INativeWindowWrapper CreateWindow(Window window, XamlRoot xamlRoot)
	{
		var index = _windowIndex++;
		var options = _builder.ResolveWindowOptions(index, window);
		// Initial size is the builder default (same for every window); apps resize per window via AppWindow.Resize.
		var wrapper = new HeadlessWindowWrapper(window, xamlRoot, _builder.Width, _builder.Height, options);
		_windows.Add(wrapper);
		return wrapper;
	}

	/// <summary>Tears down every window (unregister + stop its render thread). Called on host shutdown.</summary>
	internal void TearDownWindows()
	{
		foreach (var window in _windows)
		{
			window.TearDown();
		}
	}
}
