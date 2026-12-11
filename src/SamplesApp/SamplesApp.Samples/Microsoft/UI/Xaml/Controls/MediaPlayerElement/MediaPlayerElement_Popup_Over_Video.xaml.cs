using System;
using Uno.UI.Samples.Controls;
using Windows.Media.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace UITests.Shared.Windows_UI_Xaml_Controls.MediaPlayerElement
{
	[Sample("MediaPlayerElement", Name = "Dialog with a video over a video", IgnoreInSnapshotTests = true, Description = "A video in a dialog over another video: the video below must not show in the empty strips above and below the picture of the one above. Beside it, a picture in picture with nothing between the two videos: the large one shows through the small one's bars.")]
	public sealed partial class MediaPlayerElement_Popup_Over_Video : UserControl
	{
		public MediaPlayerElement_Popup_Over_Video()
		{
			this.InitializeComponent();
		}

		private async void OpenPopup_Click(object sender, RoutedEventArgs e)
		{
			var player = new Microsoft.UI.Xaml.Controls.MediaPlayerElement
			{
				Source = MediaSource.CreateFromUri(new Uri("ms-appx:///Assets/Videos/Getting_Started_with_Uno_Platform_for_Figma.mp4")),
				AreTransportControlsEnabled = true,
				AutoPlay = true,
				Stretch = Stretch.Uniform,
				// A 4:3 box for a 16:9 video: empty strips about 45 pixels tall above and below the picture, showing the dialog's background.
				Width = 480,
				Height = 360,
			};

			var dialog = new ContentDialog
			{
				Title = "Popup Video",
				Content = player,
				CloseButtonText = "Close",
				XamlRoot = XamlRoot,
			};

			await dialog.ShowAsync();
			player.MediaPlayer?.Pause();
		}
	}
}
