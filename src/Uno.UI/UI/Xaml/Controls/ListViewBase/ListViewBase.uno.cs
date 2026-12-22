#nullable enable

using System;
using Uno.Disposables;
using Windows.System;

namespace Microsoft.UI.Xaml.Controls;

partial class ListViewBase
{
	/// <summary>
	/// When this flag is set, the ListViewBase will process every notification from <see cref="INotifyCollectionChanged"/> as if it
	/// were a 'Reset', triggering a complete refresh of the list. By default this is false.
	/// </summary>
	public bool RefreshOnCollectionChanged { get; set; }

	// TODO Uno: The panel is created on ItemsPresenter's Loaded, after the first arrange. WinUI has it by then, so that
	// arrange can start the incremental load of an empty source.
	private protected override void OnItemsPanelRootPrepared()
	{
		base.OnItemsPanelRootPrepared();

		InvalidateArrange();
	}

	private VirtualKeyModifiers? m_currentInputModifiers;

	// TODO Uno: Pointer and key events carry their own modifiers, which input injection doesn't reflect in the
	// thread's key state read by CoreImports::Input_GetKeyboardModifiers, so the event's value wins while it's processed.
	private new VirtualKeyModifiers GetKeyboardModifiers() => m_currentInputModifiers ?? Control.GetKeyboardModifiers();

	internal IDisposable SetCurrentInputModifiers(VirtualKeyModifiers modifiers)
	{
		var previous = m_currentInputModifiers;
		m_currentInputModifiers = modifiers;

		return Disposable.Create(() => m_currentInputModifiers = previous);
	}
}
