using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Windows.Foundation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.UI.Popups;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using static Private.Infrastructure.TestServices;
using System.Linq;
using Private.Infrastructure;
using System.Net.Sockets;
using System.Diagnostics;



#if HAS_UNO
using Uno.UI.WinRT.Extensions.UI.Popups;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Popups
{
	[TestClass]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public class Given_MessageDialog
	{
		[TestMethod]
		[RunsOnUIThread]
		public void Should_Close_Open_Flyouts()
		{
			if (WindowHelper.IsXamlIsland)
			{
				// MessageDialog is not supported in Uno Islands.
				return;
			}

			var button = new Microsoft.UI.Xaml.Controls.Button();
			var flyout = new Flyout();
			FlyoutBase.SetAttachedFlyout(button, flyout);
			WindowHelper.WindowContent = button;
			Assert.AreEqual(0, GetNonMessageDialogPopupsCount());
			FlyoutBase.ShowAttachedFlyout(button);
			Assert.AreEqual(1, GetNonMessageDialogPopupsCount());
			var messageDialog = new MessageDialog("Should_Close_Open_Popups");
			var asyncOperation = messageDialog.ShowAsync();
			Assert.AreEqual(0, GetNonMessageDialogPopupsCount());
			asyncOperation.Cancel();
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task Should_Not_Close_Open_ContentDialogs()
		{
			if (WindowHelper.IsXamlIsland)
			{
				// MessageDialog is not supported in Uno Islands.
				return;
			}

			Assert.AreEqual(0, GetNonMessageDialogPopupsCount());

			var contentDialog = new ContentDialog
			{
				Title = "Title",
				Content = "My Dialog Content"
			};
			contentDialog.XamlRoot = WindowHelper.XamlRoot;

			_ = contentDialog.ShowAsync();

			await WindowHelper.WaitFor(() => GetNonMessageDialogPopupsCount() > 0);
			Assert.AreEqual(1, GetNonMessageDialogPopupsCount());

			var messageDialog = new MessageDialog("Hello");

#if HAS_UNO_WINUI || WINAPPSDK
			var handle = global::WinRT.Interop.WindowNative.GetWindowHandle(WindowHelper.CurrentTestWindow);
			global::WinRT.Interop.InitializeWithWindow.Initialize(messageDialog, handle);
#endif

			var asyncOperation = messageDialog.ShowAsync();
			Assert.AreEqual(1, GetNonMessageDialogPopupsCount());
			contentDialog.Hide();
			asyncOperation.Cancel();
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27355")]
		public async Task When_Cancel_Then_CloseDialog()
		{
			if (WindowHelper.IsXamlIsland)
			{
				// MessageDialog is not supported in Uno Islands.
				return;
			}

			var messageDialog = new MessageDialog("When_Cancel_Then_CloseDialog");

#if HAS_UNO_WINUI
			var handle = global::WinRT.Interop.WindowNative.GetWindowHandle(WindowHelper.CurrentTestWindow);
			global::WinRT.Interop.InitializeWithWindow.Initialize(messageDialog, handle);
#endif

			var asyncOperation = messageDialog.ShowAsync();

			Assert.AreEqual(AsyncStatus.Started, asyncOperation.Status);

			await WindowHelper.WaitForIdle();

			asyncOperation.Cancel();

			// Wait for the cancelled status to happen, regardless of the dispatcher idle status
			var sw = Stopwatch.StartNew();
			while (asyncOperation.Status != AsyncStatus.Canceled && sw.Elapsed < TimeSpan.FromSeconds(3))
			{
				await Task.Delay(100);
			}

			Assert.AreEqual(AsyncStatus.Canceled, asyncOperation.Status);
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Escape_Pressed_Cancel_Command_Handles_It()
		{
			if (WindowHelper.IsXamlIsland)
			{
				// MessageDialog is not supported in Uno Islands.
				return;
			}

			var messageDialog = new MessageDialog("When_Escape_Pressed_Cancel_Command_Handles_It");
			messageDialog.Commands.Add(new UICommand("First"));
			messageDialog.Commands.Add(new UICommand("Second"));
			messageDialog.CancelCommandIndex = 1;

#if HAS_UNO_WINUI
			var handle = global::WinRT.Interop.WindowNative.GetWindowHandle(WindowHelper.CurrentTestWindow);
			global::WinRT.Interop.InitializeWithWindow.Initialize(messageDialog, handle);
#endif

			var asyncOperation = messageDialog.ShowAsync();
			MessageDialogContentDialog dialog = null;
			await WindowHelper.WaitFor(() => (dialog = VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot).Select(p => p.Child).OfType<MessageDialogContentDialog>().FirstOrDefault()) is not null);
			var handled = new List<bool>();
			dialog.AddHandler(UIElement.KeyDownEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler((s, e) => handled.Add(e.Handled)), handledEventsToo: true);
			await WindowHelper.WaitFor(() => Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(WindowHelper.XamlRoot) is DependencyObject focused && IsInside(focused, dialog));

			var injector = Windows.UI.Input.Preview.Injection.InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			injector.InjectKeyboardInput(new[]
			{
				new Windows.UI.Input.Preview.Injection.InjectedInputKeyboardInfo { VirtualKey = (ushort)Windows.System.VirtualKey.Escape },
				new Windows.UI.Input.Preview.Injection.InjectedInputKeyboardInfo { VirtualKey = (ushort)Windows.System.VirtualKey.Escape, KeyOptions = Windows.UI.Input.Preview.Injection.InjectedInputKeyOptions.KeyUp },
			});

			var command = await asyncOperation;
			Assert.AreEqual("Second", command.Label);
			CollectionAssert.AreEqual(new[] { true }, handled);

			static bool IsInside(DependencyObject element, DependencyObject ancestor)
			{
				for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
				{
					if (current == ancestor)
					{
						return true;
					}
				}

				return false;
			}
		}
#endif

		private int GetNonMessageDialogPopupsCount()
		{
			var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(TestServices.WindowHelper.XamlRoot);
#if HAS_UNO
			return popups.Count(p => p.Child is not MessageDialogContentDialog);
#else
			return popups.Count;
#endif
		}
	}
}
