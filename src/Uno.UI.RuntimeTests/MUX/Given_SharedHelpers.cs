#if HAS_UNO
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.AnimatedVisuals;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.Helpers.WinUI;
using Uno.UI.Xaml;

namespace Uno.UI.RuntimeTests.MUX;

[TestClass]
public class Given_SharedHelpers
{
	[TestMethod]
	public void When_Available_Contract_Requested()
	{
		Assert.IsTrue(SharedHelpers.IsAPIContractVxAvailable(1));
	}

	[TestMethod]
	public void When_Unavailable_Contract_Requested()
	{
		Assert.IsFalse(SharedHelpers.IsAPIContractVxAvailable(1000));
	}

	[TestMethod]
	public void When_Contract_Requested_In_Ascending_Order()
	{
		Assert.IsTrue(SharedHelpers.IsAPIContractVxAvailable(1));
		Assert.IsFalse(SharedHelpers.IsAPIContractVxAvailable(1000));
	}

	[TestMethod]
	public void When_Contract_Requested_In_Descending_Order()
	{
		Assert.IsFalse(SharedHelpers.IsAPIContractVxAvailable(1000));
		Assert.IsTrue(SharedHelpers.IsAPIContractVxAvailable(1));
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_ScheduleActionAfterWait()
	{
		// Try scheduling a wait action 100ms and assert it happened
		var actionTriggered = false;
		SharedHelpers.ScheduleActionAfterWait(() => actionTriggered = true, 100);
		Assert.IsFalse(actionTriggered);

		await TestServices.WindowHelper.WaitFor(() => actionTriggered);
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27156")]
	public void When_MakeIconElementFrom_AnimatedIconSource()
	{
		var visualSource = new AnimatedAcceptVisualSource();
		var fallback = new SymbolIconSource { Symbol = Symbol.Accept };
		var foreground = new SolidColorBrush(Microsoft.UI.Colors.Red);
		var iconSource = new AnimatedIconSource { Source = visualSource, FallbackIconSource = fallback, Foreground = foreground };

		var animatedIcon = SharedHelpers.MakeIconElementFrom(iconSource) as AnimatedIcon;

		Assert.IsNotNull(animatedIcon, "An AnimatedIconSource should produce an AnimatedIcon.");
		Assert.AreSame(visualSource, animatedIcon.Source);
		Assert.AreSame(fallback, animatedIcon.FallbackIconSource);
		Assert.AreSame(foreground, animatedIcon.Foreground);
	}
}
#endif
