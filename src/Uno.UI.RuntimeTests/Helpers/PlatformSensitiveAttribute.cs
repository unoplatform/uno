#nullable enable

using System;

namespace Uno.UI.RuntimeTests;

/// <summary>
/// Runs a shared-layer test on every target in pull requests, not only on Win32, because it reaches platform
/// behavior: rendering and pixel checks, windowing, text input and IME, fonts, accessibility bridges, native hosting. See <see cref="PlatformTestScope"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class PlatformSensitiveAttribute : Attribute
{
}
