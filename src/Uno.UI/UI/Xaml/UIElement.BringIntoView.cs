using System;
using Uno.UI.Dispatching;
using Windows.Foundation;

namespace Microsoft.UI.Xaml;

public partial class UIElement
{
	/// <summary>
	/// Called before the BringIntoViewRequested event occurs.
	/// </summary>
	/// <param name="e">Event args.</param>
	protected virtual void OnBringIntoViewRequested(BringIntoViewRequestedEventArgs e)
	{
	}

	/// <summary>
	/// Initiates a request to the XAML framework to bring the element into view within any scrollable regions it is contained within.
	/// </summary>
	public void StartBringIntoView()
	{
		var bringIntoViewOptions = new BringIntoViewOptions()
		{
			AnimationDesired = true,
		};

		StartBringIntoView(bringIntoViewOptions);
	}

	/// <summary>
	/// Initiates a request to the XAML framework to bring the element into view using the specified options.
	/// </summary>
	/// <param name="options">Options.</param>
	public void StartBringIntoView(BringIntoViewOptions options)
	{
		if (options is null)
		{
			throw new ArgumentNullException(nameof(options));
		}

		if (!IsActiveInVisualTree)
		{
			// Bringing into view requires the element to be in the live tree (it doesn't need to be Loaded yet).
			return;
		}

		Rect targetRect;
		if (options.TargetRect != null)
		{
			targetRect = options.TargetRect.Value;
		}
		else
		{
			targetRect = new Rect(0, 0, RenderSize.Width, RenderSize.Height);
		}


		var args = new BringIntoViewRequestedEventArgs()
		{
			AnimationDesired = options.AnimationDesired,
			HorizontalOffset = options.HorizontalOffset,
			VerticalOffset = options.VerticalOffset,
			HorizontalAlignmentRatio = options.HorizontalAlignmentRatio,
			VerticalAlignmentRatio = options.VerticalAlignmentRatio,
			TargetRect = targetRect,
			OriginalSource = this,
			TargetElement = this,
		};

		// WinUI routes this event asynchronously (CUIElement::RaiseRequestBringIntoViewEvent), and ported code
		// such as ItemsView's navigation-key handling relies on it running after StartBringIntoView returns.
		NativeDispatcher.Main.Enqueue(() => RaiseEvent(BringIntoViewRequestedEvent, args), NativeDispatcherPriority.High);
	}
}
