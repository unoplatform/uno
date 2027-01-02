#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.Helpers;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation;

[TestClass]
[PlatformSensitive]
public class Given_AccessibilityAnnouncements
{
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_Polite_Announcement_Then_Implementation_Receives_Message()
	{
#if HAS_UNO
		var implementation = new RecordingAccessibility();
		var previous = AccessibilityAnnouncer.TestAccessibilityImpl;
		try
		{
			AccessibilityAnnouncer.TestAccessibilityImpl = implementation;

			AccessibilityAnnouncer.AnnouncePolite("Polite message");

			Assert.AreEqual("Polite message", implementation.LastPoliteMessage);
			Assert.AreEqual(1, implementation.PoliteCount);
		}
		finally
		{
			AccessibilityAnnouncer.TestAccessibilityImpl = previous;
		}
#endif
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_Assertive_Announcement_Then_Implementation_Receives_Message()
	{
#if HAS_UNO
		var implementation = new RecordingAccessibility();
		var previous = AccessibilityAnnouncer.TestAccessibilityImpl;
		try
		{
			AccessibilityAnnouncer.TestAccessibilityImpl = implementation;

			AccessibilityAnnouncer.AnnounceAssertive("Assertive message");

			Assert.AreEqual("Assertive message", implementation.LastAssertiveMessage);
			Assert.AreEqual(1, implementation.AssertiveCount);
		}
		finally
		{
			AccessibilityAnnouncer.TestAccessibilityImpl = previous;
		}
#endif
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_Accessibility_Is_Disabled_Then_Announcement_Is_Not_Routed()
	{
#if HAS_UNO
		var implementation = new RecordingAccessibility { IsAccessibilityEnabled = false };
		var previous = AccessibilityAnnouncer.TestAccessibilityImpl;
		try
		{
			AccessibilityAnnouncer.TestAccessibilityImpl = implementation;

			AccessibilityAnnouncer.AnnouncePolite("Suppressed");
			AccessibilityAnnouncer.AnnounceAssertive("Suppressed");

			Assert.AreEqual(0, implementation.PoliteCount);
			Assert.AreEqual(0, implementation.AssertiveCount);
		}
		finally
		{
			AccessibilityAnnouncer.TestAccessibilityImpl = previous;
		}
#endif
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27959")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Wasm)]
	public async Task When_Pointer_Enters_TextBlock_Then_Nothing_Is_Announced()
	{
		var textBlock = new TextBlock { Text = "Hovered text" };
		var bounds = await UITestHelper.Load(textBlock);

#if HAS_UNO
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		mouse.MoveTo(new Point(bounds.Right + 50, bounds.Bottom + 50));
		await UITestHelper.WaitForIdle();

		var entered = 0;
		textBlock.PointerEntered += (_, _) => entered++;

		var implementation = new RecordingAccessibility();
		var previous = AccessibilityAnnouncer.TestAccessibilityImpl;
		try
		{
			AccessibilityAnnouncer.TestAccessibilityImpl = implementation;

			mouse.MoveTo(textBlock.GetAbsoluteCenter());
			await UITestHelper.WaitForIdle();

			Assert.AreEqual(1, entered);
			Assert.IsNull(implementation.LastPoliteMessage);
			Assert.IsNull(implementation.LastAssertiveMessage);
		}
		finally
		{
			AccessibilityAnnouncer.TestAccessibilityImpl = previous;
		}
#endif
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_LiveRegionChanged_Event_Raised_Then_No_Error()
	{
		var button = new Button { Content = "Test" };
		await UITestHelper.Load(button);

		var peer = FrameworkElementAutomationPeer.CreatePeerForElement(button);
		Assert.IsNotNull(peer);

		peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
	}

#if HAS_UNO
	private sealed class RecordingAccessibility : IUnoAccessibility
	{
		public bool IsAccessibilityEnabled { get; set; } = true;

		public int PoliteCount { get; private set; }

		public int AssertiveCount { get; private set; }

		public string? LastPoliteMessage { get; private set; }

		public string? LastAssertiveMessage { get; private set; }

		public void AnnouncePolite(string text)
		{
			PoliteCount++;
			LastPoliteMessage = text;
		}

		public void AnnounceAssertive(string text)
		{
			AssertiveCount++;
			LastAssertiveMessage = text;
		}
	}
#endif
}
