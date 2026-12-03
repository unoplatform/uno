#nullable enable

using System;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.Core;
using Windows.UI.Core;

namespace Uno.UI.Runtime.Uwp.Interop;

internal sealed partial class UwpFrameworkViewSource(Action<IUwpCoreWindowAdapter> run) : IFrameworkViewSource
{
	public IFrameworkView CreateView() => new UwpFrameworkView(run);
}

internal sealed partial class UwpFrameworkView(Action<IUwpCoreWindowAdapter> run) : IFrameworkView
{
	private UwpCoreWindowAdapter? _adapter;
	private string _launchArguments = "";
	private bool _activated;

	public void Initialize(CoreApplicationView applicationView)
		=> applicationView.Activated += OnActivated;

	public void SetWindow(CoreWindow window)
		=> _adapter = new UwpCoreWindowAdapter(window);

	public void Load(string entryPoint)
	{
	}

	public void Run()
	{
		var adapter = _adapter ?? throw new InvalidOperationException("SetWindow was not called.");

		// The activation (and its arguments) is dispatched once Run starts pumping, so wait for it.
		var dispatcher = CoreWindow.GetForCurrentThread().Dispatcher;
		while (!_activated)
		{
			dispatcher.ProcessEvents(CoreProcessEventsOption.ProcessOneAndAllPending);
		}

		adapter.Activate(_launchArguments);
		run(adapter);
	}

	public void Uninitialize() => _adapter?.Dispose();

	private void OnActivated(CoreApplicationView sender, IActivatedEventArgs args)
	{
		if (args is ILaunchActivatedEventArgs launch)
		{
			_launchArguments = launch.Arguments ?? "";
		}

		_activated = true;
		CoreWindow.GetForCurrentThread().Activate();
	}
}
