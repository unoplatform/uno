#pragma warning disable 105 // Disabled until the tree is migrate to WinUI

using System;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using SampleControl.Entities;
using Microsoft.UI.Xaml.Data;
using Uno.Extensions;
using Microsoft.UI.Xaml;
using Uno.UI.Common;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.Samples.Controls;
using Windows.Storage;

#if __ANDROID__ || __APPLE_UIKIT__ || UNO_REFERENCE_API
using Microsoft.UI.Xaml.Controls;
#else
using Windows.Graphics.Imaging;
using Microsoft.Graphics.Display;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Microsoft.UI.Xaml.Controls;
#endif

#if HAS_UNO
using Uno.UI.Xaml.Core;
using WinUICoreServices = Uno.UI.Xaml.Core.CoreServices;
using Uno.UI;
using Uno;
#endif

namespace SampleControl.Presentation
{
	public partial class SampleChooserViewModel : System.ComponentModel.INotifyPropertyChanged
	{
		private bool _categoriesSelected = true;
		private bool _favoritesSelected = false;
		private bool _recentsSelected = false;
		private bool _searchSelected = false;
		private bool _isSplitVisible = true;
		private bool _categoryVisibility = true;
		private bool _sampleVisibility = false;
		private bool _recentsVisibility = false;
		private bool _favoritesVisibility = false;
		private bool _searchVisibility = false;
		private bool _contentVisibility = false;
		private bool _isFavoritedSample = false;
		private bool _isAnyContentVisible = false;
		private bool _contentAttachedToWindow;
		private bool _useFluentStyles;
		private bool _manualTestsOnly;
		private object _contentPhone = null;
		private string _searchTerm = "";

		private List<SampleChooserContent> _sampleContents;
		private List<SampleChooserContent> _favoriteSamples = new List<SampleChooserContent>();
		private SampleChooserCategory _selectedCategory;
		private IEnumerable<SampleChooserContent> _recentSamples;
		private SampleChooserContent _currentSelectedSample;
		private SampleChooserContent _previousSample;
		private SampleChooserContent _nextSample;
		private SampleChooserContent _selectedLibrarySample;
		private SampleChooserContent _selectedRecentSample;
		private SampleChooserContent _selectedFavoriteSample;
		private SampleChooserContent _selectedSearchSample;
		private List<SampleChooserContent> _filteredSamples;
#if HAS_UNO
		private XamlControlsResources _fluentResources;
#endif
		private bool _isRecordAllTests = false;

