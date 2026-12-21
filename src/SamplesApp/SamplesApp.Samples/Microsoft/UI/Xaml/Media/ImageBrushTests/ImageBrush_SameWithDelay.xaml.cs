using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Uno.UI.Samples.Controls;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Private.Infrastructure;
using UITests.Shared.Helpers;

// The User Control item template is documented at https://go.microsoft.com/fwlink/?LinkId=234236

namespace UITests.Shared.Windows_UI_Xaml_Media.ImageBrushTests
{
	[Sample("Brushes")]
	public sealed partial class ImageBrush_SameWithDelay : UserControl, IWaitableSample
	{
		private BrushContext _ctx = new BrushContext();
		private TaskCompletionSource _tcs = new();

		public ImageBrush_SameWithDelay()
		{
			this.InitializeComponent();

			DataContext = _ctx;

			var _ = UnitTestDispatcherCompat.From(this).RunAsync(UnitTestDispatcherCompat.Priority.Normal, () => _ctx.ImgSource = "https://uno-assets.platform.uno/tests/images/google-doodle-water-hands.jpg");

			imageBrush.ImageOpened += (s, e) =>
			{
				// _tcs.SetResult() shouldn't be called here. We wait for imageBrush2 to be loaded so that screenshot comparison is stable.
				_ctx.ImgSource2 = "https://uno-assets.platform.uno/tests/images/google-doodle-water-hands.jpg";
			};

			imageBrush.ImageFailed += (_, _) => _tcs.SetResult();

			imageBrush2.ImageOpened += (_, _) => _tcs.SetResult();
			imageBrush2.ImageFailed += (_, _) => _tcs.SetResult();
		}

		public Task SamplePreparedTask => _tcs.Task;
	}

	public class BrushContext : System.ComponentModel.INotifyPropertyChanged
	{
		private string _imageSource;
		private string _imageSource2;

		public string ImgSource
		{
			get { return _imageSource; }
			set
			{
				_imageSource = value;
				PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(ImgSource)));
			}
		}

		public string ImgSource2
		{
			get { return _imageSource2; }
			set
			{
				_imageSource2 = value;
				PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(ImgSource2)));
			}
		}

		public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
	}
}
