// Uncomment to get additional reference tracking
//#define TRACK_REFS
#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Uno.UI.Extensions;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml.Controls;
using Windows.UI.Core;
using Uno.Extensions;
using System.Diagnostics.CodeAnalysis;


#if !HAS_UNO_WINUI && !WINAPPSDK
using Microsoft.UI.Xaml.Controls;
#endif

#if WINAPPSDK
using Microsoft.UI.Xaml.Media;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_FrameworkElement_And_Leak
	{
		private const string SamplesAppAssembly = "SamplesApp";

		private const DynamicallyAccessedMemberTypes TypeRequirements = ActivatableDataRowAttribute.TypeRequirements;

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		[ActivatableDataRow(typeof(XamlEvent_Leak_UserControl), 15)]
		[ActivatableDataRow(typeof(XamlEvent_Leak_UserControl_xBind), 15)]
		[ActivatableDataRow(typeof(XamlEvent_Leak_UserControl_xBind_Event), 15)]
		[ActivatableDataRow(typeof(XamlEvent_Leak_TextBox), 15)]
		[ActivatableDataRow(typeof(Animation_Leak), 15)]
		[ActivatableDataRow(typeof(TextBox), 15)]
		[ActivatableDataRow(typeof(Button), 15)]
		[ActivatableDataRow(typeof(RadioButton), 15)]
		[ActivatableDataRow(typeof(ToggleButton), 15)]
		[ActivatableDataRow(typeof(RepeatButton), 15)]
		[ActivatableDataRow(typeof(TextBlock), 15)]
		[ActivatableDataRow(typeof(ScrollViewer), 15)]
		[ActivatableDataRow(typeof(CheckBox), 15)]
		[ActivatableDataRow(typeof(ListView), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.ProgressBar), 15, LeakTestStyles.All)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.ProgressRing), 15)]
		//[DataRow(typeof(Microsoft.UI.Xaml.Controls.ProgressRing), 15)] This leaks, issue #9078
		[ActivatableDataRow(typeof(Pivot), 15)]
		[ActivatableDataRow(typeof(ScrollBar), 15)]
		[ActivatableDataRow(typeof(Slider), 15)]
		[ActivatableDataRow(typeof(SymbolIcon), 15)]
		[ActivatableDataRow(typeof(Viewbox), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.MenuBar), 15)]
		[ActivatableDataRow(typeof(ComboBox), 15)]
		[ActivatableDataRow(typeof(Canvas), 15)]
		[ActivatableDataRow(typeof(AutoSuggestBox), 15)]
		[ActivatableDataRow(typeof(AppBar), 15)]
		[ActivatableDataRow(typeof(CommandBar), 15)]
		[ActivatableDataRow(typeof(Border), 15)]
		[ActivatableDataRow(typeof(ContentControl), 15)]
		[ActivatableDataRow(typeof(ContentDialog), 15)]
		[ActivatableDataRow(typeof(RelativePanel), 15)]
		[ActivatableDataRow(typeof(FlipView), 15)]
		[ActivatableDataRow(typeof(DatePicker), 15)]
		[ActivatableDataRow(typeof(TimePicker), 15)]
		[ActivatableDataRow(typeof(CalendarView), 15)]
		[ActivatableDataRow(typeof(Page), 15)]
		[ActivatableDataRow(typeof(Image), 15)]
		[ActivatableDataRow(typeof(ToggleSwitch), 15)]
#if __SKIA__ && HAS_UNO_WINUI // Control is currently supported on Skia targets only.
		[ActivatableDataRow(typeof(SelectorBar), 15)]
		[ActivatableDataRow(typeof(SelectorBarItem), 15)]
		[ActivatableDataRow(typeof(ItemsView), 15)]
		[ActivatableDataRow(typeof(ScrollView), 15)]
