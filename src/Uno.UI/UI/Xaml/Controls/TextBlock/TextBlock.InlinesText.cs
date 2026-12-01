#nullable enable

using System.Linq;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Documents;
using Uno.UI.Dispatching;

namespace Microsoft.UI.Xaml.Controls;

// Text built from the inlines when it is next looked up, while nothing can see its change (see InvalidateInlines).
partial class TextBlock : IPendingPropertyValueSource
{
	private string BuildInlinesText() => string.Concat(_inlines.Select(InlineExtensions.GetText));

	// Deferring Text is invisible only while a change of it reaches nothing but OnTextChanged, and OnTextChanged would
	// do nothing InvalidateInlines doesn't: a subclass may override it, a text box drives the selection of its display
	// block, a selection would be reset, and automation would raise events.
	private bool CanDeferText()
		=> GetType() == typeof(TextBlock)
			&& OwningTextBox is null
			&& _selection == default
			&& AutomationProperties.GetLiveSetting(this) == AutomationLiveSetting.Off
			&& !HasPropertyObservers(TextProperty)
			// Last: on Win32 it asks the system whether any UI Automation client listens.
			&& AutomationPeer.AutomationPeerListener?.ListenerExistsHelper(AutomationEvents.PropertyChanged) != true;

	// Off the UI thread, a read gets the Text last written, as it never reads the inlines another thread is changing.
	bool IPendingPropertyValueSource.CanSupplyPendingValue => NativeDispatcher.Main.HasThreadAccess;

	object IPendingPropertyValueSource.GetPendingValue(DependencyProperty property)
	{
		global::System.Diagnostics.Debug.Assert(property == TextProperty);
		return _inlinesText = BuildInlinesText();
	}

	private bool _isWatchingLiveSetting;

	private void DeferText()
	{
		SetPendingValue(TextProperty);

		if (!_isWatchingLiveSetting)
		{
			// A live region raises an event on each text change, which Text can't defer any more. Watched only by a
			// TextBlock that defers its text, so others pay nothing.
			_isWatchingLiveSetting = true;
			RegisterPropertyChangedCallback(AutomationProperties.LiveSettingProperty, static (sender, _) => ((TextBlock)sender).ApplyPendingText());
		}
	}

	// Called before an observer that doesn't look Text up appears, so that its first change starts from the current text.
	private void ApplyPendingText()
	{
		if (_inlines is not null)
		{
			_ = ReadLocalValue(TextProperty);
		}
	}
}
