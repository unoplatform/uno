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
