#nullable enable

using System;

namespace WinRT;

/// <summary>
/// Marks a type whose properties are bound with <c>{Binding}</c> in trimmed and Native AOT apps.
/// </summary>
/// <remarks>
/// This mirrors the CsWinRT attribute, so code shared with WinUI needs a single annotation. On WinUI, CsWinRT generates
/// an <c>ICustomPropertyProvider</c> implementation for the type. On Uno Platform the type gets the same binding metadata
/// as a type marked with <c>Microsoft.UI.Xaml.Data.BindableAttribute</c>, covering all of its public properties.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = false)]
public sealed class GeneratedBindableCustomPropertyAttribute : Attribute
{
	/// <summary>
	/// Makes all public properties of the type bindable.
	/// </summary>
	public GeneratedBindableCustomPropertyAttribute()
	{
	}

	/// <summary>
	/// Makes the given properties and indexers of the type bindable on WinUI. Uno Platform makes all public properties bindable.
	/// </summary>
	/// <param name="propertyNames">The names of the properties to make bindable.</param>
	/// <param name="indexerPropertyTypes">The parameter types of the indexers to make bindable.</param>
	public GeneratedBindableCustomPropertyAttribute(string[] propertyNames, Type[] indexerPropertyTypes)
	{
		PropertyNames = propertyNames;
		IndexerPropertyTypes = indexerPropertyTypes;
	}

	internal string[]? PropertyNames { get; }

	internal Type[]? IndexerPropertyTypes { get; }
}
