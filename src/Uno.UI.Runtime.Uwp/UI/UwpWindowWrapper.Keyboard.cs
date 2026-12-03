#nullable enable

using Windows.Foundation;
using Windows.UI.Core;

namespace Uno.UI.Runtime.Uwp.UI;

internal sealed partial class UwpWindowWrapper : IUnoKeyboardInputSource
{
#pragma warning disable CS0067 // TODO (P3): raised from the adapter's key events
	public event TypedEventHandler<object, KeyEventArgs>? KeyDown;

	public event TypedEventHandler<object, KeyEventArgs>? KeyUp;

	public event TypedEventHandler<object, CharacterReceivedEventArgs>? CharacterReceived;
#pragma warning restore CS0067

	private void InitializeKeyboard()
	{
		// TODO (P3): subscribe to _adapter.KeyDown/KeyUp/CharacterReceived and raise the events above. Uno expects
		// the typed character on KeyDown, but CoreWindow delivers it in a separate CharacterReceived that follows.
	}
}
