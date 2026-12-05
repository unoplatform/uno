using System;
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
			CollectUnreferencedRadioButtons();

			var radio = new RadioButton { IsChecked = true, Content = "R" };
			var panel = new StackPanel { Children = { radio } };
			var host = new StackPanel { Children = { panel, new RadioButton { GroupName = "Other", Content = "O" } } };

			try
			{
				await UITestHelper.Load(host);

				host.Children.Remove(panel);
				await WindowHelper.WaitForIdle();
				AssumeUnnamedGroupIsEmpty();

				host.Children.Add(panel);
				await WindowHelper.WaitForLoaded(radio);

				Assert.IsTrue(radio.IsChecked);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25523")]
		public async Task When_Unnamed_Radio_Checked_After_Leaving_Tree()
		{
			CollectUnreferencedRadioButtons();

			var radio = new RadioButton { Content = "R" };
			var panel = new StackPanel { Children = { radio } };
			var host = new StackPanel { Children = { panel, new RadioButton { GroupName = "Other", Content = "O" } } };

			try
			{
				await UITestHelper.Load(host);

				host.Children.Remove(panel);
				await WindowHelper.WaitForIdle();
				AssumeUnnamedGroupIsEmpty();

				// Still in its panel, so it has a parent to group in, but no longer in the window.
				radio.IsChecked = true;

				Assert.IsTrue(radio.IsChecked);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// The group table only lets go of a dead button when another one is unregistered after it is collected.
		private static void CollectUnreferencedRadioButtons()
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
		}

		// These scenarios need the button that left the tree to have been the last one in the unnamed group, while
		// another group (the named one in each test) keeps the group table from being empty.
		private static void AssumeUnnamedGroupIsEmpty()
		{
#if HAS_UNO
			if (global::DirectUI.DXamlCore.Current.GetRadioButtonGroupsByName(false)?.ContainsKey("") is true)
			{
				Assert.Inconclusive("Another unnamed RadioButton is still registered, so the unnamed group can't be emptied.");
			}
#endif
		}
	}
}
