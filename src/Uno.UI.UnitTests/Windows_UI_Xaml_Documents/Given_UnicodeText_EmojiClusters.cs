using System.Text;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.Tests.Windows_UI_Xaml_Documents;

[UITestClass]
public class Given_UnicodeText_EmojiClusters
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27878")]
	[DataRow("#\uFE0F\u20E3", DisplayName = "Keycap")]
	[DataRow("1\u20E3", DisplayName = "Keycap, unqualified")]
	[DataRow("\u00A9\uFE0F", DisplayName = "Emoji presentation selector")]
	[DataRow("\u261D\U0001F3FD", DisplayName = "Skin tone")]
	[DataRow("\U0001F3F4\u200D\u2620\uFE0F", DisplayName = "ZWJ sequence")]
	[DataRow("\u2764\u200D\U0001F525", DisplayName = "ZWJ sequence with a BMP base, unqualified")]
	[DataRow("\U0001F1FA\U0001F1F8", DisplayName = "Country flag")]
	[DataRow("\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F", DisplayName = "Tag flag")]
	public void When_Cluster_Asks_For_Emoji(string cluster)
	{
		Rune.DecodeFromUtf16(cluster, out _, out var baseLength);

		Assert.IsTrue(UnicodeText.MayStartEmojiCluster(cluster, baseLength), "The cheap test must let the cluster through.");
		Assert.IsTrue(UnicodeText.IsEmojiPresentationCluster(cluster));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27878")]
	[DataRow("\u2639\uFE0E", DisplayName = "Text presentation selector")]
	[DataRow("1\uFE0F", DisplayName = "Digit with selector, no keycap")]
	[DataRow("1\uFE0E\u20E3", DisplayName = "Keycap with text selector")]
	[DataRow("a\uFE0F", DisplayName = "Latin letter with selector")]
	[DataRow("\u0915\u094D\u200D", DisplayName = "Devanagari with joiner")]
	[DataRow("\u0628\u200D", DisplayName = "Arabic with joiner")]
	[DataRow("\u4E00\u200D", DisplayName = "CJK with joiner")]
	[DataRow("\U0001F1FA", DisplayName = "Lone regional indicator")]
	[DataRow("\uFE0F\u200D", DisplayName = "Selector as base")]
	public void When_Cluster_Does_Not_Ask_For_Emoji(string cluster)
		=> Assert.IsFalse(UnicodeText.IsEmojiPresentationCluster(cluster));
}
