using System;
using System.Diagnostics;
using Windows.Foundation;

namespace Windows.Media.Playback
{
	public partial class MediaPlaybackSession
	{
		public Windows.Media.Playback.MediaPlayer MediaPlayer { get; }

		// A player that hasn't reported for this long has probably stalled.
		private static readonly TimeSpan _maxTimeSinceReport = TimeSpan.FromSeconds(1);

		private TimeSpan _position;
		private long _reportTimestamp;
		// Zero until the player reports where it is while playing.
		private double _reportedRate;

		public TimeSpan Position
		{
			get
			{
				if (PlaybackState != MediaPlaybackState.Playing || _reportedRate == 0)
				{
					return _position;
				}

				var elapsed = Stopwatch.GetElapsedTime(_reportTimestamp);
				var position = _position + (elapsed < _maxTimeSinceReport ? elapsed : _maxTimeSinceReport) * _reportedRate;
				return position < NaturalDuration ? position : NaturalDuration;
			}
			set
			{
				// Seeking takes a moment, so stay there until the player reports again.
				_reportedRate = 0;

				if (value < TimeSpan.Zero)
				{
					_position = TimeSpan.Zero;
					UpdateTimePositionRate = 1;
				}
				else if (value > NaturalDuration)
				{
					_position = NaturalDuration;
					UpdateTimePositionRate = 1;
				}
				else
				{
					_position = value;
				}

				MediaPlayer.Position = _position;
				PositionChanged?.Invoke(this, _position);
			}
		}

		internal TimeSpan PositionFromPlayer
		{
			set
			{
				if (value < TimeSpan.Zero)
				{
					_position = TimeSpan.Zero;
					UpdateTimePositionRate = 1;
				}
				else if (value > NaturalDuration)
				{
					_position = NaturalDuration;
					UpdateTimePositionRate = 1;
				}
				else
				{
					_position = value;
				}

				PositionChanged?.Invoke(this, _position);
			}
		}

		/// <summary>
		/// For players that report their position only a few times per second. <see cref="Position"/> keeps moving in between.
		/// </summary>
		internal void ReportPosition(TimeSpan position, long timestamp, double rate)
		{
			_reportTimestamp = timestamp;
			_reportedRate = rate;
			PositionFromPlayer = position;
		}

		private TimeSpan _naturalDuration;
		public TimeSpan NaturalDuration
		{
			get => _naturalDuration;
			internal set
			{
				_naturalDuration = value;
				NaturalDurationChanged?.Invoke(this, _naturalDuration);
			}
		}

		public bool IsUpdateTimePosition { get; set; }

		public double UpdateTimePositionRate { get; set; }

		private double _bufferingProgress;
		public double BufferingProgress
		{
			get => _bufferingProgress;
			internal set
			{
				_bufferingProgress = value;
				BufferingProgressChanged?.Invoke(this, _bufferingProgress);
			}
		}

		private double _playbackRate;
		public double PlaybackRate
		{
			get => _playbackRate;
			set
			{
				_playbackRate = value;
				PlaybackRateChanged?.Invoke(this, _playbackRate);
			}
		}

		private MediaPlaybackState _playbackState;
		public MediaPlaybackState PlaybackState
		{
			get => _playbackState;
			internal set
			{
				if (_playbackState != value)
				{
					_position = Position;
					_reportedRate = 0;
					_playbackState = value;
					PlaybackStateChanged?.Invoke(this, _playbackState);
				}
			}
		}

		internal bool IsPlaying => PlaybackState
			is MediaPlaybackState.Playing
			or MediaPlaybackState.Buffering;

		public event TypedEventHandler<MediaPlaybackSession, object> BufferingProgressChanged;

		public event TypedEventHandler<MediaPlaybackSession, object> NaturalDurationChanged;

		public event TypedEventHandler<MediaPlaybackSession, object> PlaybackRateChanged;

		public event TypedEventHandler<MediaPlaybackSession, object> PlaybackStateChanged;

		public event TypedEventHandler<MediaPlaybackSession, object> PositionChanged;

		internal MediaPlaybackSession(Windows.Media.Playback.MediaPlayer mediaPlayer)
		{
			MediaPlayer = mediaPlayer;
		}
	}
}
