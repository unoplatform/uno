using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Uno.UI.RuntimeTests.Helpers;
using Color = Windows.UI.Color;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

[TestClass]
[RunsOnUIThread]
public class Given_VisualCollection
{
	[TestMethod]
	[DataRow(0)]
	[DataRow(1)]
	[DataRow(2)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25281")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26745")]
	public async Task When_InsertAbove_Then_Directly_Above_Sibling(int siblingIndex)
	{
		var (container, children) = await CreateContainer(3);
		var newChild = container.Compositor.CreateSpriteVisual();

		container.Children.InsertAbove(newChild, children[siblingIndex]);

		var expected = children.ToList();
		expected.Insert(siblingIndex + 1, newChild);
		AssertOrder(expected, container);
		Assert.AreSame(container, newChild.Parent);
	}

	[TestMethod]
	[DataRow(0)]
	[DataRow(1)]
	[DataRow(2)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25281")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26745")]
	public async Task When_InsertBelow_Then_Directly_Below_Sibling(int siblingIndex)
	{
		var (container, children) = await CreateContainer(3);
		var newChild = container.Compositor.CreateSpriteVisual();

		container.Children.InsertBelow(newChild, children[siblingIndex]);

		var expected = children.ToList();
		expected.Insert(siblingIndex, newChild);
		AssertOrder(expected, container);
		Assert.AreSame(container, newChild.Parent);
	}

	[TestMethod]
	public async Task When_InsertAbove_Then_Drawn_Over_Sibling()
	{
		var (host, container, red, blue) = await CreateOverlappingSprites();

		container.Children.InsertAtTop(red);
		container.Children.InsertAbove(blue, red);

		await AssertOverlapColor(host, Colors.Blue);
	}

	[TestMethod]
	public async Task When_InsertBelow_Then_Drawn_Under_Sibling()
	{
		var (host, container, red, blue) = await CreateOverlappingSprites();

		container.Children.InsertAtTop(red);
		container.Children.InsertBelow(blue, red);

		await AssertOverlapColor(host, Colors.Red);
	}

	[TestMethod]
	[DataRow(true, false)]
	[DataRow(false, false)]
	[DataRow(true, true)]
	[DataRow(false, true)]
	public async Task When_Sibling_Not_In_Collection_Then_Throws(bool above, bool siblingInOtherContainer)
	{
		var (container, children) = await CreateContainer(2);
		var sibling = container.Compositor.CreateSpriteVisual();
		if (siblingInOtherContainer)
		{
			container.Compositor.CreateContainerVisual().Children.InsertAtTop(sibling);
		}
		var newChild = container.Compositor.CreateSpriteVisual();

		Assert.ThrowsExactly<ArgumentException>(() =>
		{
			if (above)
			{
				container.Children.InsertAbove(newChild, sibling);
			}
			else
			{
				container.Children.InsertBelow(newChild, sibling);
			}
		});

		AssertOrder(children, container);
		Assert.IsNull(newChild.Parent);
	}

	public enum InsertMethod
	{
		AtTop,
		AtBottom,
		Above,
		Below,
	}

	// WinUI throws E_INVALIDARG and changes nothing, also for a second insert into the same collection.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26955")]
	[DataRow(InsertMethod.AtTop, false)]
	[DataRow(InsertMethod.AtBottom, false)]
	[DataRow(InsertMethod.Above, false)]
	[DataRow(InsertMethod.Below, false)]
	[DataRow(InsertMethod.AtTop, true)]
	[DataRow(InsertMethod.AtBottom, true)]
	[DataRow(InsertMethod.Above, true)]
	[DataRow(InsertMethod.Below, true)]
	public async Task When_Visual_Has_Parent_Then_Insert_Throws(InsertMethod method, bool sameCollection)
	{
		var (first, firstChildren) = await CreateContainer(2);
		var (second, secondChildren) = await CreateContainer(1);
		var visual = firstChildren[1];
		var target = sameCollection ? first : second;
		var sibling = sameCollection ? firstChildren[0] : secondChildren[0];

		Assert.ThrowsExactly<ArgumentException>(() => Insert(target, method, visual, sibling));

		AssertOrder(firstChildren, first);
		AssertOrder(secondChildren, second);
		Assert.AreSame(first, visual.Parent);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26955")]
	public async Task When_Visual_Removed_Then_Inserted_Elsewhere()
	{
		var (first, firstChildren) = await CreateContainer(2);
		var (second, _) = await CreateContainer(0);
		var visual = firstChildren[1];

		first.Children.Remove(visual);
		second.Children.InsertAtTop(visual);

		AssertOrder(new[] { firstChildren[0] }, first);
		AssertOrder(new[] { visual }, second);
		Assert.AreSame(second, visual.Parent);
	}

	public enum ChildVisualReuse
	{
		SameElementTwice,
		OtherElement,
		AlreadyInContainer,
		Replaced,
	}

	// SetElementChildVisual doesn't throw: a visual that is already in a tree stays where it is.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26955")]
	[DataRow(ChildVisualReuse.SameElementTwice)]
	[DataRow(ChildVisualReuse.OtherElement)]
	[DataRow(ChildVisualReuse.AlreadyInContainer)]
	[DataRow(ChildVisualReuse.Replaced)]
	public async Task When_Child_Visual_Reused(ChildVisualReuse reuse)
	{
		var left = new Border { Width = 50, Height = 20, Background = new SolidColorBrush(Colors.White) };
		var right = new Border { Width = 50, Height = 20, Background = new SolidColorBrush(Colors.White) };
		var panel = new StackPanel { Orientation = Orientation.Horizontal, Children = { left, right } };
		await UITestHelper.Load(panel);
		var compositor = ElementCompositionPreview.GetElementVisual(panel).Compositor;
		var blue = compositor.CreateSpriteVisual();
		blue.Brush = compositor.CreateColorBrush(Colors.Blue);
		blue.Size = new Vector2(50, 20);
		var other = compositor.CreateContainerVisual();

		Color expectedLeft = Colors.Blue, expectedRight = Colors.White;
		switch (reuse)
		{
			case ChildVisualReuse.SameElementTwice:
				ElementCompositionPreview.SetElementChildVisual(left, blue);
				ElementCompositionPreview.SetElementChildVisual(left, blue);
				break;
			case ChildVisualReuse.OtherElement:
				ElementCompositionPreview.SetElementChildVisual(left, blue);
				ElementCompositionPreview.SetElementChildVisual(right, blue);
				break;
			case ChildVisualReuse.AlreadyInContainer:
				other.Children.InsertAtTop(blue);
				ElementCompositionPreview.SetElementChildVisual(left, blue);
				expectedLeft = Colors.White;
				break;
			case ChildVisualReuse.Replaced:
				ElementCompositionPreview.SetElementChildVisual(left, blue);
				await UITestHelper.WaitForIdle();
				ElementCompositionPreview.SetElementChildVisual(left, compositor.CreateSpriteVisual());
				await UITestHelper.WaitForIdle();
				// Let go of by the element it was replaced on, so it can go to another.
				ElementCompositionPreview.SetElementChildVisual(right, blue);
				expectedLeft = Colors.White;
				expectedRight = Colors.Blue;
				break;
		}

		await UITestHelper.WaitForIdle();
		var screenshot = await UITestHelper.ScreenShot(panel);
		ImageAssert.HasColorAt(screenshot, 25, 10, expectedLeft, tolerance: 10);
		ImageAssert.HasColorAt(screenshot, 75, 10, expectedRight, tolerance: 10);
	}

#if HAS_UNO
	public enum ElementReuse
	{
		InsertedFromAnotherPanel,
		IndexerSetToSibling,
		AddedTwice,
		ItemOfAnotherItemsControl,
	}

	// Both outcomes are valid: once the collections refuse an element that already has a parent (as WinUI does), nothing
	// moves; until then the element moves to where it was put last. Either way no visual collection sees a parented visual.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26955")]
	[DataRow(ElementReuse.InsertedFromAnotherPanel)]
	[DataRow(ElementReuse.IndexerSetToSibling)]
	[DataRow(ElementReuse.AddedTwice)]
	[DataRow(ElementReuse.ItemOfAnotherItemsControl)]
	public async Task When_Element_Still_Listed_Then_Children_As_Before(ElementReuse reuse)
	{
		var a = new Border { Width = 10, Height = 10 };
		var x = new Border { Width = 10, Height = 10 };
		Panel panel;
		UIElement[] expected;

		switch (reuse)
		{
			case ElementReuse.InsertedFromAnotherPanel:
				{
					var q = new StackPanel { Children = { a, x } };
					panel = new StackPanel();
					await UITestHelper.Load(new StackPanel { Children = { q, panel } });
					if (IsRefusedWithNothingMoved(() => panel.Children.Insert(0, x), q, panel))
					{
						return;
					}

					CollectionAssert.AreEqual(new UIElement[] { a, x }, q.Children.ToArray());
					// The first panel still lists the element, without its visual.
					q.Children.Move(1, 0);
					CollectionAssert.AreEqual(new UIElement[] { x, a }, q.Children.ToArray());
					expected = new UIElement[] { x };
					break;
				}
			case ElementReuse.IndexerSetToSibling:
				panel = new StackPanel { Children = { a, x } };
				await UITestHelper.Load(panel);
				if (IsRefusedWithNothingMoved(() => panel.Children[0] = x, panel))
				{
					return;
				}

				Assert.IsNull(a.Parent);
				expected = new UIElement[] { x, x };
				break;
			case ElementReuse.AddedTwice:
				panel = new StackPanel { Children = { x, a } };
				await UITestHelper.Load(panel);
				if (IsRefusedWithNothingMoved(() => panel.Children.Add(x), panel))
				{
					return;
				}

				expected = new UIElement[] { x, a, x };
				break;
			default:
				{
					var first = new ItemsControl { Items = { a, x } };
					var second = new ItemsControl();
					await UITestHelper.Load(new StackPanel { Children = { first, second } });
					if (IsRefusedWithNothingMoved(() => second.Items.Add(x), first.ItemsPanelRoot, second.ItemsPanelRoot))
					{
						return;
					}

					await UITestHelper.WaitForIdle();
					panel = second.ItemsPanelRoot;
					CollectionAssert.AreEqual(new UIElement[] { a, x }, first.ItemsPanelRoot.Children.ToArray());
					expected = new UIElement[] { x };
					break;
				}
		}

		CollectionAssert.AreEqual(expected, panel.Children.ToArray());
		Assert.AreSame(panel, x.Parent);
		Assert.AreSame(panel.Visual, x.Visual.Parent);
	}

	// Runs the step; when the collection refuses the element (0x800F1000), checks that the parents list the same
	// children and visuals as before and returns true. Any other exception fails the test.
	private static bool IsRefusedWithNothingMoved(Action step, params Panel[] parents)
	{
		var before = parents.Select(p => (children: p.Children.ToArray(), visuals: p.Visual.Children.ToArray())).ToArray();
		try
		{
			step();
			return false;
		}
		catch (Exception e) when (e.HResult == unchecked((int)0x800F1000))
		{
			for (var i = 0; i < parents.Length; i++)
			{
				CollectionAssert.AreEqual(before[i].children, parents[i].Children.ToArray());
				CollectionAssert.AreEqual(before[i].visuals, parents[i].Visual.Children.ToArray());
			}

			return true;
		}
	}

	// An index past the end throws before the element's visual leaves the panel that still lists it.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26955")]
	public async Task When_Insert_Index_Out_Of_Range_Then_Visual_Stays()
	{
		var x = new Border { Width = 10, Height = 10 };
		var first = new StackPanel { Children = { x } };
		var second = new StackPanel();
		await UITestHelper.Load(new StackPanel { Children = { first, second } });

		Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => second.Children.Insert(1, x));

		CollectionAssert.AreEqual(new UIElement[] { x }, first.Children.ToArray());
		Assert.AreEqual(0, second.Children.Count);
		Assert.AreSame(first.Visual, x.Visual.Parent);
	}

