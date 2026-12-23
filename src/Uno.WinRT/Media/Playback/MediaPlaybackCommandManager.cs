#nullable enable

namespace Windows.Media.Playback;

/// <summary>
/// Integrates a <see cref="Playback.MediaPlayer"/> with the media controls of the system.
/// </summary>
public partial class MediaPlaybackCommandManager
{
	internal MediaPlaybackCommandManager(MediaPlayer mediaPlayer) => MediaPlayer = mediaPlayer;

	/// <summary>
	/// Gets the media player the commands are for.
	/// </summary>
	public MediaPlayer MediaPlayer { get; }

	/// <summary>
	/// Gets or sets a value that indicates whether the media player is integrated with the media controls of the system.
	/// </summary>
	/// <remarks>Stored only: Uno Platform doesn't show media players in the controls of the system.</remarks>
	public bool IsEnabled { get; set; } = true;
}
