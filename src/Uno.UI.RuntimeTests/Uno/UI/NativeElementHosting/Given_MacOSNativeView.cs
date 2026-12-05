#if __SKIA__
#nullable enable
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Extensions;
using Uno.UI.NativeElementHosting;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Uno_UI_NativeElementHosting;

[TestClass]
[RunsOnUIThread]
public class Given_MacOSNativeView
{
	private const string LibObjC = "/usr/lib/libobjc.A.dylib";

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	public void When_Handle_Is_Zero_Then_Throws()
		=> Assert.ThrowsExactly<ArgumentException>(() => new MacOSNativeView(IntPtr.Zero));

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public void When_Handle_Is_Not_A_View_Then_Throws()
	{
		var obj = objc_msgSend(objc_msgSend(objc_getClass("NSObject"), sel_registerName("alloc")), sel_registerName("init"));

		try
		{
			Assert.ThrowsExactly<ArgumentException>(() => new MacOSNativeView(obj));
		}
		finally
		{
			Release(obj);
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Created_Off_The_UI_Thread_Then_Throws()
	{
		var view = CreateNSView();

		try
		{
			await Task.Run(() => Assert.ThrowsExactly<InvalidOperationException>(() => new MacOSNativeView(view)));
			Assert.AreEqual(0, GetSuperview(view));
		}
		finally
		{
			Release(view);
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Hosted_Then_Detach_And_Reattach()
	{
		var view = CreateNSView();
		using var wrapper = new MacOSNativeView(view);
		// the wrapper now owns the view: drop the reference taken by `alloc`
		Release(view);

		var host = new ContentControl { Width = 200, Height = 100, Content = wrapper };
		var panel = new StackPanel();
		var window = GetNativeWindow(WindowHelper.CurrentTestWindow);

		try
		{
			WindowHelper.WindowContent = panel;
			// An empty panel never gets a size, which the default loaded check waits for.
			await WindowHelper.WaitForLoaded(panel, p => p.IsLoaded);

			for (var i = 0; i < 3; i++)
			{
				panel.Children.Add(host);
				await WindowHelper.WaitForLoaded(host);
				await WindowHelper.WaitFor(() => GetWindow(view) == window, message: $"attach #{i}");
				await WindowHelper.WaitFor(() => GetFrame(view) is { Width: 200, Height: 100 }, message: $"arrange #{i}");
				Assert.IsFalse(IsHiddenOrHasHiddenAncestor(view), $"hidden #{i}");

				panel.Children.Remove(host);
				await WindowHelper.WaitFor(() => GetWindow(view) == 0, message: $"detach #{i}");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Unconstrained_Then_Sized_By_The_View()
	{
		var view = CreateNSView();
		using var wrapper = new MacOSNativeView(view);
		Release(view);

		var host = new ContentControl { Content = wrapper };
		var vertical = new StackPanel();
		var horizontal = new StackPanel { Orientation = Orientation.Horizontal };

		try
		{
			vertical.Children.Add(host);
			WindowHelper.WindowContent = vertical;
			await WindowHelper.WaitForLoaded(host);
			Assert.AreEqual(50, host.ActualHeight);

			vertical.Children.Remove(host);
			horizontal.Children.Add(host);
			WindowHelper.WindowContent = horizontal;
			await WindowHelper.WaitForLoaded(host);
			Assert.AreEqual(100, host.ActualWidth);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Opacity_And_Visibility_Change_Then_View_Follows()
	{
		var view = CreateNSView();
		using var wrapper = new MacOSNativeView(view);
		Release(view);

		var host = new ContentControl { Width = 200, Height = 100, Content = wrapper };
		var parent = new Border { Child = host };

		try
		{
			await UITestHelper.Load(parent);
			var window = GetNativeWindow(WindowHelper.CurrentTestWindow);
			await WindowHelper.WaitFor(() => GetWindow(view) == window);

			parent.Opacity = 0.5;
			await WindowHelper.WaitFor(() => GetAlphaValue(GetSuperview(view)) == 0.5);

			bool IsShown() => GetWindow(view) == window && IsShownAt(GetSuperview(view), 100, 50);

			// Visibility reaches the native view through the frames, which detach the hosts they no longer draw.
			await UITestHelper.WaitForRender(2);
			host.Visibility = Visibility.Collapsed;
			await UITestHelper.WaitForRender(2);
			await WindowHelper.WaitFor(() => !IsShown(), message: "collapsed");

			host.Visibility = Visibility.Visible;
			await UITestHelper.WaitForRender(2);
			await WindowHelper.WaitFor(IsShown, message: "visible");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	[BackendCondition(ConditionMode.Exclude, RuntimeTestBackends.WebGpu)] // WebGPU on macOS keeps the previous native clip when a popup opens
	public async Task When_Popup_Over_View_Then_View_Is_Clipped()
	{
		var view = CreateNSView();
		using var wrapper = new MacOSNativeView(view);
		Release(view);

		var host = new ContentControl { Width = 200, Height = 100, Content = wrapper };
		var popup = new Popup { Child = new Border { Width = 50, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) } };
		var root = new Grid
		{
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Children = { host, popup },
		};

		try
		{
			await UITestHelper.Load(root);
			await WindowHelper.WaitFor(() => GetWindow(view) != 0);
			var container = GetSuperview(view);

			// The mask is updated as frames are presented.
			popup.IsOpen = true;
			await UITestHelper.WaitForRender(2);
			await WindowHelper.WaitFor(() => !IsShownAt(container, 25, 50) && IsShownAt(container, 150, 50), message: "masked under the popup");

			popup.IsOpen = false;
			await UITestHelper.WaitForRender(2);
			await WindowHelper.WaitFor(() => IsShownAt(container, 25, 50), message: "unmasked once the popup closed");
		}
		finally
		{
			popup.IsOpen = false;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23657")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	[BackendCondition(ConditionMode.Exclude, RuntimeTestBackends.WebGpu)] // WebGPU on macOS keeps the previous native clip when a popup opens
	public async Task When_Popup_With_View_Over_View_Then_Lower_View_Is_Hidden_Under_It()
	{
		// A plain NSView draws nothing, so whatever is under the upper view shows through it, as through a video's letterbox.
		var lowerView = CreateNSView();
		using var lowerWrapper = new MacOSNativeView(lowerView);
		Release(lowerView);
		var upperView = CreateNSView();
		using var upperWrapper = new MacOSNativeView(upperView);
		Release(upperView);

		var lowerHost = new ContentControl { Width = 200, Height = 100, Content = lowerWrapper };
		var upperHost = new ContentControl { Width = 100, Height = 100, Content = upperWrapper };
		var popup = new Popup
		{
			HorizontalOffset = 50,
			Child = new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.Black), Child = upperHost },
		};
		var root = new Grid
		{
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Children = { lowerHost, popup },
		};

		try
		{
			await UITestHelper.Load(root);
			await WindowHelper.WaitFor(() => GetWindow(lowerView) != 0);
			var lower = GetSuperview(lowerView);

			popup.IsOpen = true;
			await WindowHelper.WaitFor(() => GetWindow(upperView) != 0, message: "upper view attached");
			var upper = GetSuperview(upperView);
			await UITestHelper.WaitForRender(2);

			// Each point is in its own view's coordinates. In the lower view, x = 100 is under the popup, 25 and 175 beside it.
			await WindowHelper.WaitFor(
				() => IsShownAt(upper, 50, 50) && IsShownAt(lower, 25, 50) && IsShownAt(lower, 175, 50),
				message: "both views shown where nothing covers them");
			await WindowHelper.WaitFor(() => !IsShownAt(lower, 100, 50), message: "lower view hidden under the popup's view");

			popup.IsOpen = false;
			await UITestHelper.WaitForRender(2);
			await WindowHelper.WaitFor(() => IsShownAt(lower, 100, 50), message: "lower view shown again once the popup closed");
		}
		finally
		{
			popup.IsOpen = false;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23657")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_View_Over_View_Without_Xaml_Between_Then_Lower_View_Shows_Under_It()
	{
		// Picture in picture: nothing opaque lies between them, so the lower view shows wherever the upper one doesn't paint.
		var (lowerView, lowerWrapper) = CreateHostedView();
		using var lowerOwner = lowerWrapper;
		var (upperView, upperWrapper) = CreateHostedView();
		using var upperOwner = upperWrapper;

		var root = new Grid
		{
			Width = 200,
			Height = 100,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Children =
			{
				new ContentControl { Width = 200, Height = 100, Content = lowerWrapper },
				new ContentControl { Width = 100, Height = 100, HorizontalAlignment = HorizontalAlignment.Left, Content = upperWrapper },
			},
		};

		try
		{
			await UITestHelper.Load(root);
			await WindowHelper.WaitFor(() => GetWindow(lowerView) != 0 && GetWindow(upperView) != 0);
			var lower = GetSuperview(lowerView);
			var upper = GetSuperview(upperView);
			await UITestHelper.WaitForRender(2);

			await WindowHelper.WaitFor(() => IsShownAt(upper, 50, 50) && IsShownAt(lower, 150, 50), message: "both views shown");
			await UITestHelper.WaitForRender(2);
			Assert.IsTrue(IsShownAt(lower, 50, 50), "The lower view must stay shown under the upper one.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23657")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Upper_View_Is_Clipped_By_Its_Ancestor_Then_Only_Its_Visible_Part_Covers_The_Lower_One()
	{
		var (lowerView, lowerWrapper) = CreateHostedView();
		using var lowerOwner = lowerWrapper;
		var (upperView, upperWrapper) = CreateHostedView();
		using var upperOwner = upperWrapper;

		var root = new Grid
		{
			Width = 200,
			Height = 100,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Children =
			{
				new ContentControl { Width = 200, Height = 100, Content = lowerWrapper },
				// Only the top half of the upper view is inside its parent's clip, which has a background under it.
				new Grid
				{
					Width = 100,
					Height = 100,
					HorizontalAlignment = HorizontalAlignment.Left,
					Background = new SolidColorBrush(Microsoft.UI.Colors.Black),
					Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, 100, 50) },
					Children = { new ContentControl { Width = 100, Height = 100, Content = upperWrapper } },
				},
			},
		};

		try
		{
			await UITestHelper.Load(root);
			await WindowHelper.WaitFor(() => GetWindow(lowerView) != 0 && GetWindow(upperView) != 0);
			var lower = GetSuperview(lowerView);
			var upper = GetSuperview(upperView);
			await UITestHelper.WaitForRender(2);

			await WindowHelper.WaitFor(() => IsShownAt(upper, 50, 25) && !IsShownAt(lower, 50, 25), message: "the upper view's visible part covers the lower view");
			await UITestHelper.WaitForRender(2);
			Assert.IsFalse(IsShownAt(upper, 50, 75), "The upper view must not show outside its parent's clip.");
			Assert.IsTrue(IsShownAt(lower, 50, 75), "The lower view must show where the upper one is clipped away.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23657")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Upper_View_Is_Partly_Scrolled_Out_Then_It_Does_Not_Cover_The_Lower_One_There()
	{
		var (lowerView, lowerWrapper) = CreateHostedView();
		using var lowerOwner = lowerWrapper;
		var (upperView, upperWrapper) = CreateHostedView();
		using var upperOwner = upperWrapper;

		// The upper view is 200 high in a 100 high viewport right below the lower view: scrolled by 100, its top half
		// lies over the lower view, out of the viewport.
		var scrollViewer = new ScrollViewer
		{
			Height = 100,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Black),
			Content = new ContentControl { Width = 200, Height = 200, Content = upperWrapper },
		};
		var root = new StackPanel
		{
			Width = 200,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Children = { new ContentControl { Width = 200, Height = 100, Content = lowerWrapper }, scrollViewer },
		};

		try
		{
			await UITestHelper.Load(root);
			await WindowHelper.WaitFor(() => GetWindow(lowerView) != 0 && GetWindow(upperView) != 0);
			scrollViewer.ChangeView(null, 100, null, disableAnimation: true);
			await WindowHelper.WaitFor(() => scrollViewer.VerticalOffset == 100);
			var lower = GetSuperview(lowerView);
			var upper = GetSuperview(upperView);
			await UITestHelper.WaitForRender(3);

			await WindowHelper.WaitFor(() => GetFrame(upper).Y < GetFrame(lower).Y + 1 && IsShownAt(upper, 100, 150), message: "the upper view scrolled over the lower one");
			await UITestHelper.WaitForRender(2);
			Assert.IsFalse(IsShownAt(upper, 100, 50), "The upper view must not show out of its viewport.");
			Assert.IsTrue(IsShownAt(lower, 100, 50), "The lower view must show where the upper one is scrolled out.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23657")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	[BackendCondition(ConditionMode.Exclude, RuntimeTestBackends.WebGpu)] // WebGPU on macOS keeps the previous native clip when a popup opens
	public async Task When_ContentDialog_Hosts_A_View_Over_A_View_Then_The_Lower_One_Stays_Hidden()
	{
		var (lowerView, lowerWrapper) = CreateHostedView();
		using var lowerOwner = lowerWrapper;
		var (upperView, upperWrapper) = CreateHostedView();
		using var upperOwner = upperWrapper;

		var lowerHost = new ContentControl
		{
			HorizontalContentAlignment = HorizontalAlignment.Stretch,
			VerticalContentAlignment = VerticalAlignment.Stretch,
			Content = lowerWrapper,
		};
		var dialog = new ContentDialog { Content = new ContentControl { Width = 100, Height = 100, Content = upperWrapper }, CloseButtonText = "Close" };

		try
		{
			WindowHelper.WindowContent = lowerHost;
			await WindowHelper.WaitForLoaded(lowerHost);
			await WindowHelper.WaitFor(() => GetWindow(lowerView) != 0);
			var lower = GetSuperview(lowerView);

			dialog.XamlRoot = lowerHost.XamlRoot;
			_ = dialog.ShowAsync();
			await WindowHelper.WaitFor(() => GetWindow(upperView) != 0, message: "dialog's view attached");
			var upper = GetSuperview(upperView);
			await UITestHelper.WaitForRender(3);
			await WindowHelper.WaitFor(() => IsShownAt(upper, 50, 50), message: "the dialog's view shown");
			await UITestHelper.WaitForRender(2);

			// The center of the dialog's view, in the lower view's coordinates.
			var lowerFrame = GetFrame(lower);
			var upperFrame = GetFrame(upper);
			Assert.IsFalse(IsShownAt(lower, upperFrame.X - lowerFrame.X + 50, upperFrame.Y - lowerFrame.Y + 50), "The lower view must stay hidden under the dialog's view.");
			Assert.IsFalse(IsShownAt(lower, 5, 5), "The lower view must stay hidden under the dialog's smoke layer.");
		}
		finally
		{
			dialog.Hide();
			WindowHelper.WindowContent = null;
		}
	}

	private static (nint View, MacOSNativeView Wrapper) CreateHostedView()
	{
		var view = CreateNSView();
		var wrapper = new MacOSNativeView(view);
		// the wrapper now owns the view: drop the reference taken by `alloc`
		Release(view);
		return (view, wrapper);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23657")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Video_Under_WebView2_Without_Xaml_Between_Then_Each_Keeps_Its_Own_Area()
	{
		var video = new MediaPlayerElement
		{
			Width = 300,
			Height = 200,
			Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri("ms-appx:///Assets/Videos/Getting_Started_with_Uno_Platform_for_Figma.mp4")),
		};
		var webView = new WebView2 { Width = 150, Height = 100, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		var root = new Grid
		{
			Width = 300,
			Height = 200,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Children = { video, webView },
		};

		try
		{
			await UITestHelper.Load(root);
			nint videoView = 0;
			nint webViewView = 0;
			await WindowHelper.WaitFor(() => (videoView = GetNativeContainer(video)) != 0 && (webViewView = GetNativeContainer(webView)) != 0, message: "both native views created");
			await WindowHelper.WaitFor(() => GetWindow(videoView) != 0 && GetWindow(webViewView) != 0, message: "both native views attached");
			await UITestHelper.WaitForRender(3);

			await WindowHelper.WaitFor(() => IsShownAt(webViewView, 75, 50) && IsShownAt(videoView, 225, 150), message: "both views shown");
			Assert.IsTrue(IsShownAt(videoView, 75, 50), "Nothing lies between them, so the video stays shown under the web view.");
			Assert.IsFalse(IsShownAt(webViewView, 225, 150), "The web view's area must stay its own.");
		}
		finally
		{
			video.MediaPlayer?.Pause();
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23657")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Two_Videos_Side_By_Side_Under_Xaml_Then_Each_Is_Cut_Only_Where_It_Is_Covered()
	{
		MediaPlayerElement CreateVideo() => new()
		{
			Width = 150,
			Height = 100,
			Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri("ms-appx:///Assets/Videos/Getting_Started_with_Uno_Platform_for_Figma.mp4")),
		};

		var left = CreateVideo();
		var right = CreateVideo();
		var root = new Grid
		{
			Width = 300,
			Height = 100,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Children =
			{
				new StackPanel { Orientation = Orientation.Horizontal, Children = { left, right } },
				// From 125 to 175: over both videos.
				new Border { Width = 50, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) },
			},
		};

		try
		{
			await UITestHelper.Load(root);
			nint leftView = 0;
			nint rightView = 0;
			await WindowHelper.WaitFor(() => (leftView = GetNativeContainer(left)) != 0 && (rightView = GetNativeContainer(right)) != 0, message: "both native views created");
			await WindowHelper.WaitFor(() => GetWindow(leftView) != 0 && GetWindow(rightView) != 0, message: "both native views attached");
			await UITestHelper.WaitForRender(3);

			await WindowHelper.WaitFor(() => IsShownAt(leftView, 50, 50) && IsShownAt(rightView, 100, 50), message: "both views shown");
			Assert.IsFalse(IsShownAt(leftView, 140, 50), "The left video must be hidden under the border.");
			Assert.IsFalse(IsShownAt(rightView, 10, 50), "The right video must be hidden under the border.");
		}
		finally
		{
			left.MediaPlayer?.Pause();
			right.MediaPlayer?.Pause();
			WindowHelper.WindowContent = null;
		}
	}

	// The NSView a control hosts, whatever kind of native element it is (MacOSNativeElement is internal to the macOS runtime).
	private static nint GetNativeContainer(FrameworkElement element)
	{
		if (element.FindFirstDescendant<ContentPresenter>(p => p.IsNativeHost)?.Content is not { } content)
		{
			return 0;
		}

		var handle = content.GetType().GetProperty("NativeHandle", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(content);
		return handle is nint value ? value : 0;
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23657")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	[BackendCondition(ConditionMode.Exclude, RuntimeTestBackends.WebGpu)] // WebGPU on macOS keeps the previous native clip when a popup opens
	[DataRow(true, DisplayName = "XAML between")]
	[DataRow(false, DisplayName = "Nothing between")]
	public async Task When_View_Over_Red_View_Then_The_Composited_Pixels_Follow_The_Xaml_Between(bool xamlBetween)
	{
		// The lower view paints red; the upper one paints nothing, as a video's letterbox. What the window composites
		// under the upper one is red only when no XAML lies between them.
		var (lowerView, lowerWrapper) = CreateHostedView();
		using var lowerOwner = lowerWrapper;
		var (upperView, upperWrapper) = CreateHostedView();
		using var upperOwner = upperWrapper;
		SetLayerColor(lowerView, 1, 0, 0);

		var upperHost = new ContentControl { Width = 100, Height = 100, Content = upperWrapper };
		var popup = new Popup
		{
			HorizontalOffset = 50,
			Child = new Border { Background = xamlBetween ? new SolidColorBrush(Microsoft.UI.Colors.Black) : null, Child = upperHost },
		};
		var root = new Grid
		{
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Children = { new ContentControl { Width = 200, Height = 100, Content = lowerWrapper }, popup },
		};

		try
		{
			await UITestHelper.Load(root);
			await WindowHelper.WaitFor(() => GetWindow(lowerView) != 0);
			popup.IsOpen = true;
			await WindowHelper.WaitFor(() => GetWindow(upperView) != 0, message: "upper view attached");
			var lower = GetSuperview(lowerView);
			var upper = GetSuperview(upperView);
			await UITestHelper.WaitForRender(3);
			await WindowHelper.WaitFor(() => IsShownAt(upper, 50, 50), message: "the upper view shown");
			await UITestHelper.WaitForRender(2);

			// In the rendering view's coordinates: beside the popup at x = 25, under it at x = 100.
			var lowerFrame = GetFrame(lower);
			var (besideRed, _) = RenderNativeLayersAt(GetSuperview(lower), lowerFrame.X + 25, lowerFrame.Y + 50);
			Assert.IsTrue(besideRed, "Beside the upper view, the window must show the red lower view.");

			var (underRed, alpha) = RenderNativeLayersAt(GetSuperview(lower), lowerFrame.X + 100, lowerFrame.Y + 50);
			if (xamlBetween)
			{
				Assert.IsFalse(underRed, $"Under the upper view, the XAML between must hide the red lower view (alpha {alpha}).");
			}
			else
			{
				Assert.IsTrue(underRed, "Under the upper view, with nothing between, the red lower view must show through.");
			}
		}
		finally
		{
			popup.IsOpen = false;
			WindowHelper.WindowContent = null;
		}
	}

	private static void SetLayerColor(nint view, double r, double g, double b)
	{
		objc_msgSend_bool_arg(view, sel_registerName("setWantsLayer:"), true);
		var color = CGColorCreateSRGB(r, g, b, 1);
		objc_msgSend_ptr_arg(objc_msgSend(view, sel_registerName("layer")), sel_registerName("setBackgroundColor:"), color);
		CGColorRelease(color);
	}

	// Renders the rendering view's layer tree (the native views with their masks; the Metal content isn't part of it)
	// into an offscreen bitmap, and reads one pixel, in the view's top-left coordinates.
	private static (bool IsRed, byte Alpha) RenderNativeLayersAt(nint renderingView, double x, double y)
	{
		var layer = objc_msgSend(renderingView, sel_registerName("layer"));
		var bounds = GetBounds(renderingView);
		var width = (int)Math.Ceiling(bounds.Width);
		var height = (int)Math.Ceiling(bounds.Height);
		var space = CGColorSpaceCreateDeviceRGB();
		var context = CGBitmapContextCreate(0, (nuint)width, (nuint)height, 8, (nuint)(width * 4), space, 1 /* kCGImageAlphaPremultipliedLast */);
		CGColorSpaceRelease(space);
		try
		{
			if (!objc_msgSend_bool(renderingView, sel_registerName("isFlipped")))
			{
				y = height - y;
			}

			// CoreGraphics' origin is at the bottom left; the layer tree is drawn the way the window shows it.
			CGContextTranslateCTM(context, 0, height);
			CGContextScaleCTM(context, 1, -1);
			objc_msgSend_ptr_arg(layer, sel_registerName("renderInContext:"), context);

			var data = CGBitmapContextGetData(context);
			var offset = ((int)y * width + (int)x) * 4;
			var r = Marshal.ReadByte(data, offset);
			var g = Marshal.ReadByte(data, offset + 1);
			var b = Marshal.ReadByte(data, offset + 2);
			var a = Marshal.ReadByte(data, offset + 3);
			return (a > 200 && r > 200 && g < 50 && b < 50, a);
		}
		finally
		{
			CGContextRelease(context);
		}
	}

	private static CGRect GetBounds(nint view)
		=> RuntimeInformation.ProcessArchitecture == Architecture.X64
			? objc_msgSend_stret_rect(view, sel_registerName("bounds"))
			: objc_msgSend_rect(view, sel_registerName("bounds"));

	private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

	[DllImport(CoreGraphics)]
	private static extern nint CGColorCreateSRGB(double red, double green, double blue, double alpha);

	[DllImport(CoreGraphics)]
	private static extern void CGColorRelease(nint color);

	[DllImport(CoreGraphics)]
	private static extern nint CGColorSpaceCreateDeviceRGB();

	[DllImport(CoreGraphics)]
	private static extern void CGColorSpaceRelease(nint space);

	[DllImport(CoreGraphics)]
	private static extern nint CGBitmapContextCreate(nint data, nuint width, nuint height, nuint bitsPerComponent, nuint bytesPerRow, nint space, uint bitmapInfo);

	[DllImport(CoreGraphics)]
	private static extern nint CGBitmapContextGetData(nint context);

	[DllImport(CoreGraphics)]
	private static extern void CGContextTranslateCTM(nint context, double tx, double ty);

	[DllImport(CoreGraphics)]
	private static extern void CGContextScaleCTM(nint context, double sx, double sy);

	[DllImport(CoreGraphics)]
	private static extern void CGContextRelease(nint context);

	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	private static extern void objc_msgSend_ptr_arg(nint receiver, nint selector, nint arg);

	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	private static extern void objc_msgSend_bool_arg(nint receiver, nint selector, [MarshalAs(UnmanagedType.I1)] bool arg);

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23657")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	[BackendCondition(ConditionMode.Exclude, RuntimeTestBackends.WebGpu)] // WebGPU on macOS keeps the previous native clip when a popup opens
	public async Task When_ContentDialog_Video_Is_Letterboxed_Then_The_Video_Behind_Stays_Hidden_In_Its_Bars()
	{
		// The issue's page: a video in the window, and a second one in a dialog. A 16:9 video in a 4:3 box leaves empty bars above and below the picture, where XAML under it shows.
		var source = new Uri("ms-appx:///Assets/Videos/Getting_Started_with_Uno_Platform_for_Figma.mp4");
		var behind = new MediaPlayerElement
		{
			AutoPlay = true,
			Stretch = Stretch.UniformToFill,
			Source = Windows.Media.Core.MediaSource.CreateFromUri(source),
		};
		var inDialog = new MediaPlayerElement
		{
			AutoPlay = true,
			Stretch = Stretch.Uniform,
			Width = 480,
			Height = 360,
			Source = Windows.Media.Core.MediaSource.CreateFromUri(source),
		};
		var dialog = new ContentDialog { Content = inDialog, CloseButtonText = "Close" };

		try
		{
			WindowHelper.WindowContent = behind;
			await WindowHelper.WaitForLoaded(behind);
			nint behindView = 0;
			await WindowHelper.WaitFor(() => (behindView = GetNativeContainer(behind)) != 0 && GetWindow(behindView) != 0, message: "the video behind attached");

			dialog.XamlRoot = behind.XamlRoot;
			_ = dialog.ShowAsync();
			nint dialogView = 0;
			await WindowHelper.WaitFor(() => (dialogView = GetNativeContainer(inDialog)) != 0 && GetWindow(dialogView) != 0, message: "the dialog's video attached");

			await UITestHelper.WaitForRender(3);

			// A 16:9 picture in a 480x360 box leaves bars 45 high: 20 from the top is in the top bar, in each view's coordinates.
			var dialogFrame = GetFrame(dialogView);
			var behindFrame = GetFrame(behindView);
			var x = dialogFrame.Width / 2;
			const double y = 20;
			await WindowHelper.WaitFor(() => IsShownAt(dialogView, x, y), message: "the dialog's video shown");
			Assert.IsFalse(
				IsShownAt(behindView, dialogFrame.X - behindFrame.X + x, dialogFrame.Y - behindFrame.Y + y),
				"The video behind must stay hidden in the dialog video's bar.");

			// And the dialog's video is drawn, letterboxed: the picture is shorter than its box.
			nint playerLayer = 0;
			for (var i = 0; i < 150 && GetVideoRect(playerLayer = FindPlayerLayer(dialogView)) is not { Height: > 100 and < 330 }; i++)
			{
				await Task.Delay(100);
			}

			var videoRect = GetVideoRect(playerLayer);
			Assert.IsTrue(videoRect is { Y: > y, Height: > 100 and < 330 }, $"The dialog's video isn't drawn letterboxed: its picture is {videoRect} in a {dialogFrame} view, player layer 0x{playerLayer:X}.");
		}
		finally
		{
			dialog.Hide();
			inDialog.MediaPlayer?.Pause();
			behind.MediaPlayer?.Pause();
			WindowHelper.WindowContent = null;
		}
	}

	// The AVPlayerLayer the media player view hosts, wherever it sits in the view's layer tree.
	private static nint FindPlayerLayer(nint view)
	{
		var playerLayerClass = objc_getClass("AVPlayerLayer");
		var pending = new System.Collections.Generic.Stack<nint>();
		pending.Push(objc_msgSend(view, sel_registerName("layer")));
		while (pending.Count > 0)
		{
			var layer = pending.Pop();
			if (layer == 0)
			{
				continue;
			}

			if (objc_msgSend_bool_ptr(layer, sel_registerName("isKindOfClass:"), playerLayerClass))
			{
				return layer;
			}

			var sublayers = objc_msgSend(layer, sel_registerName("sublayers"));
			var count = sublayers == 0 ? 0 : objc_msgSend(sublayers, sel_registerName("count"));
			for (nint i = 0; i < count; i++)
			{
				pending.Push(objc_msgSend_index(sublayers, sel_registerName("objectAtIndex:"), i));
			}
		}

		return 0;
	}

	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	[return: MarshalAs(UnmanagedType.I1)]
	private static extern bool objc_msgSend_bool_ptr(nint receiver, nint selector, nint arg);

	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	private static extern nint objc_msgSend_index(nint receiver, nint selector, nint index);

	private static CGRect GetVideoRect(nint playerLayer)
		=> playerLayer == 0
			? default
			: RuntimeInformation.ProcessArchitecture == Architecture.X64
				? objc_msgSend_stret_rect(playerLayer, sel_registerName("videoRect"))
				: objc_msgSend_rect(playerLayer, sel_registerName("videoRect"));

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Moved_Between_Windows()
	{
		var view = CreateNSView();
		using var wrapper = new MacOSNativeView(view);
		Release(view);

		var host = new ContentControl { Width = 200, Height = 100, Content = wrapper };
		var first = new Border();
		var secondWindow = new Window();
		WindowHelper.WindowContent = first;

		try
		{
			first.Child = host;
			await WindowHelper.WaitForLoaded(host);
			var firstNativeWindow = GetNativeWindow(WindowHelper.CurrentTestWindow);
			await WindowHelper.WaitFor(() => GetWindow(view) == firstNativeWindow);

			first.Child = null;
			secondWindow.Content = new Border { Child = host };
			secondWindow.Activate();
			await WindowHelper.WaitForLoaded(host);

			var secondNativeWindow = GetNativeWindow(secondWindow);
			Assert.AreNotEqual(firstNativeWindow, secondNativeWindow);
			await WindowHelper.WaitFor(() => GetWindow(view) == secondNativeWindow);
		}
		finally
		{
			secondWindow.Close();
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Hosted_In_Two_Windows_Then_Both_Stay_Attached()
	{
		var firstView = CreateNSView();
		using var firstWrapper = new MacOSNativeView(firstView);
		Release(firstView);
		var secondView = CreateNSView();
		using var secondWrapper = new MacOSNativeView(secondView);
		Release(secondView);

		var firstHost = new ContentControl { Width = 200, Height = 100, Content = firstWrapper };
		var secondHost = new ContentControl { Width = 200, Height = 100, Content = secondWrapper };
		var secondWindow = new Window();

		try
		{
			await UITestHelper.Load(firstHost);
			var firstNativeWindow = GetNativeWindow(WindowHelper.CurrentTestWindow);
			await WindowHelper.WaitFor(() => GetWindow(firstView) == firstNativeWindow);

			// Only the second window's native z-order changes.
			secondWindow.Content = secondHost;
			secondWindow.Activate();
			await WindowHelper.WaitForLoaded(secondHost);
			var secondNativeWindow = GetNativeWindow(secondWindow);
			await WindowHelper.WaitFor(() => GetWindow(secondView) == secondNativeWindow);

			// Let both windows render a few frames.
			for (var i = 0; i < 5; i++)
			{
				await Task.Delay(50);
				await WindowHelper.WaitForIdle();
			}

			Assert.AreEqual(firstNativeWindow, GetWindow(firstView));
			Assert.AreEqual(secondNativeWindow, GetWindow(secondView));
		}
		finally
		{
			secondWindow.Close();
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Window_Closed_Then_View_Can_Be_Hosted_Elsewhere()
	{
		var view = CreateNSView();
		using var wrapper = new MacOSNativeView(view);
		Release(view);

		var host = new ContentControl { Width = 200, Height = 100, Content = wrapper };
		var secondWindow = new Window { Content = new Border { Child = host } };
		var closed = false;

		try
		{
			secondWindow.Activate();
			await WindowHelper.WaitForLoaded(host);
			var secondNativeWindow = GetNativeWindow(secondWindow);
			await WindowHelper.WaitFor(() => GetWindow(view) == secondNativeWindow);

			secondWindow.Close();
			closed = true;
			await WindowHelper.WaitFor(() => GetWindow(view) == 0);

			// A new ContentControl: one moved out of a closed window keeps that window's XamlRoot.
			host.Content = null;
			var mainHost = new ContentControl { Width = 200, Height = 100, Content = wrapper };
			await UITestHelper.Load(mainHost);
			var window = GetNativeWindow(WindowHelper.CurrentTestWindow);
			await WindowHelper.WaitFor(() => GetWindow(view) == window);
		}
		finally
		{
			if (!closed)
			{
				secondWindow.Close();
			}
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Disposed_Then_View_Is_Returned_As_Wrapped()
	{
		var view = CreateNSView();
		var wrapper = new MacOSNativeView(view);
		var host = new ContentControl { Width = 200, Height = 100, Content = wrapper };

		try
		{
			await UITestHelper.Load(host);
			await WindowHelper.WaitFor(() => GetFrame(view) is { Width: 200, Height: 100 });

			host.Content = null;
			wrapper.Dispose();

			// the app still owns the view through `alloc`
			Assert.AreEqual(0, GetSuperview(view));
			Assert.AreEqual(new CGRect(0, 0, 100, 50), GetFrame(view));
			Assert.AreEqual(0, GetAutoresizingMask(view));

			// a disposed wrapper must not reach native code again, which would crash the process
			host.Content = wrapper;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(0, GetSuperview(view));
		}
		finally
		{
			WindowHelper.WindowContent = null;
			Release(view);
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Disposed_While_Hosted_Then_View_Is_Released()
	{
		var view = CreateNSView();
		var wrapper = new MacOSNativeView(view);
		var host = new ContentControl { Width = 200, Height = 100, Content = wrapper };

		try
		{
			await UITestHelper.Load(host);
			await WindowHelper.WaitFor(() => GetWindow(view) != 0);

			wrapper.Dispose();
			Assert.AreEqual(0, GetSuperview(view));

			// layout and rendering go on around the released peer
			host.Width = 150;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(150, host.ActualWidth);
			Assert.AreEqual(0, GetSuperview(view));
		}
		finally
		{
			WindowHelper.WindowContent = null;
			Release(view);
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Disposed_Then_View_Can_Be_Wrapped_Again()
	{
		var view = CreateNSView();
		var first = new MacOSNativeView(view);
		var host = new ContentControl { Width = 200, Height = 100, Content = first };

		try
		{
			await UITestHelper.Load(host);
			var window = GetNativeWindow(WindowHelper.CurrentTestWindow);
			await WindowHelper.WaitFor(() => GetWindow(view) == window);

			host.Content = null;
			first.Dispose();
			using var second = new MacOSNativeView(view);
			host.Content = second;
			await WindowHelper.WaitFor(() => GetWindow(view) == window);

			// nothing left from the first wrapper may take the view back out
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(window, GetWindow(view));
		}
		finally
		{
			WindowHelper.WindowContent = null;
			Release(view);
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Wrapped_Twice_Then_Disposing_The_First_Leaves_The_View()
	{
		var view = CreateNSView();
		var first = new MacOSNativeView(view);
		// takes the view from the first wrapper's container
		using var second = new MacOSNativeView(view);
		var host = new ContentControl { Width = 200, Height = 100, Content = second };

		try
		{
			await UITestHelper.Load(host);
			var window = GetNativeWindow(WindowHelper.CurrentTestWindow);
			await WindowHelper.WaitFor(() => GetWindow(view) == window);

			first.Dispose();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(window, GetWindow(view));
		}
		finally
		{
			WindowHelper.WindowContent = null;
			Release(view);
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Wrapped_Twice_Then_Collecting_The_First_Leaves_The_View()
	{
		var view = CreateNSView();
		var weakFirst = CreateUnattachedWrapper(view);
		using var second = new MacOSNativeView(view);
		var host = new ContentControl { Width = 200, Height = 100, Content = second };

		try
		{
			await UITestHelper.Load(host);
			var window = GetNativeWindow(WindowHelper.CurrentTestWindow);
			await WindowHelper.WaitFor(() => GetWindow(view) == window);

			// a collected wrapper's release is queued to the main thread, so it runs after the view moved on
			await Collect(weakFirst);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(window, GetWindow(view));
		}
		finally
		{
			WindowHelper.WindowContent = null;
			Release(view);
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Unattached_Wrapper_Is_Collected_Then_View_Is_Released()
	{
		var view = CreateNSView();

		try
		{
			await Collect(CreateUnattachedWrapper(view));
			await WindowHelper.WaitFor(() => GetSuperview(view) == 0);
		}
		finally
		{
			Release(view);
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25639")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	public async Task When_Detached_Wrapper_Is_Collected_Then_View_Is_Released()
	{
		var view = CreateNSView();
		var panel = new StackPanel();

		try
		{
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(panel, p => p.IsLoaded);

			await Collect(await HostAndRemove(panel, view));
			await WindowHelper.WaitFor(() => GetSuperview(view) == 0);
		}
		finally
		{
			WindowHelper.WindowContent = null;
			Release(view);
		}
	}

	private static async Task Collect(WeakReference reference)
	{
		for (var i = 0; i < 10 && reference.IsAlive; i++)
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
			await WindowHelper.WaitForIdle();
		}

		Assert.IsFalse(reference.IsAlive);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference CreateUnattachedWrapper(nint view) => new(new MacOSNativeView(view));

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static async Task<WeakReference> HostAndRemove(Panel panel, nint view)
	{
		var host = new ContentControl { Width = 200, Height = 100, Content = new MacOSNativeView(view) };
		panel.Children.Add(host);
		await WindowHelper.WaitForLoaded(host);
		await WindowHelper.WaitFor(() => GetWindow(view) != 0);

		panel.Children.Remove(host);
		await WindowHelper.WaitFor(() => GetWindow(view) == 0);

		return new(host.Content);
	}

	private static nint CreateNSView()
	{
		var view = objc_msgSend(objc_msgSend(objc_getClass("NSView"), sel_registerName("alloc")), sel_registerName("init"));
		objc_msgSend_size(view, sel_registerName("setFrameSize:"), 100, 50);
		return view;
	}

	// MacOSWindowNative is internal to the macOS runtime, which the tests don't reference.
	private static nint GetNativeWindow(Window window)
	{
		var native = window.NativeWindow!;
		return (nint)native.GetType().GetProperty("Handle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(native)!;
	}

	private static void Release(nint obj) => objc_msgSend(obj, sel_registerName("release"));

	private static nint GetWindow(nint view) => objc_msgSend(view, sel_registerName("window"));

	private static nint GetSuperview(nint view) => objc_msgSend(view, sel_registerName("superview"));

	private static nint GetAutoresizingMask(nint view) => objc_msgSend(view, sel_registerName("autoresizingMask"));

	private static double GetAlphaValue(nint view) => objc_msgSend_double(view, sel_registerName("alphaValue"));

	private static bool IsHiddenOrHasHiddenAncestor(nint view) => objc_msgSend_bool(view, sel_registerName("isHiddenOrHasHiddenAncestor"));

	// Whether the point, in the view's coordinates, is inside the mask that keeps managed content drawn over the view visible.
	private static bool IsShownAt(nint view, double x, double y)
	{
		var mask = objc_msgSend(objc_msgSend(view, sel_registerName("layer")), sel_registerName("mask"));
		return mask == 0 || CGPathContainsPoint(objc_msgSend(mask, sel_registerName("path")), 0, new CGPoint(x, y), false);
	}

	// arm64 returns an NSRect in registers; x64 returns it through the hidden pointer `objc_msgSend_stret` takes.
	private static CGRect GetFrame(nint view)
		=> RuntimeInformation.ProcessArchitecture == Architecture.X64
			? objc_msgSend_stret_rect(view, sel_registerName("frame"))
			: objc_msgSend_rect(view, sel_registerName("frame"));

	[StructLayout(LayoutKind.Sequential)]
	private record struct CGRect(double X, double Y, double Width, double Height);

	[StructLayout(LayoutKind.Sequential)]
	private record struct CGPoint(double X, double Y);

	[DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
	[return: MarshalAs(UnmanagedType.I1)]
	private static extern bool CGPathContainsPoint(nint path, nint transform, CGPoint point, [MarshalAs(UnmanagedType.I1)] bool eoFill);

	[DllImport(LibObjC)]
	private static extern nint objc_getClass(string name);

	[DllImport(LibObjC)]
	private static extern nint sel_registerName(string name);

	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	private static extern nint objc_msgSend(nint receiver, nint selector);

	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	private static extern void objc_msgSend_size(nint receiver, nint selector, double width, double height);

	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	private static extern double objc_msgSend_double(nint receiver, nint selector);

	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	[return: MarshalAs(UnmanagedType.I1)]
	private static extern bool objc_msgSend_bool(nint receiver, nint selector);

	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	private static extern CGRect objc_msgSend_rect(nint receiver, nint selector);

	[DllImport(LibObjC, EntryPoint = "objc_msgSend_stret")]
	private static extern CGRect objc_msgSend_stret_rect(nint receiver, nint selector);
}
#endif
