using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Uno.UI.Samples.Controls;
using Windows.Foundation;

namespace UITests.Windows_UI_Xaml_Media_Animation;

[Sample(
	"Animations",
	Name = "Storyboard_Showcase",
	Description = "Every storyboard animation feature, in small snippets. Run it on WinUI and Uno Platform side by side: the slider holds all storyboards at the same time, so both must look the same at any position.",
	IsManualTest = true,
	IgnoreInSnapshotTests = true)]
public sealed partial class Storyboard_Showcase : Page
{
	private const double CurveWidth = 72;
	private const double CurveHeight = 48;
	private const double DotTravel = 120;

	private readonly Dictionary<ContentControl, bool> _atEnd = new();
	private Panel _currentSection;
	private Storyboard _retargetStoryboard;

	public Storyboard_Showcase()
	{
		this.InitializeComponent();

		AddEasingSnippets();

		foreach (var section in Sections.Children.OfType<Panel>())
		{
			SectionList.Items.Add(new ListViewItem { Content = section.Tag, Tag = section });
		}

		Loaded += (s, e) =>
		{
			if (SectionList.SelectedIndex < 0)
			{
				SectionList.SelectedIndex = 0;
			}
		};
		Unloaded += (s, e) => ForEachSnippet(snippet => snippet.Stop());
	}

	private void OnSectionChanged(object sender, SelectionChangedEventArgs e)
	{
		if ((SectionList.SelectedItem as ListViewItem)?.Tag is not Panel section)
		{
			return;
		}

		ForEachSnippet(snippet => snippet.Stop());
		if (_currentSection is not null)
		{
			_currentSection.Visibility = Visibility.Collapsed;
		}

		_currentSection = section;
		section.Visibility = Visibility.Visible;
		ForEachSnippet(snippet => snippet.Play());
	}

	private void ForEachSnippet(Action<AnimationSnippet> action)
	{
		foreach (var snippet in _currentSection?.Children.OfType<AnimationSnippet>() ?? Enumerable.Empty<AnimationSnippet>())
		{
			action(snippet);
		}
	}

	private void OnPlayAll(object sender, RoutedEventArgs e) => ForEachSnippet(snippet => snippet.Play());

	private void OnPauseAll(object sender, RoutedEventArgs e) => ForEachSnippet(snippet => snippet.Pause());

	private void OnResumeAll(object sender, RoutedEventArgs e) => ForEachSnippet(snippet => snippet.Resume());

	private void OnSkipAll(object sender, RoutedEventArgs e) => ForEachSnippet(snippet => snippet.SkipToFill());

	private void OnStopAll(object sender, RoutedEventArgs e) => ForEachSnippet(snippet => snippet.Stop());

	private void OnSeek(object sender, RangeBaseValueChangedEventArgs e)
	{
		SeekText.Text = $"{e.NewValue:0} ms";
		ForEachSnippet(snippet => snippet.Seek(TimeSpan.FromMilliseconds(e.NewValue)));
	}

	private void AddEasingSnippets()
	{
		AddEasingSnippet("BackEase", "Amplitude 1", mode => new BackEase { EasingMode = mode });
		AddEasingSnippet("BackEase, small", "Amplitude 0.3", mode => new BackEase { Amplitude = 0.3, EasingMode = mode });
		AddEasingSnippet("BounceEase", "3 bounces, bounciness 2", mode => new BounceEase { EasingMode = mode });
		AddEasingSnippet("BounceEase, stiff", "5 bounces, bounciness 1.3", mode => new BounceEase { Bounces = 5, Bounciness = 1.3, EasingMode = mode });
		AddEasingSnippet("CircleEase", "Circular arc", mode => new CircleEase { EasingMode = mode });
		AddEasingSnippet("CubicEase", "t³", mode => new CubicEase { EasingMode = mode });
		AddEasingSnippet("ElasticEase", "3 oscillations, springiness 3", mode => new ElasticEase { EasingMode = mode });
		AddEasingSnippet("ElasticEase, loose", "1 oscillation, springiness 1", mode => new ElasticEase { Oscillations = 1, Springiness = 1, EasingMode = mode });
		AddEasingSnippet("ExponentialEase", "Exponent 2", mode => new ExponentialEase { EasingMode = mode });
		AddEasingSnippet("ExponentialEase, steep", "Exponent 7", mode => new ExponentialEase { Exponent = 7, EasingMode = mode });
		AddEasingSnippet("PowerEase", "Power 2", mode => new PowerEase { EasingMode = mode });
		AddEasingSnippet("PowerEase, high", "Power 8", mode => new PowerEase { Power = 8, EasingMode = mode });
		AddEasingSnippet("QuadraticEase", "t²", mode => new QuadraticEase { EasingMode = mode });
		AddEasingSnippet("QuarticEase", "t⁴", mode => new QuarticEase { EasingMode = mode });
		AddEasingSnippet("QuinticEase", "t⁵", mode => new QuinticEase { EasingMode = mode });
		AddEasingSnippet("SineEase", "Sine wave", mode => new SineEase { EasingMode = mode });
	}

