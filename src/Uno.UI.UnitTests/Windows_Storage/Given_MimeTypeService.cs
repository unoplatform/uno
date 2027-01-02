#nullable enable

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Storage;

namespace Uno.UI.Tests.Windows_Storage;

[UITestClass]
public class Given_MimeTypeService
{
	[TestMethod]
	[DataRow(".jpg", "image/jpeg")]
	[DataRow(".mp4", "video/mp4")]
	[DataRow(".3gp", "video/3gpp")]
	public void When_Known_Extension(string extension, string expected)
		=> Assert.AreEqual(expected, MimeTypeService.GetFromExtension(extension));
}
