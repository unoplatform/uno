#nullable enable

using Uno.UI.DataBinding;
using Uno.Extensions;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Uno.Disposables;
using System.Text;
using Uno.Foundation.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Uno.UI.Helpers;

namespace Uno.UI.DataBinding
{
	[DebuggerDisplay("Path={_path} DataContext={_dataContextWeakStorage?.TargetOrNull}")]
	internal partial class BindingPath : IDisposable
	{
		private static List<IPropertyChangedRegistrationHandler> _propertyChangedHandlers = new List<IPropertyChangedRegistrationHandler>(2);
		private readonly string _path;

		// A BindingPath is a path to a property starting from the DataContext.
		// This is represented internally as a linked list (BindingItem) where the tail of the path is the target value.
		// _chain is the "head" of the list. _value is the tail i.e. the target.
		// Each node in the linked list will have a different DataContext to reflect its nesting level.
		// E.g. BindingPath("Level1.Level2.Level3") will be represented as
		//  BindingItem("Level1")   DataContext = the actual DC set on the BindingPath (i.e. BindingPath.DataContext)    <---- _chain
		//        |
		//        |
		//        v
		//  BindingItem("Level2")   DataContext = BindingPath.DataContext.Level1
		//        |
		//        |
		//        v
		//  BindingItem("Level3")   DataContext = BindingPath.DataContext.Level1.Level2                                  <---- _value

		private BindingItem? _chain;
		private BindingItem? _value;
		private ManagedWeakReference? _dataContextWeakStorage;
		private bool _disposed;

		/// <summary>
		/// Defines a interface that will allow for the creation of a registration on the specified dataContext
		/// for the specified propertyName.
		/// </summary>
		public interface IPropertyChangedRegistrationHandler
		{
			/// <summary>
			/// Registere a new <see cref="IPropertyChangedValueHandler"/> for the specified property
			/// </summary>
			/// <param name="dataContext">The datacontext to use</param>
			/// <param name="propertyName">The property in the datacontext</param>
			/// <param name="onNewValue">The action to execute when a new value is raised</param>
			/// <returns>A disposable that will cleanup resources.</returns>
			IDisposable? Register(ManagedWeakReference dataContext, string propertyName, IPropertyChangedValueHandler onNewValue);
		}

		/// <summary>
		/// PropertyChanged value handler.
		/// </summary>
		/// <remarks>
		/// This is an interface to avoid the use of delegates, and delegates type conversion as
		/// there are two available signatures. (<see cref="Action"/> and <see cref="DependencyPropertyChangedCallback"/>)
		/// </remarks>
		public interface IPropertyChangedValueHandler
		{
			/// <summary>
			/// Process a property changed using the <see cref="DependencyPropertyChangedCallback"/> signature.
			/// </summary>
			void NewValue(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args);

			/// <summary>
			/// Processa a property changed using <see cref="Action"/>-like signature (e.g. for <see cref="BindingItem"/>)
			/// </summary>
			void NewValue();
		}

		public BindingExpression? Expression { get; set; }

		static BindingPath()
		{
			RegisterPropertyChangedRegistrationHandler(new BindingPathPropertyChangedRegistrationHandler());
		}

		/// <summary>
		/// Creates a BindingPath for the specified path
		/// </summary>
		/// <param name="path"></param>
		/// <param name="fallbackValue">Provides the fallback value to apply when the source is invalid.</param>
		public BindingPath(string path, object? fallbackValue) :
			this(path, fallbackValue, forAnimations: false, false)
		{
		}

		/// <summary>
		/// Creates a BindingPath for the specified path using a specified DependencyProperty precedence.
		/// </summary>
		/// <param name="path">The path to the property</param>
		/// <param name="fallbackValue">Provides the fallback value to apply when the source is invalid.</param>
		/// <param name="allowPrivateMembers">Allows for the binding engine to include private properties in the lookup</param>
		internal BindingPath(string path, object? fallbackValue, bool forAnimations, bool allowPrivateMembers)
		{
			_path = path ?? "";

			Parse(_path, fallbackValue, forAnimations, allowPrivateMembers, ref _chain, ref _value);

			if (_value != null)
			{
				_value.Path = this;
			}
		}

		/// <summary>
		/// Returns a chain of items composing the currently databound path.
		/// </summary>
		/// <returns>An enumerable of binding items</returns>
		/// <remarks>
		/// The DataContext and PropertyType of the descriptor may be null
		/// if the binding is incomplete (the DataContext may be null, or the path is invalid)
		/// </remarks>
		public IEnumerable<IBindingItem> GetPathItems()
		{
			return _chain?.Flatten(i => i.Next!) ?? Array.Empty<BindingItem>();
		}

