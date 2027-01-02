// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// DXamlCore.h, DXamlCore.cpp

#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.Helpers.WinUI;
using Uno.UI.Xaml.Controls;
using Uno.UI.Xaml.Core;
using Uno.UI.Xaml.Core.Scaling;
using Windows.Devices.Input;
using Uno;
using Windows.Foundation;
using static Microsoft.UI.Xaml.Controls._Tracing;

namespace DirectUI
{
	internal class DXamlCore
	{
		private static readonly Lazy<DXamlCore> _current = new Lazy<DXamlCore>(() => new DXamlCore());

		private Dictionary<string, List<WeakReference<RadioButton>>>? _radioButtonGroupsByName;

		private KeyboardCapabilities? _keyboardCapabilities;
		private BuildTreeService? _buildTreeService;
		private BudgetManager? _budgetManager;

		// UNO: This should **NOT** create the singleton!
		//		_but_ if we do return a 'null' the 'OnApplyTemplate' of the `CalendarView` will fail.
		//		As for now our implementation of the 'DXamlCore' is pretty light and stored as a basic singleton,
		//		we accept to create it even with the "NoCreate" overload.
		public static DXamlCore Current => _current.Value;

		public static DXamlCore GetCurrentNoCreate() => Current;

		public Uno.UI.Xaml.Core.CoreServices GetHandle() => Uno.UI.Xaml.Core.CoreServices.Instance;

		public Rect DipsToPhysicalPixels(float scale, Rect dipRect)
		{
			var physicalRect = dipRect;
			physicalRect.X = dipRect.X * scale;
			physicalRect.Y = dipRect.Y * scale;
			physicalRect.Width = dipRect.Width * scale;
			physicalRect.Height = dipRect.Height * scale;
			return physicalRect;
		}

		public Microsoft.UI.Xaml.Window? GetAssociatedWindow(Microsoft.UI.Xaml.UIElement element)
		{
			if (element == null)
			{
				throw new ArgumentNullException(nameof(element));
			}

			return element.XamlRoot?.HostWindow;
		}

		public string GetLocalizedResourceString(string key)
			=> ResourceAccessor.GetLocalizedStringResource(key);

		public BuildTreeService GetBuildTreeService()
			=> _buildTreeService ??= new BuildTreeService();

		public BudgetManager GetBudgetManager()
			=> _budgetManager ??= new BudgetManager();

		public ElementSoundPlayerService GetElementSoundPlayerServiceNoRef()
			=> ElementSoundPlayerService.Instance;

		internal Dictionary<string, List<WeakReference<RadioButton>>>? GetRadioButtonGroupsByName(bool ensure)
		{
			if (_radioButtonGroupsByName == null && ensure)
			{
				_radioButtonGroupsByName = new Dictionary<string, List<WeakReference<RadioButton>>>();
			}

			return _radioButtonGroupsByName;
		}

		internal void OnCompositionContentStateChangedForUWP()
		{
			var contentRootCoordinator = Uno.UI.Xaml.Core.CoreServices.Instance.ContentRootCoordinator;
			var root = contentRootCoordinator.Unsafe_IslandsIncompatible_CoreWindowContentRoot;
			if (root is null)
			{
				// The CoreWindow is not initialized, ignore the content state change.
				return;
			}

			var rootScale = RootScale.GetRootScaleForContentRoot(root);
			if (rootScale is null) // Check that we still have an active tree
			{
				return;
			}
			rootScale.UpdateSystemScale();

			// TODO Uno: Adjusting for visibility changes on CoreWindow is not supported yet.
			root?.AddPendingXamlRootChangedEvent(default);
			root?.RaisePendingXamlRootChangedEventIfNeeded(false);

			// TODO Uno: Not needed now.
			// OnUWPWindowSizeChanged();
		}

		// MUX Reference DXamlCore.cpp, tag winui3/release/2.7.2, lines 4641-4689
		// ContentBounds are visible bounds or XamlIslandRoot bounds if Xaml is hosted in island mode
		internal Rect GetVisibleContentBoundsForElement(DependencyObject? dependencyObject)
			=> GetVisibleContentBoundsForElement(ignoreIHM: false, inDesktopCoordinates: false, dependencyObject);

		internal Rect GetVisibleContentBoundsForElement(bool ignoreIHM, bool inDesktopCoordinates, DependencyObject? dependencyObject)
		{
			if (TryGetXamlIslandBoundsForElement(dependencyObject, out var bounds))
			{
				return bounds;
			}

			// TODO Uno: ignoreIHM and inDesktopCoordinates (UWPWindowImpl::GetVisibleBounds) are not supported for the CoreWindow root.
			if (VisualTree.GetForElement(dependencyObject) is { } visualTree)
			{
				return visualTree.VisibleBounds;
			}

			MUX_ASSERT(false); // HasBounds should always be called before retrieving bounds
			return default;
		}

		// Returns the XamlIslandRoot bounds if Xaml is in XamlIslandRoot host mode. Some elements such as connected animations
		// will always have a non-XamlIslandRoot root and will never have XamlIslandRoot bounds.
		private static bool TryGetXamlIslandBoundsForElement(DependencyObject? dependencyObject, out Rect value)
		{
			var xamlIslandRoot = VisualTree.GetXamlIslandRootForElement(dependencyObject);
			if (xamlIslandRoot is not null)
			{
				var size = xamlIslandRoot.GetSize();
				value = new Rect(0, 0, size.Width, size.Height);

				return true;
			}

			value = default;
			return false;
		}

		internal static bool IsWinRTDndOperationInProgress() => false; // TODO Uno: Not implemented for now

		internal Rect GetContentBoundsForElement(Microsoft.UI.Xaml.UIElement? element)
		{
			// Returns the window/content bounds in which the element resides.
			// The UIElement.XamlRoot getter would create a XamlRoot for a detached element;
			// a detached element has no content bounds to report, so ask for the existing one only.
			var xamlRoot = element is null
				? null
				: Microsoft.UI.Xaml.XamlRoot.GetForElement(element, createIfNotExist: false);
			if (xamlRoot is not null)
			{
				return new Rect(0, 0, xamlRoot.Size.Width, xamlRoot.Size.Height);
			}

			return Rect.Empty;
		}

		internal Rect GetContentLayoutBoundsForElement(Microsoft.UI.Xaml.UIElement? element)
		{
			// TODO Uno: WinUI returns the layout bounds here (window bounds shrunk by the input
			// host / status bar via GetLayoutBounds), which is what makes AppBar decide to open up
			// instead of down when the IME or a status bar covers the bottom edge. Uno has no
			// equivalent visible-bounds source yet, so this reports the full content bounds.
			return GetContentBoundsForElement(element);
		}

		internal bool IsKeyboardPresent
		{
			get
			{
				_keyboardCapabilities ??= new KeyboardCapabilities();
				return _keyboardCapabilities.KeyboardPresent != 0;
			}
		}

		internal bool BackButtonSupported =>
			OperatingSystem.IsAndroid() ||
			OperatingSystem.IsBrowser() ||
			WinRTFeatureConfiguration.DebugOptions.ForceEnableBackButtonIntegration;
	}
}
