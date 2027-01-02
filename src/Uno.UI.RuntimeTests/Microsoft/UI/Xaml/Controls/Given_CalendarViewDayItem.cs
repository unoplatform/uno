#nullable enable

using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using MUXControlsTestApp.Utilities;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Colors = Microsoft.UI.Colors;
#if HAS_UNO
using Uno.Extensions;
using Uno.UI.DevTools.Input;
using Windows.UI.Input.Preview.Injection;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_CalendarViewDayItem
{
	[TestMethod]
	public async Task When_Style_Sets_Template_Then_Template_Is_Added_Once_As_First_Child()
	{
		var SUT = CreateCalendar(CreateTemplateStyle("TemplateRoot"));

		try
		{
			var dayItems = await LoadDayItems(SUT);
			var childCounts = dayItems.Select(VisualTreeHelper.GetChildrenCount).ToArray();
			RepeatMeasure(SUT, dayItems);

			CollectionAssert.AreEqual(childCounts, dayItems.Select(VisualTreeHelper.GetChildrenCount).ToArray());
			foreach (var dayItem in dayItems)
			{
				Assert.AreEqual(1, CountChildren(dayItem, "TemplateRoot"));
				Assert.AreEqual("TemplateRoot", (VisualTreeHelper.GetChild(dayItem, 0) as FrameworkElement)?.Name);
			}
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Style_Sets_Only_Background_Then_Default_Style_Is_Kept()
	{
		var SUT = CreateCalendar(new Style(typeof(CalendarViewDayItem))
		{
			Setters = { new Setter(Control.BackgroundProperty, new SolidColorBrush(Colors.Red)) },
		});

		try
		{
			var dayItems = await LoadDayItems(SUT);
			RepeatMeasure(SUT, dayItems);

			foreach (var dayItem in dayItems)
			{
				Assert.AreSame(SUT.CalendarViewDayItemStyle, dayItem.Style);
				Assert.AreEqual(Colors.Red, (dayItem.Background as SolidColorBrush)?.Color);
				Assert.AreEqual(40, dayItem.MinWidth);
				Assert.AreEqual(40, dayItem.MinHeight);
				Assert.AreEqual(new Thickness(1), dayItem.Margin);
				Assert.AreEqual(new Thickness(0, 0, 0, 4), dayItem.Padding);
				Assert.AreEqual(1, CountChildren(dayItem, "Root"), "The default template should be applied once");
			}
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Style_Changes_Template_Then_Old_Template_Is_Removed()
	{
		var SUT = CreateCalendar(CreateTemplateStyle("OldRoot"));

		try
		{
			await LoadDayItems(SUT);
			SUT.CalendarViewDayItemStyle = CreateTemplateStyle("NewRoot");
			await TestServices.WindowHelper.WaitForIdle();
			SUT.UpdateLayout(); // WinUI can be idle before the days have applied the new template.

			var dayItems = GetDayItems(SUT);
			Assert.IsTrue(dayItems.Length > 0);
			foreach (var dayItem in dayItems)
			{
				Assert.AreEqual(0, CountChildren(dayItem, "OldRoot"));
				Assert.AreEqual(1, CountChildren(dayItem, "NewRoot"));
			}
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	public async Task When_Template_Has_Background_Then_Day_Is_Drawn_Over_It()
	{
		var SUT = CreateCalendar(CreateTemplateStyle("TemplateRoot"));
		SUT.CalendarItemForeground = new SolidColorBrush(Colors.Red);
		SUT.OutOfScopeForeground = new SolidColorBrush(Colors.Red);
		SUT.DayItemFontSize = 30;

		try
		{
			var dayItem = (await LoadDayItems(SUT))[0];

			var screenshot = await UITestHelper.ScreenShot(dayItem);
			ImageAssert.HasColorAt(screenshot, 4, 4, Colors.Blue, tolerance: 3);
			ImageAssert.HasColorInRectangle(screenshot, new Rectangle(0, 0, screenshot.Width, screenshot.Height), Colors.Red, tolerance: 20);
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

#if HAS_UNO
	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_Pointer_Is_Over_Then_Template_Goes_To_PointerOver_State()
	{
		var SUT = CreateCalendar(CreateTemplateStyle("TemplateRoot"));

		try
		{
			var dayItem = (await LoadDayItems(SUT))[0];
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			mouse.MoveTo(dayItem.GetAbsoluteBounds().GetCenter());
			await TestServices.WindowHelper.WaitForIdle();

			var templateRoot = (FrameworkElement)VisualTreeHelper.GetChild(dayItem, 0);
			Assert.AreEqual("TemplateRoot", templateRoot.Name);
			Assert.AreEqual(0.5, templateRoot.Opacity);
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}
#endif

	// Today is outside of the date range, so that no day has its own look.
	private static CalendarView CreateCalendar(Style dayItemStyle)
		=> new()
		{
			MinDate = new DateTimeOffset(2020, 1, 1, 12, 0, 0, TimeSpan.Zero),
			MaxDate = new DateTimeOffset(2020, 3, 31, 12, 0, 0, TimeSpan.Zero),
			CalendarViewDayItemStyle = dayItemStyle,
		};

	private static Style CreateTemplateStyle(string rootName)
		=> (Style)XamlReader.Load(
			$$"""
			<Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="CalendarViewDayItem">
				<Setter Property="Template">
					<Setter.Value>
						<ControlTemplate TargetType="CalendarViewDayItem">
							<Border x:Name="{{rootName}}" Background="Blue">
								<VisualStateManager.VisualStateGroups>
									<VisualStateGroup x:Name="CommonStates">
										<VisualState x:Name="Normal" />
										<VisualState x:Name="PointerOver">
											<VisualState.Setters>
												<Setter Target="{{rootName}}.Opacity" Value="0.5" />
											</VisualState.Setters>
										</VisualState>
										<VisualState x:Name="Pressed" />
									</VisualStateGroup>
								</VisualStateManager.VisualStateGroups>
							</Border>
						</ControlTemplate>
					</Setter.Value>
				</Setter>
			</Style>
			""");

	private static async Task<CalendarViewDayItem[]> LoadDayItems(CalendarView calendarView)
	{
		await UITestHelper.Load(calendarView);
		await TestServices.WindowHelper.WaitFor(() => GetDayItems(calendarView).Length > 0);
		await TestServices.WindowHelper.WaitForIdle();

		return GetDayItems(calendarView);
	}

	private static CalendarViewDayItem[] GetDayItems(CalendarView calendarView)
		=> VisualTreeUtils.FindVisualChildrenByType<CalendarViewDayItem>(calendarView).Where(x => x.ActualHeight > 0).ToArray();

	private static void RepeatMeasure(CalendarView calendarView, CalendarViewDayItem[] dayItems)
	{
		for (var i = 0; i < 5; i++)
		{
			foreach (var dayItem in dayItems)
			{
				dayItem.InvalidateMeasure();
			}

			calendarView.UpdateLayout();
		}
	}

	private static int CountChildren(CalendarViewDayItem dayItem, string name)
		=> Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(dayItem))
			.Count(i => VisualTreeHelper.GetChild(dayItem, i) is FrameworkElement child && child.Name == name);
}