		public (object DataContext, string PropertyName) GetTargetContextAndPropertyName()
		{
			var info = GetPathItems().Last();
			var propertyName = info.PropertyName
				.Split('.').Last()
				.Replace("(", "").Replace(")", "");

			return (info.DataContext, propertyName);
		}

		/// <summary>
		/// Gives the target its own copy of the brush or transform that the path continues into, unless it already has one, so
		/// that animating it doesn't affect the other elements that share it.
		/// </summary>
		/// <remarks>
		/// MUX Reference: CCoreServices::ParsePropertyPath in xcpcore.cpp. Only the first step of a multi-step path is copied, and
		/// the copy becomes the local value of the property.
		/// </remarks>
		internal void CloneShareableObjectsInPath()
		{
			if (_chain is { Next: not null } firstStep
				&& firstStep.DataContext is DependencyObject target
				&& firstStep.Value is IShareableDependencyObject { IsClone: false } shareable
				&& DependencyProperty.GetProperty(target.GetType(), firstStep.PropertyName) is { } property
				&& shareable.Clone() is { } clone)
			{
				target.SetValue(property, clone);
			}
		}

		/// <summary>
		/// Finds the property that a "(Type.Property)" step of an animation path means for an object: the property of that type if
		/// it applies to the object, otherwise the object's own property of that name.
		/// </summary>
		/// <remarks>MUX Reference: CCoreServices::GetPropertyIndexForPropertyPath in xcpcore.cpp</remarks>
		private static string ResolveTypedStep(Type targetType, string step)
		{
			var separator = step.LastIndexOf('.');
			if (separator < 0 || step[0] == '[')
			{
				return step;
			}

			if (_typedSteps.TryGetValue((targetType, step), out var resolved))
			{
				return resolved;
			}

			var typeName = step.Substring(0, separator);
			var propertyName = step.Substring(separator + 1);

			// XAML writes "Microsoft.UI.Xaml.Controls:Border.Background", code only names the type.
			var ownerType = typeName.Contains(':')
				? DependencyPropertyDescriptor.Parse(step)?.OwnerType
				: FindXamlType(targetType, typeName);

			resolved = propertyName;
			if (ownerType is not null
				&& DependencyProperty.GetProperty(ownerType, propertyName) is { } property
				&& (property.IsAttached || ownerType.IsAssignableFrom(targetType))
				&& DependencyProperty.GetProperty(targetType, propertyName) != property)
			{
				resolved = $"{ownerType.Namespace}:{ownerType.Name}.{propertyName}";
			}

			// Types of a collectible AssemblyLoadContext must not be kept alive by the cache.
			if (!targetType.IsCollectible)
			{
				_typedSteps[(targetType, step)] = resolved;
			}

			return resolved;
		}

		private static readonly Dictionary<(Type TargetType, string Step), string> _typedSteps = new();

		[UnconditionalSuppressMessage("Trimming", "IL2026:RequiresUnreferencedCode", Justification = "The property is looked up on the object itself when the type was trimmed")]
		private static Type? FindXamlType(Type targetType, string typeName)
		{
			for (var type = targetType; type is not null; type = type.BaseType)
			{
				if (type.Name == typeName)
				{
					return type;
				}
			}

			foreach (var @namespace in Microsoft.UI.Xaml.Markup.Reader.XamlConstants.Namespaces.PresentationNamespaces)
			{
				if (typeof(DependencyObject).Assembly.GetType(@namespace + "." + typeName) is { } type)
				{
					return type;
				}
			}

			return null;
		}

		/// <summary>
		/// Registers a property changed registration handler.
		/// </summary>
		/// <param name="handler">The handled to be called when a property needs to be observed.</param>
		/// <remarks>This method exists to provide layer separation,
		/// when BindingPath is in the presentation layer, and DependencyProperty is in the (some) Views layer.
		/// </remarks>
		public static void RegisterPropertyChangedRegistrationHandler(IPropertyChangedRegistrationHandler handler)
		{
			_propertyChangedHandlers.Add(handler);
		}

		public string Path
		{
			get
			{
				return _path;
			}
		}

