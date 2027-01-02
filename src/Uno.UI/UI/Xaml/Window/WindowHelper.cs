#nullable enable

using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Composition.Drawing;
using Uno.UI.Hosting;

namespace Uno.UI.Xaml;

/// <summary>
/// An Uno Platform specific <see cref="Microsoft.UI.Xaml.Window"/> helper.
/// </summary>
public static class WindowHelper
{
	/// <summary>
	/// Sets the Window background
	/// </summary>
	public static void SetBackground(this Window window, Brush? background)
	{
		if (window is null)
		{
			throw new ArgumentNullException(nameof(window));
		}

		window.Background = background;
	}

	/// <summary>
	/// Retrieves the native Window object backing the given window.
	/// Only applicable on some targets.
	/// </summary>
	/// <param name="window">Window.</param>
	/// <returns>Native window type or null.</returns>
	public static object? GetNativeWindow(this Window window) => window.NativeWindow;

	/// <summary>
	/// Describes what the given window actually renders with, which differs from what was requested when a
	/// rendering backend is not available and the window falls back to another one.
	/// </summary>
	/// <remarks>Call it from the UI thread.</remarks>
	/// <param name="window">Window.</param>
	/// <returns>
	/// The description, or null while the window has no renderer: before it is created, and on Android until its
	/// rendering surface is ready. It is also null after the window is closed, except on platforms with a single
	/// window that can be shown again (Android, WebAssembly and the Linux framebuffer), which may keep the renderer.
	/// </returns>
	public static GraphicsDescription? GetGraphicsDescription(this Window window)
	{
		ArgumentNullException.ThrowIfNull(window);

		// The window's root rather than its content, which may not be in the tree yet at launch.
		return window.RootElement?.XamlRoot is { } xamlRoot
			&& XamlRootMap.GetHostForRoot(xamlRoot)?.Renderer is { } renderer
				? GraphicsRegistry.GetDescription(renderer)
				: null;
	}

	/// <summary>
	/// Gets or sets the global content host override used for secondary AssemblyLoadContext hosting scenarios.
	/// </summary>
	public static ContentControl? ContentHostOverride
	{
		get => Window.ContentHostOverride;
		set => Window.ContentHostOverride = value;
	}
}
