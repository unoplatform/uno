// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// corep.h, xpcore.cpp

#nullable enable

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Uno.UI;
using Uno.UI.Dispatching;
using Windows.UI.ViewManagement;

namespace Uno.UI.Xaml.Core
{
	internal partial class CoreServices
	{
		/// <summary>
		/// Whether the singleton has been created — guards ambient-theme reads from
		/// contexts where core UI services may not exist yet (early resource loads, unit tests).
		/// </summary>
		internal static bool HasInstance => _instance.IsValueCreated;

		private static Lazy<CoreServices> _instance = new Lazy<CoreServices>(() => new CoreServices());

		private VisualTree? _mainVisualTree;
		private double _fontScale = 1.0;
		private double _lastEffectiveFontScale;


		private static int _isAdditionalFrameRequested;

		public EventManager EventManager { get; private set; }

		public CoreServices()
		{
			ContentRootCoordinator = new ContentRootCoordinator(this);
			_lastEffectiveFontScale = FontScale;
			EventManager = EventManager.Create();
		}

		private static XamlRoot? GetXamlRoot()
		{
			if (CoreServices.Instance.ContentRootCoordinator.ContentRoots.Count > 0)
			{
				return CoreServices.Instance.ContentRootCoordinator.ContentRoots[0].XamlRoot;
			}

			if (CoreServices.Instance.MainVisualTree is { } mainVisualTree)
			{
				return mainVisualTree.XamlRoot;
			}

			return null;
		}

		internal static void RequestAdditionalFrame()
		{
			if (HasRootWithBounds() &&
				Interlocked.CompareExchange(ref _isAdditionalFrameRequested, 1, 0) == 0)
			{
				// This lambda is intentionally static. It shouldn't capture anything to avoid allocations.
				NativeDispatcher.Main.Enqueue(static () => OnTick(), NativeDispatcherPriority.Normal);
			}
		}

		// Any root, not only the first: a minimized main window must not stop the others' layout and frame ticks.
		internal static bool HasRootWithBounds()
		{
			var contentRoots = CoreServices.Instance.ContentRootCoordinator.ContentRoots;
			if (contentRoots.Count == 0)
			{
				return GetXamlRoot() is { } xamlRoot && HasBounds(xamlRoot);
			}

			foreach (var contentRoot in contentRoots)
			{
				if (contentRoot.XamlRoot is { } xamlRoot && HasBounds(xamlRoot))
				{
					return true;
				}
			}

			return false;
		}

		private static bool HasBounds(XamlRoot xamlRoot) => xamlRoot.Bounds is { Width: not 0, Height: not 0 };

		private static void OnTick()
		{
			_isAdditionalFrameRequested = 0;

#if __SKIA__
			// Feeds the layout slice of the UNO_LOG_FRAME_PHASES itemization (see CompositionTarget.Rendering.skia.cs).
			var phaseTicksT0 = Microsoft.UI.Xaml.Media.CompositionTarget.IsFramePhaseLoggingEnabled
				? global::System.Diagnostics.Stopwatch.GetTimestamp()
				: 0L;
			try
			{
				UpdateLayoutForAllRoots();
			}
			finally
			{
				if (phaseTicksT0 != 0)
				{
					Microsoft.UI.Xaml.Media.CompositionTarget.PhaseAddLayout(global::System.Diagnostics.Stopwatch.GetTimestamp() - phaseTicksT0);
				}
			}
#else
			UpdateLayoutForAllRoots();
#endif
		}