		private void RaisePropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string propertyName = "")
		{
			PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(propertyName));
		}

		//TABS

		public bool CategoriesSelected
		{
			get => _categoriesSelected;
			set
			{
				_categoriesSelected = value;
				RaisePropertyChanged();
			}
		}

		public bool FavoritesSelected
		{
			get => _favoritesSelected;
			set
			{
				_favoritesSelected = value;
				RaisePropertyChanged();
			}
		}

		public bool RecentsSelected
		{
			get => _recentsSelected;
			set
			{
				_recentsSelected = value;
				RaisePropertyChanged();
			}
		}

		public bool SearchSelected
		{
			get => _searchSelected;
			set
			{
				_searchSelected = value;
				RaisePropertyChanged();
			}
		}

		public bool IsSplitVisible
		{
			get => _isSplitVisible;
			set
			{
				_isSplitVisible = value;
				RaisePropertyChanged();
			}
		}


		//TABS

		public bool CategoryVisibility
		{
			get => _categoryVisibility;
			set
			{
				_categoryVisibility = value;
				RaisePropertyChanged();
			}
		}

		public bool ManualTestsOnly
		{
			get => _manualTestsOnly;
			set
			{
				_manualTestsOnly = value;
				RaisePropertyChanged();
				UpdateCategoryList();
			}
		}

		public bool SampleVisibility
		{
			get => _sampleVisibility;
			set
			{
				_sampleVisibility = value;
				RaisePropertyChanged();
			}
		}

		public bool RecentsVisibility
		{
			get => _recentsVisibility;
			set
			{
				_recentsVisibility = value;
				RaisePropertyChanged();
			}
		}

		public bool FavoritesVisibility
		{
			get => _favoritesVisibility;
			set
			{
				_favoritesVisibility = value;
				RaisePropertyChanged();
			}
		}

		public bool SearchVisibility
		{
			get => _searchVisibility;
			set
			{
				_searchVisibility = value;
				RaisePropertyChanged();
			}
		}

		public bool ContentVisibility
		{
			get => _contentVisibility;
			set
			{
				_contentVisibility = value;
				RaisePropertyChanged();
				OnContentVisibilityChanged();
			}
		}


		//CONTENTS

		public List<SampleChooserCategory> Categories
		{
			get => _categories;
			set
			{
				var selected = _selectedCategory;
				_categories = value;
				RaisePropertyChanged();

				// After the bindings: WinUI's ListView drops its selection on a new ItemsSource and writes null back.
				RemapSelectedCategory(selected);
			}
		}

		public List<SampleChooserContent> SampleContents
		{
			get => _sampleContents;
			set
			{
				_sampleContents = value;
				RaisePropertyChanged();
			}
		}

		public List<SampleChooserContent> FavoriteSamples
		{
			get => _favoriteSamples;
			set
			{
				_favoriteSamples = value;
				RaisePropertyChanged();
			}
		}

		public SampleChooserCategory SelectedCategory
		{
			get => _selectedCategory;
			set
			{
				_selectedCategory = value;
				RaisePropertyChanged();
				OnSelectedCategoryChanged();
			}
		}

		public IEnumerable<SampleChooserContent> RecentSamples
		{
			get => _recentSamples;
			set
			{
				_recentSamples = value;
				RaisePropertyChanged();
			}
		}

		public static string TargetPlatform
		{
			get
			{
#if !HAS_UNO
				return "WinUI";
#else
				string targetPlatform;
				if (OperatingSystem.IsAndroid())
				{
					targetPlatform = "Android";
				}
				else if (OperatingSystem.IsIOS())
				{
					targetPlatform = "iOS";
				}
				else if (OperatingSystem.IsTvOS())
				{
					targetPlatform = "tvOS";
				}
				else if (OperatingSystem.IsBrowser())
				{
					targetPlatform = "WebAssembly";
				}
				else if (OperatingSystem.IsWindows())
				{
					targetPlatform = "Windows";
				}
				else if (OperatingSystem.IsMacOS())
				{
					targetPlatform = "macOS";
				}
				else if (OperatingSystem.IsLinux())
				{
					targetPlatform = "Linux";
				}
				else
				{
					targetPlatform = "Unknown";
				}

				return RenderingInfo.Current is { } rendering
					? $"{RenderingInfo.GetRendererName(rendering)} {targetPlatform}"
					: targetPlatform;
#endif
			}
		}

		/// <summary>The graphics API, library and GPU in use; empty until the renderer is known, and on WinUI.</summary>
		public static string RenderingDetails
#if HAS_UNO
			=> RenderingInfo.Current is { } rendering ? RenderingInfo.GetDetails(rendering) : "";
#else
			=> "";
