#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.Samples.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Streams;

namespace UITests.Windows_UI_Xaml.DragAndDrop
{
	[Sample(
		Description =
		"""
		Drop files, folders, text or links from outside the app. Each drop lists the formats the DataPackageView offers, the bitmap, the text and link,
		and every storage item with its type; each dropped folder is read to the bottom (GetItemsAsync, GetFilesAsync, GetFoldersAsync, GetFileAsync,
		GetFolderAsync and each file's content). Each drop is also written to the console as one JSON line starting with [drop-contents], for automated runs.
		The optional write probe creates and deletes a file in each dropped folder on disk, where the browser allows it.
		""",
		IsManualTest = true,
		IgnoreInSnapshotTests = true)]
	public sealed partial class DragDrop_DropContents : UserControl
	{
		private const int MaxDepth = 8;

		private int _drops;
		private string? _dragOverFormats;

		public DragDrop_DropContents()
		{
			this.InitializeComponent();
		}

		private void OnDragOver(object sender, DragEventArgs e)
		{
			_dragOverFormats ??= string.Join(", ", e.DataView.AvailableFormats);
			e.AcceptedOperation = DataPackageOperation.Copy;
		}

		private async void OnDrop(object sender, DragEventArgs e)
		{
			var deferral = e.GetDeferral();
			var record = new JsonObject { ["drop"] = ++_drops, ["dragOverFormats"] = _dragOverFormats };
			_dragOverFormats = null;

			try
			{
				var view = e.DataView;
				record["formats"] = string.Join(", ", view.AvailableFormats);
				record["containsStorageItems"] = view.Contains(StandardDataFormats.StorageItems);
				record["containsBitmap"] = view.Contains(StandardDataFormats.Bitmap);

				if (view.Contains(StandardDataFormats.Bitmap))
				{
					record["bitmap"] = await Try(async () =>
					{
						using var stream = await (await view.GetBitmapAsync()).OpenReadAsync();
						return $"{stream.Size} bytes";
					});
				}

				if (view.Contains(StandardDataFormats.Text))
				{
					record["text"] = await Try(async () => await view.GetTextAsync());
				}

				if (view.Contains(StandardDataFormats.WebLink))
				{
					record["webLink"] = await Try(async () => (await view.GetWebLinkAsync()).ToString());
				}

				if (view.Contains(StandardDataFormats.StorageItems))
				{
					try
					{
						var items = new JsonArray();
						foreach (var item in await view.GetStorageItemsAsync())
						{
							items.Add(await DescribeAsync(item, 0));
						}

						record["items"] = items;
					}
					catch (Exception ex)
					{
						record["items"] = Describe(ex);
					}
				}
			}
			catch (Exception ex)
			{
				record["error"] = Describe(ex);
			}
			finally
			{
				deferral.Complete();
			}

			var json = record.ToJsonString();
			Console.WriteLine("[drop-contents] " + json);
			Output.Text = json + Environment.NewLine + Environment.NewLine + Output.Text;
		}

		private async Task<JsonObject> DescribeAsync(IStorageItem item, int depth)
		{
			var result = new JsonObject
			{
				["type"] = item.GetType().Name,
				["name"] = item.Name,
				["isFile"] = item.IsOfType(StorageItemTypes.File),
				["isFolder"] = item.IsOfType(StorageItemTypes.Folder),
			};

			if (item is StorageFile file)
			{
				result["size"] = await Try(async () => (await file.GetBasicPropertiesAsync()).Size.ToString());
				result["read"] = await Try(async () =>
				{
					using var stream = await file.OpenReadAsync();
					var buffer = new Windows.Storage.Streams.Buffer((uint)stream.Size);
					var read = await stream.ReadAsync(buffer, (uint)stream.Size, InputStreamOptions.None);
					return $"{read.Length} bytes";
				});
			}
			else if (item is StorageFolder folder && depth < MaxDepth)
			{
				try
				{
					var children = await folder.GetItemsAsync();
					var files = await folder.GetFilesAsync();
					var folders = await folder.GetFoldersAsync();
					result["counts"] = $"items {children.Count}, files {files.Count}, folders {folders.Count}";

					if (files.FirstOrDefault() is { } firstFile)
					{
						result["getFileByName"] = await Try(async () => (await folder.GetFileAsync(firstFile.Name)).Name);
					}

					if (folders.FirstOrDefault() is { } firstFolder)
					{
						result["getFolderByName"] = await Try(async () => (await folder.GetFolderAsync(firstFolder.Name)).Name);
					}

					if (TryWrite.IsChecked == true)
					{
						result["create"] = await Try(async () =>
						{
							var created = await folder.CreateFileAsync("uno-drop-contents.txt", CreationCollisionOption.GenerateUniqueName);
							await created.DeleteAsync();
							return "created and deleted";
						});
					}

					var described = new JsonArray();
					foreach (var child in children)
					{
						described.Add(await DescribeAsync(child, depth + 1));
					}

					result["children"] = described;
				}
				catch (Exception ex)
				{
					result["children"] = Describe(ex);
				}
			}

			return result;
		}

		private static async Task<string> Try(Func<Task<string>> action)
		{
			try
			{
				return await action();
			}
			catch (Exception ex)
			{
				return Describe(ex);
			}
		}

		private static string Describe(Exception ex)
		{
			var text = new StringBuilder($"threw {ex.GetType().Name}: {ex.Message}");
			for (var inner = ex.InnerException; inner is not null; inner = inner.InnerException)
			{
				text.Append($" <- {inner.GetType().Name}: {inner.Message}");
			}

			return text.ToString();
		}
	}
}