		private static void UpdateLayoutForAllRoots()
		{
			// MUX Reference: xcpcore.cpp:6422-6426 — the layout pass is a synchronous callout to app code,
			// and applying templates makes a great many elements enter the tree, each of which resolves its
			// theme references. WinUI caches those lookups for the duration of the pass (its scenario 2,
			// "spares ~69k ResourceDictionary lookups"). ResourceDictionary already evicts affected entries
			// when a dictionary is mutated (ResourceDictionary.Set/Remove call ThemeWalkResourceCache.RemoveCacheEntry,
			// as MUX CResourceDictionary::AddKey/RemoveKey do),
			// which is what makes caching safe across the callout.
			using var themeResourceCacheSession = Instance.ThemeWalkResourceCache.BeginCachingThemeResources();

			// NOTE: The below code should really be replaced with just this:
			// ----------------------------
			//if (GetXamlRoot()?.VisualTree?.RootElement is { } root)
			//{
			//	root.UpdateLayout();
			//
			//	if (CoreServices.Instance.EventManager.ShouldRaiseLoadedEvent)
			//	{
			//		CoreServices.Instance.EventManager.RaiseLoadedEvent();
			//		root.UpdateLayout();
			//	}
			//}
			// -----------------------------
			// However, as we don't yet have XamlIslandRootCollection, we will need to enumerate the windows through ApplicationHelper.Windows.

			PendingImageReleases.OnLayoutPassStarting();

			// Before layout and before the record: what the frame's motion writes is then an ordinary pre-frame
			// invalidation, and the layout it dirties is cleaned by this same tick instead of the next one.
			CompositionTarget.RaiseFrameTick();

			UpdateLayoutAndRaiseLoaded();

			// As in WinUI, Rendering sees this tick's layout, and what its handlers change is laid out again
			// before the record.
			if (CompositionTarget.RaiseRendering())
			{
				UpdateLayoutAndRaiseLoaded();
			}

			// xcpcore.cpp: the phased work (BuildTreeService) runs once per tick, after Rendering, and what it changes is
			// laid out by this same tick.
			if (DirectUI.DXamlCore.Current.GetBuildTreeService() is { HasWork: true } buildTreeService)
			{
				buildTreeService.PerformWork();
				UpdateLayoutAndRaiseLoaded();
			}

			// xcpcore.cpp: realizes the layout transitions registered by this frame's layout, before the record, and advances the layout counter.
			Microsoft.UI.Xaml.Media.Animation.Transition.OnFrameLayoutCompleted();

			// Loaded has been raised for what this pass brought back into the tree: release the undisplayed images now due.
			PendingImageReleases.OnLayoutPassCompleted();

#if __SKIA__
			foreach (var window in ApplicationHelper.WindowsInternal)
			{
				if (window.RootElement?.XamlRoot is { } xamlRoot && HasBounds(xamlRoot))
				{
					(xamlRoot.Content?.Visual.CompositionTarget as CompositionTarget)?.OnRenderFrameOpportunity();
				}
			}
#endif
		}

		private static void UpdateLayoutAndRaiseLoaded()
		{
			// This happens for Islands.
			if (GetXamlRoot() is { HostWindow: null, VisualTree.RootElement: { } xamlIsland })
			{
				xamlIsland.UpdateLayout();

				if (CoreServices.Instance.EventManager.ShouldRaiseLoadedEvent)
				{
					CoreServices.Instance.EventManager.RaiseLoadedEvent();
					xamlIsland.UpdateLayout();
				}
			}

			// Indexed: a Loaded or layout handler can open or close a window while this runs.
			var windows = ApplicationHelper.WindowsInternal;
			for (var i = 0; i < windows.Count; i++)
			{
				var window = windows[i];

				// A window without bounds (minimized) would only be laid out at 0x0.
				if (window.RootElement is not { } root || (root.XamlRoot is { } xamlRoot && !HasBounds(xamlRoot)))
				{
					continue;
				}

				root.UpdateLayout();

				if (CoreServices.Instance.EventManager.ShouldRaiseLoadedEvent)
				{
					CoreServices.Instance.EventManager.RaiseLoadedEvent();
					root.UpdateLayout();
				}
			}
		}

		// TODO Uno: This will not be a singleton when multi-window setups are supported.
		public static CoreServices Instance => _instance.Value;

		private FrameworkTheming? _theming;

		/// <summary>
		/// The app/system theme state machine. Analog of CCoreServices::m_spTheming (corep.h:2205-2206),
		/// created with a SystemThemingInterop and a callback to CCoreServices::NotifyThemeChange
		/// (xcpcore.cpp:1202-1205); accessor analog: CCoreServices::GetFrameworkTheming (corep.h:1414-1417).
		/// </summary>
		internal FrameworkTheming Theming => _theming ??= new FrameworkTheming(new SystemThemingInterop(), NotifyThemeChange);

		/// <summary>
		/// Per-walk theme resource lookup cache. Analog of CCoreServices::m_themeWalkResourceCache
		/// (activated around theme walks via BeginCachingThemeResources, xcpcore.cpp:8015).
		/// </summary>
		internal Microsoft.UI.Xaml.ThemeWalkResourceCache ThemeWalkResourceCache { get; } = new();

		/// <summary>
		/// Provides the content root coordinator.
		/// </summary>
		public ContentRootCoordinator ContentRootCoordinator { get; }

		/// <summary>
		/// Initialization type.
		/// </summary>
		public InitializationType InitializationType { get; internal set; } =
			InitializationType.IslandsOnly;

