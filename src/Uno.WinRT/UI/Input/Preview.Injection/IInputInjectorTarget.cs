#nullable enable
using System;
using Windows.Foundation;
using Windows.UI.Core;

namespace Windows.UI.Input.Preview.Injection;

internal interface IInputInjectorTarget
{
	void InjectPointerAdded(PointerEventArgs args);

	void InjectPointerUpdated(PointerEventArgs args);

	void InjectPointerRemoved(PointerEventArgs args);

	void InjectKeyDown(KeyEventArgs args);

	void InjectKeyUp(KeyEventArgs args);

	/// <summary>
	/// Gets a value indicating whether the window owning this target is currently activated.
	/// Keyboard injection targets the active window, mirroring the foreground-window behavior
	/// of the Windows implementation.
	/// </summary>
	bool IsActive { get; }

	/// <summary>
	/// Gets a value indicating whether the window owning this target is open and shown.
	/// A closed window keeps its last activation state, so <see cref="IsActive"/> alone is not enough.
	/// </summary>
	bool IsVisible { get; }

	/// <summary>
	/// Gets the bounds, in the same coordinate space as injected <see cref="PointerEventArgs"/> positions,
	/// used to resolve <see cref="InjectedInputMouseOptions.Absolute"/> normalized coordinates.
	/// </summary>
	/// <param name="relativeRoot">The root of a scoped injector, whose positions are relative to that element.</param>
	Size GetInjectionBounds(object? relativeRoot);
}
