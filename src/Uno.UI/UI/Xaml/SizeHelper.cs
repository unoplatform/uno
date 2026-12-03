using Windows.Foundation;

namespace Microsoft.UI.Xaml;

/// <summary>
/// Provides helper methods to evaluate or set Size values.
/// </summary>
public partial class SizeHelper
{
	internal SizeHelper()
	{
	}

	public static Size Empty => Size.Empty;

	public static Size FromDimensions(float width, float height) => new Size(width, height);

	public static bool GetIsEmpty(Size target) => target.IsEmpty;
}
