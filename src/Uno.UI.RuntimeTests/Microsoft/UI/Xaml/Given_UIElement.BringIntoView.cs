using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml
{
	public partial class Given_UIElement
	{
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_StartBringIntoView_In_Live_Tree_Before_Loaded()
		{
			try
			{
				var panel = new StackPanel();
				var scrollViewer = new ScrollViewer { Height = 100, Content = panel };
				await UITestHelper.Load(scrollViewer);

				var raised = false;
				panel.BringIntoViewRequested += (_, _) => raised = true;

				var element = new Border { Width = 50, Height = 50 };

				// WinUI reports IsLoaded as true on entering the live tree unless a Loaded handler is still pending.
				element.Loaded += (_, _) => { };
				panel.Children.Add(element);
				panel.UpdateLayout();

				// WinUI only requires the element to be in the live tree, not Loaded.
				Assert.IsFalse(element.IsLoaded);

				element.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });

				// WinUI routes BringIntoViewRequested asynchronously.
				await TestServices.WindowHelper.WaitFor(() => raised, timeoutMS: 2000, message: "BringIntoViewRequested was not raised.");
			}
			finally
			{
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_BringIntoViewRequested_Already_Handled_Then_Override_Still_Runs_Before_Handlers()
		{
			try
			{
				var calls = new List<string>();
				var target = new Border { Width = 50, Height = 50 };
				var sut = new BringIntoViewOverrideGrid { Children = { target } };
				await UITestHelper.Load(sut);

				target.BringIntoViewRequested += (_, e) => e.Handled = true;
				sut.BringIntoViewOverride = e => calls.Add($"override, handled: {e.Handled}");
				sut.BringIntoViewRequested += (_, _) => calls.Add("handler");
				sut.AddHandler(UIElement.BringIntoViewRequestedEvent, new TypedEventHandler<UIElement, BringIntoViewRequestedEventArgs>((_, _) => calls.Add("handledEventsToo handler")), true);

				target.StartBringIntoView();
				await TestServices.WindowHelper.WaitFor(() => calls.Count >= 2, timeoutMS: 2000, message: "The handled request did not reach the parent.");

				CollectionAssert.AreEqual(new[] { "override, handled: True", "handledEventsToo handler" }, calls);
			}
			finally
			{
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		private partial class BringIntoViewOverrideGrid : Grid
		{
			public Action<BringIntoViewRequestedEventArgs> BringIntoViewOverride { get; set; }

			protected override void OnBringIntoViewRequested(BringIntoViewRequestedEventArgs e)
			{
				base.OnBringIntoViewRequested(e);
				BringIntoViewOverride?.Invoke(e);
			}
		}
	}
}
