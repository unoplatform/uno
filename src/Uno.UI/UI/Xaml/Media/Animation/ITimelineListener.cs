namespace Microsoft.UI.Xaml.Media.Animation
{
	internal interface ITimelineListener
	{
		/// <summary>
		/// Called when a child has reached its own end, or a frame in the middle of it, before it acts on it.
		/// </summary>
		/// <returns>True if the listener's own time was up already. It has ended the child, or started it again.</returns>
		bool ChildEnding(Timeline timeline);
		void ChildCompleted(Timeline timeline);
		void ChildFailed(Timeline timeline);
	}
}