		/// <summary>
		/// Provides the value of the <see cref="Path"/> using the
		/// current <see cref="DataContext"/> using the current precedence.
		/// </summary>
		public object? Value
		{
			get
			{
				if (_value != null)
				{
					return _value.Value;
				}
				else
				{
					return DataContext;
				}
			}
			set
			{
				if (!_disposed
					&& _value != null
					&& (
						!_value.IsDependencyProperty

						// Don't get the source value if we're not accessing a dependency property.
						// WinUI does not read the property value before setting the value for a
						// non-dependency property source.
						// Animations and VisualState setters always write, like WinUI's SetAnimatedValue: an
						// equal effective value may come from a lower precedence, and the write must also
						// retake precedence over a local value set after the animation.
						|| _value.IsForAnimations
						|| DependencyObject.AreDifferent(value, _value.GetSourceValue())
					))
				{
					_value.Value = value;
				}
			}
		}

		/// <summary>
		/// Name of the leaf property in the path.
		/// </summary>
		internal string? LeafPropertyName => _value?.PropertyName;

		/// <summary>
		/// Gets the value of the DependencyProperty with a
		/// precedence immediately below the one specified at the creation
		/// of the BindingPath.
		/// </summary>
		/// <returns>The lower precedence value</returns>
		public object? GetSubstituteValue()
		{
			if (_value != null)
			{
				return _value.GetSubstituteValue();
			}
			else
			{
				return DataContext;
			}
		}

		/// <summary>
		/// Clears the value of the current precedence.
		/// </summary>
		/// <remarks>After this call, the value returned
		/// by <see cref="Value"/> will be of the next available
		///  precedence.</remarks>
		public void ClearValue()
		{
			if (!_disposed)
			{
				_value?.ClearValue();
			}
		}

		public Type? ValueType => _value?.PropertyType;

		/// <summary>
		/// Whether a step of the path is known to have nothing to read: its source is null, or reading it failed.
		/// </summary>
		/// <param name="hasUnreadableStep">
		/// Whether a member cannot be found on its runtime type (e.g. its metadata was trimmed) while other steps
		/// follow it: they are unknown rather than broken, and their changes cannot be observed.
		/// </param>
		/// <remarks>
		/// Only meaningful for an x:Bind, whose compiled selector reads such a member anyway.
		/// </remarks>
		internal bool IsKnownBroken(out bool hasUnreadableStep)
		{
			hasUnreadableStep = false;

			BindingItem? previous = null;

			for (var item = _chain; item is not null; previous = item, item = item.Next)
			{
				if (!item.HasSource)
				{
					return true;
				}

				if (item.IsSourceUnset)
				{
					hasUnreadableStep = previous is { IsMemberUnresolved: true };

					return !hasUnreadableStep;
				}
			}

			return false;
		}

		/// <summary>
		/// Finds the member the path cannot read past, unless it was already reported for its type.
		/// </summary>
		internal (Type SourceType, string Member)? ReportUnreadableStep()
		{
			for (var item = _chain; item?.Next is not null; item = item.Next)
			{
				if (item.IsMemberUnresolved)
				{
					return item.ReportUnresolvedMember() is { } sourceType ? (sourceType, item.PropertyName) : null;
				}
			}

			return null;
		}

		internal object? DataItem => _value?.DataContext;

		public object? DataContext
		{
			get => _dataContextWeakStorage?.TargetOrNull;
			set
			{
				// Not rented once disposed: nothing would return it.
				if (!_disposed)
				{
					SetWeakDataContext(Uno.UI.DataBinding.WeakReferencePool.RentWeakReference(this, value));
				}
			}
		}

		// Ownership: whoever rented the reference returns it, after everything sharing it is disposed.
		// This path and its head item only return the references they rented; one provided by a BindingExpression is returned by it.
		internal void SetWeakDataContext(ManagedWeakReference weakDataContext)
		{
			if (!_disposed)
			{
				var previousStorage = _dataContextWeakStorage;

				_dataContextWeakStorage = weakDataContext;
				OnDataContextChanged();

				// Return the reference to the pool after it's been released from the underlying BindingItem instances.
				// Failing to do so makes the reference change without the bindings knowing about it,
				// making the reference comparison always equal.
				Uno.UI.DataBinding.WeakReferencePool.ReturnWeakReference(this, previousStorage);
			}
		}

		private void OnDataContextChanged()
		{
			if (_chain != null)
			{
				_chain.SetWeakDataContext(_dataContextWeakStorage);
			}
			else
			{
				// This is an empty path binding, raise the current value as changed.
				Expression?.OnValueChanged(Value);
			}
		}

