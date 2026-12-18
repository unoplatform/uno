using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Uno.UI.Helpers;
using Uno.UI.Samples.Controls;
using Windows.Media.Capture;

namespace UITests.Windows_Media;

[Sample("CameraCapture", IsManualTest = true, Description = "Only available on iOS and Android. The 'cancel after 5 s' buttons cancel the operation while the camera is open.")]
public sealed partial class CameraCaptureUISample : Page
{
	public CameraCaptureUISample()
	{
		this.InitializeComponent();
	}

	private bool IsTargetSupported() =>
#if HAS_UNO
		DeviceTargetHelper.IsMobile();
#else
		true;
#endif

	private void CaptureImage_Click(object sender, RoutedEventArgs e) => _ = Capture(CameraCaptureUIMode.Photo, cancelAfter: null);

	private void CaptureVideo_Click(object sender, RoutedEventArgs e) => _ = Capture(CameraCaptureUIMode.Video, cancelAfter: null);

	private void CaptureImageCancel_Click(object sender, RoutedEventArgs e) => _ = Capture(CameraCaptureUIMode.Photo, TimeSpan.FromSeconds(5));

	private void CaptureVideoCancel_Click(object sender, RoutedEventArgs e) => _ = Capture(CameraCaptureUIMode.Video, TimeSpan.FromSeconds(5));

	private async Task Capture(CameraCaptureUIMode mode, TimeSpan? cancelAfter)
	{
		if (!IsTargetSupported())
		{
			return;
		}

		ImageControl.Source = null;
		ResultText.Text = "Capturing...";

		try
		{
			var captureUI = new CameraCaptureUI();
			var operation = captureUI.CaptureFileAsync(mode);

			if (cancelAfter is { } delay)
			{
				_ = Task.Delay(delay).ContinueWith(_ => operation.Cancel(), TaskScheduler.FromCurrentSynchronizationContext());
			}

			var file = await operation;

			if (file is null)
			{
				ResultText.Text = "Result: null";
				return;
			}

			ResultText.Text = $"Name: {file.Name}, ContentType: {file.ContentType}, Size: {new FileInfo(file.Path).Length}, Path: {file.Path}";

			if (mode == CameraCaptureUIMode.Photo)
			{
				using var stream = await file.OpenReadAsync();
				var bitmapImage = new BitmapImage();
				await bitmapImage.SetSourceAsync(stream);
				ImageControl.Source = bitmapImage;
			}
		}
		catch (Exception ex)
		{
			ResultText.Text = $"Exception: {ex.GetType().Name}: {ex.Message}";
		}
	}
}
