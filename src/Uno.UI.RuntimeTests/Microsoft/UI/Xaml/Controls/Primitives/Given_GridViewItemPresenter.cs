#if HAS_UNO
#nullable enable

using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.UI;
using static Private.Infrastructure.TestServices;

#if HAS_INPUT_INJECTOR
using Uno.UI.DevTools.Input;
using Windows.UI.Input.Preview.Injection;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_GridViewItemPresenter
{
	// The implicit GridViewItem style still uses the expanded template, so opt into WinUI's presenter-based one.
	private static Style DefaultStyle => (Style)Application.Current.Resources["DefaultGridViewItemStyle"];

	[TestInitialize]
	public void Init() => ListViewBaseItemPresenter.ClearIsRoundedListViewBaseItemChromeEnabledCache();

	[TestCleanup]
	public void Cleanup() => ListViewBaseItemPresenter.ClearIsRoundedListViewBaseItemChromeEnabledCache();

	[TestMethod]
	public async Task When_Default_GridViewItem_Template_Root_Is_Rounded_Presenter()
	{
		var (_, item, presenter) = await CreateGridView();

		Assert.IsInstanceOfType(presenter, typeof(ListViewItemPresenter), "The default GridViewItem style roots on ListViewItemPresenter");
		Assert.AreEqual(new CornerRadius(4), presenter.CornerRadius);
		Assert.AreEqual(ListViewItemPresenterCheckMode.Overlay, ((ListViewItemPresenter)presenter).CheckMode);
		Assert.IsTrue(item.AllowDrop, "WinUI's DefaultGridViewItemStyle sets AllowDrop");
		Assert.AreSame(presenter, item.GetGridViewItemChromeNoRef());
	}

	[TestMethod]
	public async Task When_Implicit_GridViewItem_Style_Roots_On_Presenter()
	{
		var grid = new GridView { Width = 400, Height = 300, ItemsSource = new[] { "Item 0" } };
		WindowHelper.WindowContent = grid;
		await WindowHelper.WaitForLoaded(grid);
		await WindowHelper.WaitForIdle();

		var item = (GridViewItem)grid.ContainerFromIndex(0);
		Assert.IsInstanceOfType(VisualTreeHelper.GetChild(item, 0), typeof(ListViewItemPresenter));
		Assert.IsTrue(item.AllowDrop, "WinUI's DefaultGridViewItemStyle sets AllowDrop");
	}

	[TestMethod]
	[PlatformSensitive]
	public async Task When_Implicit_GridViewItem_Selected_In_Multiple_Mode_Then_Chrome_Drawn()
	{
		var grid = new GridView
		{
			SelectionMode = ListViewSelectionMode.Multiple,
			ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
				"""
				<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
					<Border Width="100" Height="100"><TextBlock Text="{Binding}" /></Border>
				</DataTemplate>
				"""),
			ItemsSource = new[] { "Item 0", "Item 1" },
		};
		var root = new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.White), Padding = new Thickness(10), Child = grid };
		WindowHelper.WindowContent = root;
		await WindowHelper.WaitForLoaded(grid);

		var item = (GridViewItem)grid.ContainerFromIndex(0);
		var presenter = (ListViewItemPresenter)VisualTreeHelper.GetChild(item, 0);
		grid.SelectedIndex = 0;
		await ChromeTestHelper.WaitForNoRunningAnimation(presenter);
		await WindowHelper.WaitForIdle();

		// The pointer may rest over the item on CI, so check the brushes of whichever selected state it is in.
		var selectedState = presenter.m_visualStates.commonState2;
		Assert.IsTrue(
			selectedState is ListViewBaseItemPresenter.CommonStates2.Selected or ListViewBaseItemPresenter.CommonStates2.PointerOverSelected,
			$"Selected state: {selectedState}");
		var outerBorder = presenter.m_outerBorder!;
		var checkBox = presenter.m_multiSelectCheckBoxRectangle!;
		Assert.IsTrue(checkBox.Background == presenter.CheckBoxSelectedBrush || checkBox.Background == presenter.CheckBoxSelectedPointerOverBrush, "Selected check box fill");

		var itemBounds = item.TransformToVisual(root).TransformBounds(new Rect(0, 0, item.ActualWidth, item.ActualHeight));
		var checkBoxBounds = checkBox.TransformToVisual(root).TransformBounds(new Rect(0, 0, checkBox.ActualWidth, checkBox.ActualHeight));
		// The default ItemContainerTransitions include an EntranceThemeTransition, so the items fade in on load, as on WinUI.
		var edgeX = (float)itemBounds.X + 1;
		var edgeY = (float)(itemBounds.Y + itemBounds.Height / 2);
		var edgeColor = ((SolidColorBrush)outerBorder.BorderBrush).Color;
		var deadline = DateTime.UtcNow.AddSeconds(5);
		RawBitmap screenshot;
		while (true)
		{
			screenshot = await UITestHelper.ScreenShot(root);
			if (screenshot.GetPixel((int)edgeX, (int)edgeY) == edgeColor || DateTime.UtcNow > deadline)
			{
				break;
			}

			await Task.Delay(50);
		}

		ImageAssert.HasColorAt(screenshot, edgeX, edgeY, edgeColor, tolerance: 10);
		// The check glyph sits close by, and its anti-aliasing tints this pixel on some agents (macOS).
		ImageAssert.HasColorAt(screenshot, (float)checkBoxBounds.X + 3, (float)(checkBoxBounds.Y + checkBoxBounds.Height / 2), ((SolidColorBrush)checkBox.Background!).Color, tolerance: 32);

		// The unselected item draws the empty check box border, not a filled one.
		var other = (GridViewItem)grid.ContainerFromIndex(1);
		var otherCheckBox = ((ListViewItemPresenter)VisualTreeHelper.GetChild(other, 0)).m_multiSelectCheckBoxRectangle!;
		var otherBounds = otherCheckBox.TransformToVisual(root).TransformBounds(new Rect(0, 0, otherCheckBox.ActualWidth, otherCheckBox.ActualHeight));
		ImageAssert.DoesNotHaveColorAt(screenshot, (float)(otherBounds.X + otherBounds.Width / 2), (float)(otherBounds.Y + otherBounds.Height / 2), ((SolidColorBrush)presenter.CheckBoxSelectedBrush!).Color, tolerance: 10);
	}

	[TestMethod]
	public async Task When_Default_GridViewItem_PointerOver_Shows_Outer_Border()
	{
		var (_, item, presenter) = await CreateGridView();

		Assert.IsNull(presenter.m_outerBorder);

		VisualStateManager.GoToState(item, "PointerOver", false);

		var outer = presenter.m_outerBorder!;
		Assert.AreSame(((ListViewItemPresenter)presenter).PointerOverBorderBrush, outer.BorderBrush);
		Assert.AreEqual(1, outer.BorderThickness.Left, 0.5, "Hover draws a 1 px outer border");
		Assert.AreEqual(new CornerRadius(4), outer.CornerRadius);
		Assert.IsNull(presenter.m_innerSelectionBorder);

		VisualStateManager.GoToState(item, "Normal", false);

		Assert.IsNull(presenter.m_outerBorder);
		Assert.IsNull(outer.GetParent());
	}

	[TestMethod]
	public async Task When_Default_GridViewItem_Selected_Shows_Outer_And_Inner_Borders()
	{
		var (grid, _, presenter) = await CreateGridView();
		var lvip = (ListViewItemPresenter)presenter;

		grid.SelectedIndex = 0;
		await WindowHelper.WaitForIdle();

		var outer = presenter.m_outerBorder!;
		var inner = presenter.m_innerSelectionBorder!;
		var backplate = presenter.m_backplateRectangle!;
		Assert.AreSame(lvip.SelectedBorderBrush, outer.BorderBrush);
		Assert.AreSame(lvip.SelectedInnerBorderBrush, inner.BorderBrush);
		Assert.AreSame(lvip.SelectedBackground, backplate.Background);
		Assert.AreEqual(2, outer.BorderThickness.Left, 0.5, "Selected draws a 2 px outer border");

		// The accent border brush is opaque: the inner border nests in the outer one and the backplate insets by 1 px.
		Assert.AreSame(outer, inner.GetParent());
		Assert.AreEqual(1, backplate.Margin.Left, 0.5);
		Assert.AreEqual(1, backplate.Margin.Top, 0.5);
		Assert.AreEqual(new CornerRadius(4), outer.CornerRadius);
		Assert.AreEqual(new CornerRadius(3), inner.CornerRadius);

		grid.SelectedIndex = -1;
		await WindowHelper.WaitForIdle();

		Assert.IsNull(presenter.m_innerSelectionBorder);
		Assert.IsNull(presenter.m_outerBorder);
		Assert.AreEqual(default(Thickness), backplate.Margin);
	}

	[TestMethod]
	public async Task When_Selected_Border_Translucent_Inner_Border_Not_Nested()
	{
		var (grid, _, presenter) = await CreateGridView();
		((ListViewItemPresenter)presenter).SelectedBorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0x00, 0x00));

		grid.SelectedIndex = 0;
		await WindowHelper.WaitForIdle();

		var outer = presenter.m_outerBorder!;
		var inner = presenter.m_innerSelectionBorder!;
		Assert.AreSame(presenter, inner.GetParent());
		Assert.AreSame(presenter, outer.GetParent());
		Assert.AreEqual(default(Thickness), presenter.m_backplateRectangle!.Margin);
		Assert.AreEqual(new CornerRadius(4), inner.CornerRadius, "A non-nested inner border keeps the general radius");
	}

	[TestMethod]
	public async Task When_PointerOver_Repeats_Outer_Border_Is_Reused()
	{
		var (_, item, presenter) = await CreateGridView();

		VisualStateManager.GoToState(item, "PointerOver", false);
		var first = presenter.m_outerBorder!;

		VisualStateManager.GoToState(item, "Normal", false);
		Assert.IsNull(first.GetParent());

		VisualStateManager.GoToState(item, "PointerOver", false);
		var second = presenter.m_outerBorder!;

		Assert.AreSame(first, second, "The removed outer border is added back instead of a new one");
		Assert.AreSame(presenter, second.GetParent());
		Assert.AreSame(((ListViewItemPresenter)presenter).PointerOverBorderBrush, second.BorderBrush);
		Assert.AreEqual(1, second.BorderThickness.Left, 0.5);
	}

	[TestMethod]
	public async Task When_Theme_Changes_While_Deselected_Reselected_Borders_Use_New_Theme()
	{
		var grid = new GridView { Width = 400, Height = 300, ItemsSource = new[] { "Item 0", "Item 1" }, ItemContainerStyle = DefaultStyle };
		var root = new Grid { RequestedTheme = ElementTheme.Light, Children = { grid } };
		WindowHelper.WindowContent = root;
		await WindowHelper.WaitForLoaded(grid);
		await WindowHelper.WaitForIdle();

		var presenter = (ListViewItemPresenter)VisualTreeHelper.GetChild(grid.ContainerFromIndex(0), 0);

		grid.SelectedIndex = 0;
		await WindowHelper.WaitForIdle();
		var lightBorder = ((SolidColorBrush)presenter.SelectedBorderBrush!).Color;
		var lightOuter = presenter.m_outerBorder!;

		// The borders sit detached, waiting for reuse, while the theme changes.
		grid.SelectedIndex = -1;
		await WindowHelper.WaitForIdle();
		root.RequestedTheme = ElementTheme.Dark;
		await WindowHelper.WaitForIdle();

		grid.SelectedIndex = 0;
		await WindowHelper.WaitForIdle();

		var outer = presenter.m_outerBorder!;
		var inner = presenter.m_innerSelectionBorder!;
		Assert.AreSame(lightOuter, outer, "Precondition: the border detached during the theme change is the one reused");
		Assert.AreNotEqual(lightBorder, ((SolidColorBrush)presenter.SelectedBorderBrush!).Color, "The selected border brush differs between Light and Dark");
		Assert.AreSame(presenter.SelectedBorderBrush, outer.BorderBrush);
		Assert.AreSame(presenter.SelectedInnerBorderBrush, inner.BorderBrush);
	}

	[TestMethod]
	public async Task When_Reselected_Unnested_Reused_Inner_Border_Drops_Nested_Margin()
	{
		var (grid, _, presenter) = await CreateGridView();

		grid.SelectedIndex = 0;
		await WindowHelper.WaitForIdle();

		var nested = presenter.m_innerSelectionBorder!;
		Assert.AreEqual(-1, nested.Margin.Left, 0.5, "A nested inner border overlaps the outer one by 1 px");

		grid.SelectedIndex = -1;
		await WindowHelper.WaitForIdle();

		// A translucent outer border no longer hosts the inner one.
		((ListViewItemPresenter)presenter).SelectedBorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0x00, 0x00));
		grid.SelectedIndex = 0;
		await WindowHelper.WaitForIdle();

		var inner = presenter.m_innerSelectionBorder!;
		Assert.AreSame(nested, inner, "The removed inner border is added back instead of a new one");
		Assert.AreSame(presenter, inner.GetParent());
		Assert.AreEqual(default(Thickness), inner.Margin);
		Assert.AreEqual(new CornerRadius(4), inner.CornerRadius);
	}

	[TestMethod]
	public async Task When_CornerRadius_Changes_On_Selected_Item_Borders_Follow()
	{
		var (grid, _, presenter) = await CreateGridView();

		grid.SelectedIndex = 0;
		await WindowHelper.WaitForIdle();

		var outer = presenter.m_outerBorder!;
		var inner = presenter.m_innerSelectionBorder!;
		var backplate = presenter.m_backplateRectangle!;

		presenter.CornerRadius = new CornerRadius(8);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(new CornerRadius(8), outer.CornerRadius);
		Assert.AreEqual(new CornerRadius(6), inner.CornerRadius, "Nested inner radius = outer radius - selected border thickness");
		Assert.AreEqual(new CornerRadius(8), backplate.CornerRadius);

		presenter.CornerRadius = new CornerRadius(1);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(new CornerRadius(1), outer.CornerRadius);
		Assert.AreEqual(new CornerRadius(3), inner.CornerRadius, "Nested inner radius never drops below 3");
	}

	[TestMethod]
	public async Task When_Disabled_While_Selected_Keeps_Selected_Border()
	{
		var (grid, item, presenter) = await CreateGridView();
		var lvip = (ListViewItemPresenter)presenter;

		grid.SelectedIndex = 0;
		await WindowHelper.WaitForIdle();

		item.IsEnabled = false;
		await WindowHelper.WaitForIdle();

		Assert.AreSame(lvip.SelectedDisabledBorderBrush, presenter.m_outerBorder!.BorderBrush);
		Assert.AreEqual(lvip.DisabledOpacity, presenter.GetTemplateChildIfExists()!.Opacity, 1e-6);
		Assert.AreSame(lvip.SelectedDisabledBackground, presenter.m_backplateRectangle!.Background);
	}

	[TestMethod]
	public async Task When_Default_GridViewItem_MultiSelect_Overlay_CheckBox()
	{
		var (grid, _, presenter) = await CreateGridView();

		var content = presenter.GetTemplateChildIfExists()!;
		var contentLeftBefore = content.TransformToVisual(presenter).TransformPoint(default).X;

		grid.SelectionMode = ListViewSelectionMode.Multiple;
		await ChromeTestHelper.WaitForNoRunningAnimation(presenter);
		await WindowHelper.WaitForIdle();

		var checkBox = presenter.m_multiSelectCheckBoxRectangle!;
		Assert.AreSame(presenter, checkBox.GetParent());
		var checkBoxOrigin = checkBox.TransformToVisual(presenter).TransformPoint(default);
		// Rounded Overlay margin: inner selection border (1) + SelectedBorderThickness + 1 on the top and right.
		var selectedBorderThickness = presenter.GetSelectedBorderThickness();
		Assert.AreEqual(presenter.ActualWidth - checkBox.ActualWidth - (2 + selectedBorderThickness.Right), checkBoxOrigin.X, 0.5, "Overlay check box is top-right");
		Assert.AreEqual(2 + selectedBorderThickness.Top, checkBoxOrigin.Y, 0.5, "Overlay check box is top-right");
		Assert.AreEqual(contentLeftBefore, content.TransformToVisual(presenter).TransformPoint(default).X, 0.5, "Overlay does not offset content");

		grid.SelectionMode = ListViewSelectionMode.None;
		await ChromeTestHelper.WaitForNoRunningAnimation(presenter);

		Assert.IsNull(presenter.m_multiSelectCheckBoxRectangle);
	}

	[TestMethod]
	public async Task When_GridViewItemPresenter_Root_Drives_Chrome()
	{
		var style = new Style(typeof(GridViewItem));
		style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(null, (_, _) => new GridViewItemPresenter
		{
			Width = 100,
			Height = 100,
			SelectedBackground = new SolidColorBrush(Microsoft.UI.Colors.Red),
			PointerOverBackground = new SolidColorBrush(Microsoft.UI.Colors.Green),
		})));

		var (grid, item, presenter) = await CreateGridView(style);
		var gvip = (GridViewItemPresenter)presenter;

		Assert.AreSame(item, presenter.m_pParentListViewBaseItemNoRef);
		Assert.AreSame(presenter, item.GetGridViewItemChromeNoRef());

		var backplate = presenter.m_backplateRectangle!;

		VisualStateManager.GoToState(item, "PointerOver", false);
		Assert.AreSame(gvip.PointerOverBackground, backplate.Background);

		grid.SelectedIndex = 0;
		await WindowHelper.WaitForIdle();
		Assert.AreSame(gvip.SelectedBackground, backplate.Background);
		Assert.AreEqual(ListViewBaseItemPresenter.CommonStates2.Selected, presenter.m_visualStates.commonState2);
	}

	[TestMethod]
	public async Task When_GridViewItemPresenter_Root_SelectionMode_Changes_With_Rounded_Chrome()
	{
		var style = (Style)Microsoft.UI.Xaml.Markup.XamlReader.Load(
			"""
			<Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="GridViewItem">
				<Setter Property="Template">
					<Setter.Value>
						<ControlTemplate TargetType="GridViewItem">
							<GridViewItemPresenter
								ContentMargin="{TemplateBinding Padding}"
								SelectedBackground="Red"
								PointerOverBackground="Green" />
						</ControlTemplate>
					</Setter.Value>
				</Setter>
			</Style>
			""");

		var (grid, _, presenter) = await CreateGridView(style, itemTemplate: true);
		Assert.IsTrue(presenter.IsRoundedListViewBaseItemChromeEnabled(), "The default Fluent resources enable rounded chrome");

		grid.SelectedIndex = 1;
		await WindowHelper.WaitForIdle();

		foreach (var mode in new[] { ListViewSelectionMode.Multiple, ListViewSelectionMode.Extended, ListViewSelectionMode.Single })
		{
			grid.SelectionMode = mode;
			await ChromeTestHelper.WaitForNoRunningAnimation(presenter);
			await WindowHelper.WaitForIdle();

			grid.SelectedIndex = 0;
			await WindowHelper.WaitForIdle();

			for (var i = 0; i < 3; i++)
			{
				var item = (GridViewItem)grid.ContainerFromIndex(i);
				var itemPresenter = (GridViewItemPresenter)VisualTreeHelper.GetChild(item, 0);
				var text = itemPresenter.FindFirstDescendant<TextBlock>();

				Assert.IsTrue(item.ActualWidth > 0 && item.ActualHeight > 0, $"Item {i} has a size in {mode}");
				Assert.IsNotNull(text, $"Item {i} content is materialized in {mode}");
				Assert.AreEqual($"Item {i}", text.Text);
				Assert.IsTrue(text.ActualWidth > 0, $"Item {i} content is laid out in {mode}");
				Assert.AreEqual(1.0, itemPresenter.GetTemplateChildIfExists()!.Opacity, 1e-6, $"Item {i} content is visible in {mode}");
			}
		}
	}

	[TestMethod]
	public void When_GridViewItemPresenter_Reads_SelectionIndicatorMode()
	{
		// WinUI reads the sparse ListViewItemPresenter DP regardless of type and gets its default.
		Assert.AreEqual(ListViewItemPresenterSelectionIndicatorMode.Overlay, new GridViewItemPresenter().GetSelectionIndicatorMode());
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_Default_GridView_Item_Dragged_Over_Uses_Horizontal_Zones()
	{
#if HAS_INPUT_INJECTOR
		var grid = new GridView
		{
			Width = 400,
			Height = 200,
			ItemContainerStyle = DefaultStyle,
			AllowDrop = true,
			CanDragItems = true,
			CanReorderItems = true,
			ItemsSource = new ObservableCollection<string> { "0", "1", "2" },
			ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
				"""
				<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
					<Border Width="100" Height="100"><TextBlock Text="{Binding}" /></Border>
				</DataTemplate>
				"""),
		};

		await UITestHelper.Load(grid, x => x.IsLoaded && grid.ContainerFromIndex(2) is { });
		await WindowHelper.WaitForIdle();

		var dragged = (GridViewItem)grid.ContainerFromIndex(0);
		var target = (GridViewItem)grid.ContainerFromIndex(2);
		Assert.IsTrue(target.AllowDrop, "The default GridViewItem style sets AllowDrop");

		var dropCount = 0;
		DataPackageOperation? dropResult = null;
		grid.AddHandler(UIElement.DropEvent, new DragEventHandler((_, _) => dropCount++), handledEventsToo: true);
		grid.DragItemsCompleted += (_, e) => dropResult = e.DropResult;

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();

		// The panel flows horizontally, so the 30/40/30 GridViewItem zones split the item's width.
		var bounds = target.GetAbsoluteBoundsRect();
		var centerNearTop = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height * 0.1);
		var rightEdge = new Point(bounds.X + bounds.Width * 0.9, bounds.Y + bounds.Height / 2);

		mouse.Press(Center(dragged));
		await WindowHelper.WaitForIdle();
		try
		{
			mouse.MoveTo(centerNearTop, 16);
			await WindowHelper.WaitForIdle();
			// Moves made while the drag operation starts are not routed as drag events.
			await Task.Delay(100);
			mouse.MoveTo(new Point(centerNearTop.X + 1, centerNearTop.Y), 2);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(grid.IsDragOverItem(target), "The horizontal center of the item is the drop-into zone");

			mouse.MoveTo(rightEdge, 2);
			await WindowHelper.WaitForIdle();
			Assert.IsFalse(grid.IsDragOverItem(target), "The horizontal edge of the item is a reorder zone");
		}
		finally
		{
			mouse.Release();
			await WindowHelper.WaitForIdle();
		}

		await UITestHelper.WaitFor(() => dropResult is not null, timeoutMS: 2000);
		Assert.AreEqual(1, dropCount, "The GridView still accepts the drop next to an AllowDrop item");
		Assert.AreEqual(DataPackageOperation.Move, dropResult);

		mouse.MoveTo(new Point(rightEdge.X, rightEdge.Y + 1000));
		await WindowHelper.WaitForIdle();

		static Point Center(FrameworkElement element)
		{
			var b = element.GetAbsoluteBoundsRect();
			return new Point(b.X + b.Width / 2, b.Y + b.Height / 2);
		}
