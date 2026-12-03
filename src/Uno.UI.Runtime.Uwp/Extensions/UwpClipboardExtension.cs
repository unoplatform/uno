#nullable enable

using System;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Uno.ApplicationModel.DataTransfer;

namespace Uno.UI.Runtime.Uwp.Extensions;

/// <summary>The system clipboard, text only.</summary>
internal sealed class UwpClipboardExtension(IUwpCoreWindowAdapter adapter) : IClipboardExtension
{
	public event EventHandler<object>? ContentChanged;

	public void StartContentChanged() => adapter.ClipboardContentChanged += OnAdapterContentChanged;

	public void StopContentChanged() => adapter.ClipboardContentChanged -= OnAdapterContentChanged;

	public void Clear() => SetText(null);

	// Nothing to flush: the content is set on the system clipboard right away.
	public void Flush() => ContentChanged?.Invoke(this, EventArgs.Empty);

	public DataPackageView GetContent()
	{
		// Read lazily: the system clipboard is only readable asynchronously.
		DataPackage package = new();
		package.SetDataProvider(StandardDataFormats.Text, async _ => await adapter.GetClipboardTextAsync() ?? "");
		return package.GetView();
	}

	public void SetContent(DataPackage content)
	{
		ArgumentNullException.ThrowIfNull(content);

		_ = SetContentAsync(content.GetView());
	}

	private async Task SetContentAsync(DataPackageView view)
	{
		if (view.Contains(StandardDataFormats.Text))
		{
			SetText(await view.GetTextAsync());
		}
	}

	private void SetText(string? text)
	{
		if (adapter.HasThreadAccess)
		{
			adapter.TrySetClipboardText(text);
		}
		else
		{
			adapter.Post(() => adapter.TrySetClipboardText(text));
		}
	}

	private void OnAdapterContentChanged(object? sender, EventArgs e) => ContentChanged?.Invoke(this, EventArgs.Empty);
}
