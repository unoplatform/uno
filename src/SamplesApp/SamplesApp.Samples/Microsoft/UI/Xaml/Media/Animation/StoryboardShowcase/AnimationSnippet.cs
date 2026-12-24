using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace UITests.Windows_UI_Xaml_Media_Animation;

/// <summary>
/// A card of the storyboard showcase: its content is the stage with the animated elements, and the resource named
/// "Storyboard" animates them. Not a UserControl: WinUI would look the target names up inside the card.
/// </summary>
public sealed partial class AnimationSnippet : ContentControl
{
	private const string StoryboardKey = "Storyboard";

	private bool _isListening;
	private int _completedCount;

	/// <summary>Raised when the card has no storyboard of its own (visual states) and is asked to play.</summary>
	public event EventHandler PlayRequested;

	public string Header
	{
		get => (string)GetValue(HeaderProperty);
		set => SetValue(HeaderProperty, value);
	}

	public static DependencyProperty HeaderProperty { get; } =
		DependencyProperty.Register(nameof(Header), typeof(string), typeof(AnimationSnippet), new PropertyMetadata(""));

	public string Description
	{
		get => (string)GetValue(DescriptionProperty);
		set => SetValue(DescriptionProperty, value);
	}

	public static DependencyProperty DescriptionProperty { get; } =
		DependencyProperty.Register(nameof(Description), typeof(string), typeof(AnimationSnippet), new PropertyMetadata(""));

	public string Status
	{
		get => (string)GetValue(StatusProperty);
		private set => SetValue(StatusProperty, value);
	}

	public static DependencyProperty StatusProperty { get; } =
		DependencyProperty.Register(nameof(Status), typeof(string), typeof(AnimationSnippet), new PropertyMetadata(""));

	public Storyboard Storyboard
	{
		get => Resources.TryGetValue(StoryboardKey, out var storyboard) ? (Storyboard)storyboard : null;
		set => Resources[StoryboardKey] = value;
	}

	public void Play()
	{
		_completedCount = 0;
		Status = "";

		if (Storyboard is { } storyboard)
		{
			if (!_isListening)
			{
				_isListening = true;
				storyboard.Completed += (s, e) => Status = $"Completed ×{++_completedCount}";
			}

			storyboard.Begin();
		}
		else
		{
			PlayRequested?.Invoke(this, EventArgs.Empty);
		}
	}

	public void Pause() => Storyboard?.Pause();

	public void Resume() => Storyboard?.Resume();

	public void Stop()
	{
		Storyboard?.Stop();
		Status = "";
	}

	public void SkipToFill()
	{
		// An endless storyboard has no end to skip to.
		if (Storyboard is { } storyboard && storyboard.RepeatBehavior.Type != RepeatBehaviorType.Forever)
		{
			storyboard.SkipToFill();
		}
	}

	/// <summary>Holds the storyboard at <paramref name="offset"/>, starting it when needed.</summary>
	public void Seek(TimeSpan offset)
	{
		if (Storyboard is not { } storyboard)
		{
			return;
		}

#if HAS_UNO
		var begin = storyboard.GetCurrentState() == ClockState.Stopped;
#else
		// WinUI 2.7.2 crashes when a finished storyboard on a PlaneProjection is seeked, so start it over.
		var begin = storyboard.GetCurrentState() != ClockState.Active;
#endif

		if (begin)
		{
			storyboard.Stop();
			storyboard.Begin();
		}

		storyboard.Pause();
		storyboard.Seek(offset);
	}

	protected override void OnApplyTemplate()
	{
		base.OnApplyTemplate();

		if (GetTemplateChild("PlayButton") is Button playButton)
		{
			playButton.Click += (s, e) => Play();
		}
	}
}
