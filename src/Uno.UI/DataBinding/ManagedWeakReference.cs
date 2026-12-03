using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Uno.Extensions;
using Uno.Foundation.Logging;
#if __ANDROID__
using INativeObject = Android.Runtime.IJavaObject;
#elif __APPLE_UIKIT__
using INativeObject = ObjCRuntime.INativeObject;
#endif
using Uno.UI.Helpers;

namespace Uno.UI.DataBinding
{
	/// <summary>
	/// Defines a WeakReference with an owner, created through <see cref="WeakReferencePool.RentWeakReference(object, object)"/>
	/// </summary>
	public class ManagedWeakReference : IDisposable
	{
		private readonly ManagedGCHandle _targetHandle;
		private readonly ManagedGCHandle _ownerHandle;
		private volatile bool _disposed;

		internal ManagedWeakReference(ManagedGCHandle ownerHandle, ManagedGCHandle targetHandle, bool isSelf)
		{
			_ownerHandle = ownerHandle;
			_targetHandle = targetHandle;
			IsSelfReference = isSelf;
		}

		/// <summary>
		/// Provides the owner of the reference, which requested the current <see cref="WeakReference"/>
		/// </summary>
		// Best effort: a concurrent return may let this read a recycled handle. Only ReturnWeakReference reads it,
		// and there a wrong read just skips the return.
		public object Owner => _disposed ? null : _ownerHandle?.Target;

		/// <summary>
		/// The managed weak reference
		/// </summary>
		public object Target
		{
			get
			{
				if (_disposed)
				{
					throw new ObjectDisposedException(nameof(ManagedWeakReference));
				}

				var target = ReadTarget();

				if (IsNativeAlive(target))
				{
					return target;
				}
				else
				{
					return null;
				}
			}
		}

		/// <summary>
		/// Provides the inner <see cref="WeakReference"/> to the target
		/// </summary>
		internal ManagedGCHandle GetUnsafeTargetHandle()
		{
			if (_disposed)
			{
				throw new ObjectDisposedException(nameof(ManagedWeakReference));
			}

			return _targetHandle;
		}


		/// <summary>
		/// Provides the inner <see cref="WeakReference"/> to the target
		/// </summary>
		public WeakReference CloneWeakReference()
		{
			if (_disposed)
			{
				throw new ObjectDisposedException(nameof(ManagedWeakReference));
			}

			return new WeakReference(ReadTarget());
		}

		/// <summary>
		/// The target, or null if it was collected or this reference was returned to the pool. Unlike <see cref="Target"/>,
		/// never throws: for readers that may race a return, such as an INotifyPropertyChanged raised off the UI thread.
		/// </summary>
		internal object TargetOrNull
		{
			get
			{
				var target = ReadTarget();
				return IsNativeAlive(target) ? target : null;
			}
		}

		// Null if disposed before or during the read (the pool may have recycled the handle). The load-load barrier
		// keeps ARM64 from reading the target after the flag; a full fence would cost ~10 ns per read on x64.
		private object ReadTarget()
		{
			var target = _targetHandle?.Target;

#if NET10_0_OR_GREATER
			if (_runsOnMono)
			{
				Interlocked.MemoryBarrier();
			}
			else
			{
				Volatile.ReadBarrier();
			}
#else
			Interlocked.MemoryBarrier();
#endif

			return _disposed ? null : target;
		}

#if NET10_0_OR_GREATER
		// Volatile.ReadBarrier's managed body calls itself and only CoreCLR replaces it: Mono overflows the stack,
		// so Mono takes the full fence. Mono fix: https://github.com/dotnet/runtime/pull/124538 (issue 124477).
		// Drop the Mono branch once every supported runtime has it.
		private static readonly bool _runsOnMono = DeviceTargetHelper.IsMonoRuntime;
#endif

		/// <summary>
		/// Provides the inner <see cref="WeakReference"/> to the owner
		/// </summary>
		internal ManagedGCHandle GetUnsafeOwnerHandle()
		{
			if (_disposed)
			{
				throw new ObjectDisposedException(nameof(ManagedWeakReference));
			}

			return _ownerHandle;
		}

		/// <summary>
		/// <see cref="WeakReference.IsAlive"/>
		/// </summary>
		public bool IsAlive
		{
			get
			{
				if (_disposed)
				{
					return false;
				}
				var target = ReadTarget();
				if (!IsNativeAlive(target))
				{
					return false;
				}
				return target != null;
			}
		}

		/// <summary>
		/// Determines if this instance is a self reference
		/// </summary>
		public bool IsSelfReference { get; }

#nullable enable
		/// <summary>
		/// Tries to retrieve the target of the weak reference and cast it to the specified type.
		/// </summary>
		/// <typeparam name="T">The type to cast the target to.</typeparam>
		/// <param name="target">When this method returns, contains the target object cast to type T if the target is alive and the cast succeeds; otherwise, the default value for type T.</param>
		/// <returns>true if the target is alive and was successfully cast to type T; otherwise, false.</returns>
		public bool TryGetTarget<T>([NotNullWhen(true)] out T? target) where T : class
		{
			target = default;

			// Return false if disposed, without throwing
			if (_disposed)
			{
				return false;
			}

			// Get the target once and check if it's alive
			var rawTarget = ReadTarget();
			if (rawTarget == null || !IsNativeAlive(rawTarget))
			{
				return false;
			}

			// Try to cast to the requested type
			if (rawTarget is T castTarget)
			{
				target = castTarget;
				return true;
			}

			return false;
		}
#nullable restore

		/// <summary>
		/// Check if the target is a managed peer whose underlying native object has been collected.
		/// </summary>
		private static bool IsNativeAlive(object obj)
		{
			if (obj is INativeObject nativeObj)
			{
				return nativeObj.Handle != IntPtr.Zero;
			}
			else
			{
				return true;
			}
		}

		/// <summary>
		/// Determines if the current instance has been disposed via <see cref="Dispose"/>.
		/// </summary>
		public bool IsDisposed => _disposed;

		/// <summary>
		/// Disposes the current instance
		/// </summary>
		public void Dispose()
		{
			_disposed = true;
		}

	}

#if !__ANDROID__ && !__APPLE_UIKIT__
	// Dummy interface to compile on WASM. (On WASM isn't implemented by anything, so IsNativeAlive will always return true)
	internal interface INativeObject
	{
		IntPtr Handle { get; }
	}
#endif
}
