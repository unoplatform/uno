---
uid: Uno.Features.Animations
---

# Animations

Uno Platform supports [storyboarded animations](https://learn.microsoft.com/windows/apps/design/motion/storyboarded-animations). `DoubleAnimation`, `ColorAnimation`, `PointAnimation` and their key frame versions, `ObjectAnimationUsingKeyFrames`, `FadeInThemeAnimation` and `FadeOutThemeAnimation` are supported.

Storyboards run on a port of the WinUI timing engine, so the WinUI documentation applies to them.

## General guidelines

1. Prefer animating `Opacity` and `RenderTransform`. They don't trigger a layout pass, and run without further settings.
1. An animation of a property that affects layout, such as `Width`, only runs with `EnableDependentAnimation="True"`. Without it, the storyboard still completes, but the value doesn't change.
1. An animation, or a storyboard, can only be a child of one storyboard.

## When values and events apply

As in WinUI:

- `Begin` and `Seek` don't change the animated properties immediately. The new values, including a key frame at `0:0:0`, are applied with the next frame. `SeekAlignedToLastTick` and `Stop` change them right away.
- `Completed` is raised asynchronously, after the last values were applied.
- `Begin` throws an exception when the target property can't be found, or has a type that the animation can't produce.
- Key frames can't be added or removed while their storyboard is running.
- `VisualStateGroup.CurrentState` changes when the `VisualTransition` to the new state ends, not when it starts.

## Upgrading from the previous animation engine

Uno Platform 7.2 replaces the animation engine. Besides the points above, existing apps can notice these changes:

| Change | What to do |
| --- | --- |
| `Completed` doesn't run inside `SkipToFill` or a frame callback anymore. | Don't rely on it running there. |
| `Begin` also throws when two animations of a storyboard have the same target property. In visual states, a problem with a target is logged as a warning, and the state is still reached. | Fix the target, or remove the animation that never ran. |
| Only dependency properties can be animated. Plain .NET properties worked before. | Make the property a dependency property. |
| Animating a gradient stop, the `Opacity` of a brush or a transform inside a brush needs `EnableDependentAnimation="True"`. Without it, the animation is skipped and a warning is logged. | Set `EnableDependentAnimation="True"`. |
| Animating a brush or transform through a property path, like `(Border.Background).(SolidColorBrush.Color)`, gives the element its own copy, even if nothing else uses the original. | Read the brush or transform from the element again instead of keeping a reference from before. |
| A nested storyboard can't be started by itself. | Start the storyboard that contains it. |
| When a visual state has a setter and an animation with a duration of zero for the same property, the value of the setter wins. Before, the value of the animation did. | Keep only the one you need. |
| `CurrentStateChanging` and `CurrentStateChanged` are raised asynchronously, and their `sender` is the root of the control template instead of the group. | Use the event arguments, not `sender`. To react to the start of a transition, use `CurrentStateChanging`. |
| `FadeInThemeAnimation` and `FadeOutThemeAnimation` take 167 ms instead of 0.75 s, and no longer change `UIElement.Opacity`. | To get the old speed back, set `FeatureConfiguration.ThemeAnimation.DefaultThemeAnimationDuration`. |
| `Timeline.BeginTime` is `null` by default, not zero. | Check for `null` when you read it. |
| A negative `KeyTime` and a `SpeedRatio` of zero or less throw. | Use valid values. |

These members existed only in Uno Platform and were removed:

- The protected helpers of `Timeline`: `GetTargetFromName`, `GetValue`, `GetNonAnimatedValue`, `SetValue`, `ClearValue`, `GetTraceProperties`, `OnCompleted` and `OnFailed`.
- The nested `TraceProvider` classes of `Storyboard` and `ObjectAnimationUsingKeyFrames`.
