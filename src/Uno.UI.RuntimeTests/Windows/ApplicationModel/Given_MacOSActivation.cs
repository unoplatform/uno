#if HAS_UNO
#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;

namespace Uno.UI.RuntimeTests.Tests.Windows_ApplicationModel;

[TestClass]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
public class Given_MacOSActivation
{
	[TestMethod]
	[RunsOnUIThread]
	public void When_Url_Opened_While_Running()
	{
		var instance = AppInstance.GetCurrent();
		var startupKind = instance.GetActivatedEventArgs().Kind;

		List<AppActivationArguments> received = new();
		void OnActivated(object? sender, AppActivationArguments args) => received.Add(args);

		instance.Activated += OnActivated;
		try
		{
			Assert.IsTrue(TryReportUrl("web+unotest://macos/path?x=1"));
		}
		finally
		{
			instance.Activated -= OnActivated;
		}

		Assert.AreEqual(1, received.Count);
		Assert.AreEqual(ExtendedActivationKind.Protocol, received[0].Kind);

		var protocol = received[0].Data as ProtocolActivatedEventArgs;
		Assert.IsNotNull(protocol);
		Assert.AreEqual(new Uri("web+unotest://macos/path?x=1"), protocol!.Uri);
		Assert.AreEqual(ApplicationExecutionState.Running, protocol.PreviousExecutionState);

		// A URL opened into a running app is not the activation the app started with.
		Assert.AreEqual(startupKind, instance.GetActivatedEventArgs().Kind);
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow(null)]
	[DataRow("")]
	[DataRow("not a uri")]
	public void When_Url_Is_Invalid(string? url)
	{
		var instance = AppInstance.GetCurrent();

		var raised = false;
		void OnActivated(object? sender, AppActivationArguments args) => raised = true;

		instance.Activated += OnActivated;
		try
		{
			Assert.IsFalse(TryReportUrl(url));
		}
		finally
		{
			instance.Activated -= OnActivated;
		}

		Assert.IsFalse(raised);
	}

	[TestMethod]
	[DataRow("file:///Users/me/document.txt")]
	[DataRow("FILE:///Users/me/document.txt")]
	public void When_Url_Is_A_File(string url)
	{
		// AppKit also delivers opened documents here, and file activation is not supported.
		AppInstance instance = new();

		Assert.IsFalse(TryReportUrl(url, instance));

		Assert.AreNotEqual(ExtendedActivationKind.Protocol, instance.GetActivatedEventArgs().Kind);
	}

	[TestMethod]
	public void When_Url_Opened_Before_Launch()
	{
		// AppInstance.GetCurrent() has already launched here, so a fresh instance stands in for a cold start.
		AppInstance instance = new();

		var raised = false;
		instance.Activated += (_, _) => raised = true;

		Assert.IsTrue(TryReportUrl("web+unotest://macos/cold", instance));

		Assert.IsFalse(raised);

		var args = instance.GetActivatedEventArgs();
		Assert.AreEqual(ExtendedActivationKind.Protocol, args.Kind);

		var protocol = args.Data as ProtocolActivatedEventArgs;
		Assert.IsNotNull(protocol);
		Assert.AreEqual(new Uri("web+unotest://macos/cold"), protocol!.Uri);
		Assert.AreEqual(ApplicationExecutionState.NotRunning, protocol.PreviousExecutionState);
	}

	[TestMethod]
	[RunsOnUIThread]
	public unsafe void When_Activated_Handler_Throws()
	{
		var instance = AppInstance.GetCurrent();
		InvalidOperationException expected = new("Thrown by an Activated handler");

		void OnActivated(object? sender, AppActivationArguments args) => throw expected;

		Exception? reported = null;
		void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
		{
			reported = e.Exception;
			e.Handled = true;
		}

		// An UnmanagedCallersOnly method can only be called through its native entry point, as AppKit does.
		var callback = (delegate* unmanaged[Cdecl]<sbyte*, void>)GetActivationMethod("OnOpenUrl").MethodHandle.GetFunctionPointer();
		var url = Marshal.StringToCoTaskMemUTF8("web+unotest://macos/throws");

		instance.Activated += OnActivated;
		Application.Current.UnhandledException += OnUnhandledException;
		try
		{
			callback((sbyte*)url);
		}
		finally
		{
			Application.Current.UnhandledException -= OnUnhandledException;
			instance.Activated -= OnActivated;
			Marshal.FreeCoTaskMem(url);
		}

		Assert.AreSame(expected, reported);
	}

	private static bool TryReportUrl(string? url, AppInstance? instance = null)
		=> (bool)GetActivationMethod("TryReportUrl").Invoke(null, [url, instance ?? AppInstance.GetCurrent()])!;

	private static MethodInfo GetActivationMethod(string name)
	{
		var activationType = Type.GetType("Uno.UI.Runtime.MacOS.MacOSActivation, Uno.UI.Runtime.MacOS", throwOnError: false);
		Assert.IsNotNull(activationType, "MacOSActivation type was not found in Uno.UI.Runtime.MacOS.");

		var method = activationType.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
		Assert.IsNotNull(method, $"MacOSActivation.{name} was not found.");

		return method;
	}
}
#endif