#endif
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.SwipeControl), 15)]
		[ActivatableDataRow(typeof(SplitView), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.AnimatedIcon), 15, LeakTestStyles.All)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.BreadcrumbBar), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.BreadcrumbBarItem), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.ColorPicker), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.Primitives.ColorPickerSlider), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.Primitives.ColorSpectrum), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.Expander), 15, LeakTestStyles.All, RuntimeTestPlatforms.SkiaWasm)] // Fails on net11.0-wasm, see https://github.com/unoplatform/uno/issues/9080
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.ImageIcon), 15)]
#if !WINAPPSDK
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.InfoBadge), 15)]
#endif
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.InfoBar), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.Primitives.InfoBarPanel), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.Primitives.MonochromaticOverlayPresenter), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.NavigationViewItem), 15, LeakTestStyles.All, RuntimeTestPlatforms.SkiaWasm)] // Fails on net11.0-wasm, see https://github.com/unoplatform/uno/issues/9080
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.Primitives.NavigationViewItemPresenter), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.NavigationView), 15, LeakTestStyles.All, RuntimeTestPlatforms.SkiaWasm)] // Fails on net11.0-wasm, see https://github.com/unoplatform/uno/issues/9080
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.NumberBox), 15)]
#if !WINAPPSDK
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.PagerControl), 15)]
#endif
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.PipsPager), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.RefreshContainer), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.RadioButtons), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.RatingControl), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.ItemsRepeater), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.DropDownButton), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.SplitButton), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.TabView), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.Primitives.TabViewListView), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.TreeView), 15)]
		[ActivatableDataRow(typeof(Microsoft.UI.Xaml.Controls.TwoPaneView), 15)]
		[ActivatableDataRow($"SamplesApp.Windows_UI_Xaml.Clipping.XamlButtonWithClipping_Scrollable, {SamplesAppAssembly}", 15)]
		[ActivatableDataRow($"Uno.UI.Samples.Content.UITests.ButtonTestsControl.AppBar_KeyBoard, {SamplesAppAssembly}", 15)]
		[ActivatableDataRow($"Uno.UI.Samples.Content.UITests.ButtonTestsControl.Buttons, {SamplesAppAssembly}", 15)]
		[ActivatableDataRow($"UITests.Windows_UI_Xaml.xLoadTests.xLoad_Test_For_Leak, {SamplesAppAssembly}", 15)]
		[ActivatableDataRow($"UITests.Windows_UI_Xaml_Controls.ToolTip.ToolTip_LeakTest, {SamplesAppAssembly}", 15)]
		[ActivatableDataRow("Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml.Controls.Button_Command_Leak, Uno.UI.RuntimeTests", 15)]
		[ActivatableDataRow("Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml.Controls.ItemsControl_ItemsSource_Leak, Uno.UI.RuntimeTests", 15)]
#if !WINAPPSDK // Disabled - https://github.com/unoplatform/uno/issues/7860
		[ActivatableDataRow("Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml.Controls.ContentDialog_Leak, Uno.UI.RuntimeTests", 15, LeakTestStyles.All, RuntimeTestPlatforms.SkiaUIKit)]
#endif
		[ActivatableDataRow(typeof(TextBox_Focus_Leak), 15, LeakTestStyles.All, RuntimeTestPlatforms.SkiaUIKit)] // UIKit Disabled - #10344
		[ActivatableDataRow(typeof(PasswordBox_Focus_Leak), 15, LeakTestStyles.All, RuntimeTestPlatforms.SkiaUIKit)] // UIKit Disabled - #10344
		[ActivatableDataRow(typeof(MediaPlayerElement), 15, LeakTestStyles.All, RuntimeTestPlatforms.None)]
		[ActivatableDataRow("Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml.Controls.CommandBarFlyout_Leak, Uno.UI.RuntimeTests", 15, LeakTestStyles.All, RuntimeTestPlatforms.SkiaWasm)] // fails on net11.0-wasm, see https://github.com/unoplatform/uno/issues/9080
#if RUNTIME_NATIVE_AOT
		[Ignore("Fails under NativeAOT for known and unknown reasons; known reasons include:\n" +
			"  * lack of a GC bridge, causing the RemoveDeadRefsAndGetAliveRefs() assert to fail.")]