#else
		await Task.CompletedTask;
#endif
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_Default_GridView_Item_Dropped_Into_Item_Center_Then_Accepted()
	{
#if HAS_INPUT_INJECTOR
		var items = new ObservableCollection<string> { "0", "1", "2" };
		var grid = new GridView
		{
			Width = 400,
			Height = 200,
			ItemContainerStyle = DefaultStyle,
			AllowDrop = true,
			CanDragItems = true,
			CanReorderItems = true,
			ItemsSource = items,
			ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
				"""
				<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
					<Border Width="100" Height="100"><TextBlock Text="{Binding}" /></Border>
				</DataTemplate>
				"""),
		};

		await UITestHelper.Load(grid, x => x.IsLoaded && grid.ContainerFromIndex(2) is { });
		await WindowHelper.WaitForIdle();

		var target = (GridViewItem)grid.ContainerFromIndex(2);
		DataPackageOperation? dropResult = null;
		grid.DragItemsCompleted += (_, e) => dropResult = e.DropResult;

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();

		var bounds = target.GetAbsoluteBoundsRect();
		var leftEdge = new Point(bounds.X + bounds.Width * 0.15, bounds.Y + bounds.Height / 2);
		var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
		var dragged = Center((GridViewItem)grid.ContainerFromIndex(0));

		mouse.Press(dragged);
		await WindowHelper.WaitForIdle();
		try
		{
			mouse.MoveTo(new Point(dragged.X + 20, dragged.Y), 4);
			await WindowHelper.WaitForIdle();
			// Moves made while the drag operation starts are not routed as drag events.
			await Task.Delay(100);
			mouse.MoveTo(leftEdge, 8);
			await WindowHelper.WaitForIdle();
			Assert.IsFalse(grid.IsDragOverItem(target), "precondition: the pointer is in the reorder zone");

			mouse.MoveTo(center, 4);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(grid.IsDragOverItem(target), "precondition: the pointer is in the drop-into zone");
		}
		finally
		{
			mouse.Release();
			await WindowHelper.WaitForIdle();
		}

		// The item marks the drag over handled, so the list stops updating the reorder; the operation it accepted in the reorder zone still applies.
		await UITestHelper.WaitFor(() => dropResult is not null, timeoutMS: 2000);
		Assert.AreEqual(DataPackageOperation.Move, dropResult);

		mouse.MoveTo(new Point(center.X, center.Y + 1000));
		await WindowHelper.WaitForIdle();

		static Point Center(FrameworkElement element)
		{
			var b = element.GetAbsoluteBoundsRect();
			return new Point(b.X + b.Width / 2, b.Y + b.Height / 2);
		}
#else
		await Task.CompletedTask;
#endif
	}

	private static async Task<(GridView grid, GridViewItem item, ListViewBaseItemPresenter presenter)> CreateGridView(Style? itemContainerStyle = null, bool itemTemplate = false)
	{
		var grid = new GridView
		{
			Width = 400,
			Height = 300,
			SelectionMode = ListViewSelectionMode.Single,
			ItemsSource = new[] { "Item 0", "Item 1", "Item 2" },
		};
		if (itemTemplate)
		{
			grid.ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
				"""
				<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
					<Border Width="100" Height="100"><TextBlock Text="{Binding}" /></Border>
				</DataTemplate>
				""");
		}
		grid.ItemContainerStyle = itemContainerStyle ?? DefaultStyle;

		WindowHelper.WindowContent = grid;
		await WindowHelper.WaitForLoaded(grid);
		await WindowHelper.WaitForIdle();

		var item = (GridViewItem)grid.ContainerFromIndex(0);
		return (grid, item, (ListViewBaseItemPresenter)VisualTreeHelper.GetChild(item, 0));
	}
}
#endif
