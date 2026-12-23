using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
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
	/// Runtime tests for the DataGrid ARIA grid pattern mapping on Skia. The Community Toolkit
	/// DataGrid is not referenced here, so these use mock peers whose control type and patterns
	/// mirror the real toolkit peers (verified by reflection against
	/// Uno.CommunityToolkit.WinUI.UI.Controls.DataGrid 7.1.205):
	///   - DataGridAutomationPeer              -> AutomationControlType.DataGrid, IGrid + ISelection
	///   - DataGridColumnHeaderAutomationPeer  -> AutomationControlType.HeaderItem, no GridItem
	///   - DataGridItemAutomationPeer (row)    -> AutomationControlType.DataItem, ISelectionItem
	///   - DataGridCellAutomationPeer          -> AutomationControlType.Custom, IGridItem + ISelectionItem
	/// Before the fix, headers mapped to a role-less generic node that emitted the invalid ARIA
	/// role "headeritem", and cells (Custom) emitted no role at all. AriaMapper.GetSemanticElementType
	/// must now resolve them to ColumnHeader / GridCell so the factory emits role="columnheader"
	/// and role="gridcell".
	///
	/// Two layers are covered:
	///   - HAS_UNO: the AriaMapper type resolution (runs on all Skia, incl. Desktop / CI).
	///   - Wasm: the full C# -> JSImport -> TS -> semantic-DOM emission, asserted against the
	///     real <c>#uno-semantics-root</c> overlay (the same tree an external runner inspects).
	/// </summary>
	[TestClass]
	[PlatformSensitive]
	public partial class Given_AccessibleDataGrid
	{
#if HAS_UNO
		[TestCleanup]
		public void DisableAccessibilityAfterTest() => DisableAccessibility();
#endif

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_ColumnHeader_Then_SemanticType_Is_ColumnHeader()
		{
			var control = new ColumnHeaderControl();
			await UITestHelper.Load(control, x => x.IsLoaded);

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(control);
			Assert.IsNotNull(peer);

			Assert.AreEqual(
				SemanticElementType.ColumnHeader,
				AriaMapper.GetSemanticElementType(peer),
				"A HeaderItem peer must map to ColumnHeader (role=columnheader), not a generic 'headeritem' node.");
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Cell_With_GridItem_Then_SemanticType_Is_GridCell()
		{
			var control = new GridCellControl();
			await UITestHelper.Load(control, x => x.IsLoaded);

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(control);
			Assert.IsNotNull(peer);

			Assert.AreEqual(
				SemanticElementType.GridCell,
				AriaMapper.GetSemanticElementType(peer),
				"A Custom peer exposing the GridItem pattern must map to GridCell (role=gridcell), not a role-less generic node.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(AutomationControlType.Text, true, SemanticElementType.GridCell)]
		[DataRow(AutomationControlType.CheckBox, true, SemanticElementType.GridCell)]
		[DataRow(AutomationControlType.Button, false, SemanticElementType.Button)]
		[DataRow(AutomationControlType.DataItem, false, SemanticElementType.GridRow)]
		public async Task When_Typed_Peer_Exposes_GridItem_Then_It_Is_A_GridCell_Only_In_A_DataGrid(AutomationControlType controlType, bool inDataGrid, SemanticElementType expected)
		{
			// A CalendarView item (Button / DataItem) exposes GridItem too, but outside a grid a gridcell is invalid ARIA.
			var cell = new ConfiguredGridCellControl { ControlType = controlType };
			Panel host = inDataGrid ? new GridPanelControl() : new StackPanel();
			host.Children.Add(cell);
			await UITestHelper.Load(host, x => x.IsLoaded);

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(cell);

			Assert.AreEqual(expected, AriaMapper.GetSemanticElementType(peer, cell));
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_CalendarView_Day_Items_Then_SemanticType_Is_Not_GridCell()
		{
			var calendar = new CalendarView();
			await UITestHelper.Load(calendar);

			var dayItems = MUXControlsTestApp.Utilities.VisualTreeUtils.FindVisualChildrenByType<CalendarViewDayItem>(calendar);
			Assert.IsTrue(dayItems.Count > 0, "The CalendarView must realize its day items.");

			foreach (var item in dayItems)
			{
				var peer = FrameworkElementAutomationPeer.CreatePeerForElement(item);
				Assert.AreNotEqual(SemanticElementType.GridCell, AriaMapper.GetSemanticElementType(peer, item), "A CalendarView day item is not in a grid row.");
			}
		}
#endif

#if __SKIA__
		// The DOM-level tests below assert the rendered semantic overlay on WASM Skia — the same
		// #uno-semantics-root tree an external (Playwright/Appium) runner reads — but with the fix
		// compiled in via project reference, so they are the in-repo "after" for the WASM backend.

		/// <summary>
		/// Issues #1/#2/#5 (grid container): a DataGrid peer exposing IGrid + ISelection emits
		/// role="grid" with aria-rowcount / aria-colcount and aria-multiselectable for Extended
		/// selection. Before the fix the container already mapped to grid, but multiselectable was
		/// never surfaced.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Grid_Then_Dom_Emits_Grid_Role_Counts_And_Multiselectable()
		{
			var control = new GridContainerControl();

			await UITestHelper.Load(control, x => x.IsLoaded);
			control.GetOrCreateAutomationPeer();
			await TestServices.WindowHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(control), timeoutMS: 5000, message: "Timed out waiting for the grid semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("grid", GetSemanticAttribute(control, "role"), "A DataGrid peer must emit role=grid.");
			Assert.AreEqual("500", GetSemanticAttribute(control, "aria-rowcount"), "aria-rowcount must come from IGridProvider.RowCount.");
			Assert.AreEqual("3", GetSemanticAttribute(control, "aria-colcount"), "aria-colcount must come from IGridProvider.ColumnCount.");
			Assert.AreEqual("true", GetSemanticAttribute(control, "aria-multiselectable"), "Extended selection (ISelectionProvider.CanSelectMultiple) must emit aria-multiselectable.");
		}

		/// <summary>
		/// Issue #1 (column header): a HeaderItem peer emits role="columnheader" instead of the
		/// invalid role="headeritem" the generic path produced before the fix.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_ColumnHeader_Then_Dom_Role_Is_ColumnHeader()
		{
			var control = new ColumnHeaderControl();

			await UITestHelper.Load(control, x => x.IsLoaded);
			control.GetOrCreateAutomationPeer();
			await TestServices.WindowHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(control), timeoutMS: 5000, message: "Timed out waiting for the column-header semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("columnheader", GetSemanticAttribute(control, "role"), "A HeaderItem peer must emit role=columnheader (not the invalid 'headeritem').");
		}

		/// <summary>
		/// Issue #4 (sort, emission path): the column header surfaces aria-sort from the generic
		/// ItemStatus channel. WCT 7.1.205 leaves this empty (upstream-blocked), so the test drives a
		/// peer that reports an "Ascending" status to prove the emission path the fix added is wired.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_ColumnHeader_Sorted_Then_Dom_Emits_Aria_Sort()
		{
			var control = new SortedColumnHeaderControl();

			await UITestHelper.Load(control, x => x.IsLoaded);
			control.GetOrCreateAutomationPeer();
			await TestServices.WindowHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(control), timeoutMS: 5000, message: "Timed out waiting for the sorted column-header semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("columnheader", GetSemanticAttribute(control, "role"));
			Assert.AreEqual("ascending", GetSemanticAttribute(control, "aria-sort"), "A column header reporting an ascending ItemStatus must emit aria-sort=ascending.");
		}

		/// <summary>
		/// Issues #1/#2/#5 (cell): a Custom peer exposing IGridItem + ISelectionItem emits
		/// role="gridcell" with 1-based aria-rowindex / aria-colindex and aria-selected. Before the
		/// fix the cell rendered role-less with none of these.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Cell_Then_Dom_Emits_GridCell_Role_Indices_And_Selected()
		{
			var control = new GridCellControl();

			await UITestHelper.Load(control, x => x.IsLoaded);
			control.GetOrCreateAutomationPeer();
			await TestServices.WindowHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(control), timeoutMS: 5000, message: "Timed out waiting for the grid-cell semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("gridcell", GetSemanticAttribute(control, "role"), "A GridItem peer must emit role=gridcell.");
			// GridItemProvider is 0-based (Row=4, Column=1); ARIA aria-rowindex/aria-colindex are 1-based.
			Assert.AreEqual("5", GetSemanticAttribute(control, "aria-rowindex"), "aria-rowindex must be IGridItemProvider.Row + 1.");
			Assert.AreEqual("2", GetSemanticAttribute(control, "aria-colindex"), "aria-colindex must be IGridItemProvider.Column + 1.");
			Assert.AreEqual("true", GetSemanticAttribute(control, "aria-selected"), "A selected cell (ISelectionItemProvider.IsSelected) must emit aria-selected=true.");
		}

		/// <summary>
		/// Issues #1/#5 (row), plus the bogus-uniform-index regression: a DataItem peer emits
		/// role="row" and aria-selected from ISelectionItem, and must NOT carry aria-rowindex (the row
		/// peer reports no position; the per-row index travels on each cell). Before the fix every row
		/// emitted aria-rowindex=1.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Row_Then_Dom_Emits_Row_Role_Selected_And_No_Bogus_RowIndex()
		{
			var control = new GridRowControl();

			await UITestHelper.Load(control, x => x.IsLoaded);
			control.GetOrCreateAutomationPeer();
			await TestServices.WindowHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(control), timeoutMS: 5000, message: "Timed out waiting for the grid-row semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("row", GetSemanticAttribute(control, "role"), "A DataItem peer must emit role=row.");
			Assert.AreEqual("false", GetSemanticAttribute(control, "aria-selected"), "An unselected row must emit aria-selected=false.");
			Assert.IsFalse(SemanticElementHasAttribute(control, "aria-rowindex"), "A row with no known position must NOT emit aria-rowindex (no more uniform 'row 1').");
		}

		/// <summary>
		/// Issue #5 hygiene: a single-selection grid must NOT advertise aria-multiselectable (the
		/// attribute is emitted only for multi-select), while still being a role=grid with counts.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_SingleSelect_Grid_Then_No_Multiselectable()
		{
			var control = new GridContainerControl { CanSelectMultipleValue = false };

			await UITestHelper.Load(control, x => x.IsLoaded);
			control.GetOrCreateAutomationPeer();
			await TestServices.WindowHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(control), timeoutMS: 5000, message: "Timed out waiting for the single-select grid semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("grid", GetSemanticAttribute(control, "role"));
			Assert.AreEqual("500", GetSemanticAttribute(control, "aria-rowcount"));
			Assert.IsFalse(SemanticElementHasAttribute(control, "aria-multiselectable"), "A single-selection grid must NOT emit aria-multiselectable.");
		}

		/// <summary>
		/// Issue #2 hygiene: an empty grid (RowCount/ColumnCount 0) omits aria-rowcount/aria-colcount
		/// but still announces role=grid.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Empty_Grid_Then_No_Counts_But_Role_Grid()
		{
			var control = new GridContainerControl { RowCountValue = 0, ColumnCountValue = 0 };

			await UITestHelper.Load(control, x => x.IsLoaded);
			control.GetOrCreateAutomationPeer();
			await TestServices.WindowHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(control), timeoutMS: 5000, message: "Timed out waiting for the empty grid semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("grid", GetSemanticAttribute(control, "role"), "An empty grid is still role=grid.");
			Assert.IsFalse(SemanticElementHasAttribute(control, "aria-rowcount"), "RowCount=0 must omit aria-rowcount.");
			Assert.IsFalse(SemanticElementHasAttribute(control, "aria-colcount"), "ColumnCount=0 must omit aria-colcount.");
		}

		/// <summary>
		/// Issue #5 hygiene: a cell whose peer does not expose SelectionItem must omit aria-selected
		/// entirely (omitting is correct; aria-selected="false" would wrongly imply a selectable cell).
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Cell_Not_Selectable_Then_No_Aria_Selected()
		{
			var control = new UnselectableGridCellControl();

			await UITestHelper.Load(control, x => x.IsLoaded);
			control.GetOrCreateAutomationPeer();
			await TestServices.WindowHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(control), timeoutMS: 5000, message: "Timed out waiting for the unselectable grid-cell semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("gridcell", GetSemanticAttribute(control, "role"));
			Assert.AreEqual("3", GetSemanticAttribute(control, "aria-colindex"), "A non-selectable cell still carries aria-colindex.");
			Assert.IsFalse(SemanticElementHasAttribute(control, "aria-selected"), "A cell with no SelectionItem pattern must NOT emit aria-selected.");
		}

		/// <summary>
		/// Issue #1/#4 hygiene: a plain (unsorted, no-GridItem) column header omits aria-sort and
		/// aria-colindex — they appear only when a sort status / column index is actually available.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_ColumnHeader_Unsorted_Then_No_Sort_Or_ColIndex()
		{
			var control = new ColumnHeaderControl();

			await UITestHelper.Load(control, x => x.IsLoaded);
			control.GetOrCreateAutomationPeer();
			await TestServices.WindowHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(control), timeoutMS: 5000, message: "Timed out waiting for the plain column-header semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("columnheader", GetSemanticAttribute(control, "role"));
			Assert.IsFalse(SemanticElementHasAttribute(control, "aria-sort"), "An unsorted header must NOT emit aria-sort.");
			Assert.IsFalse(SemanticElementHasAttribute(control, "aria-colindex"), "A header without a GridItem column must NOT emit aria-colindex.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Grid_Counts_Change_After_Creation_Then_Aria_Counts_Follow()
		{
			var grid = new GridPanelControl { RowCountValue = 0, ColumnCountValue = 0 };
			var panel = new StackPanel { Children = { grid } };

			await UITestHelper.Load(panel, x => x.IsLoaded);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(grid), timeoutMS: 5000, message: "Timed out waiting for the grid semantic element.");
			await UITestHelper.WaitForIdle();
			Assert.IsFalse(SemanticElementHasAttribute(grid, "aria-rowcount"));

			// Rows arrive after the grid node exists, as when a DataGrid loads its data; its peer raises no event.
			grid.RowCountValue = 67;
			grid.ColumnCountValue = 6;
			grid.Children.Add(new GridRowControl());

			await UITestHelper.WaitFor(
				() => GetSemanticAttribute(grid, "aria-rowcount") == "67" && GetSemanticAttribute(grid, "aria-colcount") == "6",
				timeoutMS: 5000,
				message: "aria-rowcount/aria-colcount must follow the grid's counts after the tree under it changes.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Toolkit_Column_Is_Sorted_Then_Aria_Sort_Follows()
		{
			var header = new ToolkitColumnHeaderControl();
			var grid = new GridPanelControl { Children = { header } };

			await UITestHelper.Load(grid, x => x.IsLoaded);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(header), timeoutMS: 5000, message: "Timed out waiting for the header semantic element.");
			await UITestHelper.WaitForIdle();
			Assert.IsFalse(SemanticElementHasAttribute(header, "aria-sort"));

			// Sorting re-lays the grid's rows; the header peer raises no event for its new SortDirection.
			header.SortHelpText = "Ascending";
			grid.Children.Add(new GridRowControl());
			await UITestHelper.WaitFor(() => GetSemanticAttribute(header, "aria-sort") == "ascending", timeoutMS: 5000,
				message: "aria-sort must follow the toolkit header's sort direction.");

			header.SortHelpText = null;
			grid.Children.RemoveAt(1);
			await UITestHelper.WaitFor(() => !SemanticElementHasAttribute(header, "aria-sort"), timeoutMS: 5000,
				message: "aria-sort must be removed when the column is no longer sorted.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Grid_Rebinds_In_Place_Then_Counts_And_Sort_Follow()
		{
			var header = new ToolkitColumnHeaderControl();
			var cell = new GridCellControl();
			AutomationProperties.SetName(cell, "Alice");
			var grid = new GridPanelControl { RowCountValue = 2, ColumnCountValue = 1, Children = { header, cell } };

			await UITestHelper.Load(grid, x => x.IsLoaded);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(cell), timeoutMS: 5000, message: "Timed out waiting for the cell semantic element.");
			await UITestHelper.WaitForIdle();
			Assert.AreEqual("2", GetSemanticAttribute(grid, "aria-rowcount"));
			Assert.IsFalse(SemanticElementHasAttribute(header, "aria-sort"));

			// A sort or filter rebinds the realized cells in place: no element is added or removed, only cell names change.
			grid.RowCountValue = 5;
			header.SortHelpText = "Descending";
			AutomationProperties.SetName(cell, "Zoe");

			await UITestHelper.WaitFor(
				() => GetSemanticAttribute(grid, "aria-rowcount") == "5" && GetSemanticAttribute(header, "aria-sort") == "descending",
				timeoutMS: 5000,
				message: "A cell name change inside a grid must re-read the grid's counts and its headers' sort.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Toolkit_Column_Starts_Sorted_Then_Sort_Is_Not_Also_A_Description()
		{
			var header = new ToolkitColumnHeaderControl { SortHelpText = "Descending" };

			await UITestHelper.Load(header, x => x.IsLoaded);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(header), timeoutMS: 5000, message: "Timed out waiting for the header semantic element.");

			Assert.AreEqual("descending", GetSemanticAttribute(header, "aria-sort"));
			Assert.IsFalse(SemanticElementHasAttribute(header, "aria-description"), "The sort direction must not be announced twice.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_ColumnHeader_Has_FullDescription_Then_It_Is_Kept()
		{
			// Only a HelpText fallback can be the toolkit's sort direction; an authored FullDescription is not a sort.
			var header = new ColumnHeaderControl();
			AutomationProperties.SetFullDescription(header, "Ascending");

			await UITestHelper.Load(header, x => x.IsLoaded);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(header), timeoutMS: 5000, message: "Timed out waiting for the header semantic element.");

			Assert.IsFalse(SemanticElementHasAttribute(header, "aria-sort"));
			Assert.AreEqual("Ascending", GetSemanticAttribute(header, "aria-description"), "An explicit FullDescription must be kept.");

			AutomationProperties.SetHelpText(header, "Descending");
			await UITestHelper.WaitForIdle();
			Assert.AreEqual("Ascending", GetSemanticAttribute(header, "aria-description"), "HelpText must not override FullDescription.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_ColumnHeader_ItemStatus_Changes_Then_Aria_Sort_Follows()
		{
			var header = new ColumnHeaderControl();

			await UITestHelper.Load(header, x => x.IsLoaded);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(header), timeoutMS: 5000, message: "Timed out waiting for the header semantic element.");
			await UITestHelper.WaitForIdle();

			AutomationProperties.SetItemStatus(header, "Ascending");
			await UITestHelper.WaitFor(() => GetSemanticAttribute(header, "aria-sort") == "ascending", timeoutMS: 5000,
				message: "aria-sort must follow a runtime ItemStatus change.");

			AutomationProperties.SetItemStatus(header, "Descending");
			await UITestHelper.WaitFor(() => GetSemanticAttribute(header, "aria-sort") == "descending", timeoutMS: 5000,
				message: "aria-sort must follow a runtime ItemStatus change.");

			AutomationProperties.SetItemStatus(header, string.Empty);
			await UITestHelper.WaitFor(() => !SemanticElementHasAttribute(header, "aria-sort"), timeoutMS: 5000,
				message: "aria-sort must be removed when the header is no longer sorted.");
		}

		/// <summary>
		/// Issue #4: a header reporting a descending ItemStatus emits aria-sort=descending.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_ColumnHeader_Descending_Then_Aria_Sort_Descending()
		{
			var control = new DescendingColumnHeaderControl();

			await UITestHelper.Load(control, x => x.IsLoaded);
			control.GetOrCreateAutomationPeer();
			await TestServices.WindowHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(control), timeoutMS: 5000, message: "Timed out waiting for the descending column-header semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("descending", GetSemanticAttribute(control, "aria-sort"));
		}

		/// <summary>
		/// Issue #4 hygiene: an ItemStatus that is neither ascending nor descending (e.g. "Busy") must
		/// NOT be mis-mapped to aria-sort.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_ColumnHeader_Unknown_Status_Then_No_Aria_Sort()
		{
			var control = new BusyColumnHeaderControl();

			await UITestHelper.Load(control, x => x.IsLoaded);
			control.GetOrCreateAutomationPeer();
			await TestServices.WindowHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(control), timeoutMS: 5000, message: "Timed out waiting for the busy column-header semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("columnheader", GetSemanticAttribute(control, "role"));
			Assert.IsFalse(SemanticElementHasAttribute(control, "aria-sort"), "A non-sort ItemStatus must NOT produce aria-sort.");
		}

		/// <summary>
		/// Issue #2 (positive branch): a row peer that DOES report a position emits aria-rowindex
		/// (the de-bogus fix omits it only when the position is unknown).
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Row_With_Position_Then_Aria_RowIndex()
		{
			var control = new PositionedGridRowControl();

			await UITestHelper.Load(control, x => x.IsLoaded);
			control.GetOrCreateAutomationPeer();
			await TestServices.WindowHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(control), timeoutMS: 5000, message: "Timed out waiting for the positioned grid-row semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("row", GetSemanticAttribute(control, "role"));
			Assert.AreEqual("7", GetSemanticAttribute(control, "aria-rowindex"), "A row reporting PositionInSet=7 must emit aria-rowindex=7.");
		}

		/// <summary>
		/// Issue #1/#2: a cell with an accessible name announces it as aria-label.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Cell_With_Name_Then_Aria_Label()
		{
			var control = new GridCellControl();
			AutomationProperties.SetName(control, "John Smith");

			await UITestHelper.Load(control, x => x.IsLoaded);
			control.GetOrCreateAutomationPeer();
			await TestServices.WindowHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(control), timeoutMS: 5000, message: "Timed out waiting for the named grid-cell semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("gridcell", GetSemanticAttribute(control, "role"));
			Assert.AreEqual("John Smith", GetSemanticAttribute(control, "aria-label"), "A named cell must expose its content as aria-label.");
		}

		/// <summary>
		/// Issue #5 (dynamic) / de-risks #6: toggling a cell's selection at runtime updates aria-selected
		/// via the push (NotifyPropertyChangedEvent) path, not only at creation time.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Cell_Selection_Toggled_Then_Aria_Selected_Updates()
		{
			var control = new MutableGridCellControl();

			await UITestHelper.Load(control, x => x.IsLoaded);
			var peer = (MutableGridCellPeer)control.GetOrCreateAutomationPeer();
			await TestServices.WindowHelper.WaitForIdle();

			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(control), timeoutMS: 5000, message: "Timed out waiting for the mutable grid-cell semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("true", GetSemanticAttribute(control, "aria-selected"), "Cell starts selected.");

			peer.SetSelected(false);
			await UITestHelper.WaitFor(() => GetSemanticAttribute(control, "aria-selected") == "false", timeoutMS: 3000, message: "aria-selected did not update to false after a runtime selection change.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		[DataRow(AutomationControlType.Text)]
		[DataRow(AutomationControlType.CheckBox)]
		[DataRow(AutomationControlType.ComboBox)]
		[DataRow(AutomationControlType.Custom)]
		public async Task When_Cell_Control_Type_Varies_Then_Dom_Emits_GridCell(AutomationControlType controlType)
		{
			// The toolkit cell peer reports Text, CheckBox, ComboBox or Custom depending on its column.
			var cell = new ConfiguredGridCellControl { ControlType = controlType, Row = 2, Column = 3, CellName = "Research" };
			var grid = new GridPanelControl { Children = { cell } };

			await UITestHelper.Load(grid, x => x.IsLoaded);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(cell), timeoutMS: 5000, message: "Timed out waiting for the cell semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("gridcell", GetSemanticAttribute(cell, "role"), $"A {controlType} cell must be a gridcell, not a bare text, checkbox or combobox node.");
			Assert.AreEqual("3", GetSemanticAttribute(cell, "aria-rowindex"));
			Assert.AreEqual("4", GetSemanticAttribute(cell, "aria-colindex"));
			Assert.AreEqual("Research", GetSemanticAttribute(cell, "aria-label"));
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Column_Headers_Presenter_Has_No_Peer_Then_Headers_Are_In_A_Header_Row()
		{
			var firstHeader = new ColumnHeaderControl();
			var secondHeader = new ColumnHeaderControl();
			var presenter = new StackPanel { Orientation = Orientation.Horizontal, Children = { firstHeader, secondHeader } };
			var grid = new GridPanelControl { Children = { presenter } };

			await UITestHelper.Load(grid, x => x.IsLoaded);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(secondHeader), timeoutMS: 5000, message: "Timed out waiting for the column header semantic elements.");
			await UITestHelper.WaitForIdle();

			AssertHeaderRow(grid, presenter, firstHeader, secondHeader);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Column_Headers_Are_Added_After_Accessibility_Is_On_Then_They_Are_In_A_Header_Row()
		{
			await EnsureAccessibilityEnabledAsync();

			var presenter = new StackPanel { Orientation = Orientation.Horizontal };
			var grid = new GridPanelControl { Children = { presenter } };
			await UITestHelper.Load(grid, x => x.IsLoaded);
			await UITestHelper.WaitFor(() => SemanticElementExists(grid), timeoutMS: 5000, message: "Timed out waiting for the grid semantic element.");

			// The toolkit creates its headers after the grid is in the tree.
			var firstHeader = new ColumnHeaderControl();
			var secondHeader = new ColumnHeaderControl();
			presenter.Children.Add(firstHeader);
			presenter.Children.Add(secondHeader);
			await UITestHelper.WaitFor(() => SemanticElementExists(secondHeader), timeoutMS: 5000, message: "Timed out waiting for the column header semantic elements.");
			await UITestHelper.WaitForIdle();

			AssertHeaderRow(grid, presenter, firstHeader, secondHeader);
		}

		private static void AssertHeaderRow(UIElement grid, UIElement presenter, UIElement firstHeader, UIElement secondHeader)
		{
			Assert.IsTrue(SemanticElementExists(presenter), "The header presenter must be emitted as the header row.");
			Assert.AreEqual("row", GetSemanticAttribute(presenter, "role"));
			Assert.AreEqual(GetSemanticElementId(presenter), GetSemanticParentId(firstHeader), "Column headers must be children of the header row, not of the grid.");
			Assert.AreEqual(GetSemanticElementId(presenter), GetSemanticParentId(secondHeader));
			Assert.AreEqual(GetSemanticElementId(grid), GetSemanticParentId(presenter), "The header row must be a child of the grid.");
			Assert.IsFalse(SemanticElementHasAttribute(presenter, "aria-selected"), "A header row is not selectable.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Raw_Column_Headers_Presenter_Has_Header_Peer_Then_It_Is_The_Header_Row()
		{
			var firstHeader = new ColumnHeaderControl();
			var secondHeader = new ColumnHeaderControl();
			var presenter = new HeaderPresenterPanel { Orientation = Orientation.Horizontal, Children = { firstHeader, secondHeader } };
			AutomationProperties.SetAccessibilityView(presenter, AccessibilityView.Raw);
			var grid = new GridPanelControl { Children = { presenter } };

			await UITestHelper.Load(grid, x => x.IsLoaded);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(secondHeader), timeoutMS: 5000, message: "Timed out waiting for the column header semantic elements.");
			await UITestHelper.WaitForIdle();

			AssertHeaderRow(grid, presenter, firstHeader, secondHeader);
			Assert.IsFalse(SemanticElementHasAttribute(presenter, "aria-rowindex"), "A header row has no data row index.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Column_Headers_Are_Outside_A_Grid_Then_Their_Panel_Is_Not_A_Row()
		{
			var header = new ColumnHeaderControl();
			var presenter = new StackPanel { Orientation = Orientation.Horizontal, Children = { header } };

			await UITestHelper.Load(new StackPanel { Children = { presenter } }, x => x.IsLoaded);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(header), timeoutMS: 5000, message: "Timed out waiting for the column header semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.IsFalse(SemanticElementExists(presenter), "A row is only valid inside a grid, so a plain panel of headers stays structural.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Row_Peer_Has_No_Position_Or_Selection_Then_Row_Takes_Them_From_Its_Cells()
		{
			var cell = new ConfiguredGridCellControl { ControlType = AutomationControlType.Text, Row = 4, Column = 0, CellName = "Row 005", CellSelected = true };
			var row = new PlainGridRowPanel { Children = { cell } };
			var grid = new GridPanelControl { Children = { row } };

			await UITestHelper.Load(grid, x => x.IsLoaded);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(row), timeoutMS: 5000, message: "Timed out waiting for the row semantic element.");
			await UITestHelper.WaitForIdle();

			Assert.AreEqual("row", GetSemanticAttribute(row, "role"));
			Assert.AreEqual("5", GetSemanticAttribute(row, "aria-rowindex"), "The row reports no position, so it takes its first cell's row.");
			Assert.AreEqual("true", GetSemanticAttribute(row, "aria-selected"), "The row reports no selection, so it is selected when its cells are.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Grid_Recycles_Rows_In_Place_Then_Row_And_Cells_Follow_The_Grid_Scrolling()
		{
			var cell = new ConfiguredGridCellControl { ControlType = AutomationControlType.Text, Row = 0, Column = 0, CellName = "Row 001" };
			var row = new PlainGridRowPanel { Children = { cell } };
			var grid = new GridPanelControl { Children = { row } };

			await UITestHelper.Load(grid, x => x.IsLoaded);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(cell), timeoutMS: 5000, message: "Timed out waiting for the cell semantic element.");
			await UITestHelper.WaitForIdle();
			Assert.AreEqual("Row 001", GetSemanticAttribute(cell, "aria-label"));
			Assert.AreEqual("false", GetSemanticAttribute(cell, "aria-selected"));

			// A virtualized grid reuses the row container for another item and only reports the scroll.
			cell.Row = 70;
			cell.CellName = "Row 071";
			cell.CellSelected = true;
			((GridPeer)grid.GetOrCreateAutomationPeer()).RaiseScrolled();

			await UITestHelper.WaitFor(
				() => GetSemanticAttribute(cell, "aria-label") == "Row 071"
					&& GetSemanticAttribute(cell, "aria-rowindex") == "71"
					&& GetSemanticAttribute(cell, "aria-selected") == "true"
					&& GetSemanticAttribute(row, "aria-rowindex") == "71"
					&& GetSemanticAttribute(row, "aria-selected") == "true",
				timeoutMS: 5000,
				message: "The recycled row and cell must report the new item's name, index and selection.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		[DataRow(AutomationEvents.AutomationFocusChanged, false, true)]
		[DataRow(AutomationEvents.SelectionPatternOnInvalidated, true, true)]
		[DataRow(AutomationEvents.SelectionItemPatternOnElementSelected, false, false)]
		public async Task When_Grid_Raises_An_Event_For_A_New_Selection_Then_Both_Rows_Follow(AutomationEvents eventId, bool raisedByGrid, bool isSynchronous)
		{
			var (first, second) = (CreateCell(0), CreateCell(1));
			second.CellSelected = true;
			var (firstRow, secondRow) = (new PlainGridRowPanel { Children = { first } }, new PlainGridRowPanel { Children = { second } });
			var grid = new GridPanelControl { Children = { firstRow, secondRow } };

			await LoadAccessibleGrid(grid, secondRow);
			Assert.AreEqual("false,true", Selection());

			// Like the toolkit grid on an arrow key: the peers report the new selection, and the only sign of it is an event.
			(first.CellSelected, second.CellSelected) = (true, false);
			((UIElement)(raisedByGrid ? grid : first)).GetOrCreateAutomationPeer().RaiseAutomationEvent(eventId);

			if (isSynchronous)
			{
				Assert.AreEqual("true,false", Selection(), "The selection must be up to date when browser focus reaches the new cell.");
			}
			else
			{
				await UITestHelper.WaitFor(() => Selection() == "true,false", timeoutMS: 5000, message: "The rows must follow the new selection.");
			}

			string Selection() => GetSemanticAttribute(firstRow, "aria-selected") + "," + GetSemanticAttribute(secondRow, "aria-selected");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Rows_Are_Realized_Or_Recycled_Out_Of_Order_Then_Dom_Follows_The_Screen()
		{
			var grid = new GridCanvasControl();
			var header = new StackPanel { Children = { new ColumnHeaderControl() } };
			var row3 = CreateRow(3);
			var row4 = CreateRow(4);
			var group = new Button { Content = "Group", Height = MockHeight };
			grid.Children.Add(row4);
			grid.Children.Add(row3);
			grid.Children.Add(new ScrollBar { Orientation = Orientation.Vertical, Height = 100, Maximum = 100 });
			grid.Children.Add(header);

			await LoadAccessibleGrid(grid, row3);
			Assert.AreEqual("header,3,4,scrollbar", Order(), "Rows already out of order when accessibility is enabled.");

			// Scrolling up adds the new row last in the tree.
			var row2 = CreateRow(2);
			grid.Children.Add(row2);
			await WaitForOrder("header,2,3,4,scrollbar", "A realized row.");

			// Scrolling down reuses the first container for the last row.
			var cell = (ConfiguredGridCellControl)row2.Children[0];
			cell.Row = 4;
			Canvas.SetTop(row2, 5 * MockHeight);
			((GridPeer)grid.GetOrCreateAutomationPeer()).RaiseScrolled();
			await WaitForOrder("header,3,4,5,scrollbar", "A recycled row.");

			// The toolkit collapses the containers it doesn't need and shows them again.
			row4.Visibility = Visibility.Collapsed;
			await WaitForOrder("header,3,5,scrollbar", "A collapsed row.");
			row4.Visibility = Visibility.Visible;
			await WaitForOrder("header,3,4,5,scrollbar", "A row shown again.");

			// A row group header has no index, and a tall row can start above the header row.
			Canvas.SetTop(group, 4.5 * MockHeight);
			grid.Children.Add(group);
			Canvas.SetTop(row3, -MockHeight);
			await WaitForOrder("header,3,4,button,5,scrollbar", "A group header.");

			string Order() => InvokeBrowserJs($"Array.from(document.getElementById('{GetSemanticElementId(grid)}').children, e => e.getAttribute('aria-rowindex') ?? (e.getAttribute('role') === 'row' ? 'header' : e.getAttribute('role') ?? e.tagName.toLowerCase())).join(',')");

			Task WaitForOrder(string expected, string message) => UITestHelper.WaitFor(() => Order() == expected, timeoutMS: 5000, message: $"{message} Expected {expected}.");

			static PlainGridRowPanel CreateRow(int index)
			{
				var row = new PlainGridRowPanel { Children = { CreateCell(index - 1) } };
				Canvas.SetTop(row, index * MockHeight);
				return row;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Rows_Have_No_Index_Yet_Then_They_Stay_Below_Their_Group_Header()
		{
			// The toolkit rows are first positioned before their cells give them an index.
			var header = new StackPanel { Children = { new ColumnHeaderControl() } };
			var group = new GroupHeaderPanel { Children = { new StackPanel { Children = { new ColumnHeaderControl() } } } };
			var row = new PlainGridRowPanel { Height = MockHeight, Width = MockWidth };
			var grid = new GridCanvasControl { Children = { row, group, header } };
			Canvas.SetTop(group, MockHeight);
			Canvas.SetTop(row, 2 * MockHeight);

			await LoadAccessibleGrid(grid, row);

			Assert.AreEqual(
				string.Join(",", GetSemanticElementId(header), GetSemanticElementId(group), GetSemanticElementId(row)),
				InvokeBrowserJs($"Array.from(document.getElementById('{GetSemanticElementId(grid)}').children, e => e.id).join(',')"));
			Assert.IsFalse(SemanticElementExists(group.Children[0]), "The panel inside a row group header is not a row.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Rows_Are_Reordered_Then_The_Focused_Cell_Keeps_Focus()
		{
			var (first, second) = (CreateCell(0), CreateCell(1));
			var (firstRow, secondRow) = (new PlainGridRowPanel { Children = { first } }, new PlainGridRowPanel { Children = { second } });
			var grid = new GridCanvasControl { Children = { firstRow, secondRow } };
			Canvas.SetTop(secondRow, MockHeight);

			await LoadAccessibleGrid(grid, secondRow);
			first.GetOrCreateAutomationPeer().RaiseAutomationEvent(AutomationEvents.AutomationFocusChanged);
			Assert.AreEqual(GetSemanticElementId(first), GetActiveElementId());

			Canvas.SetTop(firstRow, 2 * MockHeight);
			await UITestHelper.WaitFor(
				() => InvokeBrowserJs($"document.getElementById('{GetSemanticElementId(grid)}').lastElementChild.id") == GetSemanticElementId(firstRow),
				timeoutMS: 5000,
				message: "The rows must be reordered.");

			Assert.AreEqual(GetSemanticElementId(first), GetActiveElementId());
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_The_Focused_Cell_Leaves_The_Grid_Then_Focus_Returns_To_The_Grid()
		{
			var cell = CreateCell(0);
			var row = new PlainGridRowPanel { Children = { cell } };
			var grid = new FocusableGridControl { Content = new StackPanel { Children = { row } } };

			await LoadAccessibleGrid(grid, row);
			Assert.IsTrue(grid.Focus(FocusState.Programmatic));
			await UITestHelper.WaitForIdle();
			cell.GetOrCreateAutomationPeer().RaiseAutomationEvent(AutomationEvents.AutomationFocusChanged);
			Assert.AreEqual(GetSemanticElementId(cell), GetActiveElementId());

			row.Visibility = Visibility.Collapsed;
			await UITestHelper.WaitFor(() => !SemanticElementExists(row), timeoutMS: 5000, message: "The collapsed row must leave the semantic tree.");

			Assert.AreEqual(GetSemanticElementId(grid), GetActiveElementId(), "Browser focus must not fall back to the page body.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_A_Row_Has_A_Row_Header_Then_No_Row_Is_Nested_In_It(bool addedAfterAccessibilityIsOn)
		{
			// The toolkit row template lays out its DataGridRowHeader, visible until the row is set up, and its cells in one panel.
			var cell = CreateCell(0);
			var root = new StackPanel { Children = { new ColumnHeaderControl(), cell } };
			var row = new PlainGridRowPanel { Children = { root } };
			var grid = new GridPanelControl();

			if (addedAfterAccessibilityIsOn)
			{
				await LoadAccessibleGrid(grid, grid);
				grid.Children.Add(row);
				await UITestHelper.WaitFor(() => SemanticElementExists(cell), timeoutMS: 5000, message: "Timed out waiting for the cell semantic element.");
			}
			else
			{
				grid.Children.Add(row);
				await LoadAccessibleGrid(grid, cell);
			}

			Assert.IsFalse(SemanticElementExists(root), "The panel inside a data row is not a row.");
			Assert.AreEqual(GetSemanticElementId(row), GetSemanticParentId(cell));
		}

		private static ConfiguredGridCellControl CreateCell(int row)
			=> new() { ControlType = AutomationControlType.Text, Row = row, CellName = $"Row {row + 1:000}" };

		private static async Task LoadAccessibleGrid(FrameworkElement grid, UIElement awaited)
		{
			await UITestHelper.Load(grid, x => x.IsLoaded);
			EnableAccessibilityThroughDom();
			await UITestHelper.WaitFor(() => SemanticElementExists(awaited), timeoutMS: 5000, message: "Timed out waiting for the grid's semantic elements.");
			await UITestHelper.WaitForIdle();
		}
#endif

#if HAS_UNO
		// Sized so the element lays out to a real (non-zero) visual that participates in the semantic
		// tree. A template-less Control otherwise measures to 0×0, which fails the default WaitForLoaded
		// size check — the DOM tests load with an explicit x => x.IsLoaded predicate for the same reason.
		private const double MockWidth = 120;
		private const double MockHeight = 32;

		private abstract partial class SizedMockControl : Control
		{
			protected SizedMockControl()
			{
				Width = MockWidth;
				Height = MockHeight;
			}

			protected override Size MeasureOverride(Size availableSize) => new Size(MockWidth, MockHeight);

			protected override Size ArrangeOverride(Size finalSize) => finalSize;
		}

		// A control whose peer matches the toolkit's DataGridAutomationPeer shape: DataGrid control
		// type exposing Grid (counts) + Selection (multi-select). Counts/selection are configurable so
		// the same mock covers the multi-select, single-select and empty-grid cases.
		private interface IGridCounts
		{
			int RowCountValue { get; }
			int ColumnCountValue { get; }
			bool CanSelectMultipleValue { get; }
		}

		private sealed partial class GridContainerControl : SizedMockControl, IGridCounts
		{
			public int RowCountValue { get; set; } = 500;
			public int ColumnCountValue { get; set; } = 3;
			public bool CanSelectMultipleValue { get; init; } = true;

			protected override AutomationPeer OnCreateAutomationPeer() => new GridPeer(this);
		}

		// The same grid peer on a panel, so rows, headers and cells can live inside the grid as in the toolkit DataGrid.
		private sealed partial class GridPanelControl : StackPanel, IGridCounts
		{
			public int RowCountValue { get; set; } = 500;
			public int ColumnCountValue { get; set; } = 3;
			public bool CanSelectMultipleValue => true;

			protected override AutomationPeer OnCreateAutomationPeer() => new GridPeer(this);
		}

		// A grid that places its rows itself, so their order on screen is not their order in the tree.
		private sealed partial class GridCanvasControl : Canvas, IGridCounts
		{
			public GridCanvasControl() => (Width, Height) = (300, 300);

			public int RowCountValue => 500;
			public int ColumnCountValue => 3;
			public bool CanSelectMultipleValue => false;

			protected override AutomationPeer OnCreateAutomationPeer() => new GridPeer(this);
		}

		// A grid that takes focus itself, as the toolkit DataGrid does for its current cell.
		private sealed partial class FocusableGridControl : ContentControl, IGridCounts
		{
			public int RowCountValue => 500;
			public int ColumnCountValue => 3;
			public bool CanSelectMultipleValue => false;

			protected override AutomationPeer OnCreateAutomationPeer() => new GridPeer(this);
		}

		private sealed partial class GridPeer : FrameworkElementAutomationPeer, IGridProvider, ISelectionProvider
		{
			private readonly IGridCounts _owner;

			public GridPeer(FrameworkElement owner) : base(owner) => _owner = (IGridCounts)owner;

			protected override AutomationControlType GetAutomationControlTypeCore()
				=> AutomationControlType.DataGrid;

			protected override object GetPatternCore(PatternInterface patternInterface)
				=> patternInterface is PatternInterface.Grid or PatternInterface.Selection
					? this
					: base.GetPatternCore(patternInterface);

			public int RowCount => _owner.RowCountValue;
			public int ColumnCount => _owner.ColumnCountValue;
			public IRawElementProviderSimple GetItem(int row, int column) => null;

			public bool CanSelectMultiple => _owner.CanSelectMultipleValue;
			public bool IsSelectionRequired => false;
			public IRawElementProviderSimple[] GetSelection() => System.Array.Empty<IRawElementProviderSimple>();

			// The toolkit grid reports scrolling as property changes on its own peer, and nothing else when it recycles rows.
			public void RaiseScrolled()
				=> RaisePropertyChangedEvent(ScrollPatternIdentifiers.VerticalScrollPercentProperty, 0d, 10d);
		}

		// A control whose peer matches the toolkit's DataGridColumnHeaderAutomationPeer shape.
		private sealed partial class ColumnHeaderControl : SizedMockControl
		{
			protected override AutomationPeer OnCreateAutomationPeer() => new ColumnHeaderPeer(this);
		}

		private partial class ColumnHeaderPeer : FrameworkElementAutomationPeer
		{
			public ColumnHeaderPeer(FrameworkElement owner) : base(owner) { }

			protected override AutomationControlType GetAutomationControlTypeCore()
				=> AutomationControlType.HeaderItem;
		}

		// A column header reporting its sort like the toolkit's DataGridColumnHeaderAutomationPeer:
		// GetHelpTextCore returns "Ascending"/"Descending" from the column's SortDirection.
		private sealed partial class ToolkitColumnHeaderControl : SizedMockControl
		{
			public string SortHelpText { get; set; }

			protected override AutomationPeer OnCreateAutomationPeer() => new ToolkitColumnHeaderPeer(this);
		}

		private sealed partial class ToolkitColumnHeaderPeer : ColumnHeaderPeer
		{
			private readonly ToolkitColumnHeaderControl _owner;

			public ToolkitColumnHeaderPeer(ToolkitColumnHeaderControl owner) : base(owner) => _owner = owner;

			protected override string GetHelpTextCore() => _owner.SortHelpText ?? base.GetHelpTextCore();
		}

		// A column header reporting an ascending sort via the generic ItemStatus channel.
		private sealed partial class SortedColumnHeaderControl : SizedMockControl
		{
			protected override AutomationPeer OnCreateAutomationPeer() => new SortedColumnHeaderPeer(this);
		}

		private sealed partial class SortedColumnHeaderPeer : ColumnHeaderPeer
		{
			public SortedColumnHeaderPeer(FrameworkElement owner) : base(owner) { }

			protected override string GetItemStatusCore() => "Ascending";
		}

		private sealed partial class DescendingColumnHeaderControl : SizedMockControl
		{
			protected override AutomationPeer OnCreateAutomationPeer() => new DescendingColumnHeaderPeer(this);
		}

		private sealed partial class DescendingColumnHeaderPeer : ColumnHeaderPeer
		{
			public DescendingColumnHeaderPeer(FrameworkElement owner) : base(owner) { }

			protected override string GetItemStatusCore() => "Descending";
		}

		// A header reporting a non-sort ItemStatus: must not be mis-mapped to aria-sort.
		private sealed partial class BusyColumnHeaderControl : SizedMockControl
		{
			protected override AutomationPeer OnCreateAutomationPeer() => new BusyColumnHeaderPeer(this);
		}

		private sealed partial class BusyColumnHeaderPeer : ColumnHeaderPeer
		{
			public BusyColumnHeaderPeer(FrameworkElement owner) : base(owner) { }

			protected override string GetItemStatusCore() => "Busy";
		}

		// A control whose peer matches the toolkit's DataGridItemAutomationPeer (row) shape: DataItem
		// control type exposing SelectionItem, with no reported position.
		private sealed partial class GridRowControl : SizedMockControl
		{
			protected override AutomationPeer OnCreateAutomationPeer() => new GridRowPeer(this);
		}

		private partial class GridRowPeer : FrameworkElementAutomationPeer, ISelectionItemProvider
		{
			public GridRowPeer(FrameworkElement owner) : base(owner) { }

			protected override AutomationControlType GetAutomationControlTypeCore()
				=> AutomationControlType.DataItem;

			protected override object GetPatternCore(PatternInterface patternInterface)
				=> patternInterface is PatternInterface.SelectionItem
					? this
					: base.GetPatternCore(patternInterface);

			public virtual bool IsSelected => false;
			public IRawElementProviderSimple SelectionContainer => null;
			public void AddToSelection() { }
			public void RemoveFromSelection() { }
			public void Select() { }
		}

		// A row that DOES report a position — exercises the aria-rowindex positive branch.
		private sealed partial class PositionedGridRowControl : SizedMockControl
		{
			protected override AutomationPeer OnCreateAutomationPeer() => new PositionedGridRowPeer(this);
		}

		private sealed partial class PositionedGridRowPeer : GridRowPeer
		{
			public PositionedGridRowPeer(FrameworkElement owner) : base(owner) { }

			protected override int GetPositionInSetCore() => 7;
		}

		// A control whose peer matches the toolkit's DataGridCellAutomationPeer shape: Custom control
		// type, exposing GridItem + SelectionItem.
		private sealed partial class GridCellControl : SizedMockControl
		{
			protected override AutomationPeer OnCreateAutomationPeer() => new GridCellPeer(this);
		}

		private sealed partial class GridCellPeer : FrameworkElementAutomationPeer, IGridItemProvider, ISelectionItemProvider
		{
			public GridCellPeer(FrameworkElement owner) : base(owner) { }

			protected override AutomationControlType GetAutomationControlTypeCore()
				=> AutomationControlType.Custom;

			protected override object GetPatternCore(PatternInterface patternInterface)
				=> patternInterface is PatternInterface.GridItem or PatternInterface.SelectionItem
					? this
					: base.GetPatternCore(patternInterface);

			public int Row => 4;
			public int Column => 1;
			public int RowSpan => 1;
			public int ColumnSpan => 1;
			public IRawElementProviderSimple ContainingGrid => null;

			public bool IsSelected => true;
			public IRawElementProviderSimple SelectionContainer => null;
			public void AddToSelection() { }
			public void RemoveFromSelection() { }
			public void Select() { }
		}

		// A cell exposing GridItem but NOT SelectionItem — its aria-selected must be omitted.
		private sealed partial class UnselectableGridCellControl : SizedMockControl
		{
			protected override AutomationPeer OnCreateAutomationPeer() => new UnselectableGridCellPeer(this);
		}

		private sealed partial class UnselectableGridCellPeer : FrameworkElementAutomationPeer, IGridItemProvider
		{
			public UnselectableGridCellPeer(FrameworkElement owner) : base(owner) { }

			protected override AutomationControlType GetAutomationControlTypeCore()
				=> AutomationControlType.Custom;

			protected override object GetPatternCore(PatternInterface patternInterface)
				=> patternInterface is PatternInterface.GridItem
					? this
					: base.GetPatternCore(patternInterface);

			public int Row => 0;
			public int Column => 2;
			public int RowSpan => 1;
			public int ColumnSpan => 1;
			public IRawElementProviderSimple ContainingGrid => null;
		}

		// A cell whose selection can be toggled at runtime, raising the SelectionItem.IsSelected
		// property-changed event so the push-update path can be exercised.
		private sealed partial class MutableGridCellControl : SizedMockControl
		{
			protected override AutomationPeer OnCreateAutomationPeer() => new MutableGridCellPeer(this);
		}

		private sealed partial class MutableGridCellPeer : FrameworkElementAutomationPeer, IGridItemProvider, ISelectionItemProvider
		{
			private bool _isSelected = true;

			public MutableGridCellPeer(FrameworkElement owner) : base(owner) { }

			protected override AutomationControlType GetAutomationControlTypeCore()
				=> AutomationControlType.Custom;

			protected override object GetPatternCore(PatternInterface patternInterface)
				=> patternInterface is PatternInterface.GridItem or PatternInterface.SelectionItem
					? this
					: base.GetPatternCore(patternInterface);

			public int Row => 0;
			public int Column => 0;
			public int RowSpan => 1;
			public int ColumnSpan => 1;
			public IRawElementProviderSimple ContainingGrid => null;

			public bool IsSelected => _isSelected;
			public IRawElementProviderSimple SelectionContainer => null;
			public void AddToSelection() { }
			public void RemoveFromSelection() { }
			public void Select() { }

			public void SetSelected(bool value)
			{
				var old = _isSelected;
				_isSelected = value;
				RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, old, value);
			}
		}


		// A cell whose peer reports a configurable control type, name, position and selection, as the
		// toolkit cell peer does for text, checkbox, combo box and template columns.
		private sealed partial class ConfiguredGridCellControl : SizedMockControl
		{
			public AutomationControlType ControlType { get; set; } = AutomationControlType.Custom;
			public int Row { get; set; }
			public int Column { get; set; }
			public string CellName { get; set; } = string.Empty;
			public bool CellSelected { get; set; }

			protected override AutomationPeer OnCreateAutomationPeer() => new ConfiguredGridCellPeer(this);
		}

		private sealed partial class ConfiguredGridCellPeer : FrameworkElementAutomationPeer, IGridItemProvider, ISelectionItemProvider
		{
			private readonly ConfiguredGridCellControl _cell;

			public ConfiguredGridCellPeer(ConfiguredGridCellControl owner) : base(owner) => _cell = owner;

			protected override AutomationControlType GetAutomationControlTypeCore() => _cell.ControlType;

			protected override string GetNameCore() => _cell.CellName;

			protected override object GetPatternCore(PatternInterface patternInterface)
				=> patternInterface is PatternInterface.GridItem or PatternInterface.SelectionItem
					? this
					: base.GetPatternCore(patternInterface);

			public int Row => _cell.Row;
			public int Column => _cell.Column;
			public int RowSpan => 1;
			public int ColumnSpan => 1;
			public IRawElementProviderSimple ContainingGrid => null;

			public bool IsSelected => _cell.CellSelected;
			public IRawElementProviderSimple SelectionContainer => null;
			public void AddToSelection() { }
			public void RemoveFromSelection() { }
			public void Select() { }
		}

		// A row shaped like DataGridRowAutomationPeer: DataItem control type, with neither a position nor SelectionItem.
		private sealed partial class PlainGridRowPanel : StackPanel
		{
			protected override AutomationPeer OnCreateAutomationPeer() => new PlainGridRowPeer(this);
		}

		private sealed partial class PlainGridRowPeer : FrameworkElementAutomationPeer
		{
			public PlainGridRowPeer(FrameworkElement owner) : base(owner) { }

			protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataItem;
		}

		// Shaped like the toolkit's DataGridRowGroupHeader: a Group peer.
		private sealed partial class GroupHeaderPanel : StackPanel
		{
			protected override AutomationPeer OnCreateAutomationPeer() => new GroupHeaderPeer(this);
		}

		private sealed partial class GroupHeaderPeer : FrameworkElementAutomationPeer
		{
			public GroupHeaderPeer(FrameworkElement owner) : base(owner) { }

			protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
		}

		// Shaped like the toolkit's DataGridColumnHeadersPresenter: a Header peer, made Raw by the DataGrid template.
		private sealed partial class HeaderPresenterPanel : StackPanel
		{
			protected override AutomationPeer OnCreateAutomationPeer() => new HeaderPresenterPeer(this);
		}

		private sealed partial class HeaderPresenterPeer : FrameworkElementAutomationPeer
		{
			public HeaderPresenterPeer(FrameworkElement owner) : base(owner) { }

			protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Header;
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Android | RuntimeTestPlatforms.IOS)]
		public async Task When_GridCell_On_Mobile_Then_Native_CollectionItem_Details_Match_Provider()
		{
			var control = new GridCellControl();
			await UITestHelper.Load(control, x => x.IsLoaded);
			await TestServices.WindowHelper.WaitForIdle();

			var snapshot = MobileAccessibilityTestHelper.TryGetNativeSnapshot(control);
			Assert.IsNotNull(snapshot, "Native snapshot must be available on mobile Skia.");
			Assert.IsNotNull(snapshot.Details?.CollectionItem, "CollectionItem must be populated for a GridItem peer.");

			var item = snapshot.Details!.CollectionItem!;
			Assert.AreEqual(4, item.Row, "CollectionItem.Row must match IGridItemProvider.Row.");
			Assert.AreEqual(1, item.Column, "CollectionItem.Column must match IGridItemProvider.Column.");

			if (AccessibilityPeerHelper.AndroidAccessibilityNodeSnapshotAccessor is not null)
			{
				Assert.IsNotNull(AccessibilityPeerHelper.AndroidAccessibilityCollectionItemAccessor);
				var nativeItem = AccessibilityPeerHelper.AndroidAccessibilityCollectionItemAccessor(control);
				Assert.IsNotNull(nativeItem, "Android CollectionItemInfo must be populated for a Custom GridItem peer.");
				Assert.AreEqual(4, nativeItem.Row);
				Assert.AreEqual(1, nativeItem.Column);
			}

			if (AccessibilityPeerHelper.IOSAccessibilityElementAccessor is not null)
			{
				Assert.IsNotNull(AccessibilityPeerHelper.IOSAccessibilityCustomContentValuesAccessor);
				var values = AccessibilityPeerHelper.IOSAccessibilityCustomContentValuesAccessor(control);
				Assert.IsNotNull(values, "iOS AX custom content must expose GridItem coordinates.");
				CollectionAssert.Contains(values, "5", "AX custom content must expose the one-based row.");
				CollectionAssert.Contains(values, "2", "AX custom content must expose the one-based column.");
			}
		}
#endif
	}
}