#endif
	private static void Insert(ContainerVisual target, InsertMethod method, Visual visual, Visual sibling)
	{
		switch (method)
		{
			case InsertMethod.AtTop:
				target.Children.InsertAtTop(visual);
				break;
			case InsertMethod.AtBottom:
				target.Children.InsertAtBottom(visual);
				break;
			case InsertMethod.Above:
				target.Children.InsertAbove(visual, sibling);
				break;
			case InsertMethod.Below:
				target.Children.InsertBelow(visual, sibling);
				break;
		}
	}

	// An indexed insert into a panel puts the new element below the element that was at that index.
	[TestMethod]
	[DataRow(0)]
	[DataRow(1)]
	public async Task When_Panel_Children_Insert_Then_ZOrder_Follows_Index(int insertIndex)
	{
		var red = CreateStrip(Colors.Red, 0);
		var blue = CreateStrip(Colors.Blue, 40);
		var green = CreateStrip(Colors.Green, 20);
		var grid = new Grid
		{
			Width = 100,
			Height = 20,
			Background = new SolidColorBrush(Colors.White),
		};
		grid.Children.Add(red);
		grid.Children.Add(blue);
		await UITestHelper.Load(grid);

		grid.Children.Insert(insertIndex, green);
		await UITestHelper.WaitForIdle();

		var screenshot = await UITestHelper.ScreenShot(grid);

		// red covers 0-40, green 20-60, blue 40-80.
		ImageAssert.HasColorAt(screenshot, 30, 10, insertIndex == 0 ? Colors.Red : Colors.Green, tolerance: 10);
		ImageAssert.HasColorAt(screenshot, 50, 10, Colors.Blue, tolerance: 10);
		ImageAssert.HasColorAt(screenshot, 70, 10, Colors.Blue, tolerance: 10);
	}

	// The item chrome inserts its backplate at index 0, under the content that is already there.
	[TestMethod]
	public async Task When_ListViewItem_Selected_Then_Content_Drawn_Over_Backplate()
	{
		var content = new Border
		{
			Width = 20,
			Height = 20,
			HorizontalAlignment = HorizontalAlignment.Left,
			Background = new SolidColorBrush(Colors.Red),
		};
		var item = new ListViewItem { Content = content };
		item.Resources["ListViewItemBackgroundSelected"] = new SolidColorBrush(Colors.Blue);
		var list = new ListView
		{
			Width = 200,
			Height = 100,
			Background = new SolidColorBrush(Colors.White),
			SelectionMode = ListViewSelectionMode.Single,
			// No entrance transition: WinUI would capture its first, faded-out frame.
			ItemContainerTransitions = new TransitionCollection(),
		};
		list.Items.Add(item);
		await UITestHelper.Load(list);

		list.SelectedIndex = 0;
		await UITestHelper.WaitForIdle();

		var screenshot = await UITestHelper.ScreenShot(list);
		var contentCenter = content.TransformToVisual(list).TransformPoint(new Windows.Foundation.Point(10, 10));

		// Left of the content, inside the item: the selected backplate.
		ImageAssert.HasColorAt(screenshot, (float)(contentCenter.X - 12), (float)contentCenter.Y, Colors.Blue, tolerance: 10);
		ImageAssert.HasColorAt(screenshot, (float)contentCenter.X, (float)contentCenter.Y, Colors.Red, tolerance: 10);
	}

	private static Border CreateStrip(Color color, double left) => new()
	{
		Width = 40,
		Height = 20,
		HorizontalAlignment = HorizontalAlignment.Left,
		Margin = new Thickness(left, 0, 0, 0),
		Background = new SolidColorBrush(color),
	};

	private static async Task<(ContainerVisual Container, Visual[] Children)> CreateContainer(int count)
	{
		var anchor = new Border { Width = 1, Height = 1 };
		await UITestHelper.Load(anchor);
		var compositor = ElementCompositionPreview.GetElementVisual(anchor).Compositor;

		var container = compositor.CreateContainerVisual();
		var children = new Visual[count];
		for (var i = 0; i < count; i++)
		{
			children[i] = compositor.CreateSpriteVisual();
			container.Children.InsertAtTop(children[i]);
		}

		return (container, children);
	}

	private static void AssertOrder(IReadOnlyList<Visual> expected, ContainerVisual container)
	{
		var actual = container.Children.ToList();
		Assert.AreEqual(expected.Count, container.Children.Count);
		CollectionAssert.AreEqual(
			expected.ToList(),
			actual,
			$"Expected [{string.Join(", ", expected.Select(v => actual.IndexOf(v)))}] in bottom-to-top order.");
	}

	private static async Task<(Border Host, ContainerVisual Container, SpriteVisual Red, SpriteVisual Blue)> CreateOverlappingSprites()
	{
		var host = new Border
		{
			Width = 100,
			Height = 40,
			Background = new SolidColorBrush(Colors.White),
		};
		await UITestHelper.Load(host);
		var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;

		var container = compositor.CreateContainerVisual();
		container.Size = new Vector2(100, 40);
		ElementCompositionPreview.SetElementChildVisual(host, container);

		var red = compositor.CreateSpriteVisual();
		red.Brush = compositor.CreateColorBrush(Colors.Red);
		red.Size = new Vector2(60, 40);

		var blue = compositor.CreateSpriteVisual();
		blue.Brush = compositor.CreateColorBrush(Colors.Blue);
		blue.Size = new Vector2(60, 40);
		blue.Offset = new Vector3(40, 0, 0);

		return (host, container, red, blue);
	}

	private static async Task AssertOverlapColor(Border host, Color expected)
	{
		await UITestHelper.WaitForIdle();
		var screenshot = await UITestHelper.ScreenShot(host);

		// red covers 0-60, blue 40-100.
		ImageAssert.HasColorAt(screenshot, 20, 20, Colors.Red, tolerance: 10);
		ImageAssert.HasColorAt(screenshot, 50, 20, expected, tolerance: 10);
		ImageAssert.HasColorAt(screenshot, 80, 20, Colors.Blue, tolerance: 10);
	}
}