		public RootVisual? MainRootVisual => _mainVisualTree?.RootVisual;

		public PopupRoot? MainPopupRoot => _mainVisualTree?.PopupRoot;

		public Canvas? MainFocusVisualRoot => _mainVisualTree?.FocusVisualRoot;

		public FullWindowMediaRoot? MainFullWindowMediaRoot => _mainVisualTree?.FullWindowMediaRoot;

		public VisualTree? MainVisualTree => _mainVisualTree;

		public UIElement? VisualRoot => _mainVisualTree?.PublicRootVisual;

		internal void InitCoreWindowContentRoot()
		{
			if (_mainVisualTree is not null)
			{
				return;
			}

			var contentRoot = ContentRootCoordinator.CreateContentRoot(ContentRootType.CoreWindow, ThemingHelper.FromArgb(Theming.GetRootVisualBackground()), null);
			_mainVisualTree = contentRoot.VisualTree;

			//TODO Uno: Add input services
			//m_inputServices.attach(new CInputServices(this));

			//// While the tree is loading, delay async processing (such as downloads and drawing)
			//// until we're ready to raise the Loaded event and render the first frame.
			//if (m_pBrowserHost)
			//{
			//	m_isMainTreeLoading = TRUE;
			//}
		}

		internal bool IsXamlVisible()
		{
			// TODO Uno: This is currently highly simplified, adjust when all islands are rooted under main tree.
			return ContentRootCoordinator.Unsafe_IslandsIncompatible_CoreWindowContentRoot?.CompositionContent.IsSiteVisible ?? false;
		}

		[NotImplemented]
		internal void UIARaiseFocusChangedEventOnUIAWindow(DependencyObject sender)
		{
		}

		internal void RaisePendingLoadedRequests()
		{
			EventManager.RequestRaiseLoadedEventOnNextTick();
		}

		/// <summary>
		/// Gets the current text scale factor, with FeatureConfiguration overrides applied.
		/// </summary>
		// MUX Reference xcpcore.cpp, tag winui3/release/1.8.1
		internal double FontScale => TextScaleHelper.GetEffectiveFontScale(_fontScale);

		/// <summary>
		/// Updates the global font scale factor from the OS setting.
		/// If changed, fires UISettings.TextScaleFactorChanged and invalidates text elements.
		/// </summary>
		// MUX Reference xcpcore.cpp, tag winui3/release/1.8.1, line 11076
		internal void UpdateFontScale(double newScale)
		{
			_fontScale = newScale;
			var effectiveNew = FontScale;

			if (_lastEffectiveFontScale != effectiveNew)
			{
				_lastEffectiveFontScale = effectiveNew;
				UISettings.OnTextScaleFactorChanged();
				RecursiveInvalidateTextScale();
			}
		}

		/// <summary>
		/// Walks all visual trees and invalidates measure on text-rendering elements.
		/// </summary>
		// MUX Reference uielement.cpp, tag winui3/release/1.8.1, line 3498
		private void RecursiveInvalidateTextScale()
		{
			foreach (var window in ApplicationHelper.WindowsInternal)
			{
				if (window.RootElement is { } root)
				{
					InvalidateTextScaleRecursive(root);
				}
			}
		}

		private static void InvalidateTextScaleRecursive(UIElement element)
		{
			if (element is TextBlock or RichTextBlock)
			{
				element.InvalidateMeasure();
			}
#if __SKIA__
			// ContentPresenter only needs Uno-level measure invalidation on Skia/WASM where
			// GetScaledFontSize() is called during the Uno measure pass. On iOS/Android, native
			// font APIs already handle text scaling, and invalidating ContentPresenter there
			// causes spurious layout passes that can break the TextBox auto-grow mechanism.
			else if (element is ContentPresenter)
			{
				element.InvalidateMeasure();
			}
#endif

#if __SKIA__
			// Invalidate cached font info on Inlines
			if (element is TextBlock textBlock)
			{
				foreach (var inline in textBlock.Inlines)
				{
					foreach (var descendant in InlineExtensions.Enumerate(inline))
					{
						descendant.InvalidateTextScaleFontInfo();
					}
				}
			}
#endif

			var count = VisualTreeHelper.GetChildrenCount(element);
			for (var i = 0; i < count; i++)
			{
				if (VisualTreeHelper.GetChild(element, i) is UIElement child)
				{
					InvalidateTextScaleRecursive(child);
				}
			}
		}
	}
}
