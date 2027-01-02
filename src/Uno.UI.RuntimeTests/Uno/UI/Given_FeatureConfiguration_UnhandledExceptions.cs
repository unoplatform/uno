#if HAS_UNO // Exercises Uno-only APIs (FeatureConfiguration, SafeRaiseEvent, Uno.UI.Xaml.BindingHelper) absent from native WinUI.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.Extensions;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;
using BindingHelper = Uno.UI.Xaml.BindingHelper;
using MuxUnhandledExceptionEventArgs = Microsoft.UI.Xaml.UnhandledExceptionEventArgs;

namespace Uno.UI.RuntimeTests.Tests.Uno_UI;

[TestClass]
public class Given_FeatureConfiguration_UnhandledExceptions
{
	private sealed class TestException : Exception
	{
		public TestException(string message) : base(message) { }
	}

	private static void ThrowingHandler(object s, TappedRoutedEventArgs e)
	{
		throw new TestException("from-tap");
	}

	private static void ThrowingDispatcherWorkItem()
	{
		throw new TestException("from-dispatch");
	}

	[TestMethod]
	[RunsOnUIThread]
	public void When_SafeRaiseEvent_Throws_FlagOff_Swallowed()
	{
		var originalFlag = FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions;
		try
		{
			FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = false;

			var sut = new Border();
			sut.Tapped += ThrowingHandler;

			var raised = sut.SafeRaiseEvent(UIElement.TappedEvent, new TappedRoutedEventArgs());

			Assert.IsFalse(raised);
		}
		finally
		{
			FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = originalFlag;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public void When_SafeRaiseEvent_Throws_FlagOn_NoSubscriber_Propagates()
	{
		var originalFlag = FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions;
		try
		{
			FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = true;

			var sut = new Border();
			sut.Tapped += ThrowingHandler;

			Assert.ThrowsExactly<TestException>(() =>
				sut.SafeRaiseEvent(UIElement.TappedEvent, new TappedRoutedEventArgs()));
		}
		finally
		{
			FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = originalFlag;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public void When_SafeRaiseEvent_Throws_FlagOn_Handled_DoesNotPropagate()
	{
		var originalFlag = FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions;
		Exception observed = null;

		void Handler(object s, MuxUnhandledExceptionEventArgs e)
		{
			observed = e.Exception;
			e.Handled = true;
		}

		try
		{
			FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = true;
			Application.Current.UnhandledException += Handler;

			var sut = new Border();
			sut.Tapped += ThrowingHandler;

			sut.SafeRaiseEvent(UIElement.TappedEvent, new TappedRoutedEventArgs());

			Assert.IsInstanceOfType(observed, typeof(TestException));
		}
		finally
		{
			Application.Current.UnhandledException -= Handler;
			FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = originalFlag;
		}
	}

	private sealed partial class ThrowingBringIntoViewControl : ContentControl
	{
		protected override void OnBringIntoViewRequested(BringIntoViewRequestedEventArgs e)
			=> throw new TestException("from-override");
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Control_Override_Throws_Then_Reported(bool propagateInputExceptions)
	{
		// WinUI raises a Control's overrides through DXamlCore::FireEvent, which reports the failure. Only the
		// overrides of other UIElements fail silently (CEventManager::RaiseUIElementEvents).
		var originalFlag = FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions;
		var reported = 0;
		var parentInvoked = false;

		void Handler(object s, MuxUnhandledExceptionEventArgs e)
		{
			reported++;
			e.Handled = true;
		}

		var sut = new ThrowingBringIntoViewControl { Content = new Border { Width = 50, Height = 50 } };
		var parent = new Grid { Children = { sut } };
		parent.BringIntoViewRequested += (s, e) => parentInvoked = true;

		try
		{
			await UITestHelper.Load(parent);
			FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = propagateInputExceptions;
			Application.Current.UnhandledException += Handler;

			if (propagateInputExceptions)
			{
				sut.StartBringIntoView();

				Assert.AreEqual(1, reported);
				Assert.IsTrue(parentInvoked, "The event should keep bubbling once the app handled the failure.");
			}
			else
			{
				Assert.ThrowsExactly<TestException>(sut.StartBringIntoView);
			}
		}
		finally
		{
			Application.Current.UnhandledException -= Handler;
			FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = originalFlag;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public void When_Handler_Throws_FlagOn_Handled_RouteContinues()
	{
		// WinUI reports a failing handler through Application.UnhandledException and, once the app
		// marks it handled, keeps raising the event on the remaining handlers and ancestors
		// (CEventManager ignores the per-listener failure, DXamlCore::FireEvent reports it).
		var originalFlag = FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions;
		var reported = 0;
		var sameElementInvoked = false;
		var parentInvoked = false;

		void Handler(object s, MuxUnhandledExceptionEventArgs e)
		{
			reported++;
			e.Handled = true;
		}

		try
		{
			FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = true;
			Application.Current.UnhandledException += Handler;

			var sut = new Border();
			var parent = new Border { Child = sut };
			sut.Tapped += ThrowingHandler;
			sut.Tapped += (s, e) => sameElementInvoked = true;
			parent.Tapped += (s, e) => parentInvoked = true;

			sut.SafeRaiseEvent(UIElement.TappedEvent, new TappedRoutedEventArgs());

			Assert.AreEqual(1, reported);
			Assert.IsTrue(sameElementInvoked, "The next handler on the same element should still run.");
			Assert.IsTrue(parentInvoked, "The event should keep bubbling to the parent.");
		}
		finally
		{
			Application.Current.UnhandledException -= Handler;
			FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = originalFlag;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public void When_Handler_Throws_FlagOn_Unhandled_ReportedOnce()
	{
		var originalFlag = FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions;
		var reported = 0;

		void Handler(object s, MuxUnhandledExceptionEventArgs e) => reported++;

		try
		{
			FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = true;
			Application.Current.UnhandledException += Handler;

			var sut = new Border();
			sut.Tapped += ThrowingHandler;

			Assert.ThrowsExactly<TestException>(() =>
				sut.SafeRaiseEvent(UIElement.TappedEvent, new TappedRoutedEventArgs()));

			Assert.AreEqual(1, reported);
		}
		finally
		{
			Application.Current.UnhandledException -= Handler;
			FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = originalFlag;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_PointerPressed_Throws_FlagOn_Unhandled_ReportedOnce()
	{
		var originalFlag = FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions;
		var reported = 0;

		void Handler(object s, MuxUnhandledExceptionEventArgs e) => reported++;

		try
		{
			var sut = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
			sut.PointerPressed += (_, _) => throw new TestException("from-pointer");

			await UITestHelper.Load(sut);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = true;
			Application.Current.UnhandledException += Handler;

			// Goes through the InputManager, whose outer catch sees the error the element already reported.
			Assert.ThrowsExactly<TestException>(() => mouse.Press(sut.GetAbsoluteBounds().GetCenter()));

			Assert.AreEqual(1, reported);
		}
		finally
		{
			Application.Current.UnhandledException -= Handler;
			FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = originalFlag;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Dispatcher_Throws_FlagOff_Swallowed()
	{
		var originalFlag = FeatureConfiguration.UnhandledExceptionHandling.PropagateDispatcherExceptions;
		try
		{
			FeatureConfiguration.UnhandledExceptionHandling.PropagateDispatcherExceptions = false;

			var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
			var ran = false;
			dispatcher.TryEnqueue(ThrowingDispatcherWorkItem);

			await WindowHelper.WaitForIdle();

			// A subsequent enqueue still runs, meaning the dispatcher caught and logged the
			// prior exception (legacy behavior).
			dispatcher.TryEnqueue(() => ran = true);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(ran);
		}
		finally
		{
			FeatureConfiguration.UnhandledExceptionHandling.PropagateDispatcherExceptions = originalFlag;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Dispatcher_Throws_FlagOn_Handled_Continues()
	{
		// WinUI raises Application.UnhandledException for a failing dispatcher work item
		// (FinalUnhandledErrorDetected -> ProcessUnhandledError) and only fails fast when unhandled.
		// The unhandled case reaches the platform message pump, which the test harness cannot survive.
		var originalFlag = FeatureConfiguration.UnhandledExceptionHandling.PropagateDispatcherExceptions;
		Exception observed = null;

		void Handler(object s, MuxUnhandledExceptionEventArgs e)
		{
			observed = e.Exception;
			e.Handled = true;
		}

		try
		{
			FeatureConfiguration.UnhandledExceptionHandling.PropagateDispatcherExceptions = true;
			Application.Current.UnhandledException += Handler;

			var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
			var ran = false;
			dispatcher.TryEnqueue(ThrowingDispatcherWorkItem);
			dispatcher.TryEnqueue(() => ran = true);

			await WindowHelper.WaitFor(() => ran);

			Assert.IsInstanceOfType(observed, typeof(TestException));
		}
		finally
		{
			Application.Current.UnhandledException -= Handler;
			FeatureConfiguration.UnhandledExceptionHandling.PropagateDispatcherExceptions = originalFlag;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public void When_Resource_Missing_FlagOff_Update_Logs_Only()
	{
		var originalFlag = FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource;
		try
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = false;

			var xaml = "<ContentControl xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Tag=\"{StaticResource NonExistentResource_ShouldOnlyLog}\" />";
			var sut = (ContentControl)XamlReader.Load(xaml);

			// Triggering binding resolution with the flag off should NOT throw.
			BindingHelper.UpdateResourceBindings(sut);
		}
		finally
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = originalFlag;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Resource_Missing_FlagOn_NotLoaded_DoesNotThrow()
	{
		var originalFlag = FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource;
		try
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = true;

			// A {StaticResource} binding exists precisely because the key could not be resolved at
			// parse time; it is retried once the tree scope is available. Before the owner is loaded
			// the retry has not had its chance, so a miss must not be reported as a failure.
			var xaml = "<ContentControl xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Tag=\"{StaticResource NonExistentResource_NotLoaded}\" />";
			var sut = (ContentControl)XamlReader.Load(xaml);

			BindingHelper.UpdateResourceBindings(sut);

			await WindowHelper.WaitForIdle();
		}
		finally
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = originalFlag;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Resource_Missing_FlagOn_Loaded_Throws_XamlParseException()
	{
		var originalFlag = FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource;
		try
		{
			var xaml = "<ContentControl xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Tag=\"{StaticResource NonExistentResource_ShouldThrow}\" />";
			var sut = (ContentControl)XamlReader.Load(xaml);

			// Load with the flag off, so only the explicit post-load update below is under test.
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = false;
			await UITestHelper.Load(sut, x => x.IsLoaded);

			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = true;

			// Now that the owner is live in the tree, the key is definitively missing.
			var exception = Assert.ThrowsExactly<XamlParseException>(
				() => BindingHelper.UpdateResourceBindings(sut));

			Assert.IsTrue(
				exception.Message.Contains("NonExistentResource_ShouldThrow"),
				$"Expected message to reference the missing key, got: {exception.Message}");
			Assert.AreEqual(unchecked((int)0x802B000A), exception.HResult, "Expected WinUI's E_XAMLPARSEFAILED.");
		}
		finally
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = originalFlag;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_ThemeResource_Missing_FlagOn_Loaded_Throws_XamlParseException()
	{
		// WinUI: ThemeResourceExtension::ProvideValue raises AG_E_PARSER_FAILED_RESOURCE_FIND, surfacing
		// as XamlParseException (0x802B000A). Uno defers every XAML {ThemeResource} to load time, so a
		// key that never resolved is judged once the owner is live.
		var originalFlag = FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource;
		try
		{
			var xaml = "<ContentControl xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Tag=\"{ThemeResource NonExistentThemeResource_ShouldThrow}\" />";
			var sut = (ContentControl)XamlReader.Load(xaml);

			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = false;
			await UITestHelper.Load(sut, x => x.IsLoaded);

			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = true;

			var exception = Assert.ThrowsExactly<XamlParseException>(
				() => BindingHelper.UpdateResourceBindings(sut));

			Assert.IsTrue(
				exception.Message.Contains("NonExistentThemeResource_ShouldThrow"),
				$"Expected message to reference the missing key, got: {exception.Message}");
			Assert.AreEqual(unchecked((int)0x802B000A), exception.HResult, "Expected WinUI's E_XAMLPARSEFAILED.");
		}
		finally
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = originalFlag;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow(false, DisplayName = "Key only in Light")]
	[DataRow(true, DisplayName = "App resources also define the key")]
	public async Task When_ThemeResource_Missing_For_New_Theme_FlagOn_Throws(bool appLevelKey)
	{
		// WinUI (verified on WinAppSDK 2.5.1): CThemeResource::RefreshValue raises
		// AG_E_PARSER_FAILED_RESOURCE_FIND when the pinned dictionary lacks the key for the new theme. The
		// RequestedTheme setter throws COMException 0x800F1000 and the old value stays; an app-level
		// resource with the same key does not rescue it. The key must exist in the app's theme, as the
		// initial lookup runs against it.
		var originalFlag = FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource;
		var key = appLevelKey ? "ThemeMissProbe_AppLevel" : "ThemeMissProbe_LightOnly";
		if (appLevelKey)
		{
			Application.Current.Resources[key] = new SolidColorBrush(Microsoft.UI.Colors.Orange);
		}

		try
		{
			var (root, target, otherTheme) = CreateSingleThemeResource(key);
			await UITestHelper.Load(root, x => x.IsLoaded);
			Assert.AreEqual(Microsoft.UI.Colors.Red, ((SolidColorBrush)target.Background).Color);

			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = true;

			var exception = Assert.ThrowsExactly<COMException>(() => root.RequestedTheme = otherTheme);

			Assert.AreEqual(unchecked((int)0x800F1000), exception.HResult);
			Assert.IsTrue(exception.Message.Contains(key), $"Expected message to reference the missing key, got: {exception.Message}");
			Assert.AreEqual(Microsoft.UI.Colors.Red, ((SolidColorBrush)target.Background).Color);
		}
		finally
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = originalFlag;
			WindowHelper.WindowContent = null;
			if (appLevelKey)
			{
				Application.Current.Resources.Remove(key);
			}
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_HighContrast_Key_Only_In_Global_Theme_FlagOn_DoesNotThrow()
	{
		// The Fluent TextBox dictionaries define TextControlBackground for Light/Default but not HighContrast,
		// in WinUI too. WinUI's RefreshValue lookup (LookupScope::All) falls back to the global theme
		// resources, where generic.xaml has the HighContrast entry.
		var originalFlag = FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource;
		var originalHighContrast = Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride;
		try
		{
			var sut = new TextBox();
			await UITestHelper.Load(sut, x => x.IsLoaded);

			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = true;
			Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride = true;
			await WindowHelper.WaitForIdle();

			Assert.IsNotNull(sut.Background);
		}
		finally
		{
			Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride = originalHighContrast;
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = originalFlag;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_ThemeResource_Missing_For_New_Theme_FlagOff_DoesNotThrow()
	{
		var originalFlag = FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource;
		try
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = false;

			var (root, _, otherTheme) = CreateSingleThemeResource("ThemeMissProbe_FlagOff");
			await UITestHelper.Load(root, x => x.IsLoaded);

			root.RequestedTheme = otherTheme;
		}
		finally
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = originalFlag;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow("<Border Background=\"{StaticResource MissingKey}\" />", DisplayName = "StaticResource brush")]
	[DataRow("<Border Background=\"{ThemeResource MissingKey}\" />", DisplayName = "ThemeResource brush")]
	[DataRow("<Button Style=\"{StaticResource MissingKey}\" />", DisplayName = "StaticResource style")]
	[DataRow("<Border><Border.Background><LinearGradientBrush><GradientStop Color=\"{StaticResource MissingKey}\" /></LinearGradientBrush></Border.Background></Border>", DisplayName = "Nested in a brush")]
	[DataRow("<Border><Border.Resources><Style x:Key=\"S\" TargetType=\"Border\"><Setter Property=\"Background\" Value=\"{ThemeResource MissingKey}\" /></Style></Border.Resources><Border Style=\"{StaticResource S}\" /></Border>", DisplayName = "Style setter")]
	[DataRow("<ContentControl Content=\"x\"><ContentControl.ContentTemplate><DataTemplate><Border Background=\"{StaticResource MissingKey}\" /></DataTemplate></ContentControl.ContentTemplate></ContentControl>", DisplayName = "DataTemplate")]
	public async Task When_Resource_Missing_FlagOn_Load_Reports_XamlParseException(string content)
	{
		// WinUI throws for all of these while parsing (verified on WinAppSDK 2.7.0).
		var reported = await LoadAndCollectUnhandledAsync(content);

		Assert.AreEqual(1, reported.Count, $"Reported: {string.Join(" | ", reported)}");
		Assert.IsInstanceOfType<XamlParseException>(reported[0]);
		StringAssert.Contains(reported[0].Message, "MissingKey");
		Assert.AreEqual(unchecked((int)0x802B000A), reported[0].HResult);
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow("<Border><Border.Resources><SolidColorBrush x:Key=\"HostKey\" Color=\"Red\" /></Border.Resources><Border><Border Background=\"{StaticResource HostKey}\" /></Border></Border>", DisplayName = "Key defined by an ancestor")]
	[DataRow("<Border><Border.Resources><Style x:Key=\"Unused\" TargetType=\"Border\"><Setter Property=\"Background\" Value=\"{StaticResource MissingKey}\" /></Style></Border.Resources></Border>", DisplayName = "Unused style")]
	[DataRow("<Button Content=\"x\" Background=\"{ThemeResource ButtonBackground}\" />", DisplayName = "Existing theme key")]
	public async Task When_Resource_Not_Missing_FlagOn_Load_Reports_Nothing(string content)
	{
		var reported = await LoadAndCollectUnhandledAsync(content);

		Assert.AreEqual(0, reported.Count, $"Reported: {string.Join(" | ", reported)}");
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow(typeof(UnresolvedConverter_Binding))]
	[DataRow(typeof(UnresolvedConverter_Bind))]
	public void When_Converter_Missing_FlagOn_Throws(Type controlType)
	{
		var originalFlag = FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource;
		try
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = true;

			var exception = Assert.ThrowsExactly<TargetInvocationException>(() => Activator.CreateInstance(controlType)).InnerException;

			Assert.IsInstanceOfType<XamlParseException>(exception);
			StringAssert.Contains(exception.Message, "MissingConverter_ShouldThrow");
			Assert.AreEqual(unchecked((int)0x802B000A), exception.HResult);
		}
		finally
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = originalFlag;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow(typeof(UnresolvedConverter_Binding))]
	[DataRow(typeof(UnresolvedConverter_Bind))]
	public void When_Converter_Missing_FlagOff_DoesNotThrow(Type controlType)
	{
		var originalFlag = FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource;
		try
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = false;

			Assert.IsNotNull(Activator.CreateInstance(controlType));
		}
		finally
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = originalFlag;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public void When_Converter_Missing_XamlReader_FlagOn_Throws()
	{
		var originalFlag = FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource;
		try
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = true;

			var exception = Assert.ThrowsExactly<XamlParseException>(() => XamlReader.Load(
				"<ContentControl xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Content=\"{Binding Tag, Converter={StaticResource MissingConverter_ShouldThrow}}\" />"));

			StringAssert.Contains(exception.ToString(), "MissingConverter_ShouldThrow");
		}
		finally
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = originalFlag;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Resources_Missing_FlagOn_Load_Reports_All_Once()
	{
		var reported = await LoadAndCollectUnhandledAsync("<Border Background=\"{StaticResource MissingKey1}\" BorderBrush=\"{StaticResource MissingKey2}\" />");

		Assert.AreEqual(1, reported.Count, $"Reported: {string.Join(" | ", reported)}");
		StringAssert.Contains(reported[0].Message, "MissingKey1");
		StringAssert.Contains(reported[0].Message, "MissingKey2");
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Resource_Missing_FlagOn_Unhandled_Throws_Once()
	{
		var originalFlag = FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource;
		var reportedCount = 0;

		void Handler(object sender, MuxUnhandledExceptionEventArgs e) => reportedCount++;

		Application.Current.UnhandledException += Handler;
		try
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = true;

			var sut = (Border)XamlReader.Load("""
				<Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
						Width="50" Height="50" Background="{StaticResource MissingKey}" />
				""");
			var loadedCount = 0;
			sut.Loaded += (_, _) => loadedCount++;

			WindowHelper.WindowContent = sut;

			var exception = Assert.ThrowsExactly<XamlParseException>(() => sut.UpdateLayout());
			StringAssert.Contains(exception.Message, "MissingKey");

			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, reportedCount);
			Assert.AreEqual(1, loadedCount);
		}
		finally
		{
			Application.Current.UnhandledException -= Handler;
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = originalFlag;
			WindowHelper.WindowContent = null;
		}
	}

	/// <summary>
	/// Loads the content with the flag on and returns what reached <see cref="Application.UnhandledException"/>.
	/// </summary>
	private static async Task<List<Exception>> LoadAndCollectUnhandledAsync(string content)
	{
		var originalFlag = FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource;
		var reported = new List<Exception>();

		void Handler(object sender, MuxUnhandledExceptionEventArgs e)
		{
			reported.Add(e.Exception);
			e.Handled = true;
		}

		Application.Current.UnhandledException += Handler;
		try
		{
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = true;

			var root = (Grid)XamlReader.Load($"""
				<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
					  Width="50" Height="50">{content}</Grid>
				""");

			await UITestHelper.Load(root, x => x.IsLoaded);
			await WindowHelper.WaitForIdle();

			return reported;
		}
		finally
		{
			Application.Current.UnhandledException -= Handler;
			FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = originalFlag;
			WindowHelper.WindowContent = null;
		}
	}

	/// <summary>
	/// Defines <paramref name="key"/> only in the theme dictionary of the app's current theme, so it resolves
	/// initially and is missing once the root switches to the returned other theme.
	/// </summary>
	private static (Grid Root, Border Target, ElementTheme OtherTheme) CreateSingleThemeResource(string key)
	{
		var isAppLight = Application.Current.RequestedTheme == ApplicationTheme.Light;
		var (current, other) = isAppLight ? ("Light", "Dark") : ("Dark", "Light");

		var root = (Grid)XamlReader.Load($$"""
			<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
				  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
				  RequestedTheme="{{current}}">
				<Grid.Resources>
					<ResourceDictionary>
						<ResourceDictionary.ThemeDictionaries>
							<ResourceDictionary x:Key="{{current}}"><SolidColorBrush x:Key="{{key}}" Color="Red" /></ResourceDictionary>
							<ResourceDictionary x:Key="{{other}}"><SolidColorBrush x:Key="Unrelated" Color="Blue" /></ResourceDictionary>
						</ResourceDictionary.ThemeDictionaries>
					</ResourceDictionary>
				</Grid.Resources>
				<Border x:Name="Target" Width="50" Height="50" Background="{ThemeResource {{key}}}" />
			</Grid>
			""");

		return (root, (Border)root.FindName("Target"), isAppLight ? ElementTheme.Dark : ElementTheme.Light);
	}
}
#endif
