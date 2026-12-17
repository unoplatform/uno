using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.Xaml.Controls.Extensions;

namespace Uno.UI.Runtime.AppleUIKit;

// Tracks the loaded text inputs, among which Password AutoFill looks for login forms. The keyboard and the native text
// follow the focused input through InvisibleTextBoxViewExtension.
internal sealed class AppleUIKitTextBoxNotificationsProviderSingleton : ITextBoxNotificationsProviderSingleton
{
	// Weak, so that an input whose Unloaded never comes can't keep its page alive.
	private readonly ConditionalWeakTable<TextBoxCore, object?> _loadedInputs = new();

	internal static AppleUIKitTextBoxNotificationsProviderSingleton Instance { get; } = new();

	private AppleUIKitTextBoxNotificationsProviderSingleton()
	{
	}

	internal List<TextBoxCore> GetLoadedInputs(XamlRoot xamlRoot)
	{
		var inputs = new List<TextBoxCore>();
		foreach (var (input, _) in _loadedInputs)
		{
			if (input.Owner.XamlRoot == xamlRoot)
			{
				inputs.Add(input);
			}
		}

		return inputs;
	}

	public void OnEnteredVisualTree(TextBoxCore core) => _loadedInputs.AddOrUpdate(core, null);

	public void OnLeaveVisualTree(TextBoxCore core) => _loadedInputs.Remove(core);

	public void OnFocused(TextBoxCore core)
	{
	}

	public void OnUnfocused(TextBoxCore core)
	{
	}

	public void FinishAutofillContext(bool shouldSave)
	{
	}

	public void NotifyValueChanged(TextBoxCore core)
	{
	}

	public void NotifySelectionChanged(TextBoxCore core)
	{
	}
}
