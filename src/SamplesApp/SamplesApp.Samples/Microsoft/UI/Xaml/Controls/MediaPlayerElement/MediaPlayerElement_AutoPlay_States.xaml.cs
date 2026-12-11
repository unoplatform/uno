using Uno.UI.Samples.Controls;
using Microsoft.UI.Xaml.Controls;

namespace UITests.Shared.Windows_UI_Xaml_Controls.MediaPlayerElement
{
	[Sample("MediaPlayerElement", Name = "AutoPlay states", IgnoreInSnapshotTests = true, Description = "A local video with AutoPlay off and on: the transport controls must offer play, then pause, as each one plays.")]
	public sealed partial class MediaPlayerElement_AutoPlay_States : UserControl
	{
		public MediaPlayerElement_AutoPlay_States()
		{
			this.InitializeComponent();
		}
	}
}