#endif

		public static string DefaultAppTitle
		{
			get
			{
				var details = RenderingDetails;
				var appTitle = $"Uno Samples ({TargetPlatform}{(details.Length > 0 ? ": " : "")}{details})";

				var repositoryPath = RepositoryPath;
				appTitle += $" [{repositoryPath}]";
				return appTitle;
			}
		}

		public static string RepositoryPath => GetRepositoryPath();

		public SampleChooserContent CurrentSelectedSample
		{
			get => _currentSelectedSample;
			set
			{
				_currentSelectedSample = value;
				RaisePropertyChanged();
				(ReloadCurrentTestCommand as DelegateCommand).CanExecuteEnabled = true;

				var currentTextIndex = SelectedCategory?.SamplesContent.IndexOf(value);
				// Set Previous
				PreviousSample = currentTextIndex == null || currentTextIndex < 1
					? null
					: SelectedCategory.SamplesContent.Skip((int)currentTextIndex - 1).FirstOrDefault();

				// Set Next
				NextSample = currentTextIndex == null || currentTextIndex < 0 || currentTextIndex == SelectedCategory.SamplesContent.Count - 1
					? null
					: SelectedCategory.SamplesContent.Skip((int)currentTextIndex + 1).FirstOrDefault();
			}
		}

		public SampleChooserContent PreviousSample
		{
			get => _previousSample;
			set
			{
				_previousSample = value;
				RaisePropertyChanged();
				(LoadPreviousTestCommand as DelegateCommand).CanExecuteEnabled = value != null;
			}
		}

		public SampleChooserContent NextSample
		{
			get => _nextSample;
			set
			{
				_nextSample = value;
				RaisePropertyChanged();
				(LoadNextTestCommand as DelegateCommand).CanExecuteEnabled = value != null;
			}
		}

		public SampleChooserContent SelectedLibrarySample
		{
			get => _selectedLibrarySample;
			set
			{
				_selectedLibrarySample = value;
				RaisePropertyChanged();
			}
		}

		public SampleChooserContent SelectedRecentSample
		{
			get => _selectedRecentSample;
			set
			{
				_selectedRecentSample = value;
				RaisePropertyChanged();
			}
		}

		public SampleChooserContent SelectedFavoriteSample
		{
			get => _selectedFavoriteSample;
			set
			{
				_selectedFavoriteSample = value;
				RaisePropertyChanged();
			}
		}

		public SampleChooserContent SelectedSearchSample
		{
			get => _selectedSearchSample;
			set
			{
				_selectedSearchSample = value;
				RaisePropertyChanged();
			}
		}

		public List<SampleChooserContent> FilteredSamples
		{
			get => _filteredSamples;
			set
			{
				_filteredSamples = value;
				RaisePropertyChanged();
			}
		}

		public object ContentPhone
		{
			get => _contentPhone;
			set
			{
				_contentPhone = value;
				RaisePropertyChanged();
			}
		}

		// OTHER
		public string SearchTerm
		{
			get => _searchTerm;
			set
			{
				_searchTerm = value;
				RaisePropertyChanged();
			}
		}

		/// <summary>
		/// Whether the current sample is a favorite. Setting a value that differs from the persisted state
		/// persists it, so a TwoWay toggle button needs no command. Rapid toggles are serialised and the last one wins.
		/// </summary>
		public bool IsFavoritedSample
		{
			get => _isFavoritedSample;
			set
			{
				_isFavoritedSample = value;
				RaisePropertyChanged();

				if (CurrentSelectedSample is { } sample && value != IsPersistedFavorite(sample))
				{
					_ = PersistRequestedFavoriteAsync(sample);
				}
			}
		}

		public bool IsAnyContentVisible
		{
			get => _isAnyContentVisible;
			set
			{
				_isAnyContentVisible = value;
				RaisePropertyChanged();
			}
		}

		/// <summary>
		/// Toggling this property will detach and reattach the sample control without destroying or recreating it. Useful for verifying correct behaviour.
		/// </summary>
		public bool ContentAttachedToWindow
		{
			get => _contentAttachedToWindow;
			set
			{
				_contentAttachedToWindow = value;
				RaisePropertyChanged();
			}
		}

		public bool UseFluentStyles
		{
			get => _useFluentStyles;
			set
			{
				_useFluentStyles = value;
#if HAS_UNO
				if (_useFluentStyles)
				{
					_fluentResources ??= new XamlControlsResources();
					Application.Current.Resources.MergedDictionaries.Add(_fluentResources);
				}
				else
				{
					Application.Current.Resources.MergedDictionaries.Remove(_fluentResources);
				}
				// Force the in app styles to reload
				var updateReason = ResourceUpdateReason.ThemeResource;
				Application.Current.Resources?.UpdateThemeBindings(updateReason);
				Uno.UI.ResourceResolver.UpdateSystemThemeBindings(updateReason);
				foreach (var root in WinUICoreServices.Instance.ContentRootCoordinator.ContentRoots)
				{
					Application.PropagateResourcesChanged(root.XamlRoot?.Content, updateReason);
				}
#endif
				RaisePropertyChanged();
			}
		}

		public bool UseRtl
		{
			get => Owner.FlowDirection == FlowDirection.RightToLeft;
			set
			{
				var newValue = value ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
				if (newValue != Owner.FlowDirection)
				{
					Owner.FlowDirection = newValue;
					RaisePropertyChanged();
				}
			}
		}

		public bool ShowFpsIndicator
		{
			get => Application.Current.DebugSettings.EnableFrameRateCounter;
			set
			{
				Application.Current.DebugSettings.EnableFrameRateCounter = value;
				var localSettings = ApplicationData.Current.LocalSettings;
				localSettings.Values[nameof(ShowFpsIndicator)] = value;
				RaisePropertyChanged();
			}
		}

