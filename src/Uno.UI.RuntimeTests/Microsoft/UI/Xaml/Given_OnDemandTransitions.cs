using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media.Animation;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

/// <summary>
/// WinUI creates the collection of the TransitionCollection properties on the first read.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_OnDemandTransitions
{
	[TestMethod]
	public async Task When_Implicit_Items_In_Xaml()
	{
		var control = new OnDemandTransitionsControl();

		try
		{
			await UITestHelper.Load(control, x => x.IsLoaded);

			Assert.HasCount(1, control.Transitions);
			Assert.IsInstanceOfType<EntranceThemeTransition>(control.Transitions[0]);

			var childrenTransitions = control.RootPanelElement.ChildrenTransitions;
			Assert.HasCount(2, childrenTransitions);
			Assert.IsInstanceOfType<RepositionThemeTransition>(childrenTransitions[0]);
			Assert.IsInstanceOfType<EntranceThemeTransition>(childrenTransitions[1]);

			Assert.HasCount(1, control.ContentHostElement.ContentTransitions);
			Assert.HasCount(1, control.ItemsHostElement.ItemContainerTransitions);
			Assert.HasCount(1, control.BorderHostElement.ChildTransitions);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public void When_Implicit_Items_In_XamlReader()
	{
		var panel = (StackPanel)XamlReader.Load("""
			<StackPanel xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
				<StackPanel.ChildrenTransitions>
					<RepositionThemeTransition />
				</StackPanel.ChildrenTransitions>
			</StackPanel>
			""");

		Assert.HasCount(1, panel.ChildrenTransitions);
	}

	[TestMethod]
	public void When_Read_From_Code()
	{
		foreach (var (owner, property) in GetProperties())
		{
			var created = owner.GetValue(property);

			Assert.IsInstanceOfType<TransitionCollection>(created, owner.GetType().Name);
			Assert.AreSame(created, owner.GetValue(property), owner.GetType().Name);
		}
	}

	[TestMethod]
	public void When_Created_Then_Instances_Are_Not_Shared()
	{
		var first = new StackPanel();
		var second = new StackPanel();

		first.ChildrenTransitions.Add(new RepositionThemeTransition());

		Assert.HasCount(1, first.ChildrenTransitions);
		Assert.HasCount(0, second.ChildrenTransitions);
	}

	[TestMethod]
	public void When_Created_Then_Style_Still_Applies()
	{
		var panel = new StackPanel();
		var created = panel.ChildrenTransitions;
		Assert.AreEqual(DependencyProperty.UnsetValue, panel.ReadLocalValue(Panel.ChildrenTransitionsProperty));

		var fromStyle = new TransitionCollection();
		var style = new Style(typeof(StackPanel));
		style.Setters.Add(new Setter(Panel.ChildrenTransitionsProperty, fromStyle));
		panel.Style = style;

		Assert.AreNotSame(created, panel.ChildrenTransitions);
		Assert.AreSame(fromStyle, panel.ChildrenTransitions);
	}

	[TestMethod]
	public void When_Cleared_Then_Created_Again()
	{
		foreach (var (owner, property) in GetProperties())
		{
			var name = owner.GetType().Name;
			var local = new TransitionCollection();
			owner.SetValue(property, local);
			Assert.AreSame(local, owner.GetValue(property), name);

			owner.ClearValue(property);

			Assert.AreEqual(DependencyProperty.UnsetValue, owner.ReadLocalValue(property), name);
			var created = owner.GetValue(property);
			Assert.IsInstanceOfType<TransitionCollection>(created, name);
			Assert.AreNotSame(local, created, name);
		}
	}

	[TestMethod]
	public void When_Cleared_Then_Property_Getter_Is_Not_Stale()
	{
		// The CLR getters, which could return a locally cached value.
		var local = new TransitionCollection();
		var grid = new Grid { Transitions = local };
		Assert.AreSame(local, grid.Transitions);
		grid.ClearValue(UIElement.TransitionsProperty);
		Assert.IsNotNull(grid.Transitions);
		Assert.AreNotSame(local, grid.Transitions);

		var header = new TransitionCollection();
		var footer = new TransitionCollection();
		var presenter = new ItemsPresenter { HeaderTransitions = header, FooterTransitions = footer };
		Assert.AreSame(header, presenter.HeaderTransitions);
		Assert.AreSame(footer, presenter.FooterTransitions);
		presenter.ClearValue(ItemsPresenter.HeaderTransitionsProperty);
		presenter.ClearValue(ItemsPresenter.FooterTransitionsProperty);
		Assert.IsNotNull(presenter.HeaderTransitions);
		Assert.IsNotNull(presenter.FooterTransitions);
		Assert.AreNotSame(header, presenter.HeaderTransitions);
		Assert.AreNotSame(footer, presenter.FooterTransitions);
	}

	[TestMethod]
	public void When_Custom_Property_Has_Same_Owner_Then_Keeps_Its_Default()
	{
		var defaultValue = new TransitionCollection();
		// A property can only be registered once per process, and the tests can run again in the same one.
		var property = DependencyProperty.RegisterAttached(
			$"CustomTransitions{Guid.NewGuid():N}",
			typeof(TransitionCollection),
			typeof(Panel),
			new PropertyMetadata(defaultValue));

		Assert.AreSame(defaultValue, new Grid().GetValue(property));
	}

	private static IEnumerable<(DependencyObject Owner, DependencyProperty Property)> GetProperties()
	{
		yield return (new Grid(), UIElement.TransitionsProperty);
		yield return (new Grid(), Panel.ChildrenTransitionsProperty);
		yield return (new Border(), Border.ChildTransitionsProperty);
		yield return (new ContentControl(), ContentControl.ContentTransitionsProperty);
		yield return (new ContentPresenter(), ContentPresenter.ContentTransitionsProperty);
		yield return (new ItemsControl(), ItemsControl.ItemContainerTransitionsProperty);
		yield return (new ItemsPresenter(), ItemsPresenter.HeaderTransitionsProperty);
		yield return (new ItemsPresenter(), ItemsPresenter.FooterTransitionsProperty);
		yield return (new ListView(), ListViewBase.HeaderTransitionsProperty);
		yield return (new ListView(), ListViewBase.FooterTransitionsProperty);
		yield return (new Popup(), Popup.ChildTransitionsProperty);
	}

#if HAS_UNO
	[TestMethod]
	public async Task When_Only_Read_By_Binding_Then_Not_Created()
	{
		var button = new Button { Content = "Text" };

		try
		{
			await UITestHelper.Load(button);

			// The default template has ContentTransitions="{TemplateBinding ContentTransitions}".
			Assert.IsNull(button.CheckOnDemandProperty(ContentControl.ContentTransitionsProperty));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
#endif
}
