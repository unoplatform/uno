using System;
using System.Collections.Generic;
using System.Text;

namespace Microsoft.UI.Xaml
{
	/// <summary>
	/// A <see cref="DependencyObject"/> that supports association with multiple 'owners'.
	/// </summary>
	internal interface IShareableDependencyObject
	{
		bool IsClone { get; }

		/// <summary>
		/// Creates the copy that an animation of one of the owners changes, or returns null if the type can't be copied.
		/// </summary>
		DependencyObject Clone();
	}
}
