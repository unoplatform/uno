using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.Extensions.Specialized;
using Uno.UI.Extensions;
using Uno.UI.Helpers;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Microsoft.UI;
using Windows.UI;
using Expander = Microsoft.UI.Xaml.Controls.Expander;
using MUXControlsTestApp.Utilities;

#if HAS_UNO
using Uno.UI.Controls.Legacy;
using Uno.UI.Xaml;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml
{
	[TestClass]
	public partial class Given_Control
	{
		private partial class CustomControl : Control
		{
			public Size AvailableSizePassedToMeasureOverride { get; private set; }
			protected override Size MeasureOverride(Size availableSize)
			{
				AvailableSizePassedToMeasureOverride = availableSize;
				return new(2000, 2000);
			}
		}

#if HAS_UNO
		private partial class OnApplyTemplateCounterControl : Control
		{
			public OnApplyTemplateCounterControl() : base()
			{
				Loading += (_, _) => OnControlLoading();
			}

			private ControlTemplate _template;
			public int OnApplyTemplateCalls { get; private set; }

			protected override void OnApplyTemplate()
			{
				// OnApplyTemplate should be called when the Template changes, so we only care
				// about (unnecessary) calls that happen when the Template doesn't change
				if (_template != Template)
				{
					_template = Template;
					OnApplyTemplateCalls = 0;
				}

				OnApplyTemplateCalls++;
			}

			private void OnControlLoading() => Style = new Style
			{
				Setters =
				{
					new Setter(TemplateProperty, new ControlTemplate(null, (_, _) => new Grid())
					{
						TargetType = typeof(OnApplyTemplateCounterControl),
					})
				}
			};
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Limited_By_Available_Size_Before_Margin_Application()
		{
			// This assert makes sure that:
			// 1. The availableSize passed to MeasureOverride is correct
			// 2. DesiredSize is properly limited by the available size used for measure, before applying the margin.

			// Note: This test might seem like it can be a unit test rather than a runtime test. But it's
			// intentional to make it a runtime test. This is to make sure we test measure logic specific to each platform.

			var SUT = new CustomControl
			{
				Margin = new Thickness(-70),
			};

			// availableSize passed to the core measure is 200x200
			SUT.Measure(new Size(200, 200));

			// The MeasureOverride is passed the size after applying margin, which is 340x340.
			Assert.AreEqual(new Size(340, 340), SUT.AvailableSizePassedToMeasureOverride);

			// The desiredSize is limited by the available size before applying the margin.
			Assert.AreEqual(new Size(200, 200), SUT.DesiredSize);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Limited_By_Available_Size_After_Margin_Application()
		{
			// This assert makes sure that:
			// 1. The availableSize passed to MeasureOverride is correct
			// 2. DesiredSize is not limited by the available size used for measure, after applying the margin.

			var SUT = new CustomControl
			{
				Margin = new Thickness(70),
			};

			// availableSize passed to the core measure is 200x200
			SUT.Measure(new Size(200, 200));

			// The MeasureOverride is passed the size after applying margin, which is 60x60.
			Assert.AreEqual(new Size(60, 60), SUT.AvailableSizePassedToMeasureOverride);

			// The desiredSize is NOT limited by the available size after applying the margin.
			Assert.AreEqual(new Size(200, 200), SUT.DesiredSize);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_SetChildTemplateUsingVisualState()
		{
			var parent = (Button)XamlReader.Load(_when_SetChildTemplateUsingVisualState);
			TestServices.WindowHelper.WindowContent = parent;
			await TestServices.WindowHelper.WaitForIdle();

			var tb = parent.FindFirstDescendant<TextBlock>();

			Assert.IsNotNull(tb);
			Assert.AreEqual("Template loaded!", tb.Text);
		}

		private const string _when_SetChildTemplateUsingVisualState =
			"""
			<Button xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
				<Button.Template>
					<ControlTemplate TargetType="ContentControl">
						<Grid>
							<VisualStateManager.VisualStateGroups>
								<VisualStateGroup x:Name="CommonStates">
									<VisualState x:Name="Normal">
										<VisualState.Setters>
											<Setter  Target="_sut.Template">
												<Setter.Value>
													<ControlTemplate TargetType="ContentControl">
														<TextBlock Text="Template loaded!" />
													</ControlTemplate>
												</Setter.Value>
											</Setter>
										</VisualState.Setters>
									</VisualState>
								</VisualStateGroup>
							</VisualStateManager.VisualStateGroups>

							<ContentControl x:Name="_sut" />
						</Grid>
					</ControlTemplate>
				</Button.Template>
			</Button>
			""";

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Refresh_Setter_BindingOnInvocation()
		{
			var SUT = new When_Refresh_Setter_BindingOnInvocation();
			TestServices.WindowHelper.WindowContent = SUT;
			await TestServices.WindowHelper.WaitForIdle();

			SUT.root.Content = 42;

			var testTransform = (SUT.root.FindName("ContentElement") as FrameworkElement).RenderTransform as CompositeTransform;

			Assert.IsNotNull(testTransform);

			Assert.AreEqual(0, testTransform.TranslateX);

			VisualStateManager.GoToState(SUT.root, "Normal", false);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(-10, testTransform.TranslateY);

			SUT.root.Tag = 42;
			VisualStateManager.GoToState(SUT.root, "Focused", false);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(42, testTransform.TranslateY);

			SUT.root.Tag = 43;
			VisualStateManager.GoToState(SUT.root, "Normal", false);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(43, testTransform.TranslateY);
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Style_Changed_During_Loading()
		{
			var SUT = new OnApplyTemplateCounterControl
			{
				Style = new Style
				{
					Setters =
					{
						new Setter(Control.TemplateProperty, new ControlTemplate(null, (_, _) => new Grid())
						{
							TargetType = typeof(OnApplyTemplateCounterControl),
						})
					}
				}
			};

			TestServices.WindowHelper.WindowContent = new UserControl
			{
				Content = SUT
			};
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(1, SUT.OnApplyTemplateCalls);
		}
#endif

#if WINAPPSDK || UNO_HAS_ENHANCED_LIFECYCLE
		[TestMethod]
		[RunsOnUIThread]
		public void When_Template_Changes_Should_Not_Be_Materialized_Immediately()
		{
			ConstructorCounterControl.Reset();

			Assert.AreEqual(0, ConstructorCounterControl.ConstructorCount);
			Assert.AreEqual(0, ConstructorCounterControl.ApplyTemplateCount);

			var controlTemplate = (ControlTemplate)XamlReader.Load("""
				<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
								 xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
								 xmlns:local="using:Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml">
					<local:ConstructorCounterControl />
				</ControlTemplate>
				""");

			var control = new OnApplyTemplateCounterContentControl();

			Assert.AreEqual(0, ConstructorCounterControl.ConstructorCount);
			Assert.AreEqual(0, ConstructorCounterControl.ApplyTemplateCount);
			Assert.AreEqual(0, control.ApplyTemplateCount);
			Assert.IsFalse(control.ApplyTemplate());
			Assert.AreEqual(0, ConstructorCounterControl.ConstructorCount);
			Assert.AreEqual(0, ConstructorCounterControl.ApplyTemplateCount);
			Assert.AreEqual(0, control.ApplyTemplateCount);

			control.Template = controlTemplate;

			Assert.AreEqual(0, ConstructorCounterControl.ConstructorCount);
			Assert.AreEqual(0, ConstructorCounterControl.ApplyTemplateCount);
			Assert.AreEqual(0, control.ApplyTemplateCount);
			Assert.IsTrue(control.ApplyTemplate());
			Assert.AreEqual(1, ConstructorCounterControl.ConstructorCount);
			Assert.AreEqual(0, ConstructorCounterControl.ApplyTemplateCount);
			Assert.AreEqual(1, control.ApplyTemplateCount);
		}

		[TestMethod]
		[RunsOnUIThread]
		public void When_Measure_Should_Materialize_Template()
		{
			ConstructorCounterControl.Reset();

			Assert.AreEqual(0, ConstructorCounterControl.ConstructorCount);
			Assert.AreEqual(0, ConstructorCounterControl.ApplyTemplateCount);

			var controlTemplate = (ControlTemplate)XamlReader.Load("""
				<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
								 xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
								 xmlns:local="using:Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml">
					<local:ConstructorCounterControl />
				</ControlTemplate>
				""");

			var control = new OnApplyTemplateCounterContentControl();

			control.Template = controlTemplate;

			control.Measure(new Size(100, 100));

			Assert.AreEqual(1, ConstructorCounterControl.ConstructorCount);
			Assert.AreEqual(0, ConstructorCounterControl.ApplyTemplateCount);
			Assert.AreEqual(1, control.ApplyTemplateCount);
			Assert.IsFalse(control.ApplyTemplate());
			Assert.AreEqual(1, ConstructorCounterControl.ConstructorCount);
			Assert.AreEqual(0, ConstructorCounterControl.ApplyTemplateCount);
			Assert.AreEqual(1, control.ApplyTemplateCount);
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Refresh_Setter_BindingOnInvocation_ElementName()
		{
			var SUT = new When_Refresh_Setter_BindingOnInvocation_ElementName();
			TestServices.WindowHelper.WindowContent = SUT;
			await TestServices.WindowHelper.WaitForIdle();

			SUT.root.Content = 42;

			var testTransform = (SUT.root.FindName("ContentElement") as FrameworkElement).RenderTransform as CompositeTransform;

			Assert.IsNotNull(testTransform);

			Assert.AreEqual(0, testTransform.TranslateX);

			VisualStateManager.GoToState(SUT.root, "Normal", false);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(-10, testTransform.TranslateY);

			SUT.sp01.Tag = 42;
			VisualStateManager.GoToState(SUT.root, "Focused", false);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(42, testTransform.TranslateY);

			SUT.sp01.Tag = 43;
			VisualStateManager.GoToState(SUT.root, "Normal", false);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(43, testTransform.TranslateY);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Padding_Set_In_SizeChanged()
		{
			var SUT = new UserControl()
			{
				Width = 200,
				Height = 200,
				Content = new Border()
				{
					Child = new Ellipse()
					{
						Fill = new SolidColorBrush(Colors.DarkOrange)
					}
				}
			};

			SUT.SizeChanged += (sender, args) => SUT.Padding = new Thickness(0, 200, 0, 0);

			TestServices.WindowHelper.WindowContent = SUT;
			await TestServices.WindowHelper.WaitForLoaded(SUT);
			await TestServices.WindowHelper.WaitForIdle();

			// Padding shouldn't affect measure
			Assert.AreEqual(0, ((UIElement)VisualTreeHelper.GetChild(SUT, 0)).ActualOffset.Y);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_CCButton_ApplyTemplate_WithChild()
		{
			// When_CC(Button|Expander)_ApplyTemplate_With(No)?Child verify that the control template
			// is applied whether or not Content is set.

			var SUT = XamlHelper.LoadXaml<Button>("""
				<Button>
					<TextBlock Text="Asd" />

					<Button.Template>
						<ControlTemplate TargetType="Button">
							<Border x:Name="ControlTemplateRoot">
								<ContentPresenter x:Name="ContentPresenter" Content="{TemplateBinding Content}" />
							</Border>
						</ControlTemplate>
					</Button.Template>
				</Button>
			""");
			await UITestHelper.Load(SUT);

			Assert.IsNotNull(SUT.FindFirstDescendant<Border>("ControlTemplateRoot"), "Failed to find the expected template root (Border#ControlTemplateRoot)");
		}
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_CCButton_ApplyTemplate_WithNoChild()
		{
			var SUT = XamlHelper.LoadXaml<Button>("""
				<Button Content="Asd">
					<Button.Template>
						<ControlTemplate TargetType="Button">
							<Border x:Name="ControlTemplateRoot">
								<ContentPresenter x:Name="ContentPresenter" Content="{TemplateBinding Content}" />
							</Border>
						</ControlTemplate>
					</Button.Template>
				</Button>
			""");
			await UITestHelper.Load(SUT);

			Assert.IsNotNull(SUT.FindFirstDescendant<Border>("ControlTemplateRoot"), "Failed to find the expected template root (Border#ControlTemplateRoot)");
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_CCExpander_ApplyTemplate_WithChild()
		{
			var SUT = XamlHelper.LoadXaml<Expander>("""
				<muxc:Expander>
					<TextBlock Text="Asd" />

					<muxc:Expander.Template>
						<ControlTemplate TargetType="muxc:Expander">
							<Border x:Name="ControlTemplateRoot">
								<ContentPresenter x:Name="ContentPresenter" Content="{TemplateBinding Content}" />
							</Border>
						</ControlTemplate>
					</muxc:Expander.Template>
				</muxc:Expander>
			""");
			await UITestHelper.Load(SUT);

			Assert.IsNotNull(SUT.FindFirstDescendant<Border>("ControlTemplateRoot"), "Failed to find the expected template root (Border#ControlTemplateRoot)");
		}
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_CCExpander_ApplyTemplate_WithNoChild()
		{
			var SUT = XamlHelper.LoadXaml<Expander>("""
				<muxc:Expander Content="Asd">
					<muxc:Expander.Template>
						<ControlTemplate TargetType="muxc:Expander">
							<Border x:Name="ControlTemplateRoot">
								<ContentPresenter x:Name="ContentPresenter" Content="{TemplateBinding Content}" />
							</Border>
						</ControlTemplate>
					</muxc:Expander.Template>
				</muxc:Expander>
			""");
			await UITestHelper.Load(SUT);

			Assert.IsNotNull(SUT.FindFirstDescendant<Border>("ControlTemplateRoot"), "Failed to find the expected template root (Border#ControlTemplateRoot)");
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25217")]
		public async Task When_Template_Changed_After_Loaded()
		{
			// Not a ContentControl: with a null Template, WinUI's ContentControl creates default visuals
			// for its content, which would change the tree between the two sets.
			var SUT = new TemplatedControl
			{
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Template = CreateSizedTemplate("FirstTemplateRoot", 40),
			};
			await UITestHelper.Load(SUT);

			Assert.IsNotNull(SUT.FindFirstDescendant<Border>("FirstTemplateRoot"));
			Assert.AreEqual(40, SUT.ActualWidth);

			SUT.Template = null;
			await TestServices.WindowHelper.WaitForIdle();

			SUT.Template = CreateSizedTemplate("SecondTemplateRoot", 60);
			await TestServices.WindowHelper.WaitForIdle();
			// WinUI marks the control dirty but doesn't schedule a layout pass for this change.
			// UpdateLayout only measures dirty elements, so this still fails if the change doesn't invalidate measure.
			SUT.UpdateLayout();

			Assert.IsNotNull(SUT.FindFirstDescendant<Border>("SecondTemplateRoot"), "The new template was not applied");
			Assert.AreEqual(60, SUT.ActualWidth);

			static ControlTemplate CreateSizedTemplate(string rootName, double width) =>
				(ControlTemplate)XamlReader.Load($"""
					<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
									 xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
						<Border x:Name="{rootName}" Width="{width}" Height="20" />
					</ControlTemplate>
					""");
		}

		private partial class TemplatedControl : Control
		{
		}

#if HAS_UNO
		/// <remarks>
		/// If this test starts failing, it may be because you have added a new UI control that's coming from
		/// WinUI. Ensure it uses this.SetDefaultStyleKey() in its constructor (the WinUI sources should have
		/// an equivalent present as well for all styled controls). Exception are unstyled controls such as
		/// TreeViewList - for those cases add the control to the builtInControls list below.
		/// We only execute this test on Skia, as native targets also have some built-in controls that are not
		/// in fact WinUI-based, so it is expected they don't have the DefaultStyleResourceUri set.
		/// </remarks>
		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21469")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
		[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Regarding Assembly.GetTypes(): nothing ensures that `allControlTypes` are what is expected; they could all be trimmed away! Assume that other tests will keep 'interesting' types around.")]
		[UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Regarding Activator.CreateInstance() around `allControlTypes`; shouldn't be a problem as `allControlTypes` checks that the constructor exists, but also see IL2070 (below): they might all be trimmed away!")]
		[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Regarding the trimming of `allControlTypes`; nothing ensures that `allControlTypes` are what is expected; they could all be trimmed away!  Assume that other tests will keep 'interesting' types around.")]
		public async Task When_Non_BuiltIn_Control()
		{
			var allControlTypes = typeof(Control).Assembly.GetTypes().OfType<Type>().Where(c => typeof(Control).IsAssignableFrom(c) && !c.IsAbstract && c.IsPublic && c.GetConstructor(Array.Empty<Type>()) is not null);
			allControlTypes = allControlTypes.Where(t => !t.GetCustomAttributes(false).Any(a => a.GetType() == typeof(NotImplementedAttribute)));

			var builtInControls = new[]
			{
				typeof(AppBar),
				typeof(AppBarButton),
				typeof(AppBarElementContainer),
				typeof(AppBarSeparator),
				typeof(AppBarToggleButton),
				typeof(AutoSuggestBox),
				typeof(Button),
				typeof(CalendarDatePicker),
				typeof(CalendarView),
				typeof(CalendarViewDayItem),
				typeof(CheckBox),
				typeof(ComboBox),
				typeof(ComboBoxItem),
				typeof(CommandBar),
				typeof(CommandBarOverflowPresenter),
				typeof(ContentControl),
				typeof(ContentDialog),
				typeof(Control),
				typeof(DatePicker),
				typeof(DatePickerFlyoutPresenter),
				typeof(FlipView),
				typeof(FlipViewItem),
				typeof(FlyoutPresenter),
				typeof(GroupItem),
				typeof(Frame),
				typeof(Microsoft.UI.Xaml.Controls.GridView),
				typeof(GridViewHeaderItem),
				typeof(GridViewItem),
				typeof(HyperlinkButton),
				typeof(ItemsControl),
				typeof(ListBox),
				typeof(ListBoxItem),
				typeof(Microsoft.UI.Xaml.Controls.ListView),
				typeof(ListViewBaseHeaderItem),
				typeof(Microsoft.UI.Xaml.Controls.ListViewHeaderItem),
				typeof(ListViewItem),
				typeof(MediaPlayerElement),
				typeof(MediaTransportControls),
				typeof(MenuFlyoutItem),
				typeof(MenuFlyoutPresenter),
				typeof(MenuFlyoutSeparator),
				typeof(MenuFlyoutSubItem),
				typeof(SplitMenuFlyoutItem),
				typeof(NavigationViewItemBase),
				typeof(Page),
				typeof(PasswordBox),
				typeof(Pivot),
				typeof(PivotItem),
				typeof(RadioButton),
				typeof(RichEditBox),
				typeof(ScrollViewer),
				typeof(SemanticZoom),
				typeof(Slider),
				typeof(SplitView),
				typeof(TextBox),
				typeof(TimePicker),
				typeof(ToggleMenuFlyoutItem),
				typeof(ToggleSwitch),
				typeof(ToolTip),
				typeof(TreeViewList),
				typeof(UserControl),
				typeof(DatePickerSelector),
				typeof(NativePivotPresenter),
				typeof(TimePickerSelector),
				typeof(ButtonBase),
				typeof(ColorPickerSlider),
				typeof(PivotHeaderItem),
				typeof(RepeatButton),
				typeof(ScrollBar),
				typeof(Selector),
				typeof(SelectorItem),
				typeof(Thumb),
				typeof(ToggleButton),
				typeof(Xaml.Controls.AlcContentHost),
				// A FrameworkElement in WinUI (WebView has no WinUI 3 counterpart), templated only by Uno.
				typeof(WebView),
				typeof(WebView2),
			};

			allControlTypes = allControlTypes.Except(builtInControls);

			var url = new Uri(XamlFilePathHelper.AppXIdentifier + XamlFilePathHelper.WinUIThemeResourceURL);

			StringBuilder nonWinUI = new StringBuilder();
			foreach (var controlInstance in allControlTypes.Select(t => Activator.CreateInstance(t) as Control))
			{
				Assert.AreEqual(url, controlInstance.DefaultStyleResourceUri, $"DefaultStyleResourceUri mismatch for {controlInstance.GetType()}");
				Assert.IsNotNull(Style.GetDefaultStyleForInstance(controlInstance, controlInstance.GetType()), $"Default style not found for {controlInstance.GetType()}");
			}
		}

		/// <remarks>
		/// If this test starts failing for a new control, set DefaultStyleKey to the control's own type in its constructor.
		/// Without it, the control only gets its default style while it has no explicit style.
		/// </remarks>
		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/4396")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
		[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Types that were trimmed away don't need to be checked.")]
		[UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Only types that still have their constructor are created.")]
		[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Types that were trimmed away don't need to be checked.")]
		public void When_Control_Has_Default_Style_Then_DefaultStyleKey_Is_Its_Own_Type()
		{
			var defaultStyleKey = typeof(Control).GetProperty("DefaultStyleKey", BindingFlags.Instance | BindingFlags.NonPublic);
			Assert.IsNotNull(defaultStyleKey);

			var controls = typeof(Control).Assembly.GetTypes()
				.Where(t => typeof(Control).IsAssignableFrom(t) && t.IsPublic && !t.IsAbstract)
				.Where(t => t.GetConstructor(Type.EmptyTypes) is { } constructor && !constructor.IsDefined(typeof(NotImplementedAttribute), false))
				.Where(t => !t.IsDefined(typeof(NotImplementedAttribute), false))
				// With its own key, GroupItem throws while it loads, until it is ported (https://github.com/unoplatform/uno/issues/26520).
				.Where(t => t != typeof(GroupItem))
				// With its own key, CalendarViewDayItem adds its template again on every measure, until its chrome inserts it at index 0.
				.Where(t => t != typeof(CalendarViewDayItem))
				.Select(t => (Control)Activator.CreateInstance(t))
				// The style can also come from the DefaultStyleResourceUri that the instance sets.
				.Where(c => Style.GetDefaultStyleForInstance(c, c.GetType()) is not null)
				.ToArray();
			Assert.IsTrue(controls.Any(c => c is Button));
			Assert.IsTrue(controls.Any(c => c is NumberBox));

			var mismatches = controls
				.Select(c => (Type: c.GetType(), Key: defaultStyleKey.GetValue(c) as Type))
				.Where(x => x.Key != x.Type)
				.Select(x => $"{x.Type.Name} uses {x.Key?.Name ?? "no key"}")
				.ToArray();

			Assert.IsTrue(mismatches.Length == 0, string.Join(", ", mismatches));
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21469")]
		public async Task When_DefaultStyleResourceUri_And_Style_Without_BasedOn()
		{
			var SUT = XamlHelper.LoadXaml<Grid>("""
				<Grid xmlns:controls="using:Microsoft.UI.Xaml.Controls">
				<Grid.Resources>
					<Style TargetType="controls:TabView">
						<Setter Property="Background" Value="Pink" />
					</Style>
				</Grid.Resources>
				<controls:TabView HorizontalAlignment="Stretch" VerticalAlignment="Stretch">
					<controls:TabViewItem Header="Home" IsClosable="False">
						<controls:TabViewItem.IconSource>
							<controls:SymbolIconSource Symbol="Home" />
						</controls:TabViewItem.IconSource>
					</controls:TabViewItem>
					<controls:TabViewItem Header="Document 1">
					</controls:TabViewItem>
					<controls:TabViewItem Header="Document 2">
						<controls:TabViewItem.IconSource>
							<controls:SymbolIconSource Symbol="Document" />
						</controls:TabViewItem.IconSource>
					</controls:TabViewItem>
					<controls:TabViewItem Header="Document 3">
						<controls:TabViewItem.IconSource>
							<controls:SymbolIconSource Symbol="Document" />
						</controls:TabViewItem.IconSource>
					</controls:TabViewItem>
				</controls:TabView>
			</Grid>
			
			""");
			await UITestHelper.Load(SUT);

			var tabView = SUT.Children.OfType<TabView>().First();
			Assert.AreEqual(Colors.Pink, ((SolidColorBrush)tabView.Background).Color);
			Assert.IsNotNull(VisualTreeUtils.FindVisualChildByName(tabView, "TabContainerGrid"));
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21469")]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_DefaultStyleResourceUri_And_Derived_Control()
		{
			var SUT = XamlHelper.LoadXaml<Grid>("""
				<Grid xmlns:controls="using:Microsoft.UI.Xaml.Controls" xmlns:local="using:Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml">
				<Grid.Resources>
					<Style TargetType="local:DerivedTabView">
						<Setter Property="Background" Value="Pink" />
					</Style>
				</Grid.Resources>
				<local:DerivedTabView HorizontalAlignment="Stretch" VerticalAlignment="Stretch">
					<controls:TabViewItem Header="Home" IsClosable="False">
						<controls:TabViewItem.IconSource>
							<controls:SymbolIconSource Symbol="Home" />
						</controls:TabViewItem.IconSource>
					</controls:TabViewItem>
					<controls:TabViewItem Header="Document 1">
					</controls:TabViewItem>
					<controls:TabViewItem Header="Document 2">
						<controls:TabViewItem.IconSource>
							<controls:SymbolIconSource Symbol="Document" />
						</controls:TabViewItem.IconSource>
					</controls:TabViewItem>
					<controls:TabViewItem Header="Document 3">
						<controls:TabViewItem.IconSource>
							<controls:SymbolIconSource Symbol="Document" />
						</controls:TabViewItem.IconSource>
					</controls:TabViewItem>
				</local:DerivedTabView>
			</Grid>
			
			""");
			await UITestHelper.Load(SUT);
			var tabView = SUT.Children.OfType<DerivedTabView>().First();
			Assert.AreEqual(Colors.Pink, ((SolidColorBrush)tabView.Background).Color);
			Assert.IsNotNull(VisualTreeUtils.FindVisualChildByName(tabView, "TabContainerGrid"));
		}
	}

	public partial class DerivedTabView : TabView { }
}
