// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference FrameworkElement_partial.cpp

using Uno.UI.Helpers.WinUI;
using Windows.Foundation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;

namespace Microsoft.UI.Xaml
{
	public partial class FrameworkElement
	{
		internal virtual DependencyObject GetLogicalParentNoRef() => LogicalParentOverride;

		// MUX Reference framework.cpp, tag winui3/release/2.7.2, lines 3166-3215
		//------------------------------------------------------------------------
		//
		//  Return the DO from which properties should inherit.
		//
		//  If fLogicalParent is passed as FALSE:
		//
		//      Returns the visual parent unless it is a popup root, when it returns
		//      the value of the framework element dependency property 'Parent'.
		//
		//  If fLogicalParent is passed as TRUE:
		//
		//      Returns the value of the framework element dependency property 'Parent'
		//      unless it's null, when it returns the visual parent.
		//
		//------------------------------------------------------------------------
		internal override DependencyObject GetInheritanceParentInternal(bool fLogicalParent = false)
		{
			var pdoVisualParent = base.GetInheritanceParentInternal();
			var pdoInheritanceParent = pdoVisualParent; // By default inheritance parent is visual parent.

			// If this object's visual parent is PopupRoot or this object is a Popup
			// we inherit properties from the logical parent.
			if (fLogicalParent
				|| pdoVisualParent is PopupRoot
				|| (pdoVisualParent is null && this is Popup))
			{
				// Get the framework element logical parent property, if set.
				if (GetLogicalParentNoRef() is { } logicalParent)
				{
					// Use the FrameworkElement logical parent property
					pdoInheritanceParent = logicalParent;
				}
			}

			// If logical parent was requested and is null, fall back to visual parent for inheritance.
			if (fLogicalParent && pdoInheritanceParent is null)
			{
				pdoInheritanceParent = pdoVisualParent;
			}

			return pdoInheritanceParent;
		}

		internal virtual string GetPlainText() => "";

		internal protected static string GetStringFromObject(object pObject)
		{
			// First, try IFrameworkElement
			var spFrameworkElement = pObject as FrameworkElement;
			if (spFrameworkElement != null)
			{
				return spFrameworkElement.GetPlainText();
			}

			// Try IPropertyValue
			var type = pObject.GetType();

			if (ValueConversionHelpers.CanConvertValueToString(type))
			{
				return ValueConversionHelpers.ConvertValueToString(pObject, pObject.GetType());
			}

			// Try ICustomPropertyProvider
			var spCustomPropertyProvider = pObject as ICustomPropertyProvider;
			if (spCustomPropertyProvider != null)
			{
				return spCustomPropertyProvider.GetStringRepresentation();
			}

			// Finally, Try IStringable
			var spStringable = pObject as IStringable;
			if (spStringable != null)
			{
				return spStringable.ToString();
			}

			//TODO MZ: Should default to null instead of ToString?
			return pObject.ToString() ?? null;
		}

		// Get property value from style.
		internal bool TryGetValueFromStyle(DependencyProperty dp, out object value)
		{
			Style activeStyle = GetActiveStyle();
			if (activeStyle is not null)
			{
				return activeStyle.TryGetPropertyValue(dp, out value);
			}

			value = null;
			return false;
		}

		/// <summary>
		/// Returns the <see cref="BindingExpression"/> that represents the binding on the specified property.
		/// </summary>
		/// <param name="dp">The binding target property from which to retrieve the binding expression.</param>
		/// <returns>The binding expression, or null if the property is not bound.</returns>
		public BindingExpression GetBindingExpression(DependencyProperty dp)
			=> GetBindingExpressionInternal(dp);

		/// <summary>
		/// Attaches a binding to this element, using the provided binding object.
		/// </summary>
		/// <param name="dp">The dependency property identifier of the property that is data bound.</param>
		/// <param name="binding">The binding to use for the property.</param>
		public void SetBinding(DependencyProperty dp, BindingBase binding)
			=> SetBindingInternal(dp, binding);

	}
}
