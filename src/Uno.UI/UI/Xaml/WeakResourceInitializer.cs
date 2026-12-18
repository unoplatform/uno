#nullable enable

using System.ComponentModel;
using Uno.UI.DataBinding;
using Microsoft.UI.Xaml;

namespace Uno.UI.Xaml
{
	/// <summary>
	/// The WeakResourceInitializer is responsible for creating resources with a WeakReference to the owner of the resource.
	/// </summary>
	/// <remarks>
	/// This class is used by the XAML source generator to propagate the top-level owner
	/// of the resources in order for code-behind references such as events can be resolved
	/// properly.
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	public class WeakResourceInitializer
	{
		[EditorBrowsable(EditorBrowsableState.Never)]
		public delegate object ResourceInitializerWithOwner(object? owner);

		private readonly ManagedWeakReference _owner;
		private readonly ResourceInitializerWithOwner _initializer;

		public WeakResourceInitializer(object owner, ResourceInitializerWithOwner initializer)
		{
			_owner = WeakReferencePool.RentWeakReference(this, owner);
			_initializer = initializer;
			Initializer = CreateResource;
		}

		public ResourceDictionary.ResourceInitializer Initializer { get; }

		/// <summary>
		/// Gets the method that creates the resource: a named generated method, or more often a compiler-generated
		/// lambda, possibly on a closure class.
		/// </summary>
		internal global::System.Reflection.MethodInfo InitializerMethod => _initializer.Method;

		private object CreateResource() => _initializer(_owner?.Target);
	}
}
