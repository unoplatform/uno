using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.Contacts;
using Windows.Storage.Streams;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Private.Infrastructure;
using SamplesApp.UITests;
using Uno.UI.RuntimeTests.Helpers;
using PersonPicture = Microsoft.UI.Xaml.Controls.PersonPicture;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public partial class Given_PersonPicture
{
	private partial class MyPersonPicture : PersonPicture
	{
		public TextBlock InitialsTextBlock { get; private set; }

		protected override void OnApplyTemplate()
		{
			base.OnApplyTemplate();
			InitialsTextBlock = (TextBlock)GetTemplateChild("InitialsTextBlock");
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/16006")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task TestInitialsTextBlockFontFamily()
	{
		var personPicture = new MyPersonPicture();
		await UITestHelper.Load(personPicture);

#if WINAPPSDK
		string symbolsFontName = "Segoe MDL2 Assets";
#else
		string symbolsFontName = "ms-appx:///Uno.Fonts.Fluent/Fonts/uno-fluentui-assets.ttf";
#endif

		var fontFamilyLight = personPicture.InitialsTextBlock.FontFamily.Source;
		Assert.AreEqual(symbolsFontName, fontFamilyLight);

		using (ThemeHelper.UseDarkTheme())
		{
			Assert.AreEqual(fontFamilyLight, personPicture.InitialsTextBlock.FontFamily.Source);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(fontFamilyLight, personPicture.InitialsTextBlock.FontFamily.Source);
		}

		Assert.AreEqual(fontFamilyLight, personPicture.InitialsTextBlock.FontFamily.Source);
	}

	[TestMethod]
	[DataRow("John Smith", "JS")]
	[DataRow("John Smith (OSG)", "JS")]
	[DataRow("John Smith [OSG]", "JS")]
	[DataRow("John Smith ", "JS")]
	[DataRow(" John  Smith", "JS")]
	[DataRow("john", "J")]
	[DataRow("   ", "")]
	public void When_DisplayName_Initials(string displayName, string expectedInitials)
	{
		var personPicture = new PersonPicture { DisplayName = displayName };

		Assert.AreEqual(expectedInitials, personPicture.TemplateSettings.ActualInitials);
	}

	[TestMethod]
	public void When_DisplayName_Has_Many_Words_Initials_Use_Twenty_Fifth()
	{
		var words = Enumerable.Range(0, 30).Select(i => ((char)('a' + (i % 26))).ToString() + "x");
		var personPicture = new PersonPicture { DisplayName = string.Join(" ", words) };

		// WinUI splits at most 25 words, so the last initial comes from the 25th one.
		Assert.AreEqual("AY", personPicture.TemplateSettings.ActualInitials);
	}

	[TestMethod]
	public async Task When_Contact_Has_Thumbnail()
	{
		var contact = new Contact
		{
			FirstName = "Jane",
			LastName = "Doe",
			Thumbnail = RandomAccessStreamReference.CreateFromUri(new Uri("ms-appx:///Uno.UI.RuntimeTests/Assets/Transitive-ingredient01.png")),
		};
		var personPicture = new PersonPicture { Width = 64, Height = 64 };
		await UITestHelper.Load(personPicture);

		personPicture.Contact = contact;

		Assert.AreEqual("JD", personPicture.TemplateSettings.ActualInitials);
		await UITestHelper.WaitFor(() => personPicture.TemplateSettings.ActualImageBrush?.ImageSource is BitmapImage { PixelWidth: > 0 }, message: "Contact thumbnail was not loaded.");
	}

	[TestMethod]
	public async Task When_Contact_Thumbnail_Is_Invalid()
	{
		InMemoryRandomAccessStream stream = new();
		var writer = stream.AsStreamForWrite();
		writer.Write(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, 0, 8);
		writer.Flush();
		stream.Seek(0);

		var contact = new Contact
		{
			FirstName = "Jane",
			LastName = "Doe",
			Thumbnail = RandomAccessStreamReference.CreateFromStream(stream),
		};
		var personPicture = new PersonPicture { Width = 64, Height = 64 };
		await UITestHelper.Load(personPicture);

		personPicture.Contact = contact;
		await TestServices.WindowHelper.WaitForIdle();
		await Task.Delay(500);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual("JD", personPicture.TemplateSettings.ActualInitials);
		Assert.IsFalse(personPicture.TemplateSettings.ActualImageBrush?.ImageSource is BitmapImage { PixelWidth: > 0 });
	}
}
