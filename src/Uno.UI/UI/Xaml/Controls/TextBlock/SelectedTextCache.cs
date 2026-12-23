#nullable enable

using System.Runtime.CompilerServices;
using Uno.Foundation.Logging;

namespace Microsoft.UI.Xaml.Controls;

// The text a control builds for its SelectedText property.
internal interface ISelectedTextSource
{
	bool HasSelection { get; }

	string BuildSelectedText();
}

// SelectedText of TextBlock and RichTextBlock, a property-method dependency property: built when read and kept until
// the selection changes, its change raised only while something listens. The state lives outside the control, and
// only while it holds a non-empty value someone could have seen: a text that is never selected keeps nothing.
internal sealed class SelectedTextCache
{
	private static readonly ConditionalWeakTable<DependencyObject, SelectedTextCache> _caches = new();
	private static bool _setIgnoredLogged;

	private string? _value;    // built since the last selection change; null until read
	private string? _lastSeen; // the last value read or raised: what a listener can hold, so the next change's old value

	internal static object? PropertyMethod(DependencyObject instance, bool isGet, object? valueToSet)
	{
		if (isGet)
		{
			var hasSelection = ((ISelectedTextSource)instance).HasSelection;
			if (!_caches.TryGetValue(instance, out var cache))
			{
				if (!hasSelection)
				{
					return string.Empty;
				}

				cache = _caches.GetValue(instance, static _ => new SelectedTextCache());
			}
			else if (!hasSelection)
			{
				// The reader now holds the empty text: nothing left to remember.
				_caches.Remove(instance);
				return string.Empty;
			}

			return cache._lastSeen = cache._value ??= ((ISelectedTextSource)instance).BuildSelectedText();
		}

		// WinUI's property is read-only. A set is ignored, not refused, since an app could set it before.
		if (!_setIgnoredLogged && valueToSet is string { Length: > 0 })
		{
			_setIgnoredLogged = true;
			if (typeof(SelectedTextCache).Log().IsEnabled(LogLevel.Warning))
			{
				typeof(SelectedTextCache).Log().Warn($"{instance.GetType().Name}.SelectedText is read-only: the value set is ignored.");
			}
		}

		return null;
	}

	internal static void OnSelectionChanged(DependencyObject owner, DependencyProperty property)
	{
		var source = (ISelectedTextSource)owner;
		_caches.TryGetValue(owner, out var cache);
		var oldValue = cache?._lastSeen ?? string.Empty;
		if (cache is not null)
		{
			cache._value = null;
		}

		if (owner.HasPropertyChangedListeners(property))
		{
			var newValue = source.HasSelection ? source.BuildSelectedText() : string.Empty;
			if (cache is null && newValue.Length > 0)
			{
				cache = _caches.GetValue(owner, static _ => new SelectedTextCache());
			}

			if (cache is not null)
			{
				cache._value = cache._lastSeen = newValue;
			}

			owner.NotifyComputedPropertyChanged(property, oldValue, newValue);
		}

		// Kept while a listener could hold a non-empty value: the next change's old value.
		if (cache is not null && !source.HasSelection && string.IsNullOrEmpty(cache._lastSeen))
		{
			_caches.Remove(owner);
		}
	}
}
