using Foundation;
using UIKit;
using Uno.UI.Runtime.AppleUIKit;

namespace Uno.UI.Runtime.AppleUIKit.UI.Xaml;

/// <summary>
/// Top layer that receives all touch events and forwards them to the
/// managed pointer handling. It also contains  <see cref="NativeOverlayLayer" /> which
/// will only capture input of the native element within.
/// Input handling must be in a layer (compared to override RootViewController.TouchesXXX methods)
/// in order to be able to properly get the multitouch events.
/// </summary>
internal partial class TopViewLayer : UIView
{
	/// <summary>
	/// This view's own pointer input source. One per window - see <see cref="AppleUIKitCorePointerInputSource"/>.
	/// </summary>
	internal AppleUIKitCorePointerInputSource PointerInputSource { get; } = new();

	public TopViewLayer()
	{
#if __IOS__
		MultipleTouchEnabled = true;
		SetupScrollGestureRecognizer();
		PointerInputSource.AttachMouse(this);
#endif
	}

#if __IOS__
	private const string NaturalScrollingKey = "com.apple.swipescrolldirection";
	// Only a Mac exposes the setting. On an iPad, UIKit already applies it to the scroll translation.
	private bool _isNaturalScrollingEnabled = true;
	private NSObject? _userDefaultsObserver;
	private void SetupScrollGestureRecognizer()
	{
		if (UIDevice.CurrentDevice.CheckSystemVersion(13, 4))
		{
			// Use two separate recognizers so each one already knows its scroll type
			AddGestureRecognizer(CreateScrollGesture(UIScrollTypeMask.Continuous, isDiscrete: false));
			AddGestureRecognizer(CreateScrollGesture(UIScrollTypeMask.Discrete, isDiscrete: true));

			// Initialize natural scrolling setting
			if (IsRunningOnMac())
			{
				RemoveObserver();
				UpdateNaturalScrollingValue();
				_userDefaultsObserver = NSNotificationCenter.DefaultCenter.AddObserver(
					NSUserDefaults.DidChangeNotification,
					notification => UpdateNaturalScrollingValue()
				);
			}
		}
	}

	private UIPanGestureRecognizer CreateScrollGesture(UIScrollTypeMask scrollTypeMask, bool isDiscrete)
	{
		void HandleScrollGesture(UIPanGestureRecognizer gesture) =>
			PointerInputSource.HandleScrollFromGesture(this, gesture, isReversed: !_isNaturalScrollingEnabled, isDiscrete);
		return new UIPanGestureRecognizer(HandleScrollGesture)
		{
			AllowedScrollTypesMask = scrollTypeMask,
			MaximumNumberOfTouches = 0,
			AllowedTouchTypes = [],
			AllowedPressTypes = [],
			CancelsTouchesInView = false,
			DelaysTouchesBegan = false,
			DelaysTouchesEnded = false,
			ShouldReceivePress = (_, __) => false,
			ShouldReceiveTouch = (_, __) => false,
			ShouldReceiveEvent = (_, evt) => evt.Type == UIEventType.Scroll,
			ShouldRecognizeSimultaneously = (recognizer, otherRecognizer) => true
		};
	}

	private static bool IsRunningOnMac()
	{
		if (UIDevice.CurrentDevice.CheckSystemVersion(14, 0))
		{
			return NSProcessInfo.ProcessInfo.IsiOSApplicationOnMac;
		}
		return false;
	}

	private void UpdateNaturalScrollingValue()
	{
		var defaults = NSUserDefaults.StandardUserDefaults;
		_isNaturalScrollingEnabled = defaults[NaturalScrollingKey] == null || defaults.BoolForKey(NaturalScrollingKey);
	}

	private void RemoveObserver()
	{
		if (_userDefaultsObserver != null)
		{
			NSNotificationCenter.DefaultCenter.RemoveObserver(_userDefaultsObserver);
			_userDefaultsObserver = null;
		}
	}
#endif

	public override void TouchesBegan(NSSet touches, UIEvent? evt)
	{
		PointerInputSource.TouchesBegan(this, touches, evt);
		base.TouchesBegan(touches, evt);
	}

	public override void TouchesMoved(NSSet touches, UIEvent? evt)
	{
		PointerInputSource.TouchesMoved(this, touches, evt);
		base.TouchesMoved(touches, evt);
	}

	public override void TouchesEnded(NSSet touches, UIEvent? evt)
	{
		PointerInputSource.TouchesEnded(this, touches, evt);
		base.TouchesEnded(touches, evt);
	}

	public override void TouchesCancelled(NSSet touches, UIEvent? evt)
	{
		PointerInputSource.TouchesCancelled(this, touches, evt);
		base.TouchesCancelled(touches, evt);
	}
}