#endif  // RUNTIME_NATIVE_AOT
		public async Task When_Add_Remove(object controlTypeRaw, int count, LeakTestStyles leakTestStyles = LeakTestStyles.All, RuntimeTestPlatforms ignoredPlatforms = RuntimeTestPlatforms.None)
		{
			if (ignoredPlatforms.HasFlag(RuntimeTestsPlatformHelper.CurrentPlatform))
			{
				Assert.Inconclusive("This test is ignored on this platform.");
			}

			if (leakTestStyles.HasFlag(LeakTestStyles.Fluent))
			{
				await When_Add_Remove_Inner(controlTypeRaw, count);
			}

			if (leakTestStyles.HasFlag(LeakTestStyles.Uwp))
			{
				using var _ = StyleHelper.UseUwpStyles();
				await When_Add_Remove_Inner(controlTypeRaw, count);
			}
		}

		private async Task When_Add_Remove_Inner(object controlTypeRaw, int count)
		{
			var controlType = GetControlType(controlTypeRaw);

			// The ordinal records which control instance a reference came from, so surviving objects can be
			// attributed to the last instance (tolerated) or to an earlier one.
			var weakRefs = new HashSet<(int Ordinal, WeakReference<DependencyObject> Reference)>();
			var totalRefCount = 0;
			void TrackDependencyObject(DependencyObject target)
			{
				weakRefs.Add((totalRefCount++, new WeakReference<DependencyObject>(target)));
			}

			List<(int Ordinal, DependencyObject Target)> RemoveDeadRefsAndGetAliveRefs()
			{
				List<(int Ordinal, DependencyObject Target)> alive = new();
				weakRefs.RemoveWhere(weakRef =>
				{
					if (weakRef.Reference.TryGetTarget(out var target))
					{
						alive.Add((weakRef.Ordinal, target));
						return false;
					}

					return true;
				});

				return alive;
			}

			var forest = new List<string>();

			var rootContainer = new ContentControl();

			TestServices.WindowHelper.WindowContent = rootContainer;

			await TestServices.WindowHelper.WaitForIdle();

#if TRACK_REFS
			Uno.UI.DataBinding.BinderReferenceHolder.IsEnabled = true;

			Uno.UI.DataBinding.BinderReferenceHolder.PurgeHolders();
			var preStats = Uno.UI.DataBinding.BinderReferenceHolder.GetReferenceStats()
				.GroupBy(x => x.Item1, x => x.Item2)
				.ToDictionary(g => g.Key, g => g.Sum());
			Dictionary<Type, int>? run0Stats = null;
#endif

			for (int i = 0; i < count - 1; i++)
			{
				await MaterializeControl(controlType, rootContainer);
			}
			var totalRefCountExceptForLastControlInstance = totalRefCount;
			await MaterializeControl(controlType, rootContainer);

			// Some platforms have a problem with GC timing and / or the way things like async methods are compiled
			// where the last created instance of the control will remain in memory, so we tolerate as many
			// survivors as the last instance tracked. This bounds the total only; it does not prove each
			// earlier instance was collected.
			var expected = totalRefCount - totalRefCountExceptForLastControlInstance;

			var sw = Stopwatch.StartNew();

			var endTime = TimeSpan.FromSeconds(30);
			// The alive count only decreases, so there is nothing left to wait for once it meets the bar.
			while (sw.Elapsed < endTime && RemoveDeadRefsAndGetAliveRefs().Count > expected)
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
				GC.Collect();

				// This gets around some GC quirks where the objects from the last instance of the control
				// stick around until this test method returns
				await Task.Yield();
				GC.Collect();
				GC.WaitForPendingFinalizers();
				GC.Collect();

				// Waiting for idle is required for collection of
				// DispatcherConditionalDisposable to be executed
				await TestServices.WindowHelper.WaitForIdle();
			}

#if TRACK_REFS
			var postStats = Uno.UI.DataBinding.BinderReferenceHolder.GetReferenceStats()
				.GroupBy(x => x.Item1, x => x.Item2)
				.ToDictionary(g => g.Key, g => g.Sum());
			var delta = preStats.Keys.Concat(postStats.Keys).Distinct()
				.Select(x => $"{x.Name}: {(preStats.TryGetValue(x, out var pre) ? pre : 0)} -> {(postStats.TryGetValue(x, out var post) ? post : 0)}")
				.ToArray();

			// GetLeakedObjects contain more objects than tracked by _holder
			//var leaks = Uno.UI.DataBinding.BinderReferenceHolder.GetLeakedObjects();
