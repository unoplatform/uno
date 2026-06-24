using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.Extensions;
using Uno.UI.Helpers;
using Uno.UI.RuntimeTests.Helpers;
using Windows_UI_Xaml_Controls;
using static Private.Infrastructure.TestServices;
using Uno.UI.Extensions;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public partial class Given_ContentControl
	{
		private ResourceDictionary _testsResources;

		public DataTemplate DataContextBindingDataTemplate => _testsResources["DataContextBindingDataTemplate"] as DataTemplate;
		public DataTemplate ContentControlComboTemplate => _testsResources["ContentControlComboTemplate"] as DataTemplate;

		private DataTemplate SelectableItemTemplateA => _testsResources["SelectableItemTemplateA"] as DataTemplate;
		private DataTemplate SelectableItemTemplateB => _testsResources["SelectableItemTemplateB"] as DataTemplate;
		private DataTemplate SelectableItemTemplateC => _testsResources["SelectableItemTemplateC"] as DataTemplate;

		// Commented types don't seem to use ContentTemplateSelector on UWP
		private static readonly ActivatableType[] _contentControlStyledDerivedTypes =
		{
			new(typeof(Button)),
			//new(typeof(AppBarButton)),
			//new(typeof(AppBar)),
			//new(typeof(CommandBar)),
			//new(typeof(SplitButton)),
			new(typeof(RepeatButton)),
			new(typeof(ToggleButton)),
			//new(typeof(AppBarToggleButton)),
			new(typeof(CheckBox)),
			new(typeof(RadioButton)),
			//new(typeof(SplitButton)),
			//new(typeof(ToggleSplitButton)),
			new(typeof(DropDownButton)),
		};

		public IEnumerable<ContentControl> DerivedStyledControlsInstances => _contentControlStyledDerivedTypes.Select(t => Activator.CreateInstance(t.Type) as ContentControl);

		[TestInitialize]
		public void Init()
		{
			_testsResources = new TestsResources();
		}

		private const DynamicallyAccessedMemberTypes ActivatorRequirements = DynamicallyAccessedMemberTypes.PublicParameterlessConstructor;

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(typeof(Grid))]
		[DataRow(typeof(StackPanel))]
		[DataRow(typeof(Border))]
		[DataRow(typeof(ContentPresenter))]
		public async Task When_SelfLoading([DynamicallyAccessedMembers(ActivatorRequirements)] Type type)
		{
			// Keep PreserveMetadata() calls in sync with the types in [DataRow] above.
			PreserveMetadata(typeof(Grid));
			PreserveMetadata(typeof(StackPanel));
			PreserveMetadata(typeof(Border));
			PreserveMetadata(typeof(ContentPresenter));

			var control = (FrameworkElement)Activator.CreateInstance(type);

			control.Width = 200;
			control.Height = 200;

			await UITestHelper.Load(control);

			static void PreserveMetadata([DynamicallyAccessedMembers(ActivatorRequirements)] Type type)
			{
			}
		}

		[TestMethod]
		public async Task When_Binding_Within_Control_Template()
		{
			var contentControl = new ContentControl
			{
				ContentTemplate = DataContextBindingDataTemplate,
			}.Apply(cc => cc.SetBinding(ContentControl.ContentProperty, new Binding()));

			var grid = new Grid()
			{
				DataContext = new ViewModel(),
			};

			grid.Children.Add(contentControl);
			TestServices.WindowHelper.WindowContent = grid;

			await TestServices.WindowHelper.WaitForLoaded(grid);

			var tb = grid.FindFirstDescendant<TextBlock>();

			Assert.IsNotNull(tb);

			await TestServices.WindowHelper.WaitFor(() => tb.Text == "Steve");
		}

		[TestMethod]
		public async Task When_ContentTemplateSelector_And_Default_Style()
		{
			var items = new[] { "item 1", "item 2", "item 3" };
			foreach (var control in DerivedStyledControlsInstances)
			{
				var templateSelector = new Given_ListViewBase.KeyedTemplateSelector
				{
					Templates =
					{
						{ items[0], SelectableItemTemplateA },
						{ items[1], SelectableItemTemplateB },
						{ items[2], SelectableItemTemplateC },
					}
				};

				control.ContentTemplateSelector = templateSelector;
				control.Content = "Dummy";

				WindowHelper.WindowContent = control;
				await WindowHelper.WaitForLoaded(control);
				control.Content = items[0];
				var text1 = await WindowHelper.WaitForNonNull(() => control.FindFirstDescendant<TextBlock>(tb => tb.Name == "TextBlockInTemplate"), message: $"Template selector not applied for {control.GetType()}");
				Assert.AreEqual("Selectable A", text1.Text, $"Template selector not applied for {control.GetType()}");

				control.Content = items[1];
				var text2 = await WindowHelper.WaitForNonNull(() => control.FindFirstDescendant<TextBlock>(tb => tb.Name == "TextBlockInTemplate"));
				Assert.AreEqual("Selectable B", text2.Text);

				control.Content = items[2];
				var text3 = await WindowHelper.WaitForNonNull(() => control.FindFirstDescendant<TextBlock>(tb => tb.Name == "TextBlockInTemplate"));
				Assert.AreEqual("Selectable C", text3.Text);
			}
		}


		[TestMethod]
		public async Task When_ContentTemplateSelector_And_Default_Style_And_Uwp()
		{
			using var _ = StyleHelper.UseUwpStyles();
			await When_ContentTemplateSelector_And_Default_Style();
		}

		[TestMethod]
		public async Task When_Template_Applied_On_Loading_DataContext_Propagation()
		{
			var page = new Template_Loading_DataContext_Page();
			WindowHelper.WindowContent = page;
			await WindowHelper.WaitForLoaded(page);
			var comboBox = page.SpawnedButtonHost.PseudoContent as ComboBox;

			var dataContextChangedCounter = 0;
			var itemsSourceChangedCounter = 0;
			comboBox.DataContextChanged += (_, __) => dataContextChangedCounter++;
			comboBox.RegisterPropertyChangedCallback(ItemsControl.ItemsSourceProperty, (_, __) => itemsSourceChangedCounter++);

			page.SpawnedButtonHost.SpawnButton();
			Assert.IsNotNull(comboBox);

			await WindowHelper.WaitForLoaded(comboBox);
			Assert.AreEqual("Froot", comboBox.SelectedItem);
			Assert.AreEqual(1, dataContextChangedCounter);
			Assert.AreEqual(1, itemsSourceChangedCounter);
		}

		[TestMethod]
		public async Task When_Content_Set_Null_ComboBox()
		{
			var contentControl = new ContentControl
			{
				ContentTemplate = ContentControlComboTemplate,
			}.Apply(cc => cc.SetBinding(ContentControl.ContentProperty, new Binding()));

			var grid = new Grid()
			{
				DataContext = new ViewModel()
			};

			grid.Children.Add(contentControl);
			WindowHelper.WindowContent = grid;

			await WindowHelper.WaitForLoaded(grid);

			var comboBox = grid.FindFirstDescendant<ComboBox>();


			Assert.IsNotNull(comboBox);
			Assert.HasCount(3, comboBox.Items);

			contentControl.Content = null;

			Assert.HasCount(3, comboBox.Items);
			Assert.AreEqual(1, comboBox.SelectedIndex);
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_FindName_ContentControl_Without_ContentTemplate()
		{
			var sut = new ContentControl
			{
				Width = 100,
				Height = 100,
				Content = new TextBox()
			};

			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);

			Assert.IsNotNull(sut.FindName("ContentElement"));
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_FindName_ContentControl_With_ContentTemplate()
		{
			var sut = new ContentControl
			{
				Width = 100,
				Height = 100,
				Content = new TextBox(),
				ContentTemplate = new DataTemplate(null, (_, _) => new TextBlock())
			};

			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);

			Assert.IsNull(sut.FindName("ContentElement"));
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		public void When_Default_ContentAlignment_Is_Center()
		{
			// Guards the WinUI-correct Center/Center default after the removal of the
			// UseLegacyContentAlignment flag, which used to opt into a Left/Top default (BC45).
			var sut = new ContentControl();

			Assert.AreEqual(HorizontalAlignment.Center, sut.HorizontalContentAlignment);
			Assert.AreEqual(VerticalAlignment.Center, sut.VerticalContentAlignment);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Default_Template_Then_Content_Is_Hosted_By_ContentPresenter()
		{
			// A ContentControl without an explicit Template gets the one from its default style, so Content is hosted by a
			// ContentPresenter rather than parented directly (#2163, removal of the ContentPresenter bypass).
			var content = new Border { Width = 50, Height = 50 };
			var sut = new ContentControl { Content = content };

			await UITestHelper.Load(sut);

			var presenter = VisualTreeHelper.GetChild(sut, 0) as ContentPresenter;
			Assert.IsNotNull(presenter, "ContentControl should host its content through a ContentPresenter.");
			Assert.AreEqual(content, presenter.Content);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_ContentTemplate_Then_ContentTemplateRoot_Is_Reported_By_Presenter()
		{
			// ContentTemplateRoot is WinUI API on ContentControl; the ContentPresenter of the applied
			// template reports the root it materialized (#2163).
			var sut = new ContentControl
			{
				Content = "Asd",
				ContentTemplate = XamlHelper.LoadXaml<DataTemplate>("""
					<DataTemplate>
						<Border x:Name="TemplateRoot" Width="50" Height="50" />
					</DataTemplate>
				"""),
			};

			await UITestHelper.Load(sut);

			var presenter = VisualTreeHelper.GetChild(sut, 0) as ContentPresenter;
			Assert.IsNotNull(presenter);
			Assert.AreEqual(VisualTreeHelper.GetChild(presenter, 0), sut.ContentTemplateRoot);
			Assert.AreEqual("TemplateRoot", (sut.ContentTemplateRoot as FrameworkElement)?.Name);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_ContentTemplate_Cleared_Then_ContentTemplateRoot_Is_Cleared()
		{
			// The presenter must not leave a stale root behind on its templated parent (#2163).
			var sut = new ContentControl
			{
				Content = "Asd",
				ContentTemplate = XamlHelper.LoadXaml<DataTemplate>("""
					<DataTemplate>
						<Border Width="50" Height="50" />
					</DataTemplate>
				"""),
			};

			await UITestHelper.Load(sut);
			Assert.IsInstanceOfType(sut.ContentTemplateRoot, typeof(Border));

			sut.ContentTemplate = null;
			await WindowHelper.WaitForIdle();

			Assert.IsNotInstanceOfType(sut.ContentTemplateRoot, typeof(Border));
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_And_UIElement_Content_Then_Content_Is_Child()
		{
			var content = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
			var sut = new BareContentControl { Content = content };
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);

			Assert.IsNull(sut.Template);
			Assert.AreEqual(1, VisualTreeHelper.GetChildrenCount(sut));
			Assert.AreSame(content, VisualTreeHelper.GetChild(sut, 0));
			Assert.AreEqual(400, content.ActualWidth);
			Assert.AreEqual(80, content.ActualHeight);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_CheckBox_And_UIElement_Content_Then_Content_Is_Child()
		{
			var page = new ContentControl_NoTemplate_CheckBox();

			await UITestHelper.Load(page);

			var sut = page.SUT;
			var content = page.SUTContent;
			Assert.IsNull(sut.Template);
			Assert.AreEqual(1, VisualTreeHelper.GetChildrenCount(sut));
			Assert.AreSame(content, VisualTreeHelper.GetChild(sut, 0));
			Assert.AreEqual(400, content.ActualWidth);
			Assert.AreEqual(80, content.ActualHeight);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_And_String_Content_Then_Default_Visuals()
		{
			// As on WinUI, the default visuals are a Grid with a TextBlock bound to the DataContext, not to the Content.
			var sut = new BareContentControl { Content = "Asd" };
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);

			Assert.AreEqual(1, VisualTreeHelper.GetChildrenCount(sut));
			var grid = VisualTreeHelper.GetChild(sut, 0) as Grid;
			Assert.IsNotNull(grid);
			var textBlock = grid.Children.Single() as TextBlock;
			Assert.IsNotNull(textBlock);
			Assert.AreEqual("", textBlock.Text);

			sut.DataContext = "Context";
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("Context", textBlock.Text);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_And_String_Then_UIElement_Content_Then_Default_Template_Kept()
		{
			// As on WinUI, the default visuals of non-UI content come from a template stored in Template,
			// so later UIElement content is not shown.
			var sut = new BareContentControl { Content = "Asd" };
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);

			Assert.IsNotNull(sut.Template);
			var grid = VisualTreeHelper.GetChild(sut, 0) as Grid;
			Assert.IsNotNull(grid);

			var content = new Border();
			sut.Content = content;
			await WindowHelper.WaitForIdle();
			sut.UpdateLayout();

			Assert.AreEqual(1, VisualTreeHelper.GetChildrenCount(sut));
			Assert.AreSame(grid, VisualTreeHelper.GetChild(sut, 0));
			Assert.IsNull(VisualTreeHelper.GetParent(content));
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_And_String_Content_Then_Style_Template_Applies()
		{
			// The default template must not block a Template that comes from a style set later.
			var sut = new BareContentControl { Content = "Asd" };
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);
			Assert.IsInstanceOfType(VisualTreeHelper.GetChild(sut, 0), typeof(Grid));

			var style = new Style(typeof(ContentControl));
			style.Setters.Add(new Setter(Control.TemplateProperty, XamlHelper.LoadXaml<ControlTemplate>("""
				<ControlTemplate TargetType="ContentControl">
					<ContentPresenter />
				</ControlTemplate>
			""")));
			sut.Style = style;
			await WindowHelper.WaitForIdle();
			sut.UpdateLayout();

			var presenter = VisualTreeHelper.GetChild(sut, 0) as ContentPresenter;
			Assert.IsNotNull(presenter);
			Assert.AreEqual("Asd", presenter.Content);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_String_Content_And_ApplyTemplate_Before_Load_Then_Default_Style_Template_Applies()
		{
			// ApplyTemplate before the control is in the tree must not keep it from getting its default style's template.
			var sut = new Button { Content = "OK" };
			sut.ApplyTemplate();

			await UITestHelper.Load(sut);

			var presenter = FindContentPresenter(sut);
			Assert.IsNotNull(presenter, "The Button template should host the content in a ContentPresenter.");
			Assert.AreEqual("OK", presenter.Content);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_String_Content_And_ContentTemplate_Before_Load_Then_ListViewItem_Template_Applies()
		{
			var sut = new ListViewItem { Content = "Item" };
			sut.ContentTemplate = XamlHelper.LoadXaml<DataTemplate>("""
				<DataTemplate>
					<TextBlock Text="{Binding}" />
				</DataTemplate>
			""");

			await UITestHelper.Load(sut);

			var presenter = FindContentPresenter(sut);
			Assert.IsNotNull(presenter, "The ListViewItem template should host the content in a ContentPresenter.");
			Assert.AreEqual("Item", presenter.Content);
		}

		private static ContentPresenter FindContentPresenter(DependencyObject root)
		{
			for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
			{
				var child = VisualTreeHelper.GetChild(root, i);
				if (child is ContentPresenter presenter)
				{
					return presenter;
				}

				if (FindContentPresenter(child) is { } found)
				{
					return found;
				}
			}

			return null;
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_And_UIElement_Then_String_Content_Then_Default_Visuals()
		{
			var content = new Border();
			var sut = new BareContentControl { Content = content };
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);
			Assert.AreSame(content, VisualTreeHelper.GetChild(sut, 0));

			sut.Content = "Asd";
			sut.UpdateLayout();

			Assert.IsNull(VisualTreeHelper.GetParent(content));
			Assert.IsNotNull(sut.Template);
			Assert.AreEqual(1, VisualTreeHelper.GetChildrenCount(sut));
			var grid = VisualTreeHelper.GetChild(sut, 0) as Grid;
			Assert.IsNotNull(grid);
			Assert.IsInstanceOfType(grid.Children.Single(), typeof(TextBlock));
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_Template_Changes_And_UIElement_DataContext_Then_DataContext_Stays_In_Tree()
		{
			// An unset Content reads as the DataContext when there's a ContentTemplate.
			var sut = new ContentControl { ContentTemplate = XamlHelper.LoadXaml<DataTemplate>("<DataTemplate><Border /></DataTemplate>") };
			var view = new Grid { Width = 50, Height = 50, Children = { sut } };
			view.DataContext = view;
			var host = new Border { Child = view };

			await UITestHelper.Load(host);

			sut.Template = CreateContentPresenterTemplate();
			sut.UpdateLayout();

			Assert.AreSame(host, VisualTreeHelper.GetParent(view));
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_Template_Changes_And_UIElement_Content_Then_Content_Is_Detached()
		{
			var content = new Border();
			var sut = new BareContentControl { Content = content };
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);
			Assert.AreSame(sut, VisualTreeHelper.GetParent(content));

			ContentPresenter previous = null;
			for (var i = 0; i < 2; i++)
			{
				sut.Template = CreateContentPresenterTemplate();
				Assert.IsNull(VisualTreeHelper.GetParent(content), "Detached when a template is set.");

				sut.UpdateLayout();
				var presenter = VisualTreeHelper.GetChild(sut, 0) as ContentPresenter;
				Assert.IsNotNull(presenter);
				Assert.AreNotSame(previous, presenter);
				Assert.AreSame(presenter, VisualTreeHelper.GetParent(content));
				previous = presenter;
			}

			sut.Template = null;
			Assert.IsNull(VisualTreeHelper.GetParent(content), "Detached when the template is cleared.");
			Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(previous));

			sut.UpdateLayout();
			Assert.AreEqual(1, VisualTreeHelper.GetChildrenCount(sut));
			Assert.AreSame(sut, VisualTreeHelper.GetParent(content));
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_No_Template_And_UIElement_Content_Has_Parent_Then_Content_Is_Moved()
		{
			// WinUI's Content setter throws for an element that already has a parent; Uno moves it.
			var content = new Border();
			var panel = new StackPanel { Children = { content } };
			var sut = new BareContentControl { Content = content };
			var host = new Grid { Width = 400, Height = 80, Children = { panel, sut } };

			await UITestHelper.Load(host);

			Assert.AreSame(sut, VisualTreeHelper.GetParent(content));
			Assert.AreEqual(0, panel.Children.Count);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_And_Content_Changes_Then_OnContentChanged_Sees_Old_Child_Removed()
		{
			var first = new Border();
			var second = new Border();
			var sut = new ContentChangedContentControl { Content = first };
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);
			Assert.AreSame(first, VisualTreeHelper.GetChild(sut, 0));

			var calls = 0;
			sut.ContentChangedCallback = (oldContent, newContent) =>
			{
				calls++;
				Assert.AreSame(first, oldContent);
				Assert.AreSame(second, newContent);
				Assert.AreSame(second, sut.Content);
				Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(sut));
				Assert.IsNull(VisualTreeHelper.GetParent(first));
			};
			sut.Content = second;

			Assert.AreEqual(1, calls);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_And_Content_Changes_While_Unloaded_Then_Child_Follows()
		{
			var first = new Border();
			var second = new Border();
			var sut = new BareContentControl { Content = first };
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);
			Assert.AreSame(first, VisualTreeHelper.GetChild(sut, 0));

			host.Child = null;
			await WindowHelper.WaitForIdle();

			sut.Content = second;
			Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(sut));
			Assert.IsNull(VisualTreeHelper.GetParent(first));

			host.Child = sut;
			sut.UpdateLayout();
			Assert.AreEqual(1, VisualTreeHelper.GetChildrenCount(sut));
			Assert.AreSame(second, VisualTreeHelper.GetChild(sut, 0));
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_Template_Cleared_While_Unloaded_Then_Content_Is_Child()
		{
			var content = new Border();
			var sut = new BareContentControl { Content = content, Template = CreateContentPresenterTemplate() };
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);
			Assert.IsInstanceOfType(VisualTreeHelper.GetChild(sut, 0), typeof(ContentPresenter));

			host.Child = null;
			await WindowHelper.WaitForIdle();

			sut.Template = null;
			Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(sut));
			Assert.IsNull(VisualTreeHelper.GetParent(content));

			host.Child = sut;
			sut.UpdateLayout();
			Assert.AreEqual(1, VisualTreeHelper.GetChildrenCount(sut));
			Assert.AreSame(content, VisualTreeHelper.GetChild(sut, 0));
		}

		private static ControlTemplate CreateContentPresenterTemplate() => XamlHelper.LoadXaml<ControlTemplate>("""
			<ControlTemplate TargetType="ContentControl">
				<ContentPresenter />
			</ControlTemplate>
		""");

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_And_Content_Changes_Then_Child_Follows()
		{
			var first = new Border();
			var second = new Border();
			var sut = new BareContentControl { Content = first };
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);
			Assert.AreSame(first, VisualTreeHelper.GetChild(sut, 0));

			sut.Content = second;
			await WindowHelper.WaitForIdle();
			sut.UpdateLayout();

			Assert.AreEqual(1, VisualTreeHelper.GetChildrenCount(sut));
			Assert.AreSame(second, VisualTreeHelper.GetChild(sut, 0));
			Assert.IsNull(VisualTreeHelper.GetParent(first));
			Assert.AreEqual(400, second.ActualWidth);

			sut.Content = null;
			await WindowHelper.WaitForIdle();
			sut.UpdateLayout();

			Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(sut));
			Assert.IsNull(VisualTreeHelper.GetParent(second));
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_And_String_Content_Then_Default_Visuals_Properties()
		{
			var sut = new BareContentControl { Content = "Asd" };
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);

			var grid = VisualTreeHelper.GetChild(sut, 0) as Grid;
			Assert.IsNotNull(grid);
			var textBlock = grid.Children.Single() as TextBlock;
			Assert.IsNotNull(textBlock);
			Assert.AreEqual(HorizontalAlignment.Left, textBlock.HorizontalAlignment);
			Assert.AreEqual(VerticalAlignment.Top, textBlock.VerticalAlignment);
			Assert.AreEqual(TextAlignment.Left, textBlock.TextAlignment);
			Assert.AreEqual(TextWrapping.NoWrap, textBlock.TextWrapping);

			var background = new SolidColorBrush(Microsoft.UI.Colors.Red);
			sut.Background = background;
			sut.UpdateLayout();

			Assert.AreSame(background, grid.Background);
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow("Other")]
		[DataRow(null)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_And_String_Content_Changes_Then_Default_Visuals_Kept(string newContent)
		{
			var sut = new BareContentControl { Content = "Asd" };
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);
			var grid = VisualTreeHelper.GetChild(sut, 0) as Grid;
			Assert.IsNotNull(grid);

			sut.Content = newContent;
			sut.UpdateLayout();

			Assert.AreEqual(1, VisualTreeHelper.GetChildrenCount(sut));
			Assert.AreSame(grid, VisualTreeHelper.GetChild(sut, 0));
			Assert.IsInstanceOfType(grid.Children.Single(), typeof(TextBlock));
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(true)]
		[DataRow(false)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_Then_ContentTemplate_Is_Ignored(bool useUIElement)
		{
			object content = useUIElement ? new Border() : "Asd";
			var sut = new BareContentControl
			{
				Content = content,
				ContentTemplate = XamlHelper.LoadXaml<DataTemplate>("""
					<DataTemplate>
						<StackPanel />
					</DataTemplate>
				"""),
			};
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);

			Assert.AreEqual(1, VisualTreeHelper.GetChildrenCount(sut));
			var child = VisualTreeHelper.GetChild(sut, 0);
			if (useUIElement)
			{
				Assert.AreSame(content, child);
			}
			else
			{
				Assert.IsInstanceOfType(child, typeof(Grid));
				Assert.IsInstanceOfType(((Grid)child).Children.Single(), typeof(TextBlock));
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(true)]
		[DataRow(false)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_Then_OnApplyTemplate_Called_Once(bool useUIElement)
		{
			var sut = new ApplyTemplateContentControl { Content = useUIElement ? new Border() : "Asd" };
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);

			Assert.AreEqual(1, sut.ApplyTemplateCount);
			Assert.IsFalse(sut.ApplyTemplate());
			Assert.AreEqual(1, sut.ApplyTemplateCount);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_And_UIElement_Content_Then_Layout_Properties_Are_Ignored()
		{
			var content = new Border();
			var sut = new BareContentControl
			{
				Content = content,
				Padding = new Thickness(10),
				BorderThickness = new Thickness(5),
				BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Green),
				HorizontalContentAlignment = HorizontalAlignment.Left,
				VerticalContentAlignment = VerticalAlignment.Top,
			};
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);

			Assert.AreEqual(400, content.ActualWidth);
			Assert.AreEqual(80, content.ActualHeight);
			var position = content.TransformToVisual(sut).TransformPoint(new Windows.Foundation.Point(0, 0));
			Assert.AreEqual(0, position.X);
			Assert.AreEqual(0, position.Y);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_And_UIElement_Content_Then_DataContext_And_FindName()
		{
			var content = new Border { Name = "Inner" };
			var sut = new BareContentControl { Content = content, DataContext = "Context" };
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);

			Assert.AreEqual("Context", content.DataContext);
			Assert.AreSame(content, sut.FindName("Inner"));
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_And_Null_Then_UIElement_Content_Then_Content_Is_Child()
		{
			var sut = new BareContentControl();
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);
			Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(sut));

			var content = new Border();
			sut.Content = content;
			sut.UpdateLayout();

			Assert.IsNull(sut.Template);
			Assert.AreEqual(1, VisualTreeHelper.GetChildrenCount(sut));
			Assert.AreSame(content, VisualTreeHelper.GetChild(sut, 0));
			Assert.AreEqual(400, content.ActualWidth);
			Assert.AreEqual(80, content.ActualHeight);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_No_Template_Then_Template_Set_Then_Content_Is_Presented()
		{
			var content = new Border();
			var sut = new BareContentControl { Content = content };
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);
			Assert.AreSame(content, VisualTreeHelper.GetChild(sut, 0));

			sut.Template = XamlHelper.LoadXaml<ControlTemplate>("""
				<ControlTemplate TargetType="ContentControl">
					<ContentPresenter />
				</ControlTemplate>
			""");
			await WindowHelper.WaitForIdle();
			sut.UpdateLayout();

			var presenter = VisualTreeHelper.GetChild(sut, 0) as ContentPresenter;
			Assert.IsNotNull(presenter);
			Assert.AreSame(presenter, VisualTreeHelper.GetParent(content));
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(false)]
		[DataRow(true)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27613")]
		public async Task When_Default_Template_And_UIElement_Content_Then_Content_At_Desired_Size_TopLeft(bool useSubclass)
		{
			var content = new Border { Width = 50, Height = 50 };
			var sut = useSubclass ? new DerivedContentControl() : new ContentControl();
			sut.Content = content;
			var host = new Border { Width = 400, Height = 80, Child = sut };

			await UITestHelper.Load(host);

			Assert.IsNotNull(sut.Template);
			var presenter = VisualTreeHelper.GetChild(sut, 0) as ContentPresenter;
			Assert.IsNotNull(presenter);
			Assert.AreSame(presenter, VisualTreeHelper.GetParent(content));
			Assert.AreEqual(50, content.ActualWidth);
			Assert.AreEqual(50, content.ActualHeight);

			var position = content.TransformToVisual(sut).TransformPoint(new Windows.Foundation.Point(0, 0));
			Assert.AreEqual(0, position.X);
			Assert.AreEqual(0, position.Y);
		}

		public partial class DerivedContentControl : ContentControl
		{
		}

		public partial class BareContentControl : ContentControl
		{
			// No style exists for this type, so the control gets no template.
			public BareContentControl() => DefaultStyleKey = typeof(BareContentControl);
		}

		public partial class ApplyTemplateContentControl : BareContentControl
		{
			public int ApplyTemplateCount { get; private set; }

			protected override void OnApplyTemplate()
			{
				base.OnApplyTemplate();
				ApplyTemplateCount++;
			}
		}

		public partial class ContentChangedContentControl : BareContentControl
		{
			public Action<object, object> ContentChangedCallback { get; set; }

			protected override void OnContentChanged(object oldContent, object newContent)
			{
				base.OnContentChanged(oldContent, newContent);
				ContentChangedCallback?.Invoke(oldContent, newContent);
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/11926")]
		public async Task When_ListView_ItemTemplate_DataContext_Preserved_After_ContentTemplate_Change()
		{
			var expectedItems = new[] { "Apple", "Banana", "Cherry" };
			var viewModel = new ListViewDataContextViewModel { Items = expectedItems };

			ListView capturedListView = null;

			// DynamicDataTemplate is used (instead of the Uno-only `new DataTemplate(Func)`)
			// so the test also compiles against native WinUI.
			using var listViewItemTemplate = new DynamicDataTemplate(() =>
			{
				var border = new Border();
				border.SetBinding(FrameworkElement.DataContextProperty, new Binding());
				var tb = new TextBlock();
				tb.SetBinding(TextBlock.TextProperty, new Binding());
				border.Child = tb;
				return border;
			});

			using var listViewTemplate = new DynamicDataTemplate(() =>
			{
				var lv = new ListView();
				capturedListView = lv;
				lv.SetBinding(ItemsControl.ItemsSourceProperty, new Binding { Path = new PropertyPath("Items") });
				lv.ItemTemplate = listViewItemTemplate.Value;
				return lv;
			});

			using var itemsControlItemTemplate = new DynamicDataTemplate(() =>
			{
				var tb = new TextBlock();
				tb.SetBinding(TextBlock.TextProperty, new Binding());
				return tb;
			});

			using var itemsControlTemplate = new DynamicDataTemplate(() =>
			{
				var ic = new ItemsControl();
				ic.SetBinding(ItemsControl.ItemsSourceProperty, new Binding { Path = new PropertyPath("Items") });
				ic.ItemTemplate = itemsControlItemTemplate.Value;
				return ic;
			});

			var contentControl = new ContentControl
			{
				HorizontalAlignment = HorizontalAlignment.Stretch,
				HorizontalContentAlignment = HorizontalAlignment.Stretch,
				ContentTemplate = listViewTemplate.Value,
			};
			contentControl.SetBinding(ContentControl.ContentProperty, new Binding());

			var grid = new Grid { DataContext = viewModel };
			grid.Children.Add(contentControl);

			WindowHelper.WindowContent = grid;
			try
			{
				await WindowHelper.WaitForLoaded(grid);
				await WindowHelper.WaitForIdle();

				capturedListView = await WindowHelper.WaitForNonNull(
					() => capturedListView,
					message: "ListView should have been created by template");
				await WindowHelper.WaitFor(() => capturedListView.Items.Count == 3, message: "ListView should have 3 items initially");

				// Switch to ItemsControl template
				contentControl.ContentTemplate = itemsControlTemplate.Value;
				await WindowHelper.WaitForIdle();

				// Switch back to ListView template — captures a fresh ListView reference
				capturedListView = null;
				contentControl.ContentTemplate = listViewTemplate.Value;
				await WindowHelper.WaitForIdle();

				capturedListView = await WindowHelper.WaitForNonNull(
					() => capturedListView,
					message: "ListView should have been recreated by template");
				await WindowHelper.WaitFor(() => capturedListView.Items.Count == 3, message: "ListView should still have 3 items after template switch");

				// Each container's DataContext should still be the original string item, not the ViewModel
				for (int i = 0; i < expectedItems.Length; i++)
				{
					var index = i;
					var container = await WindowHelper.WaitForNonNull(
						() => capturedListView.ContainerFromIndex(index) as ListViewItem,
						message: $"Container {index} should exist after template switch");
					Assert.AreEqual(
						expectedItems[index],
						container.DataContext,
						$"Item[{index}] DataContext was altered. Expected '{expectedItems[index]}' but got: {container.DataContext?.GetType().Name}: '{container.DataContext}'");
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/11926")]
		public async Task When_ItemsControl_Items_Order_Preserved_After_ContentTemplate_Toggle()
		{
			var expectedItems = new[] { "First", "Second", "Third" };
			var viewModel = new ListViewDataContextViewModel { Items = expectedItems };

			ItemsControl capturedItemsControl = null;

			using var listViewItemTemplate = new DynamicDataTemplate(() =>
			{
				var tb = new TextBlock();
				tb.SetBinding(TextBlock.TextProperty, new Binding());
				return tb;
			});

			using var listViewTemplate = new DynamicDataTemplate(() =>
			{
				var lv = new ListView();
				lv.SetBinding(ItemsControl.ItemsSourceProperty, new Binding { Path = new PropertyPath("Items") });
				lv.ItemTemplate = listViewItemTemplate.Value;
				return lv;
			});

			using var itemsControlItemTemplate = new DynamicDataTemplate(() =>
			{
				var tb = new TextBlock();
				tb.SetBinding(TextBlock.TextProperty, new Binding());
				return tb;
			});

			using var itemsControlTemplate = new DynamicDataTemplate(() =>
			{
				var ic = new ItemsControl();
				capturedItemsControl = ic;
				ic.SetBinding(ItemsControl.ItemsSourceProperty, new Binding { Path = new PropertyPath("Items") });
				ic.ItemTemplate = itemsControlItemTemplate.Value;
				return ic;
			});

			var contentControl = new ContentControl
			{
				HorizontalAlignment = HorizontalAlignment.Stretch,
				HorizontalContentAlignment = HorizontalAlignment.Stretch,
				ContentTemplate = listViewTemplate.Value,
			};
			contentControl.SetBinding(ContentControl.ContentProperty, new Binding());

			var grid = new Grid { DataContext = viewModel };
			grid.Children.Add(contentControl);

			WindowHelper.WindowContent = grid;
			try
			{
				await WindowHelper.WaitForLoaded(grid);
				await WindowHelper.WaitForIdle();

				// Switch to ItemsControl template
				capturedItemsControl = null;
				contentControl.ContentTemplate = itemsControlTemplate.Value;
				await WindowHelper.WaitForIdle();

				capturedItemsControl = await WindowHelper.WaitForNonNull(
					() => capturedItemsControl,
					message: "ItemsControl should have been created");
				await WindowHelper.WaitFor(() => capturedItemsControl.Items.Count == 3, message: "ItemsControl should have 3 items");

				// Toggle back and forth (2x as described in the issue)
				contentControl.ContentTemplate = listViewTemplate.Value;
				await WindowHelper.WaitForIdle();

				capturedItemsControl = null;
				contentControl.ContentTemplate = itemsControlTemplate.Value;
				await WindowHelper.WaitForIdle();

				capturedItemsControl = await WindowHelper.WaitForNonNull(
					() => capturedItemsControl,
					message: "ItemsControl should have been recreated after double toggle");
				await WindowHelper.WaitFor(() => capturedItemsControl.Items.Count == 3, message: "ItemsControl should have 3 items after double toggle");

				// Issue #11926 reverses the *rendered* order after toggling. Items mirrors ItemsSource
				// (always source order), so assert on realized item visuals to actually catch a reversal.
				// Wait until all visuals are realized AND their text bindings resolved, capturing the
				// snapshot in the same tick so the assertion can't observe a half-bound (empty-text) state.
				string[] realizedTexts = null;
				await WindowHelper.WaitFor(
					() =>
					{
						var texts = GetRealizedTextBlocks(capturedItemsControl).Select(tb => tb.Text).ToArray();
						if (texts.Length != expectedItems.Length || texts.Any(string.IsNullOrEmpty))
						{
							return false;
						}

						realizedTexts = texts;
						return true;
					},
					message: "ItemsControl should realize all item visuals with bound text after double toggle");

				Assert.IsNotNull(realizedTexts);
				CollectionAssert.AreEqual(
					expectedItems,
					realizedTexts,
					$"Item visual order must be preserved. Expected [{string.Join(", ", expectedItems)}] but got [{string.Join(", ", realizedTexts)}]");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		private static IEnumerable<TextBlock> GetRealizedTextBlocks(DependencyObject root)
		{
			var count = VisualTreeHelper.GetChildrenCount(root);
			for (var i = 0; i < count; i++)
			{
				var child = VisualTreeHelper.GetChild(root, i);
				if (child is TextBlock tb)
				{
					yield return tb;
				}
				else
				{
					foreach (var nested in GetRealizedTextBlocks(child))
					{
						yield return nested;
					}
				}
			}
		}

		private class SignInViewModel
		{
			public string UserName { get; set; } = "Steve";
		}

		public sealed class Item
		{
			public string DisplayName { get; init; }
		}

		private class ViewModel
		{
			public SignInViewModel SignIn { get; set; } = new SignInViewModel();

			List<Item> _items = new()
			{
				new Item { DisplayName = "Test1" },
				new Item { DisplayName = "Test2" },
				new Item { DisplayName = "Test3" },
			};

			public IEnumerable<Item> Items => _items;

			public int SelectedIndex { get; set; } = 1;
		}

		private class ListViewDataContextViewModel
		{
			public string[] Items { get; set; }
		}
	}

	struct ActivatableType
	{
		private const DynamicallyAccessedMemberTypes ActivatableRequirements = DynamicallyAccessedMemberTypes.PublicParameterlessConstructor;

		[DynamicallyAccessedMembers(ActivatableRequirements)]
		public Type Type { get; }

		public ActivatableType([DynamicallyAccessedMembers(ActivatableRequirements)] Type type)
		{
			this.Type = type;
		}
	}
}
