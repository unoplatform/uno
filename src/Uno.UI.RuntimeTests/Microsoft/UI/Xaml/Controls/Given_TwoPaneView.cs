using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;

using TwoPaneView = Microsoft.UI.Xaml.Controls.TwoPaneView;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public partial class Given_TwoPaneView
{
	private partial class MyTwoPaneView : TwoPaneView
	{
		internal bool TemplateApplied { get; private set; }
		internal Exception ExceptionThrown { get; private set; }
		internal DependencyObject Pane1ScrollViewer => GetTemplateChild("PART_Pane1ScrollViewer");
		internal DependencyObject Pane2ScrollViewer => GetTemplateChild("PART_Pane2ScrollViewer");

		protected override void OnApplyTemplate()
		{
			try
			{
				TemplateApplied = true;
				base.OnApplyTemplate();
			}
			catch (Exception e)
			{
				ExceptionThrown = e;
			}
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ApplyTemplate_Should_Not_Throw()
	{
		var SUT = new MyTwoPaneView() { Width = 100, Height = 100 };
		TestServices.WindowHelper.WindowContent = SUT;
		await TestServices.WindowHelper.WaitForIdle();
		Assert.IsTrue(SUT.TemplateApplied);
		Assert.IsNull(SUT.ExceptionThrown);
		Assert.IsNotNull(SUT.Template);
		Assert.IsNotNull(SUT.Pane1ScrollViewer);
		Assert.IsNotNull(SUT.Pane2ScrollViewer);
	}

#if HAS_UNO
	[TestMethod]
	public async Task When_Reloaded_Still_Handles_XamlRoot_Changed()
	{
		var SUT = new TwoPaneView { Width = 400, Height = 400, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		var simulatedWindow = new Grid { Name = "SimulatedWindow", Width = 700, Height = 400, Children = { SUT } };

		TestServices.WindowHelper.WindowContent = simulatedWindow;
		await TestServices.WindowHelper.WaitForLoaded(SUT);
		Assert.AreEqual(TwoPaneViewMode.SinglePane, SUT.Mode);

		TestServices.WindowHelper.WindowContent = null;
		await TestServices.WindowHelper.WaitForIdle();
		TestServices.WindowHelper.WindowContent = simulatedWindow;
		await TestServices.WindowHelper.WaitForLoaded(SUT);

		DisplayRegionHelperTestApi.SimulateDisplayRegions = true;
		DisplayRegionHelperTestApi.SimulateMode = TwoPaneViewMode.Wide;
		try
		{
			// The control spans the simulated split, so a XamlRoot change must switch it to wide mode.
			SUT.XamlRoot.RaiseChangedEvent();
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(TwoPaneViewMode.Wide, SUT.Mode);
		}
		finally
		{
			DisplayRegionHelperTestApi.SimulateDisplayRegions = false;
			DisplayRegionHelperTestApi.SimulateMode = TwoPaneViewMode.SinglePane;
		}
	}
#endif
}
