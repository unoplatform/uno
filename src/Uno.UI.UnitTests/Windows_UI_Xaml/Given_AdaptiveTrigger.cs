using System.Collections.Generic;
using System.Linq;
using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.Extensions;

namespace Uno.UI.Tests.Windows_UI_Xaml
{
	[UITestClass]
	public class Given_AdaptiveTrigger
	{
		[TestInitialize]
		public void Initialize()
		{
			UnitTestsApp.App.EnsureApplication();
		}

		[TestCleanup]
		public void Cleanup()
			=> AdaptiveTrigger.SetWindowSizeOverride(null);

		[TestMethod]
		public void When_SingleActiveState()
		{
			Window.Current.SetWindowSize(new Size(100, 100));

			var border = new Border();
			border.ForceLoaded();

			var sut = new AdaptiveTrigger { MinWindowHeight = 10, MinWindowWidth = 10 };

			var state = new VisualState { Name = "activeState" };
			state.StateTriggers.Add(sut);

			var group = new VisualStateGroup();
			group.States.Add(state);

			VisualStateManager.SetVisualStateGroups(border, new List<VisualStateGroup>() { group });

			group.CurrentState.Should().Be(state);

			Window.Current.SetWindowSize(new Size(1, 1));
			group.CurrentState.Should().Be(null);
		}

		[TestMethod]
		public void When_SingleActiveState_ExactValue()
		{
			Window.Current.SetWindowSize(new Size(100d, 100d));
			var border = new Border();
			border.ForceLoaded();

			var sut = new AdaptiveTrigger { MinWindowHeight = 100d, MinWindowWidth = 100d };

			var state = new VisualState { Name = "activeState" };
			state.StateTriggers.Add(sut);

			var group = new VisualStateGroup();
			VisualStateManager.SetVisualStateGroups(border, new List<VisualStateGroup>() { group });

			group.States.Add(state);

			group.CurrentState.Should().Be(state);
		}

		[TestMethod]
		public void When_SingleInactiveState()
		{
			Window.Current.SetWindowSize(new Size(5, 5));

			var border = new Border();
			border.ForceLoaded();

			var sut = new AdaptiveTrigger { MinWindowHeight = 10, MinWindowWidth = 10 };

			var state = new VisualState { Name = "activeState" };
			state.StateTriggers.Add(sut);

			var group = new VisualStateGroup();
			group.States.Add(state);

			VisualStateManager.SetVisualStateGroups(border, new List<VisualStateGroup>() { group });

			group.CurrentState.Should().Be(null);

			Window.Current.SetWindowSize(new Size(15, 15));
			group.CurrentState.Should().Be(state);
		}

		[TestMethod]
		public void When_SingleActiveState_DefaultValue()
		{
			Window.Current.SetWindowSize(new Size(100, 100));

			var border = new Border();
			border.ForceLoaded();

			var sut = new AdaptiveTrigger { MinWindowWidth = 0 };

			var state = new VisualState { Name = "activeState" };
			state.StateTriggers.Add(sut);

			var group = new VisualStateGroup();
			group.States.Add(state);

			VisualStateManager.SetVisualStateGroups(border, new List<VisualStateGroup>() { group });

			group.CurrentState.Should().Be(state);
		}

		[TestMethod]
		public void When_SingleWithTwoConstraints_FailingWidth()
		{
			Window.Current.SetWindowSize(new Size(100, 100));

			var border = new Border();

			var sut = new AdaptiveTrigger { MinWindowWidth = 101, MinWindowHeight = 42 };

			var state = new VisualState { Name = "activeState" };
			state.StateTriggers.Add(sut);

			var group = new VisualStateGroup();
			group.States.Add(state);

			VisualStateManager.SetVisualStateGroups(border, new List<VisualStateGroup>() { group });
			border.ForceLoaded();

			group.CurrentState.Should().Be(null);
		}

