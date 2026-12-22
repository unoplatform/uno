using Microsoft.UI.Xaml.Input;

namespace Microsoft.UI.Xaml;

partial class UIElement
{
	/// <summary>
	/// Called when a keyboard shortcut (or accelerator) is processed in your app.
	/// Override this method to handle how your app responds when a keyboard accelerator is invoked.
	/// </summary>
	/// <param name="args">The KeyboardAcceleratorInvokedEventArgs.</param>
	protected virtual void OnKeyboardAcceleratorInvoked(KeyboardAcceleratorInvokedEventArgs args)
	{
	}

	// perf: this really should be an attached DP on ItemContainerGenerator.
	// however, we call these in very tight loops and it made sense to pay for perf with a bit
	// We use this field to tell an ItemsControl to setup a transition or not. Needed to
	// know whether a container is _really_ new or just changed locations in the case
	// of virtualization.
	internal bool GetIsLocationValid() => m_IsLocationValid;
	internal void SetIsLocationValid(bool value) => m_IsLocationValid = value;

	private bool m_IsLocationValid;
}
