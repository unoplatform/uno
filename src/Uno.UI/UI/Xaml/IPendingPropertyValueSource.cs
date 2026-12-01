#nullable enable

namespace Microsoft.UI.Xaml
{
	/// <summary>
	/// A <see cref="DependencyObject"/> that defers a local value it would otherwise set, see <see cref="DependencyObject.SetPendingValue"/>.
	/// </summary>
	internal interface IPendingPropertyValueSource
	{
		/// <summary>
		/// Whether the current value can be supplied now. When false (off the thread that owns the value), a read returns
		/// the stored value and the property stays pending.
		/// </summary>
		bool CanSupplyPendingValue { get; }

		/// <summary>
		/// The current local value of a property marked pending. It must not read that property.
		/// </summary>
		object? GetPendingValue(DependencyProperty property);
	}
}