#if HAS_UNO
		public bool SimulateTouch
		{
			get => WinRTFeatureConfiguration.DebugOptions.SimulateTouch;
			set
			{
				WinRTFeatureConfiguration.DebugOptions.SimulateTouch = value;
				RaisePropertyChanged();
			}
		}

		public bool PreventLightDismissOnWindowDeactivated
		{
			get => FeatureConfiguration.Popup.PreventLightDismissOnWindowDeactivated;
			set
			{
				FeatureConfiguration.Popup.PreventLightDismissOnWindowDeactivated = value;
				RaisePropertyChanged();
			}
		}

		public bool DamageRegionOverlay
		{
			get => FeatureConfiguration.Rendering.DamageRegionOverlay;
			set
			{
				FeatureConfiguration.Rendering.DamageRegionOverlay = value;
				RaisePropertyChanged();
			}
		}
#endif

		public bool ExtendContentIntoTitleBar
		{
			get => _window?.ExtendsContentIntoTitleBar ?? false;
			set
			{
				if (_window is not null)
				{
					_window.ExtendsContentIntoTitleBar = value;
				}
				RaisePropertyChanged();
				RaisePropertyChanged(nameof(TitleBarVisualHeight));
			}
		}

		public double TitleBarVisualHeight => _window?.ExtendsContentIntoTitleBar == true ? (_window.AppWindow?.TitleBar.Height / Owner.XamlRoot.RasterizationScale) ?? 0 : 0;

		public bool IsAppThemeDark
		{
			get => GetRootTheme() == ElementTheme.Dark;
			set
			{
				if (value)
				{
					SetAppTheme(ElementTheme.Dark);
				}
			}
		}

		public bool IsAppThemeLight
		{
			get => GetRootTheme() == ElementTheme.Light;
			set
			{
				if (value)
				{
					SetAppTheme(ElementTheme.Light);
				}
			}
		}

		public bool IsAppThemeSystem
		{
			get => GetRootTheme() == ElementTheme.Default;
			set
			{
				if (value)
				{
					SetAppTheme(ElementTheme.Default);
				}
			}
		}

		private void RaiseThemeFlagsChanged()
		{
			RaisePropertyChanged(nameof(IsAppThemeDark));
			RaisePropertyChanged(nameof(IsAppThemeLight));
			RaisePropertyChanged(nameof(IsAppThemeSystem));
			RaisePropertyChanged(nameof(AppThemeIndex));
		}

		private ElementTheme GetRootTheme()
		{
			if (Owner.XamlRoot?.Content is FrameworkElement root)
			{
				return root.RequestedTheme;
			}

			return ElementTheme.Default;
		}

		private void SetRootTheme(ElementTheme theme)
		{
			if (Owner.XamlRoot.Content is FrameworkElement root)
			{
				root.RequestedTheme = theme;
			}
		}

		public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;

		public bool IsRecordAllTests
		{
			get => _isRecordAllTests;
			set
			{
				if (value != _isRecordAllTests)
				{
					_isRecordAllTests = value;
					RaisePropertyChanged();
				}
			}
		}

		/// <summary>
		/// Returns true if global keyboard shortcuts should be enabled.
		/// Shortcuts are disabled when the current sample has DisableKeyboardShortcuts set to true.
		/// </summary>
		public bool KeyboardShortcutsEnabled =>
			CurrentSelectedSample is null || !CurrentSelectedSample.DisableKeyboardShortcuts;
	}
}
