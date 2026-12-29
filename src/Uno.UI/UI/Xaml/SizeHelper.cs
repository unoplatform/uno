#nullable enable

using Windows.Foundation;

namespace Microsoft.UI.Xaml;

/// <summary>
/// Provides helper methods to evaluate or set Size values. C# code should use members of Size instead.
/// </summary>
public partial class SizeHelper
{
	internal SizeHelper()
	{
	}

	/// <summary>
	/// Gets a static Size value where the Size has no height or width. C# code should use Size.Empty instead.
	/// </summary>
	public static Size Empty => Size.Empty;

	/// <summary>
	/// Creates a new Size based on width and height element values. C# code should use the Size(Double,Double) constructor instead.
	/// </summary>
	/// <remarks>
	/// Unlike WinUI, negative dimensions are not rejected on Uno, as <see cref="Size"/> does not validate them.
	/// </remarks>
	public static Size FromDimensions(float width, float height) => new Size(width, height);

	/// <summary>
	/// Returns whether a specified Size is equivalent to an Empty Size. C# code should use Size.IsEmpty instead.
	/// </summary>
	/// <remarks>
	/// Do not use this method to test for zero area; a size with zero area is not necessarily the Empty size.
	/// </remarks>
	public static bool GetIsEmpty(Size target) => target.IsEmpty;
}