		[TestMethod]
		public void When_SingleWithTwoConstraints_FailingHeight()
		{
			Window.Current.SetWindowSize(new Size(100, 100));
			var border = new Border();

			var sut = new AdaptiveTrigger { MinWindowWidth = 42, MinWindowHeight = 101 };

			border.ForceLoaded();

			var state = new VisualState { Name = "activeState" };
			state.StateTriggers.Add(sut);

			var group = new VisualStateGroup();
			group.States.Add(state);

			VisualStateManager.SetVisualStateGroups(border, new List<VisualStateGroup>() { group });

			group.CurrentState.Should().Be(null);
		}

		[TestMethod]
		public void When_SingleNoConstraints()
		{
			Window.Current.SetWindowSize(new Size(100, 100));
			var border = new Border();
			border.ForceLoaded();

			var sut = new AdaptiveTrigger { MinWindowWidth = 0, MinWindowHeight = 0 };

			var state = new VisualState { Name = "activeState" };
			state.StateTriggers.Add(sut);

			var group = new VisualStateGroup();
			group.States.Add(state);

			VisualStateManager.SetVisualStateGroups(border, new List<VisualStateGroup>() { group });

			group.CurrentState.Should().Be(state);
		}

		[TestMethod]
		// when the widths differ, the widest win
		[DataRow(1, 100, 100, "{10,10}|{20,0}")]
		[DataRow(1, 100, 100, "{10,10}|{20,20}")]
		// when the widths are the same and the heights differ, the tallest win
		[DataRow(0, 100, 100, "{10,10}|{10,0}")]
		[DataRow(1, 100, 100, "{10,10}|{10,20}")]
		// when the widths and the heights are all same, the first in declaration order win
		[DataRow(0, 100, 100, "{10,}|{10,}")]
		[DataRow(0, 100, 100, "{,10}|{,10}")]
		[DataRow(0, 100, 100, "{10,10}|{10,10}")]
		public void When_Multiple_AdaptiveTriggers(int expectedIndex, int windowWidth, int windowHeight, string context)
		{
			Window.Current.SetWindowSize(new Size(windowWidth, windowHeight));
			var border = new Border();
			border.ForceLoaded();

			var sut = new VisualStateGroup();
			var states = context.Split('|')
				.Select(x => BuildAdaptiveTrigger(x.Trim('{', '}').Split(',')))
				.Select(x => new VisualState
				{
					StateTriggers = { x }
				})
				.ForEach(sut.States.Add);
			VisualStateManager.SetVisualStateGroups(border, new List<VisualStateGroup>() { sut });

			sut.CurrentState.Should().Be(sut.States[expectedIndex]);

			AdaptiveTrigger BuildAdaptiveTrigger(string[] args)
			{
				var result = new AdaptiveTrigger();
				if (args[0] is { Length: > 0 } arg0)
				{
					result.MinWindowWidth = double.Parse(arg0);
				}
				if (args[1] is { Length: > 0 } arg1)
				{
					result.MinWindowHeight = double.Parse(arg1);
				}

				return result;
			}
		}

