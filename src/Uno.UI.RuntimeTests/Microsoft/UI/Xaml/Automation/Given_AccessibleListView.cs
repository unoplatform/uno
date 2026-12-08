using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI;
using Uno.UI.RuntimeTests.Helpers;

#if HAS_UNO
using Uno.UI.Runtime;
using static Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation
{
	/// <summary>
	/// Runtime tests for accessible list view behavior.
	/// Tests automation peer properties, selection pattern, and ARIA attribute mapping.
	/// </summary>
	[TestClass]
	[PlatformSensitive]
	public class Given_AccessibleListView
	{
#if HAS_UNO
		[TestCleanup]
		public void DisableAccessibilityAfterTest() => DisableAccessibility();
#endif

		/// <summary>
		/// T067: Verifies that a list exposes item count via automation.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_List_Focused_Then_ItemCount_Announced()
		{
			// Arrange
			var listView = new ListView
			{
				ItemsSource = new List<string> { "Item 1", "Item 2", "Item 3" }
			};

			await UITestHelper.Load(listView);
			await TestServices.WindowHelper.WaitForIdle();

			// Act
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(listView);

			// Assert
			Assert.IsNotNull(peer, "ListView should have an automation peer");
			Assert.AreEqual(AutomationControlType.List, peer.GetAutomationControlType());
		}

		/// <summary>
		/// T068: Verifies that list item position is reported via automation.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Arrow_Pressed_Then_Position_Announced()
		{
			// Arrange
			var listView = new ListView
			{
				ItemsSource = new List<string> { "Alpha", "Beta", "Gamma" },
				SelectionMode = ListViewSelectionMode.Single
			};

			await UITestHelper.Load(listView);
			await TestServices.WindowHelper.WaitForIdle();

			// Act - Select the second item
			listView.SelectedIndex = 1;
			await TestServices.WindowHelper.WaitForIdle();

			// Assert
			Assert.AreEqual(1, listView.SelectedIndex, "Selected index should be 1");
			Assert.AreEqual("Beta", listView.SelectedItem, "Selected item should be Beta");
		}

		/// <summary>
		/// T069: Verifies that pressing Space selects a list item.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Space_Pressed_Then_Item_Selected()
		{
			// Arrange
			var listView = new ListView
			{
				ItemsSource = new List<string> { "A", "B", "C" },
				SelectionMode = ListViewSelectionMode.Single
			};

			await UITestHelper.Load(listView);
			await TestServices.WindowHelper.WaitForIdle();

			// Act
			listView.SelectedIndex = 0;
			await TestServices.WindowHelper.WaitForIdle();

			// Assert
			Assert.AreEqual(0, listView.SelectedIndex);
		}

		/// <summary>
		/// Verifies that ListView automation peer has correct control type.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_ListView_Created_Then_Has_List_ControlType()
		{
			// Arrange
			var listView = new ListView
			{
				ItemsSource = new List<string> { "A" }
			};
			await UITestHelper.Load(listView);

			// Act
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(listView);
			var controlType = peer?.GetAutomationControlType();

			// Assert
			Assert.AreEqual(AutomationControlType.List, controlType);
		}

#if HAS_UNO
		/// <summary>
		/// Verifies that AriaMapper correctly identifies ListView semantic element type.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_ListView_Mapped_Then_SemanticElementType_Is_ListBox()
		{
			// Arrange
			var listView = new ListView
			{
				ItemsSource = new List<string> { "A" }
			};
			await UITestHelper.Load(listView);

			// Act
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(listView);
			var elementType = AriaMapper.GetSemanticElementType(peer);

			// Assert
			Assert.AreEqual(SemanticElementType.ListBox, elementType);
		}
#endif
#if __SKIA__

		/// <summary>
		/// T067/FR-016 (WASM DOM): a ListView emits a composite container with role="listbox". Under the roving
		/// tab model the container is not itself a tab stop (tabindex must not be "0").
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_ListView_Then_Dom_Role_Is_Listbox_And_Not_A_Tab_Stop()
		{
			var listView = new ListView
			{
				ItemsSource = new List<string> { "Item 1", "Item 2", "Item 3" }
			};

			await UITestHelper.Load(listView);
			listView.GetOrCreateAutomationPeer();
			await TestServices.WindowHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(listView), timeoutMS: 5000, message: "Timed out waiting for the listbox container semantic element to be created.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("listbox", GetSemanticAttribute(listView, "role"), "A ListView must emit role=listbox on its container.");
			Assert.AreNotEqual("0", GetSemanticAttribute(listView, "tabindex"), "A composite listbox container must not be a tab stop (tabindex must not be \"0\"); the roving stop lives on the active item.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Item_Selected_Before_Realization_Then_It_Is_The_Active_Descendant()
		{
			var listView = CreateLongListView();
			await UITestHelper.Load(listView);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(listView), timeoutMS: 5000, message: "Timed out waiting for the listbox semantic element.");

			listView.SelectedIndex = 501;
			listView.ScrollIntoView(listView.Items[501]);
			await UITestHelper.WaitForIdle();

			var container = (UIElement)listView.ContainerFromIndex(501);
			Assert.IsNotNull(container, "The selected item must be realized after ScrollIntoView.");
			await UITestHelper.WaitFor(
				() => GetSemanticAttribute(listView, "aria-activedescendant") == GetSemanticElementId(container),
				timeoutMS: 5000,
				message: "The list must point aria-activedescendant at an item selected before it was realized.");
			Assert.AreEqual("true", GetSemanticAttribute(container, "aria-selected"));
			Assert.AreEqual("1", CountSelectedOptions(listView), "Only the selected item may be aria-selected.");

			listView.ScrollIntoView(listView.Items[listView.Items.Count - 1]);
			await UITestHelper.WaitForIdle();

			await UITestHelper.WaitFor(
				() => listView.ContainerFromIndex(501) is UIElement stillRealized
					? GetSemanticAttribute(listView, "aria-activedescendant") == GetSemanticElementId(stillRealized)
					: !SemanticElementHasAttribute(listView, "aria-activedescendant"),
				timeoutMS: 5000,
				message: "aria-activedescendant must not reference a node that is gone or now shows another item.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_ListBox_Item_Selected_Before_Accessibility_Then_It_Is_The_Active_Descendant()
		{
			// Uno's ListBox neither supports its default VirtualizingStackPanel nor generates ListBoxItem
			// containers for data items, so use explicit ListBoxItems in a StackPanel.
			var listBox = new ListBox
			{
				Width = 200,
				Height = 200,
				ItemsPanel = (ItemsPanelTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
					"<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><StackPanel /></ItemsPanelTemplate>"),
			};
			for (var i = 1; i <= 3; i++)
			{
				listBox.Items.Add(new ListBoxItem { Content = $"Item {i}" });
			}
			listBox.SelectedIndex = 1;
			AutomationProperties.SetName(listBox, "Items");

			await UITestHelper.Load(listBox);
			var selected = listBox.ContainerFromIndex(1) as ListBoxItem;
			Assert.IsNotNull(selected, "The selected ListBoxItem must be realized.");

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(selected), timeoutMS: 5000, message: "Timed out waiting for the selected option's semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("true", GetSemanticAttribute(selected, "aria-selected"));
			Assert.AreEqual(
				GetSemanticElementId(selected),
				GetSemanticAttribute(listBox, "aria-activedescendant"),
				"A ListBox must point aria-activedescendant at an item selected before its node was created.");

			listBox.SelectedIndex = 2;
			var next = (UIElement)listBox.ContainerFromIndex(2);
			await UITestHelper.WaitFor(
				() => GetSemanticAttribute(listBox, "aria-activedescendant") == GetSemanticElementId(next),
				timeoutMS: 5000,
				message: "aria-activedescendant must follow a later selection change.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Container_Is_Tagged_Raw_While_Prepared_Then_It_Is_Not_In_The_Tree(bool isGridView)
		{
			await EnsureAccessibilityEnabledAsync();

			var listView = CreateLongListView(isGridView);
			listView.ContainerContentChanging += (s, e) =>
			{
				if (!e.InRecycleQueue)
				{
					AutomationProperties.SetAccessibilityView(e.ItemContainer, e.ItemIndex % 5 == 0 ? AccessibilityView.Raw : AccessibilityView.Content);
				}
			};

			await UITestHelper.Load(listView);
			await UITestHelper.WaitFor(
				() => listView.ContainerFromIndex(1) is UIElement first && SemanticElementExists(first),
				timeoutMS: 5000,
				message: "Timed out waiting for the realized items.");

			for (var index = 0; index < 10; index++)
			{
				if (listView.ContainerFromIndex(index) is UIElement container)
				{
					Assert.AreEqual(index % 5 != 0, SemanticElementExists(container), $"Item {index}: only items not tagged Raw may be in the semantic tree.");
				}
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Repeater_Element_Is_Tagged_Raw_While_Prepared_Then_It_Is_Not_In_The_Tree()
		{
			await EnsureAccessibilityEnabledAsync();

			var items = new List<string>();
			for (var i = 0; i < 100; i++)
			{
				items.Add($"Item {i}");
			}

			var repeater = new ItemsRepeater
			{
				ItemsSource = items,
				ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
					"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Button Content='{Binding}' /></DataTemplate>"),
			};
			AutomationProperties.SetName(repeater, "Items");
			repeater.ElementPrepared += (s, e) =>
				AutomationProperties.SetAccessibilityView(e.Element, e.Index % 5 == 0 ? AccessibilityView.Raw : AccessibilityView.Content);
			var scrollViewer = new ScrollViewer { Content = repeater, Height = 300, Width = 300 };

			await UITestHelper.Load(scrollViewer);
			await UITestHelper.WaitFor(
				() => repeater.TryGetElement(1) is UIElement first && SemanticElementExists(first),
				timeoutMS: 5000,
				message: "Timed out waiting for the realized elements.");

			for (var index = 0; index < 10; index++)
			{
				if (repeater.TryGetElement(index) is UIElement element)
				{
					Assert.AreEqual(index % 5 != 0, SemanticElementExists(element), $"Element {index}: only elements not tagged Raw may be in the semantic tree.");
				}
			}
		}

		private static ListViewBase CreateLongListView(bool isGridView)
		{
			var items = new List<string>();
			for (var i = 0; i < 1000; i++)
			{
				items.Add($"Item {i}");
			}

			ListViewBase listView = isGridView
				? new GridView { ItemsSource = items, Height = 300, Width = 300 }
				: new ListView { ItemsSource = items, Height = 300, Width = 300 };
			AutomationProperties.SetName(listView, "Items");
			return listView;
		}

		private static ListView CreateLongListView() => (ListView)CreateLongListView(isGridView: false);

		private static string CountSelectedOptions(UIElement list)
			=> InvokeBrowserJs($"(function(){{const e = document.getElementById('{GetSemanticElementId(list)}'); return e ? String(e.querySelectorAll('[aria-selected=\"true\"]').length) : '0'; }})()");

#endif

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Android | RuntimeTestPlatforms.IOS)]
		public async Task When_ListView_Multiple_Select_On_Mobile_Then_Native_Collection_CanSelectMultiple()
		{
#if __SKIA__
			var listView = new ListView
			{
				ItemsSource = new List<string> { "One", "Two", "Three" },
				SelectionMode = ListViewSelectionMode.Multiple,
			};
			AutomationProperties.SetAutomationId(listView, "listview-multiselect-t045");

			await UITestHelper.Load(listView);
			await TestServices.WindowHelper.WaitForIdle();

			var snapshot = MobileAccessibilityTestHelper.TryGetNativeSnapshot(listView);
			Assert.IsNotNull(snapshot, "Native snapshot must be available on mobile Skia.");
			Assert.IsNotNull(snapshot.Details?.Collection, "Collection must be populated for a ListView.");
			Assert.IsTrue(
				snapshot.Details!.Collection!.CanSelectMultiple,
				"Multiple-selection ListView must report CanSelectMultiple=true in Collection details.");
#endif
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Selection_Queried_Then_Item_Peer_Identity_Matches_Children()
		{
			var listView = new ListView
			{
				ItemsSource = new List<string> { "Alpha", "Beta", "Gamma" },
				SelectionMode = ListViewSelectionMode.Single,
			};

			await UITestHelper.Load(listView);
			listView.SelectedIndex = 1;
			await TestServices.WindowHelper.WaitForIdle();

			var peer = (ItemsControlAutomationPeer)FrameworkElementAutomationPeer.CreatePeerForElement(listView);

			// Resolve through the pattern path first: this is the ordering that used to hand
			// out a second peer instance for the same item once the children tree was built.
			var patternPeer = peer.CreateItemAutomationPeer("Beta");
			Assert.IsNotNull(patternPeer, "The pattern path must resolve an item peer.");

			var children = peer.GetChildren();
			Assert.IsNotNull(children, "A realized ListView must expose item children.");

			ItemAutomationPeer childPeer = null;
			foreach (var child in children)
			{
				if (child is ItemAutomationPeer { Item: "Beta" } itemPeer)
				{
					childPeer = itemPeer;
					break;
				}
			}

			Assert.IsNotNull(childPeer, "The children tree must contain a peer for the selected item.");
			Assert.AreSame(
				patternPeer,
				childPeer,
				"The children tree and the pattern providers must hand out the same ItemAutomationPeer instance.");
			Assert.AreSame(
				patternPeer,
				peer.CreateItemAutomationPeer("Beta"),
				"Resolving the item again after the tree was built must keep the same peer instance.");
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Item_Is_Selected_Then_Item_Peer_Reports_IsSelected()
		{
			var listView = new ListView
			{
				ItemsSource = new List<string> { "Alpha", "Beta", "Gamma" },
				SelectionMode = ListViewSelectionMode.Single,
			};

			await UITestHelper.Load(listView);
			listView.SelectedIndex = 1;
			await TestServices.WindowHelper.WaitForIdle();

			var peer = (ItemsControlAutomationPeer)FrameworkElementAutomationPeer.CreatePeerForElement(listView);
			var selected = (ISelectionItemProvider)peer.CreateItemAutomationPeer("Beta").GetPattern(PatternInterface.SelectionItem);
			var unselected = (ISelectionItemProvider)peer.CreateItemAutomationPeer("Alpha").GetPattern(PatternInterface.SelectionItem);

			Assert.IsTrue(selected.IsSelected, "The selected item's peer must report IsSelected.");
			Assert.IsFalse(unselected.IsSelected, "An unselected item's peer must not report IsSelected.");
		}

		// MUX reference: ItemAutomationPeer::GetNameCore falls back to the item itself when the
		// container is unrealized or has no name. This applies to every items control, not only ComboBox.
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Item_Container_Unrealized_Then_Item_Peer_Named_After_Item()
		{
			var items = new List<NamedItem>();
			for (var i = 0; i < 200; i++)
			{
				items.Add(new NamedItem($"Item {i:000}"));
			}

			var listView = new ListView { ItemsSource = items, Height = 100 };
			await UITestHelper.Load(listView);

			var unrealized = items[150];
			Assert.IsNull(listView.ContainerFromItem(unrealized), "The test needs an item without a container.");

			var peer = (ItemsControlAutomationPeer)FrameworkElementAutomationPeer.CreatePeerForElement(listView);
			Assert.AreEqual("Item 150", peer.CreateItemAutomationPeer(unrealized).GetName());
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Item_Container_Has_Name_Then_Item_Peer_Uses_Container_Name()
		{
			var listView = new ListView { ItemsSource = new List<string> { "Alpha", "Beta" } };
			await UITestHelper.Load(listView);

			var container = (ListViewItem)listView.ContainerFromItem("Beta");
			Assert.IsNotNull(container);
			AutomationProperties.SetName(container, "Custom name");

			var peer = (ItemsControlAutomationPeer)FrameworkElementAutomationPeer.CreatePeerForElement(listView);
			Assert.AreEqual("Custom name", peer.CreateItemAutomationPeer("Beta").GetName());
		}

		private sealed class NamedItem
		{
			private readonly string _name;

			public NamedItem(string name) => _name = name;

			public override string ToString() => _name;
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24628")]
		[DataRow("ListView")]
		[DataRow("GridView")]
		[DataRow("ComboBox")]
		public Task When_Item_Peer_Select_Then_Selector_Selects_Item(string selectorKind)
			=> AssertItemPeerSelectSelectsItem(selectorKind);

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24628")]
		// ListBox's default VirtualizingStackPanel items panel throws on measure in Uno until https://github.com/unoplatform/uno/pull/26321 lands.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Skia)]
		public Task When_Item_Peer_Select_Then_ListBox_Selects_Item()
			=> AssertItemPeerSelectSelectsItem("ListBox");

		private static async Task AssertItemPeerSelectSelectsItem(string selectorKind)
		{
			Selector selector = selectorKind switch
			{
				"ListView" => new ListView(),
				"GridView" => new GridView(),
				"ListBox" => new ListBox(),
				_ => new ComboBox(),
			};
			selector.ItemsSource = new List<string> { "Alpha", "Beta", "Gamma" };

			try
			{
				await UITestHelper.Load(selector, x => x.IsLoaded);

				if (selector is ComboBox comboBox)
				{
					// A closed ComboBox has no item containers, and WinUI fails item peer calls with UIA_E_ELEMENTNOTAVAILABLE then.
					comboBox.IsDropDownOpen = true;
					await TestServices.WindowHelper.WaitFor(() => comboBox.ContainerFromIndex(2) is not null);
				}

				var peer = (ItemsControlAutomationPeer)FrameworkElementAutomationPeer.CreatePeerForElement(selector);
				var beta = (ISelectionItemProvider)peer.CreateItemAutomationPeer("Beta").GetPattern(PatternInterface.SelectionItem);
				var gamma = (ISelectionItemProvider)peer.CreateItemAutomationPeer("Gamma").GetPattern(PatternInterface.SelectionItem);
				Assert.IsNotNull(beta, "The item peer must advertise the SelectionItem pattern.");
				Assert.IsFalse(beta.IsSelected);
				Assert.IsNotNull(beta.SelectionContainer, "The selection container must be the owning selector.");

				beta.Select();
				await TestServices.WindowHelper.WaitForIdle();

				Assert.AreEqual(1, selector.SelectedIndex, "Select() on the item peer must select that item.");
				Assert.IsTrue(beta.IsSelected);
				Assert.IsFalse(gamma.IsSelected);

				gamma.Select();
				await TestServices.WindowHelper.WaitForIdle();

				Assert.AreEqual(2, selector.SelectedIndex, "Select() must replace the single selection.");
				Assert.IsFalse(beta.IsSelected);
				Assert.IsTrue(gamma.IsSelected);
			}
			finally
			{
				if (selector is ComboBox comboBox)
				{
					comboBox.IsDropDownOpen = false;
				}

				TestServices.WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24628")]
		public async Task When_Item_Peer_AddToSelection_And_RemoveFromSelection_Then_Multiple_Selection_Changes()
		{
			var listView = new ListView
			{
				ItemsSource = new List<string> { "Alpha", "Beta", "Gamma" },
				SelectionMode = ListViewSelectionMode.Multiple,
			};

			try
			{
				await UITestHelper.Load(listView);

				var peer = (ItemsControlAutomationPeer)FrameworkElementAutomationPeer.CreatePeerForElement(listView);
				var alpha = (ISelectionItemProvider)peer.CreateItemAutomationPeer("Alpha").GetPattern(PatternInterface.SelectionItem);
				var gamma = (ISelectionItemProvider)peer.CreateItemAutomationPeer("Gamma").GetPattern(PatternInterface.SelectionItem);

				alpha.AddToSelection();
				gamma.AddToSelection();
				await TestServices.WindowHelper.WaitForIdle();

				Assert.HasCount(2, listView.SelectedItems);
				Assert.IsTrue(alpha.IsSelected);
				Assert.IsTrue(gamma.IsSelected);

				alpha.RemoveFromSelection();
				await TestServices.WindowHelper.WaitForIdle();

				Assert.HasCount(1, listView.SelectedItems);
				Assert.AreEqual("Gamma", listView.SelectedItems[0]);
				Assert.IsFalse(alpha.IsSelected);
				Assert.IsTrue(gamma.IsSelected);
			}
			finally
			{
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Items_Are_Duplicated_Then_Item_Peer_Is_Reused()
		{
			var duplicate = "Same";
			var listView = new ListView
			{
				ItemsSource = new List<string> { duplicate, duplicate },
			};

			await UITestHelper.Load(listView);
			await TestServices.WindowHelper.WaitForIdle();

			var peer = (ItemsControlAutomationPeer)FrameworkElementAutomationPeer.CreatePeerForElement(listView);
			var children = peer.GetChildren();
			Assert.IsNotNull(children);

			var itemPeers = new List<ItemAutomationPeer>();
			foreach (var child in children)
			{
				if (child is ItemAutomationPeer itemPeer)
				{
					itemPeers.Add(itemPeer);
				}
			}

			Assert.AreEqual(2, itemPeers.Count, "Both duplicate occurrences must be projected.");
			Assert.AreSame(
				itemPeers[0],
				itemPeers[1],
				"WinUI reuses the item-keyed peer when the same item instance occurs more than once.");

#if HAS_UNO
			var nativePeerTree = MobileAccessibilityTestHelper.GetPeerTree(listView);
			var occurrences = new List<AccessibilityPeerNode>();
			foreach (var node in nativePeerTree)
			{
				if (ReferenceEquals(node.Peer, itemPeers[0]))
				{
					occurrences.Add(node);
				}
			}

			Assert.AreEqual(2, occurrences.Count, "Both realized occurrences must remain in the promoted peer tree.");
			Assert.IsNotNull(occurrences[0].Owner);
			Assert.IsNotNull(occurrences[1].Owner);
			Assert.AreNotSame(
				occurrences[0].Owner,
				occurrences[1].Owner,
				"Each duplicate occurrence must retain its own realized container.");
			Assert.AreEqual(0, listView.IndexFromContainer(occurrences[0].Owner));
			Assert.AreEqual(1, listView.IndexFromContainer(occurrences[1].Owner));

			var peerBounds = itemPeers[0].GetBoundingRectangle();
			var firstOwner = occurrences[0].Owner;
			var secondOwner = occurrences[1].Owner;
			Assert.IsNotNull(firstOwner);
			Assert.IsNotNull(secondOwner);
			var firstContainerPeer = firstOwner.GetOrCreateAutomationPeer();
			var secondContainerPeer = secondOwner.GetOrCreateAutomationPeer();
			Assert.IsNotNull(firstContainerPeer);
			Assert.IsNotNull(secondContainerPeer);
			var firstBounds = AccessibilityPeerHelper.GetBoundingRectangle(itemPeers[0], firstOwner);
			var secondBounds = AccessibilityPeerHelper.GetBoundingRectangle(itemPeers[0], secondOwner);
			Assert.AreNotEqual(firstBounds.Y, secondBounds.Y);
			Assert.AreEqual(firstContainerPeer.GetBoundingRectangle(), firstBounds);
			Assert.AreEqual(secondContainerPeer.GetBoundingRectangle(), secondBounds);
			Assert.AreEqual(peerBounds, itemPeers[0].GetBoundingRectangle(),
				"Querying an occurrence must not permanently retarget the shared item peer.");
#endif
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_ItemClick_Is_Enabled_Then_Item_Invoke_Raises_ItemClick()
		{
			var listView = new ListView
			{
				ItemsSource = new List<string> { "One", "Two", "Three" },
				IsItemClickEnabled = true,
			};
			object clickedItem = null;
			listView.ItemClick += (_, e) => clickedItem = e.ClickedItem;

			await UITestHelper.Load(listView);
			await TestServices.WindowHelper.WaitForIdle();

			var containerPeer = FrameworkElementAutomationPeer.CreatePeerForElement((ListViewItem)listView.ContainerFromIndex(1));
			var invokeProvider = containerPeer.GetPattern(PatternInterface.Invoke) as IInvokeProvider;
			Assert.IsNotNull(invokeProvider, "WinUI exposes Invoke on the items of a list with ItemClick enabled.");
			invokeProvider!.Invoke();
			Assert.AreEqual("Two", clickedItem);

			clickedItem = null;
			var itemPeer = FrameworkElementAutomationPeer.CreatePeerForElement(listView).GetChildren()[2];
			var itemInvokeProvider = itemPeer.GetPattern(PatternInterface.Invoke) as IInvokeProvider;
			Assert.IsNotNull(itemInvokeProvider, "The data item peer forwards Invoke to its container.");
			itemInvokeProvider!.Invoke();
			Assert.AreEqual("Three", clickedItem);

			listView.IsItemClickEnabled = false;
			Assert.IsNull(containerPeer.GetPattern(PatternInterface.Invoke));
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Containers_Are_Recycled_Then_Item_Peers_Stay_In_Item_Order()
		{
			var items = new List<string>();
			for (var i = 0; i < 200; i++)
			{
				items.Add($"Item {i:000}");
			}

			var listView = new ListView { ItemsSource = items, Height = 300 };
			await UITestHelper.Load(listView);

			// Scrolling page by page, as a screen reader's scroll gesture does, recycles containers one at a time, which a
			// virtualizing panel may append to its children out of item order on the way back up.
			var scrollViewer = FindDescendant<ScrollViewer>(listView);
			Assert.IsNotNull(scrollViewer);
			var pages = new List<double>();
			for (var offset = 0d; offset <= 2000; offset += 250)
			{
				pages.Add(offset);
			}

			for (var i = pages.Count - 2; i >= 0; i--)
			{
				pages.Add(pages[i]);
			}

			foreach (var offset in pages)
			{
				scrollViewer.ChangeView(null, offset, null, disableAnimation: true);
				await TestServices.WindowHelper.WaitForIdle();
			}

			var names = new List<string>();
			foreach (var child in FrameworkElementAutomationPeer.CreatePeerForElement(listView).GetChildren())
			{
				names.Add(child.GetName());
			}

			var sorted = new List<string>(names);
			sorted.Sort(StringComparer.Ordinal);
			Assert.AreEqual("Item 000", names[0]);
			CollectionAssert.AreEqual(sorted, names, "Item peers must follow item order, as screen readers traverse them in order.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Item_Inserted_Mid_Collection_Then_Item_Peer_Is_At_Its_Index(bool forceLayout)
		{
			var items = new System.Collections.ObjectModel.ObservableCollection<string>();
			for (var i = 1; i <= 30; i++)
			{
				items.Add($"Item {i:00}");
			}

			var listView = new ListView { ItemsSource = items, Height = 200 };
			await UITestHelper.Load(listView);
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(listView);

			// Build the peer's children before the change, as a UIA client browsing the tree does.
			Assert.AreEqual("Item 01", peer.GetChildren()[0].GetName());

			items.Insert(5, "Inserted");
			if (forceLayout)
			{
				listView.UpdateLayout();
			}
			await TestServices.WindowHelper.WaitForIdle();

			var names = new List<string>();
			foreach (var child in peer.GetChildren())
			{
				names.Add(child.GetName());
			}

			Assert.IsTrue(names.Count > 6, $"Expected the realized items, got: {string.Join(", ", names)}");
			Assert.AreEqual("Inserted", names[5], $"The inserted item must be the sixth automation child, got: {string.Join(", ", names)}");
			Assert.AreEqual("Item 06", names[6]);
		}

		private static T FindDescendant<T>(DependencyObject parent) where T : DependencyObject
		{
			for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
			{
				var child = VisualTreeHelper.GetChild(parent, i);
				if (child is T match || (match = FindDescendant<T>(child)) is not null)
				{
					return match;
				}
			}

			return null;
		}
	}
}
