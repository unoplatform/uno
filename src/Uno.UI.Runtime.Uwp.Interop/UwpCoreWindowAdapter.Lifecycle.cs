#nullable enable

using System;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Core;
using Windows.UI.Core;

namespace Uno.UI.Runtime.Uwp.Interop;

internal sealed partial class UwpCoreWindowAdapter
{
	private SystemNavigationManager? _navigation;

	public event EventHandler<UwpDeferrableEventArgs>? Suspending;

	public event EventHandler? Resuming;

	public event EventHandler<UwpDeferrableEventArgs>? EnteredBackground;

	public event EventHandler<UwpDeferrableEventArgs>? LeavingBackground;

	public event EventHandler<UwpHandledEventArgs>? BackRequested;

	private void SubscribeLifecycle()
	{
		CoreApplication.Suspending += OnSuspending;
		CoreApplication.Resuming += OnResuming;
		CoreApplication.EnteredBackground += OnEnteredBackground;
		CoreApplication.LeavingBackground += OnLeavingBackground;

		_navigation = SystemNavigationManager.GetForCurrentView();
		_navigation.BackRequested += OnBackRequested;
	}

	private void UnsubscribeLifecycle()
	{
		CoreApplication.Suspending -= OnSuspending;
		CoreApplication.Resuming -= OnResuming;
		CoreApplication.EnteredBackground -= OnEnteredBackground;
		CoreApplication.LeavingBackground -= OnLeavingBackground;
		_navigation!.BackRequested -= OnBackRequested;
	}

	// Deferrals have to be taken inside the WinRT handler, so these are raised inline, not posted.
	private void OnSuspending(object? sender, SuspendingEventArgs e)
	{
		var operation = e.SuspendingOperation;
		Suspending?.Invoke(this, new UwpDeferrableEventArgs(operation.Deadline, () => new Deferral(operation.GetDeferral().Complete)));
	}

	private void OnResuming(object? sender, object e) => Resuming?.Invoke(this, EventArgs.Empty);

	private void OnEnteredBackground(object? sender, EnteredBackgroundEventArgs e)
		=> EnteredBackground?.Invoke(this, new UwpDeferrableEventArgs(null, () => new Deferral(e.GetDeferral().Complete)));

	private void OnLeavingBackground(object? sender, LeavingBackgroundEventArgs e)
		=> LeavingBackground?.Invoke(this, new UwpDeferrableEventArgs(null, () => new Deferral(e.GetDeferral().Complete)));

	private void OnBackRequested(object? sender, BackRequestedEventArgs e)
	{
		UwpHandledEventArgs args = new() { Handled = e.Handled };
		BackRequested?.Invoke(this, args);
		e.Handled = args.Handled;
	}

	private sealed class Deferral(Action complete) : IDisposable
	{
		private Action? _complete = complete;

		public void Dispose() => System.Threading.Interlocked.Exchange(ref _complete, null)?.Invoke();
	}
}
