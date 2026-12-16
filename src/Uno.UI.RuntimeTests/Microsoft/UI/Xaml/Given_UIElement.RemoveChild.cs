using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
#if HAS_UNO
using Microsoft.UI.Composition;
#endif

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

// Removing children from a panel: which child goes, in what order the others stay, in the element children and in the
// composition children alike, and that a removal at a known index or at either end doesn't search for the child.
partial class Given_UIElement
{
	private static Border[] AddBorders(Panel panel, int count)
	{
		var children = Enumerable.Range(0, count).Select(i => new Border { Tag = i }).ToArray();
		foreach (var child in children)
		{
			panel.Children.Add(child);
		}

		return children;
	}

	private static void AssertChildren(Panel panel, IEnumerable<UIElement> expected, string step)
	{
		CollectionAssert.AreEqual(expected.ToArray(), panel.Children.ToArray(), step);
#if HAS_UNO
		// The children's visuals, in the same order, among whatever other visuals the panel holds.
		var childVisuals = panel.Children.Select(c => c.Visual).ToArray();
		var known = new HashSet<Visual>(childVisuals);
		CollectionAssert.AreEqual(childVisuals, panel.Visual.Children.Where(known.Contains).ToArray(), step + " (visuals)");
		foreach (var child in panel.Children)
		{
			Assert.AreSame(panel.Visual, child.Visual.Parent, step + " (visual parent)");
		}
#endif
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow("StackPanel")]
	[DataRow("Canvas")]
	[DataRow("Grid")]
	public void When_Children_Removed_By_Index_And_By_Reference_Then_The_Others_Keep_Their_Order(string kind)
	{
		Panel panel = kind switch
		{
			"Canvas" => new Canvas(),
			"Grid" => new Grid(),
			_ => new StackPanel(),
		};
		var children = AddBorders(panel, 12).ToList<UIElement>();
		if (panel is Canvas)
		{
			// Z order sorts the drawing, not the lists.
			Canvas.SetZIndex(children[2], 5);
			Canvas.SetZIndex(children[7], -1);
		}

		void RemoveAt(int index, string step)
		{
			var removed = children[index];
			panel.Children.RemoveAt(index);
			children.RemoveAt(index);
			Assert.IsNull(((FrameworkElement)removed).Parent, step + " (parent)");
			AssertChildren(panel, children, step);
		}

		void Remove(int index, string step)
		{
			var removed = children[index];
			Assert.IsTrue(panel.Children.Remove(removed), step);
			children.RemoveAt(index);
			AssertChildren(panel, children, step);
		}

		RemoveAt(children.Count - 1, "RemoveAt, back");
		RemoveAt(0, "RemoveAt, front");
		RemoveAt(children.Count / 2, "RemoveAt, middle");
		Remove(children.Count - 1, "Remove, back");
		Remove(0, "Remove, front");
		Remove(children.Count / 2, "Remove, middle");

		var replacement = new Border();
		panel.Children[2] = replacement;
		children[2] = replacement;
		AssertChildren(panel, children, "replace");

		while (children.Count > 0)
		{
			RemoveAt(children.Count - 1, "RemoveAt, back, until empty");
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public void When_Removing_A_Child_That_Is_Not_There_Then_Nothing_Changes()
	{
		var panel = new StackPanel();
		var children = AddBorders(panel, 3);

		Assert.IsFalse(panel.Children.Remove(new Border()));

		AssertChildren(panel, children, "after removing a stranger");
	}

#if HAS_UNO
	[TestMethod]
	[RunsOnUIThread]
	public void When_Child_Removed_From_A_Removal_Callback_Then_Both_Go()
	{
		// Leaving the panel resets a child's inherited DataContext (Uno raises DataContextChanged outside the live tree):
		// its handler removes another child after the first left the element children and before its visual left.
		var panel = new StackPanel { DataContext = "context" };
		var children = AddBorders(panel, 6);
		var visualStillListed = false;
		children[4].DataContextChanged += (_, e) =>
		{
			if (e.NewValue is null && panel.Children.Contains(children[1]))
			{
				visualStillListed = panel.Visual.Children.Contains(children[4].Visual);
				panel.Children.Remove(children[1]);
			}
		};

		panel.Children.RemoveAt(4);

		Assert.IsTrue(visualStillListed, "The nested removal ran while the first child's visual was still listed");
		AssertChildren(panel, new[] { children[0], children[2], children[3], children[5] }, "after the nested removal");
	}

	[TestMethod]
	[RunsOnUIThread]
	public void When_Children_Moved_Then_Removed_By_Index()
	{
		// Move reorders the element children only; the visuals keep their order, so removals find them by searching.
		var panel = new StackPanel();
		var children = AddBorders(panel, 6).ToList<UIElement>();
		panel.Children.Move(0, 4);
		var moved = children[0];
		children.RemoveAt(0);
		children.Insert(4, moved);

		foreach (var index in new[] { 4, 0, 2 })
		{
			panel.Children.RemoveAt(index);
			children.RemoveAt(index);
			CollectionAssert.AreEqual(children.ToArray(), panel.Children.ToArray(), $"RemoveAt({index})");
			CollectionAssert.AreEquivalent(children.Select(c => c.Visual).ToArray(), panel.Visual.Children.ToArray(), $"RemoveAt({index}) (visuals)");
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public void When_XLoad_Materializing_Adds_A_Sibling_Then_The_Stub_Leaves()
	{
		// The stub's content builder runs user code after the stub's index is taken: here it adds a sibling before it.
		var panel = new StackPanel();
		var before = new Border();
		var after = new Border();
		var sibling = new Border();
		var content = new Border();
		var stub = new ElementStub(() =>
		{
			panel.Children.Insert(0, sibling);
			return content;
		});
		panel.Children.Add(before);
		panel.Children.Add(stub);
		panel.Children.Add(after);

		stub.Materialize();

		// The content goes where the stub was found, as before; the stub itself leaves, not the child now at its index.
		AssertChildren(panel, new UIElement[] { sibling, content, before, after }, "after materializing");
	}

	[TestMethod]
	[RunsOnUIThread]
	public void When_Child_Inserted_While_Another_Parent_Lists_It_Then_Removals_Find_The_First_Entry()
	{
		// Insert sets the parent before adding, so a child inserted into a second panel stays listed by the first; inserted
		// back into the first panel, it is listed there twice. A removal takes the first entry, as before.
		var p = new StackPanel();
		var q = new StackPanel();
		var a = new Border();
		var x = new Border();
		q.Children.Add(a);
		q.Children.Add(x);
		p.Children.Insert(0, x);
		q.Children.Insert(0, x);
		CollectionAssert.AreEqual(new UIElement[] { x, a, x }, q.Children.ToArray());

		q.Children.RemoveAt(2);

		CollectionAssert.AreEqual(new UIElement[] { a, x }, q.Children.ToArray());
		var visuals = new[] { a.Visual, x.Visual };
		CollectionAssert.AreEqual(visuals, q.Visual.Children.Where(visuals.Contains).ToArray(), "visuals");
	}

	[TestMethod]
	[RunsOnUIThread]
	public void When_Child_Added_Twice_Then_Removals_Find_The_First_Entry()
	{
		// Uno lists a child added again to its own parent twice (WinUI throws); a removal then takes the first entry.
		var panel = new StackPanel();
		var children = AddBorders(panel, 3);
		panel.Children.Add(children[0]);
		Assert.AreEqual(4, panel.Children.Count);

		panel.Children.RemoveAt(3);

		CollectionAssert.AreEqual(new UIElement[] { children[1], children[2], children[0] }, panel.Children.ToArray());
		var visuals = children.Select(c => c.Visual).ToArray();
		CollectionAssert.AreEqual(new[] { visuals[1], visuals[2], visuals[0] }, panel.Visual.Children.Where(visuals.Contains).ToArray());
	}

	[TestMethod]
	[RunsOnUIThread]
	public void When_Other_Visuals_Are_Below_And_Between_The_Children_Then_Only_The_Child_Visual_Goes()
	{
		var panel = new StackPanel();
		var below = panel.Visual.Compositor.CreateContainerVisual();
		panel.Visual.Children.InsertAtBottom(below);
		var children = AddBorders(panel, 4).ToList<UIElement>();
		var between = panel.Visual.Compositor.CreateContainerVisual();
		panel.Visual.Children.InsertAtTop(between);
		children.AddRange(AddBorders(panel, 4));

		foreach (var index in new[] { 7, 0, 3, 2, 3, 0, 1, 0 })
		{
			panel.Children.RemoveAt(index);
			children.RemoveAt(index);
			AssertChildren(panel, children, $"RemoveAt({index})");
		}

		CollectionAssert.AreEqual(new[] { below, between }, panel.Visual.Children.ToArray());
	}

	private sealed class CountingVisual(Compositor compositor) : ContainerVisual(compositor)
	{
		public static int Comparisons;

		public override bool Equals(object? obj)
		{
			Comparisons++;
			return base.Equals(obj);
		}

		public override int GetHashCode() => base.GetHashCode();
	}

	private sealed class CountingElement : FrameworkElement
	{
		public static int Comparisons;

		public override bool Equals(object? obj)
		{
			Comparisons++;
			return base.Equals(obj);
		}

		public override int GetHashCode() => base.GetHashCode();

		private protected override ContainerVisual CreateElementVisual() => new CountingVisual(ElementVisualCompositor);
	}

	private static (int elements, int visuals) ComparisonsToRemoveAll(int count, Action<Panel> removeOne)
	{
		var panel = new StackPanel();
		for (var i = 0; i < count; i++)
		{
			panel.Children.Add(new CountingElement());
		}

		CountingElement.Comparisons = 0;
		CountingVisual.Comparisons = 0;
		while (panel.Children.Count > 0)
		{
			removeOne(panel);
		}

		return (CountingElement.Comparisons, CountingVisual.Comparisons);
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow("RemoveAt, back")]
	[DataRow("RemoveAt, middle")]
	[DataRow("RemoveAt, front")]
	[DataRow("Remove, back")]
	[DataRow("Remove, front")]
	public void When_Children_Removed_One_By_One_Then_The_Comparisons_Grow_Linearly(string how)
	{
		// The comparisons searching for the child, counted on the elements and on their visuals: a search from the
		// front makes them grow with the square of the count (16 times for 4 times the children).
		Action<Panel> removeOne = how switch
		{
			"RemoveAt, back" => p => p.Children.RemoveAt(p.Children.Count - 1),
			"RemoveAt, middle" => p => p.Children.RemoveAt(p.Children.Count / 2),
			"RemoveAt, front" => p => p.Children.RemoveAt(0),
			"Remove, back" => p => p.Children.Remove(p.Children[p.Children.Count - 1]),
			_ => p => p.Children.Remove(p.Children[0]),
		};

		const int N = 500;
		var small = ComparisonsToRemoveAll(N, removeOne);
		var large = ComparisonsToRemoveAll(4 * N, removeOne);

		Assert.IsTrue(large.elements <= 8 * Math.Max(small.elements, N), $"Element comparisons: {small.elements:N0} for {N} children, {large.elements:N0} for {4 * N}");
		Assert.IsTrue(large.visuals <= 8 * Math.Max(small.visuals, N), $"Visual comparisons: {small.visuals:N0} for {N} children, {large.visuals:N0} for {4 * N}");
	}
#endif
}