#endif

			// A single snapshot feeds both the diagnostics and the assertion, so the two cannot disagree.
			var alive = RemoveDeadRefsAndGetAliveRefs();
			var refcount = alive.Count;
			var aliveEarlier = alive.Count(x => x.Ordinal < totalRefCountExceptForLastControlInstance);
			var aliveLast = refcount - aliveEarlier;
			var retainedTypes = alive
				.GroupBy(x => ExtractTargetName(x.Target))
				.OrderByDescending(g => g.Count())
				.Select(g => $"{g.Key} x{g.Count()}")
				.ToArray();

			var retainedMessage =
				$"platform={RuntimeTestsPlatformHelper.CurrentPlatform}, settled in {sw.Elapsed.TotalSeconds:F1}s, " +
				$"alive={refcount} (expected <= {expected}), from earlier instances={aliveEarlier}, from last instance={aliveLast}, " +
				$"retained: {string.Join("; ", retainedTypes)}";

			if (refcount > 0 && (OperatingSystem.IsIOS() || OperatingSystem.IsAndroid() || OperatingSystem.IsBrowser()))
			{
				Console.WriteLine($"\n --- Retained types ---\n{string.Join("\n", retainedTypes)}");

				Console.WriteLine($"\n ========== first run: tree-graph ============\n{forest.FirstOrDefault()}");

#if TRACK_REFS
				Console.WriteLine($"\n ========== first run: total objects created ============");
				foreach (var kvp in run0Stats ?? new Dictionary<Type, int>())
				{
					Console.WriteLine($"{kvp.Key.Name}: {kvp.Value}");
				}
				Console.WriteLine();

				Console.WriteLine($"\n ========== post-run: ref count ============");
				foreach (var item in delta)
				{
					Console.WriteLine(item);
				}
				Console.WriteLine();
#endif
			}

			refcount.Should().BeLessThanOrEqualTo(expected, retainedMessage);

			[UnconditionalSuppressMessage("Trimming", "IL2057", Justification = "Use of [ActivatableDataRow] ensures that string fulfill TypeRequirements.")]
			[UnconditionalSuppressMessage("Trimming", "IL2068", Justification = "Use of [ActivatableDataRow] ensures that types fulfill TypeRequirements.")]
			[return: DynamicallyAccessedMembers(TypeRequirements)]
			static Type GetControlType(object controlTypeRaw)
			{
				return controlTypeRaw switch
				{
					Type ct => ct,
					string s => Type.GetType(s, throwOnError: false) ?? throw new InvalidOperationException($"Could not find type {s}"),
					_ => throw new InvalidOperationException()
				};
			}

			static string ExtractTargetName(DependencyObject p)
			{
				if (p is FrameworkElement { Name: { Length: > 0 } name } fe)
				{
					return $"{fe.GetType().Name}/{name}";
				}
				else
				{
					return p.ToString() ?? "null";
				}
			}

			[UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Use of `[ActivatableDataRow]` ensures Activator.CreateInstance() works.")]
			async Task MaterializeControl([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type controlType, ContentControl rootContainer)
			{
				rootContainer.Content = (FrameworkElement)Activator.CreateInstance(controlType)!;
				TrackDependencyObject((rootContainer.Content as DependencyObject)!);
				await TestServices.WindowHelper.WaitForIdle();

				if (rootContainer.Content is IExtendedLeakTest extendedTest)
				{
					void TrackAdditionalObject(object? sender, DependencyObject e)
					{
						if (e is not null)
						{
							TrackDependencyObject(e);
						}
					}
					if (rootContainer.Content is ITrackingLeakTest leakTrackingProvider)
					{
						leakTrackingProvider.ObjectTrackingRequested += TrackAdditionalObject;
					}

					await extendedTest.WaitForTestToComplete();

					// Unsubscribe to avoid memory leaks
					if (rootContainer.Content is ITrackingLeakTest leakTrackingProvider2)
					{
						leakTrackingProvider2.ObjectTrackingRequested -= TrackAdditionalObject;
					}
				}

#if TRACK_REFS
				if (run0Stats is not { })
				{
					run0Stats = Uno.UI.DataBinding.BinderReferenceHolder.GetReferenceStats()
						.GroupBy(x => x.Item1, x => x.Item2)
						.ToDictionary(g => g.Key, g => g.Sum());
				}

				forest.Add(Uno.UI.Extensions.ViewExtensions.TreeGraph(rootContainer, DescribeView));
				static IEnumerable<string> DescribeView(object x)
				{
					if (x is FrameworkElement fe)
					{
						yield return $"TP={PrettyPrint.FormatType(fe.GetTemplatedParent())}, DC={PrettyPrint.FormatObject(fe.DataContext)}";
					}
				}
#endif

				#region Add all children to the tracking
#if WINAPPSDK
				for (int i = 0; i < VisualTreeHelper.GetChildrenCount((FrameworkElement)rootContainer.Content); i++)
				{
					var child = VisualTreeHelper.GetChild((FrameworkElement)rootContainer.Content, i);
#else
				foreach (var child in ((FrameworkElement)rootContainer.Content).EnumerateAllChildren(maxDepth: 200).OfType<UIElement>())
				{
#endif
					TrackDependencyObject(child);

					if (child is FrameworkElement fe)
					{
#if !WINAPPSDK
						// Don't use VisualStateManager.GetVisualStateManager to avoid creating an instance
						if (child.GetValue(VisualStateManager.VisualStateManagerProperty) is VisualStateManager vsm)
#endif
						{
#if !WINAPPSDK
							TrackDependencyObject(vsm);
#endif

							if (VisualStateManager.GetVisualStateGroups(fe) is { } groups)
							{
								foreach (var group in groups)
								{
									TrackDependencyObject(group);

									foreach (var transition in group.Transitions)
									{
										TrackDependencyObject(transition);

										foreach (var timeline in transition.Storyboard.Children)
										{
											TrackDependencyObject(timeline);
										}
									}

									foreach (var state in group.States)
									{
										TrackDependencyObject(state);

										foreach (var setter in state.Setters)
										{
											TrackDependencyObject(setter);
										}

										foreach (var trigger in state.StateTriggers)
										{
											TrackDependencyObject(trigger);
										}
									}
								}
							}
						}
					}
				}
				#endregion

				rootContainer.Content = null;
			}
		}

#if !WINAPPSDK
		[TestMethod]
		public async Task When_Control_Loaded_Then_HardReferences()
		{
			if (FeatureConfiguration.DependencyObject.IsStoreHardReferenceEnabled)
			{
				var root = new Grid();
				var SUT = new Grid();
				root.Children.Add(SUT);

				Assert.IsFalse((SUT as DependencyObject).AreHardReferencesEnabled);
				Assert.IsNotNull(SUT.GetParent());

				TestServices.WindowHelper.WindowContent = root;
				await TestServices.WindowHelper.WaitForIdle();

				Assert.IsTrue((SUT as DependencyObject).AreHardReferencesEnabled);
				Assert.IsNotNull(SUT.GetParent());

				root.Children.Clear();
				Assert.IsFalse((SUT as DependencyObject).AreHardReferencesEnabled);
				Assert.IsNull(SUT.GetParent());
			}
		}
#endif

		[TestMethod]
		public async Task When_Element_With_Xaml_Event_Outlives_Control()
		{
			var (control, button) = CreateControlWithXamlEvent();

			for (var i = 0; i < 10 && control.IsAlive; i++)
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
				await Task.Yield();
			}

			Assert.IsFalse(control.IsAlive, "The handler set in XAML keeps the control alive.");
			GC.KeepAlive(button);
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static (WeakReference Control, Button Button) CreateControlWithXamlEvent()
		{
			var control = new XamlEvent_Leak_UserControl();

			return (new WeakReference(control), (Button)control.FindName("namedButton"));
		}

		[Flags]
		public enum LeakTestStyles
		{
			None = 0,
			Fluent = 1,
			Uwp = 2,
			All = Fluent | Uwp
		}
	}
}