		[TestMethod]
		public void When_SizeOverride_WinsOverWindow()
		{
			// Real window is large enough to satisfy the trigger.
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var border = new Border();
			border.ForceLoaded();

			var sut = new AdaptiveTrigger { MinWindowHeight = 100, MinWindowWidth = 100 };

			var state = new VisualState { Name = "activeState" };
			state.StateTriggers.Add(sut);

			var group = new VisualStateGroup();
			group.States.Add(state);

			VisualStateManager.SetVisualStateGroups(border, new List<VisualStateGroup>() { group });

			group.CurrentState.Should().Be(state);

			// A simulated (smaller) size overrides the real window, so the trigger goes inactive even
			// though the window itself never changed — the "host resizes the content" scenario.
			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50));
			group.CurrentState.Should().Be(null);
		}

		[TestMethod]
		public void When_SizeOverride_ReevaluatesOnChange()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var border = new Border();
			border.ForceLoaded();

			var sut = new AdaptiveTrigger { MinWindowHeight = 100, MinWindowWidth = 100 };

			var state = new VisualState { Name = "activeState" };
			state.StateTriggers.Add(sut);

			var group = new VisualStateGroup();
			group.States.Add(state);

			VisualStateManager.SetVisualStateGroups(border, new List<VisualStateGroup>() { group });

			// Start below the threshold via the override -> inactive.
			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50));
			group.CurrentState.Should().Be(null);

			// Growing the override above the threshold re-evaluates without any window/XamlRoot change.
			AdaptiveTrigger.SetWindowSizeOverride(new Size(200, 200));
			group.CurrentState.Should().Be(state);
		}

		[TestMethod]
		public void When_SizeOverride_SetBeforeAttach_AppliesOnAttach()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			// The override is set before the trigger ever attaches — the primary host scenario where a
			// simulated form factor is active while new pages load.
			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50));

			var border = new Border();
			border.ForceLoaded();

			var sut = new AdaptiveTrigger { MinWindowHeight = 100, MinWindowWidth = 100 };

			var state = new VisualState { Name = "activeState" };
			state.StateTriggers.Add(sut);

			var group = new VisualStateGroup();
			group.States.Add(state);

			VisualStateManager.SetVisualStateGroups(border, new List<VisualStateGroup>() { group });

			// The freshly attached trigger must evaluate against the pre-existing override, not the window.
			group.CurrentState.Should().Be(null);

			AdaptiveTrigger.SetWindowSizeOverride(new Size(200, 200));
			group.CurrentState.Should().Be(state);
		}

		[TestMethod]
		public void When_SizeOverride_FailsMinWindowHeightOnly()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var border = new Border();
			border.ForceLoaded();

			var sut = new AdaptiveTrigger { MinWindowHeight = 100, MinWindowWidth = 100 };

			var state = new VisualState { Name = "activeState" };
			state.StateTriggers.Add(sut);

			var group = new VisualStateGroup();
			group.States.Add(state);

			VisualStateManager.SetVisualStateGroups(border, new List<VisualStateGroup>() { group });

			// The override width satisfies the trigger but its height does not — both constraints must be
			// evaluated against the override, not just the width.
			AdaptiveTrigger.SetWindowSizeOverride(new Size(200, 50));
			group.CurrentState.Should().Be(null);
		}

		[TestMethod]
		public void When_SizeOverride_Cleared_RevertsToWindow()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var border = new Border();
			border.ForceLoaded();

			var sut = new AdaptiveTrigger { MinWindowHeight = 100, MinWindowWidth = 100 };

			var state = new VisualState { Name = "activeState" };
			state.StateTriggers.Add(sut);

			var group = new VisualStateGroup();
			group.States.Add(state);

			VisualStateManager.SetVisualStateGroups(border, new List<VisualStateGroup>() { group });

			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50));
			group.CurrentState.Should().Be(null);

			// Clearing the override reverts evaluation to the real window size (1000x1000) -> active.
			AdaptiveTrigger.SetWindowSizeOverride(null);
			group.CurrentState.Should().Be(state);
		}

		// Same-process hosts (e.g. a designer showing the app in its own window, with no secondary
		// AssemblyLoadContext) only have the process-wide override: app types live in the default context.

		[TestMethod]
		public void When_SizeOverride_TriggerUnderAppType_Applies()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var appElement = new ViewLibrary.MyExtControl();
			appElement.ForceLoaded();
			var (group, state) = BuildTriggeredGroup(appElement);

			group.CurrentState.Should().Be(state);

			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50));
			group.CurrentState.Should().Be(null);
		}

		[TestMethod]
		public void When_SizeOverride_AppliesToEveryLiveTrigger()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var designerChrome = new Border();
			designerChrome.ForceLoaded();
			var (chromeGroup, _) = BuildTriggeredGroup(designerChrome);

			var appRoot = new ViewLibrary.MyExtControl();
			appRoot.ForceLoaded();
			var (appGroup, _) = BuildTriggeredGroup(appRoot);

			// Without a secondary context there is nothing to scope by: the override is process-wide.
			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50));

			chromeGroup.CurrentState.Should().Be(null);
			appGroup.CurrentState.Should().Be(null);
		}

		[TestMethod]
		public void When_SizeOverride_WindowResized_IgnoredUntilCleared()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var border = new Border();
			border.ForceLoaded();
			var (group, state) = BuildTriggeredGroup(border);

			AdaptiveTrigger.SetWindowSizeOverride(new Size(200, 200));
			group.CurrentState.Should().Be(state);

			Window.Current.SetWindowSize(new Size(50, 50));
			group.CurrentState.Should().Be(state);

			AdaptiveTrigger.SetWindowSizeOverride(null);
			group.CurrentState.Should().Be(null);
		}

		[TestMethod]
		public void When_SizeOverride_MultipleTriggers_PicksBestMatch()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var border = new Border();
			border.ForceLoaded();

			var narrow = new VisualState { Name = "narrow" };
			narrow.StateTriggers.Add(new AdaptiveTrigger { MinWindowWidth = 0 });
			var medium = new VisualState { Name = "medium" };
			medium.StateTriggers.Add(new AdaptiveTrigger { MinWindowWidth = 500 });
			var wide = new VisualState { Name = "wide" };
			wide.StateTriggers.Add(new AdaptiveTrigger { MinWindowWidth = 900 });

			var group = new VisualStateGroup();
			group.States.Add(narrow);
			group.States.Add(medium);
			group.States.Add(wide);
			VisualStateManager.SetVisualStateGroups(border, new List<VisualStateGroup>() { group });

			group.CurrentState.Should().Be(wide);

			AdaptiveTrigger.SetWindowSizeOverride(new Size(600, 600));
			group.CurrentState.Should().Be(medium);

			AdaptiveTrigger.SetWindowSizeOverride(new Size(300, 300));
			group.CurrentState.Should().Be(narrow);
		}

		[TestMethod]
		public void When_SizeOverride_ChangedWhileDetached_AppliesOnReattach()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var border = new Border();
			border.ForceLoaded();
			var (group, state) = BuildTriggeredGroup(border);

			group.CurrentState.Should().Be(state);

			// The designer swaps the page out, changes the simulated size, then shows the page again.
			((Panel)border.Parent).Children.Remove(border);
			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50));

			border.ForceLoaded();
			group.CurrentState.Should().Be(null);
		}

		[TestMethod]
		public void When_SizeOverride_TriggerInPopupContent_Applies()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var anchor = new Border();
			anchor.ForceLoaded();

			var popupContent = new Grid();
			var popup = new Microsoft.UI.Xaml.Controls.Primitives.Popup
			{
				Child = popupContent,
				XamlRoot = anchor.XamlRoot,
			};
			popup.IsOpen = true;
			popupContent.ForceLoaded();

			try
			{
				var (group, state) = BuildTriggeredGroup(popupContent);
				group.CurrentState.Should().Be(state);

				AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50));
				group.CurrentState.Should().Be(null);
			}
			finally
			{
				popup.IsOpen = false;
			}
		}

		private static (VisualStateGroup Group, VisualState State) BuildTriggeredGroup(FrameworkElement element)
		{
			var state = new VisualState { Name = "activeState" };
			state.StateTriggers.Add(new AdaptiveTrigger { MinWindowHeight = 100, MinWindowWidth = 100 });

			var group = new VisualStateGroup();
			group.States.Add(state);

			VisualStateManager.SetVisualStateGroups(element, new List<VisualStateGroup>() { group });

			return (group, state);
		}
	}
}
