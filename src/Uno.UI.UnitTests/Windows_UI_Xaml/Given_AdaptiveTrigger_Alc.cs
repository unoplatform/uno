using System;
using System.Collections.Generic;
using System.Runtime.Loader;
using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.Tests.Windows_UI_Xaml
{
	// AdaptiveTrigger window-size overrides scoped to an AssemblyLoadContext (guest apps hosted in a
	// collectible context). The plain, process-wide override is covered by Given_AdaptiveTrigger.
	[UITestClass]
	public class Given_AdaptiveTrigger_Alc
	{
		private readonly List<AssemblyLoadContext> _scopedAlcs = new();

		[TestInitialize]
		public void Initialize()
		{
			UnitTestsApp.App.EnsureApplication();
		}

		[TestCleanup]
		public void Cleanup()
		{
			AdaptiveTrigger.SetWindowSizeOverride(null);

			foreach (var alc in _scopedAlcs)
			{
				AdaptiveTrigger.SetWindowSizeOverride(null, alc);
				try
				{
					alc.Unload();
				}
				catch (InvalidOperationException)
				{
					// Already unloaded by the test itself.
				}
			}

			_scopedAlcs.Clear();
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_ScopedOverride_AppliesOnlyToOwningAlcTrigger()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var (alc, guestElement) = CreateCollectibleGuestElement();

			var hostBorder = new Border();
			hostBorder.ForceLoaded();
			var (hostGroup, hostState) = BuildTriggeredGroup(hostBorder);

			guestElement.ForceLoaded();
			var (guestGroup, guestState) = BuildTriggeredGroup(guestElement);

			hostGroup.CurrentState.Should().Be(hostState);
			guestGroup.CurrentState.Should().Be(guestState);

			// A size scoped to the guest ALC deactivates the guest trigger only — the host trigger
			// keeps evaluating against the real window (the "host chrome must not collapse" scenario).
			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50), alc);

			guestGroup.CurrentState.Should().Be(null);
			hostGroup.CurrentState.Should().Be(hostState);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_ScopedOverride_WinsOverGlobal()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var (alc, guestElement) = CreateCollectibleGuestElement();

			var hostBorder = new Border();
			hostBorder.ForceLoaded();
			var (hostGroup, hostState) = BuildTriggeredGroup(hostBorder);

			guestElement.ForceLoaded();
			var (guestGroup, _) = BuildTriggeredGroup(guestElement);

			// Global override satisfies the triggers, scoped override does not: the guest trigger must
			// use the scoped value while the host trigger keeps using the global one.
			AdaptiveTrigger.SetWindowSizeOverride(new Size(200, 200));
			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50), alc);

			guestGroup.CurrentState.Should().Be(null);
			hostGroup.CurrentState.Should().Be(hostState);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_ScopedOverride_Cleared_RevertsToGlobal_ThenWindow()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var (alc, guestElement) = CreateCollectibleGuestElement();

			guestElement.ForceLoaded();
			var (guestGroup, guestState) = BuildTriggeredGroup(guestElement);

			guestGroup.CurrentState.Should().Be(guestState);

			// Without a scoped override the guest trigger follows the global override…
			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50));
			guestGroup.CurrentState.Should().Be(null);

			// …a scoped override then takes precedence over the global one…
			AdaptiveTrigger.SetWindowSizeOverride(new Size(200, 200), alc);
			guestGroup.CurrentState.Should().Be(guestState);

			// …clearing the scoped override falls back to the global override…
			AdaptiveTrigger.SetWindowSizeOverride(null, alc);
			guestGroup.CurrentState.Should().Be(null);

			// …and clearing the global override reverts to the real window size.
			AdaptiveTrigger.SetWindowSizeOverride(null);
			guestGroup.CurrentState.Should().Be(guestState);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_ScopedOverride_SetBeforeAttach_AppliesOnAttach()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var (alc, guestElement) = CreateCollectibleGuestElement();

			// The scoped override is set before the guest trigger ever attaches — the host scenario
			// where a simulated form factor is active while guest pages load.
			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50), alc);

			guestElement.ForceLoaded();
			var (guestGroup, guestState) = BuildTriggeredGroup(guestElement);

			guestGroup.CurrentState.Should().Be(null);

			AdaptiveTrigger.SetWindowSizeOverride(new Size(200, 200), alc);
			guestGroup.CurrentState.Should().Be(guestState);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_ScopedOverride_NullAlc_Throws()
			=> Assert.ThrowsExactly<ArgumentNullException>(() => AdaptiveTrigger.SetWindowSizeOverride(new Size(10, 10), null));

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_ScopedOverride_DefaultAlc_Throws()
			=> Assert.ThrowsExactly<ArgumentException>(() => AdaptiveTrigger.SetWindowSizeOverride(new Size(10, 10), AssemblyLoadContext.Default));

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_ScopedOverride_ForForeignAlc_DoesNotAffectHost()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var hostBorder = new Border();
			hostBorder.ForceLoaded();
			var (hostGroup, hostState) = BuildTriggeredGroup(hostBorder);

			hostGroup.CurrentState.Should().Be(hostState);

			// An override scoped to an ALC no element belongs to must leave every trigger alone.
			var foreignAlc = new AssemblyLoadContext(nameof(When_ScopedOverride_ForForeignAlc_DoesNotAffectHost), isCollectible: true);
			_scopedAlcs.Add(foreignAlc);
			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50), foreignAlc);

			hostGroup.CurrentState.Should().Be(hostState);

			Window.Current.SetWindowSize(new Size(20, 20));
			hostGroup.CurrentState.Should().Be(null);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_ScopedOverride_AlcUnloaded_Then_NotRootedByOverride()
		{
			var weakAlc = StageScopedOverrideOnCollectibleAlc();

			for (var i = 0; i < 10 && weakAlc.IsAlive; i++)
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
			}

			Assert.IsFalse(
				weakAlc.IsAlive,
				"A scoped window-size override must never keep the target AssemblyLoadContext alive; " +
				"otherwise a collectible guest app could no longer unload.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_GuestWithUnclearedScopedOverride_Unloaded_Then_AlcCollected()
		{
			var weakAlc = StageLoadedGuestWithScopedOverride();

			for (var i = 0; i < 10 && weakAlc.IsAlive; i++)
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
			}

			Assert.IsFalse(
				weakAlc.IsAlive,
				"A guest whose triggers used a scoped override (never cleared by the host) must still be collectible once removed and unloaded.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_ScopedOverride_AlcUnloaded_Then_ScopeSelfClears()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var (alc, guestElement) = CreateCollectibleGuestElement();
			guestElement.ForceLoaded();
			var (guestGroup, guestState) = BuildTriggeredGroup(guestElement);

			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50), alc);
			guestGroup.CurrentState.Should().Be(null);

			// Unloading fires synchronously on the calling thread and must drop the scope even when the
			// host never cleared it, so a still-live guest trigger is not left at the simulated size.
			alc.Unload();
			guestGroup.CurrentState.Should().Be(guestState);
			Assert.IsFalse(AdaptiveTrigger.HasScopedWindowSizeOverrides, "Unloading the scoped ALC must restore the fast path");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_ScopedOverride_ForUnloadingAlc_IsIgnored()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var (alc, guestElement) = CreateCollectibleGuestElement();
			guestElement.ForceLoaded();
			var (guestGroup, guestState) = BuildTriggeredGroup(guestElement);
			alc.Unload();

			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50), alc);

			guestGroup.CurrentState.Should().Be(guestState);
			Assert.IsFalse(
				AdaptiveTrigger.HasScopedWindowSizeOverrides,
				"An override for an already-unloading ALC must be ignored: its Unloading event can never fire again to clean it up");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_TwoScopedOverrides_EachAppliesToItsOwnAlc()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var (alc1, guest1) = CreateCollectibleGuestElement();
			var (alc2, guest2) = CreateCollectibleGuestElement();

			guest1.ForceLoaded();
			var (group1, state1) = BuildTriggeredGroup(guest1);

			guest2.ForceLoaded();
			var (group2, state2) = BuildTriggeredGroup(guest2);

			// Two guests simulated at different sizes at the same time: each trigger follows the
			// override of its own load context.
			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50), alc1);
			AdaptiveTrigger.SetWindowSizeOverride(new Size(200, 200), alc2);

			group1.CurrentState.Should().Be(null);
			group2.CurrentState.Should().Be(state2);

			AdaptiveTrigger.SetWindowSizeOverride(null, alc1);

			group1.CurrentState.Should().Be(state1);
			group2.CurrentState.Should().Be(state2);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_AppCleanupForDyingAlc_Then_OnlyItsOverrideIsDropped()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var (dyingAlc, dyingGuest) = CreateCollectibleGuestElement();
			var (liveAlc, liveGuest) = CreateCollectibleGuestElement();

			dyingGuest.ForceLoaded();
			var (dyingGroup, dyingState) = BuildTriggeredGroup(dyingGuest);

			liveGuest.ForceLoaded();
			var (liveGroup, _) = BuildTriggeredGroup(liveGuest);

			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50), dyingAlc);
			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50), liveAlc);

			AdaptiveTrigger.ClearScopedWindowSizeOverridesForNonDefaultAlc(dyingAlc);

			dyingGroup.CurrentState.Should().Be(dyingState);
			liveGroup.CurrentState.Should().Be(null);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_NestedScopedAlcs_InnermostWins()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var (outerAlc, outerElement) = CreateCollectibleGuestElement(typeof(ViewLibrary.MyExtBorder));
			var (innerAlc, innerElement) = CreateCollectibleGuestElement(typeof(ViewLibrary.MyExtBorder));

			((Border)outerElement).Child = innerElement;
			outerElement.ForceLoaded();
			innerElement.ForceLoaded();

			var (group, state) = BuildTriggeredGroup(innerElement);
			group.CurrentState.Should().Be(state);

			// A trigger nested under two guest-typed ancestors belongs to the INNERMOST context: the
			// outer guest's simulated size must not leak into content hosted within a nested guest…
			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50), outerAlc);
			group.CurrentState.Should().Be(state);

			// …while the inner context's own override does apply.
			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50), innerAlc);
			group.CurrentState.Should().Be(null);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_ScopedOverride_OwnerResolvedBeforeParenting_ReresolvesOnAttach()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var (alc, guestElement) = CreateCollectibleGuestElement(typeof(ViewLibrary.MyExtBorder));

			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50), alc);

			// Build the triggered subtree BEFORE parenting it under the guest element: the property
			// change forces an evaluation whose ancestor walk finds no guest-typed ancestor yet.
			var grid = new Grid();
			var sut = new AdaptiveTrigger { MinWindowHeight = 100 };
			var state = new VisualState { Name = "activeState" };
			state.StateTriggers.Add(sut);
			var group = new VisualStateGroup();
			group.States.Add(state);
			VisualStateManager.SetVisualStateGroups(grid, new List<VisualStateGroup>() { group });

			sut.MinWindowWidth = 100;

			// Parenting the subtree under a guest-typed ancestor fires no owner hook on the trigger —
			// the attach that follows must re-resolve the ancestry instead of trusting a cached miss.
			((Border)guestElement).Child = grid;
			guestElement.ForceLoaded();

			group.CurrentState.Should().Be(null);

			AdaptiveTrigger.SetWindowSizeOverride(new Size(200, 200), alc);
			group.CurrentState.Should().Be(state);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23721")]
		public void When_ScopedOverride_StateHandlerThrows_OtherTriggersStillUpdate()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var (alc, guestElement) = CreateCollectibleGuestElement(typeof(ViewLibrary.MyExtBorder));

			var first = new Grid();
			var second = new Grid();
			var panel = new StackPanel();
			panel.Children.Add(first);
			panel.Children.Add(second);
			((Border)guestElement).Child = panel;
			guestElement.ForceLoaded();
			first.ForceLoaded();
			second.ForceLoaded();

			var (firstGroup, _) = BuildTriggeredGroup(first);
			var (secondGroup, secondState) = BuildTriggeredGroup(second);
			secondGroup.CurrentState.Should().Be(secondState);

			var thrown = 0;
			firstGroup.CurrentStateChanged += (_, _) =>
			{
				thrown++;
				throw new InvalidOperationException("Guest handler failure");
			};

			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50), alc);

			thrown.Should().Be(1);
			secondGroup.CurrentState.Should().Be(null);
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
		private static WeakReference StageScopedOverrideOnCollectibleAlc()
		{
			// No Unload(): the Unloading handler would drop the entry, and the test must prove that the
			// override storage itself does not root the context.
			var alc = new AssemblyLoadContext(nameof(StageScopedOverrideOnCollectibleAlc), isCollectible: true);
			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50), alc);
			return new WeakReference(alc);
		}

		// Exercises every reference the scoped path takes (override table, shared WeakReference, trigger
		// owner cache, Unloading subscription, override-changed subscription), then tears the guest down
		// the way a host does: remove its content, run the app's ALC cache sweep, unload the context.
		// The override is never cleared.
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
		private static WeakReference StageLoadedGuestWithScopedOverride()
		{
			Window.Current.SetWindowSize(new Size(1000, 1000));

			var alc = new AssemblyLoadContext(nameof(StageLoadedGuestWithScopedOverride), isCollectible: true);
			var guestType = alc
				.LoadFromAssemblyPath(typeof(ViewLibrary.MyExtControl).Assembly.Location)
				.GetType(typeof(ViewLibrary.MyExtControl).FullName, throwOnError: true);
			var guest = (FrameworkElement)Activator.CreateInstance(guestType);

			guest.ForceLoaded();
			var (group, _) = BuildTriggeredGroup(guest);

			AdaptiveTrigger.SetWindowSizeOverride(new Size(50, 50), alc);
			group.CurrentState.Should().Be(null, "the scoped override must have been applied to the guest trigger");

			((Panel)guest.Parent).Children.Remove(guest);
			Application.CleanupNonDefaultAlcCaches(alc);
			alc.Unload();

			return new WeakReference(alc);
		}

		/// <summary>
		/// Loads a second copy of the view library into a collectible <c>AssemblyLoadContext</c> (Uno
		/// assemblies unify from the default context) and instantiates its <c>MyExtControl</c>, giving a
		/// live element whose type belongs to that context — the shape of a hosted guest app's page.
		/// </summary>
		private (AssemblyLoadContext Alc, FrameworkElement GuestElement) CreateCollectibleGuestElement()
			=> CreateCollectibleGuestElement(typeof(ViewLibrary.MyExtControl));

		private (AssemblyLoadContext Alc, FrameworkElement GuestElement) CreateCollectibleGuestElement(Type viewLibraryType)
		{
			var alc = new AssemblyLoadContext($"{nameof(Given_AdaptiveTrigger_Alc)}-guest", isCollectible: true);
			_scopedAlcs.Add(alc);

			var guestAssembly = alc.LoadFromAssemblyPath(viewLibraryType.Assembly.Location);
			var guestType = guestAssembly.GetType(viewLibraryType.FullName, throwOnError: true);
			var guestElement = (FrameworkElement)Activator.CreateInstance(guestType);

			return (alc, guestElement);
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
