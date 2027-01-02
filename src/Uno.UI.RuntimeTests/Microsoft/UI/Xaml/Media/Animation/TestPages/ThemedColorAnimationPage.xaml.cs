using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation.TestPages;

public sealed partial class ThemedColorAnimationPage : Page
{
	public ThemedColorAnimationPage()
	{
		this.InitializeComponent();
	}

	internal Storyboard Animation => AnimatedStoryboard;
}