		internal void OnValueChanged(object? o)
		{
			Expression?.OnValueChanged(o);
		}

		private static void DisposeItems(BindingItem? item)
		{
			if (item is not null)
			{
				using var current = item;
				DisposeItems(current.Next);
			}
		}

		~BindingPath()
		{
			Dispose(false);
		}

		public bool PrefixOfOrEqualTo(BindingPath? that)
		{
			if (that == null || DependencyObject.AreDifferent(this.DataContext, that.DataContext))
			{
				return false;
			}

			var currentLeft = this._chain;
			var currentRight = that._chain;
			while (currentLeft != null)
			{
				if (!currentLeft.Equals(currentRight))
				{
					return false;
				}
				currentLeft = currentLeft.Next;
				currentRight = currentRight.Next;
			}

			return true;
		}

		// We define Equals to be based on Path, so `RuntimeHelpers.GetHashCode(path)` doesn't work,
		// since we need the hashes must match if the two BindingPaths are Equal.
		public override int GetHashCode() => RuntimeHelpers.GetHashCode(Path);

		public void Dispose()
		{
			Dispose(true);
			GC.SuppressFinalize(this);
		}

		protected virtual void Dispose(bool disposing)
		{
			_disposed = true;

			if (disposing)
			{
				try
				{
					// Tail to head: disposing an item pushes UnsetValue to its Next, which must not re-subscribe.
					DisposeItems(_chain);
				}
				finally
				{
					// The items no longer use the reference. Return it if this path rented it
					// (a BindingExpression may have provided its own, which it returns itself).
					var storage = _dataContextWeakStorage;
					_dataContextWeakStorage = null;
					Uno.UI.DataBinding.WeakReferencePool.ReturnWeakReference(this, storage);
				}
			}
		}

		/// <summary>
		/// Property changed registration handler for BindingPath.
		/// </summary>
		private class BindingPathPropertyChangedRegistrationHandler : IPropertyChangedRegistrationHandler
		{
			public IDisposable? Register(ManagedWeakReference dataContext, string propertyName, IPropertyChangedValueHandler onNewValue)
				=> SubscribeToNotifyPropertyChanged(dataContext, propertyName, onNewValue);
		}

		#region Miscs helpers
		/// <summary>
		/// Parse the given string path in parts and create the linked list of binding items in head and tail
		/// </summary>
		private static void Parse(
			string path,
			object? fallbackValue, bool forAnimations, bool allowPrivateMembers,
			ref BindingItem? head, ref BindingItem? tail)
		{
			var propertyLength = 0;
			bool isInAttachedProperty = false, isInItemIndex = false;
			for (var i = path.Length - 1; i >= 0; i--)
			{
				var c = path[i];
				switch (c)
				{
					case ')':
						TryPrependItem(path, i + 1, propertyLength, fallbackValue, forAnimations, allowPrivateMembers, ref head, ref tail);
						isInAttachedProperty = true;
						propertyLength = 0;
						break;

					case '(' when isInAttachedProperty:
						TryPrependItem(path, i + 1, propertyLength, fallbackValue, forAnimations, allowPrivateMembers, ref head, ref tail);
						isInAttachedProperty = false;
						propertyLength = 0;
						break;

					case ']':
						TryPrependItem(path, i + 1, propertyLength, fallbackValue, forAnimations, allowPrivateMembers, ref head, ref tail);
						isInItemIndex = true;
						propertyLength = 1; // We include the brackets for itemIndex properties
						break;

					case '[' when isInItemIndex:
						// Note: We use 'start = i' and '++propertyLength' here for 'TryPrependItem' as we include the brackets for itemIndex properties
						TryPrependItem(path, i, ++propertyLength, fallbackValue, forAnimations, allowPrivateMembers, ref head, ref tail);
						isInItemIndex = false;
						propertyLength = 0;
						break;

					case '.' when !isInAttachedProperty:
						TryPrependItem(path, i + 1, propertyLength, fallbackValue, forAnimations, allowPrivateMembers, ref head, ref tail);
						propertyLength = 0;
						break;

					default:
						if (propertyLength > 0 || !char.IsWhiteSpace(c)) // i.e. TrimEnd
						{
							propertyLength++;
						}
						break;
				}
			}

			TryPrependItem(path, 0, propertyLength, fallbackValue, forAnimations, allowPrivateMembers, ref head, ref tail);
		}

