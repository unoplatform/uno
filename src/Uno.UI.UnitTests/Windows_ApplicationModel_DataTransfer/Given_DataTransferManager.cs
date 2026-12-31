#nullable enable

using System;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.Tests.Windows_ApplicationModel_DataTransfer;

[UITestClass]
public class Given_DataTransferManager
{
	private const string Link = "https://example.org/page";

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/28135")]
	public async Task When_WebLink_Has_Fallback_Text()
	{
		var package = new DataPackage();
		package.SetText(Link);
		package.SetWebLink(new Uri(Link));
		var view = package.GetView();
		var text = await view.GetTextAsync();
		var uri = await DataTransferManager.GetSharedUriAsync(view);

		Assert.AreEqual(Link, uri?.OriginalString);
		Assert.IsNull(DataTransferManager.GetSharedText(text, uri));
		Assert.AreEqual(Link, await view.GetTextAsync());
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/28135")]
	[DataRow(Link, Link, null)]
	[DataRow("https://example.org", "https://example.org", null)]
	[DataRow("A message", Link, "A message")]
	[DataRow("See " + Link, Link, "See " + Link)]
	[DataRow(Link + " ", Link, Link + " ")]
	[DataRow(Link, "https://example.org/Page", Link)]
	[DataRow(Link, Link + "/", Link)]
	[DataRow(Link, null, Link)]
	[DataRow(null, Link, null)]
	public void When_Sharing_Text_And_Link(string? text, string? link, string? expectedText)
	{
		var uri = link is null ? null : new Uri(link);

		Assert.AreEqual(expectedText, DataTransferManager.GetSharedText(text, uri));
	}
}
