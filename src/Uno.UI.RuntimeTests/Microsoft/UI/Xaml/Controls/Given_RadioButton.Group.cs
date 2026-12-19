using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	public partial class Given_RadioButton
	{
		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25523")]
		public async Task When_Checked_Unnamed_Radio_Reenters_Tree()
		{
			var radio = new RadioButton { IsChecked = true, Content = "R" };
			var panel = new StackPanel { Children = { radio } };
			var host = new StackPanel { Children = { panel, new RadioButton { GroupName = "Other", Content = "O" } } };
			List<WeakReference<RadioButton>> setAside = null;

			try
			{
				await UITestHelper.Load(host);

				host.Children.Remove(panel);
				await WindowHelper.WaitForIdle();
				setAside = SetAsideUnnamedGroup();

				host.Children.Add(panel);
				await WindowHelper.WaitForLoaded(radio);

				Assert.IsTrue(radio.IsChecked);
			}
			finally
			{
				RestoreUnnamedGroup(setAside);
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25523")]
		public async Task When_Unnamed_Radio_Checked_After_Leaving_Tree()
		{
			var radio = new RadioButton { Content = "R" };
			var panel = new StackPanel { Children = { radio } };
			var host = new StackPanel { Children = { panel, new RadioButton { GroupName = "Other", Content = "O" } } };
			List<WeakReference<RadioButton>> setAside = null;

			try
			{
				await UITestHelper.Load(host);

				host.Children.Remove(panel);
				await WindowHelper.WaitForIdle();
				setAside = SetAsideUnnamedGroup();

				// Still in its panel, so it has a parent to group in, but no longer in the window.
				radio.IsChecked = true;

				Assert.IsTrue(radio.IsChecked);
			}
			finally
			{
				RestoreUnnamedGroup(setAside);
				WindowHelper.WindowContent = null;
			}
		}

		// These scenarios need the button that left the tree to have been the last one in the unnamed group, while
		// another group (the named one in each test) keeps the group table from being empty. Unnamed buttons other
		// tests left alive would keep the group registered, so the test takes it out of the table until it ends.
		private static List<WeakReference<RadioButton>> SetAsideUnnamedGroup()
		{
#if HAS_UNO
			if (global::DirectUI.DXamlCore.Current.GetRadioButtonGroupsByName(false) is { } groups
				&& groups.Remove("", out var group))
			{
				return group;
			}
#endif
			return null;
		}

		// Merged rather than put back, because the test may have registered unnamed buttons in the meantime.
		private static void RestoreUnnamedGroup(List<WeakReference<RadioButton>> group)
		{
#if HAS_UNO
			if (group is null)
			{
				return;
			}

			var groups = global::DirectUI.DXamlCore.Current.GetRadioButtonGroupsByName(true);
			if (groups.TryGetValue("", out var current))
			{
				current.AddRange(group);
			}
			else
			{
				groups.Add("", group);
			}
#endif
		}
	}
}
