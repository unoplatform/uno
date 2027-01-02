#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.UI.Xaml;
using Uno.Extensions;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Uno;
using System.Threading;
using Uno.Collections;
using Uno.UI.Helpers;
using System.Collections;

namespace Microsoft.UI.Xaml
{
	public sealed partial class DependencyProperty
	{
		internal class DependencyPropertyRegistry
		{
			public static DependencyPropertyRegistry Instance { get; } = new DependencyPropertyRegistry();

			// This dictionary has a single static instance that is kept for the lifetime of the whole app.
			// So we don't use pooling to not cause pool exhaustion by renting without returning.
			private readonly HashtableEx _entries = new HashtableEx(FastTypeComparer.Default, usePooling: false);

			// Static constructors register from any thread, and HashtableEx only supports a single writer.
			private readonly Lock _writeGate = new();

			private DependencyPropertyRegistry()
			{
			}

			internal bool TryGetValueByName(string type, string name, out DependencyProperty? result)
			{
				foreach (Type key in _entries.Keys)
				{
					if (key.Name == type && TryGetTypeTable(key, out var typeTable))
					{
						if (typeTable!.TryGetValue(name, out var propertyObject))
						{
							result = (DependencyProperty)propertyObject!;
							return true;
						}
					}
				}

				result = null;
				return false;
			}

			internal bool TryGetValue(Type type, string name, out DependencyProperty? result)
			{
				if (TryGetTypeTable(type, out var typeTable))
				{
					if (typeTable!.TryGetValue(name, out var propertyObject))
					{
						result = (DependencyProperty)propertyObject!;
						return true;
					}
				}

				result = null;
				return false;
			}

			/// <summary>
			/// Makes the name resolve to the property. Like in WinUI, the last registration wins, except that a
			/// custom property never hides a built-in one (MetadataAPI::AssociateDependencyProperty and TryGetDependencyPropertyByName).
			/// </summary>
			/// <returns>True if the name resolved to another property before.</returns>
			internal bool Register(Type type, string name, DependencyProperty property)
			{
				lock (_writeGate)
				{
					if (!TryGetTypeTable(type, out var typeTable))
					{
						typeTable = new HashtableEx(usePooling: false);
						_entries[type] = typeTable;
					}

					if (!typeTable!.TryGetValue(name, out var existing))
					{
						typeTable.Add(name, property);
						return false;
					}

					if (((DependencyProperty)existing!).IsBuiltIn && !property.IsBuiltIn)
					{
						return false;
					}

					typeTable[name] = property;
					return true;
				}
			}

			internal void AppendInheritedPropertiesForType(Type type, List<DependencyProperty> properties)
			{
				if (TryGetTypeTable(type, out var typeTable))
				{
					foreach (var value in typeTable!.Values)
					{
						var dp = (DependencyProperty)value;
						if (dp.IsInherited)
						{
							properties.Add(dp);
						}
					}
				}
			}

			internal bool TryGetTypeTable(Type type, out HashtableEx? table)
			{
				if (_entries.TryGetValue(type, out var dictionaryObject))
				{
					table = (HashtableEx)dictionaryObject!;
					return true;
				}

				table = null;
				return false;
			}

			/// <summary>
			/// Removes all entries whose Type key belongs to a non-default (collectible) ALC.
			/// </summary>
			internal void RemoveNonDefaultAlcEntries()
			{
				lock (_writeGate)
				{
					var keysToRemove = new List<Type>();
					foreach (Type key in _entries.Keys)
					{
						var alc = global::System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(key.Assembly);
						if (alc is not null && alc != global::System.Runtime.Loader.AssemblyLoadContext.Default)
						{
							keysToRemove.Add(key);
						}
					}

					foreach (var key in keysToRemove)
					{
						_entries.Remove(key);
					}
				}
			}
		}
	}
}
