namespace Microsoft.UI.Xaml.Input
{
	partial class PointerRoutedEventArgs
	{
		/// <summary>
		/// The gesture which follows this event, known only for the PointerReleased of a touch or pen hold (<see cref="GestureModes.RightTapped"/>).
		/// </summary>
		/// <remarks>
		/// On WinUI it is also <see cref="GestureModes.Tapped"/> and <see cref="GestureModes.DoubleTapped"/> for a tap, and
		/// <see cref="GestureModes.RightTapped"/> for a mouse right click or a pen barrel button tap: they are not reported yet.
		/// </remarks>
		internal GestureModes GestureFollowing { get; set; }
	}
}