		/// <summary>
		/// Prepends an item in the binding linked list if the string defined between by start and length is valid.
		/// </summary>
		private static void TryPrependItem(
			string path, int start, int length,
			object? fallbackValue, bool forAnimations, bool allowPrivateMembers,
			ref BindingItem? head, ref BindingItem? tail)
		{
			if (length <= 0)
			{
				return;
			}

			// Trim start (trim end is achieved in the main Parse loop)
			var c = path[start];
			while (char.IsWhiteSpace(c) && length > 0)
			{
				start++;
				length--;
				c = path[start];
			}

			if (length <= 0)
			{
				return;
			}

			var itemPath = path.Substring(start, length);
			var item = new BindingItem(head, itemPath, forAnimations, allowPrivateMembers);

			head = item;
			tail ??= item;
		}

		/// <summary>
		/// Subscribes an indexer item (the "[0]" of "Items[0]") to the changes of the collection it indexes into, its DataContext.
		/// </summary>
		/// <remarks>
		/// Made by the indexer rather than by the item before it, so that the subscription follows the collection when
		/// it's replaced: the indexer resubscribes on each DataContext change.
		/// </remarks>
		private static IDisposable? SubscribeToNotifyCollectionChanged(BindingItem indexer)
		{
			if (!indexer.PropertyName.StartsWith('[') ||
				indexer.DataContext is not INotifyCollectionChanged notify)
			{
				return null;
			}

			// Uno-specific: a collection that outlives the binding must not keep it alive, so the handler holds the item weakly.
			var indexerWeak = new WeakReference<BindingItem>(indexer);
			NotifyCollectionChangedEventHandler handler = (s, args) =>
			{
				// The collection raises PropertyChanged for "Item[]", which doesn't match the "Item[0]" the indexer
				// listens to: re-read the indexer's value, so that it reaches the target (and the rest of the path).
				if (indexerWeak.TryGetTarget(out var item))
				{
					item.OnCollectionChanged();
				}
			};

			notify.CollectionChanged += handler;

			return new WeakSourceSubscription<INotifyCollectionChanged, NotifyCollectionChangedEventHandler>(
				notify,
				handler,
				static (source, handler) => source.CollectionChanged -= handler,
				onDisposed: null,
				typeof(BindingPath),
				"a binding's CollectionChanged handler");
		}

		/// <summary>
		/// Subscribes for updates to the INotifyPropertyChanged interface.
		/// </summary>
		private static IDisposable? SubscribeToNotifyPropertyChanged(ManagedWeakReference dataContextReference, string propertyName, IPropertyChangedValueHandler propertyChangedValueHandler)
		{
			// Attach to the Notify property changed events
			var notify = dataContextReference.Target as System.ComponentModel.INotifyPropertyChanged;

			if (notify != null)
			{
				if (propertyName.Length != 0 && propertyName[0] == '[')
				{
					propertyName = "Item" + propertyName;
				}

				var newValueActionWeak = Uno.UI.DataBinding.WeakReferencePool.RentWeakReference(null, propertyChangedValueHandler);

				System.ComponentModel.PropertyChangedEventHandler handler = (s, args) =>
				{
					if (args.PropertyName == propertyName || string.IsNullOrEmpty(args.PropertyName))
					{
						if (typeof(BindingPath).Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
						{
							var target = dataContextReference.TargetOrNull;
							typeof(BindingPath).Log().Debug($"Property changed for {propertyName} on [{target?.GetType()}]");
						}

						// TargetOrNull: this may run off the UI thread while the subscription is being disposed.
						if (newValueActionWeak.TargetOrNull is IPropertyChangedValueHandler handler)
						{
							handler.NewValue();
						}
					}
				};

				notify.PropertyChanged += handler;

				return new WeakSourceSubscription<INotifyPropertyChanged, (PropertyChangedEventHandler Handler, ManagedWeakReference Target)>(
					notify,
					(handler, newValueActionWeak),
					static (source, state) => source.PropertyChanged -= state.Handler,
					static state => Uno.UI.DataBinding.WeakReferencePool.ReturnWeakReference(null, state.Target),
					typeof(BindingPath),
					"a binding's PropertyChanged handler");
			}

			return null;
		}

		internal bool OnlyLeafNodeNull()
		{
			var tail = _chain;
			while (tail?.Value != null)
			{
				tail = tail.Next;
			}

			return tail?.Value is null && tail?.Next == null;
		}
		#endregion
	}
}