	// One row per easing mode: a dot that travels with the easing, next to the curve that Ease() draws.
	private void AddEasingSnippet(string header, string description, Func<EasingMode, EasingFunctionBase> createEasing)
	{
		Canvas stage = new() { Margin = new Thickness(16, 20, 0, 0) };
		Storyboard storyboard = new();
		var row = 0;

		foreach (var (mode, color) in new[]
		{
			(EasingMode.EaseIn, Microsoft.UI.Colors.SteelBlue),
			(EasingMode.EaseOut, Microsoft.UI.Colors.Orange),
			(EasingMode.EaseInOut, Microsoft.UI.Colors.SeaGreen),
		})
		{
			var easing = createEasing(mode);
			SolidColorBrush brush = new(color);

			PointCollection points = new();
			for (var i = 0; i <= 60; i++)
			{
				var time = i / 60.0;
				points.Add(new Point(time * CurveWidth, CurveHeight * (1 - easing.Ease(time))));
			}

			Polyline curve = new() { Points = points, Stroke = brush, StrokeThickness = 1.5 };
			Canvas.SetLeft(curve, 168);
			stage.Children.Add(curve);

			TranslateTransform transform = new();
			Ellipse dot = new() { Width = 12, Height = 12, Fill = brush, RenderTransform = transform };
			Canvas.SetTop(dot, row * 18);
			stage.Children.Add(dot);

			DoubleAnimation animation = new()
			{
				From = 0,
				To = DotTravel,
				Duration = TimeSpan.FromSeconds(1.5),
				EasingFunction = easing,
			};
			Storyboard.SetTarget(animation, transform);
			Storyboard.SetTargetProperty(animation, "X");
			storyboard.Children.Add(animation);
			row++;
		}

		EasingSection.Children.Add(new AnimationSnippet
		{
			Header = header,
			Description = description,
			Content = stage,
			Storyboard = storyboard,
		});
	}

	// A new storyboard on a property that is still animated takes over from the current value.
	private void OnRetarget(object sender, EventArgs e)
	{
		var target = _retargetStoryboard is null || (double)_retargetStoryboard.Children[0].GetValue(DoubleAnimation.ToProperty) == 0 ? 200 : 0;
		_retargetStoryboard = CreateStoryboard(RetargetX, "X", target, 1.5);
		_retargetStoryboard.Begin();
	}

	private void OnChain(object sender, EventArgs e)
	{
		var there = CreateStoryboard(ChainTx, "TranslateX", 200, 0.6);
		var back = CreateStoryboard(ChainTx, "TranslateX", 0, 0.6);
		var spin = CreateStoryboard(ChainTx, "Rotation", 360, 0.6);
		there.Completed += (s, args) => back.Begin();
		back.Completed += (s, args) => spin.Begin();
		spin.Completed += (s, args) => spin.Stop();
		there.Begin();
	}

	private static Storyboard CreateStoryboard(DependencyObject target, string property, double to, double seconds)
	{
		DoubleAnimation animation = new() { To = to, Duration = TimeSpan.FromSeconds(seconds), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, property);
		return new() { Children = { animation } };
	}

	private void OnToggleState(object sender, EventArgs e)
	{
		if ((sender as AnimationSnippet)?.Content is ContentControl host)
		{
			_atEnd.TryGetValue(host, out var atEnd);
			_atEnd[host] = !atEnd;
			VisualStateManager.GoToState(host, atEnd ? "Start" : "End", useTransitions: true);
		}
	}
}
