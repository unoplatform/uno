#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Uno.UI.DevServer.Cli.Helpers;

/// <summary>
/// Watches files by exact path, with one watcher per folder, including when they are created, deleted or renamed.
/// </summary>
/// <param name="onChanged">Called with the path of the file that changed, or of its folder when events were lost.</param>
/// <param name="onNotWatched">Called with a folder that can't be watched, e.g. because it doesn't exist.</param>
/// <remarks>Compiled into both the DevServer CLI and the Visual Studio extension (.NET Framework).</remarks>
internal sealed class FileSetWatcher(Action<string> onChanged, Action<string, Exception> onNotWatched) : IDisposable
{
	private readonly object _gate = new();
	private readonly Dictionary<string, FolderWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
	private bool _isDisposed;

	/// <summary>Replaces the watched files, changing only the watchers of the folders that differ.</summary>
	public void Watch(IEnumerable<string> files)
	{
		var folders = files
			.Select(Path.GetFullPath)
			.GroupBy(file => Path.GetDirectoryName(file) ?? file, file => Path.GetFileName(file)!, StringComparer.OrdinalIgnoreCase)
			.ToDictionary(folder => folder.Key, folder => new HashSet<string>(folder, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);

		lock (_gate)
		{
			if (_isDisposed)
			{
				return;
			}

			foreach (var folder in _watchers.Keys.Where(folder => !folders.ContainsKey(folder)).ToList())
			{
				_watchers[folder].Dispose();
				_watchers.Remove(folder);
			}

			foreach (var entry in folders)
			{
				if (!_watchers.TryGetValue(entry.Key, out var watcher))
				{
					try
					{
						watcher = new FolderWatcher(entry.Key, onChanged);
					}
					catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
					{
						onNotWatched(entry.Key, e);
						continue;
					}

					_watchers[entry.Key] = watcher;
				}

				watcher.Names = entry.Value;
			}
		}
	}

	public void Dispose()
	{
		lock (_gate)
		{
			_isDisposed = true;
			foreach (var watcher in _watchers.Values)
			{
				watcher.Dispose();
			}

			_watchers.Clear();
		}
	}

	private sealed class FolderWatcher : IDisposable
	{
		private readonly FileSystemWatcher _watcher;
		private readonly Action<string> _onChanged;

		public FolderWatcher(string folder, Action<string> onChanged)
		{
			_onChanged = onChanged;
			_watcher = new FileSystemWatcher(folder)
			{
				NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime | NotifyFilters.FileName,
			};
			_watcher.Changed += OnEvent;
			_watcher.Created += OnEvent;
			_watcher.Deleted += OnEvent;
			_watcher.Renamed += OnEvent;
			_watcher.Error += (_, _) => _onChanged(folder);
			_watcher.EnableRaisingEvents = true;
		}

		/// <summary>Replaced, never changed, so the watcher's thread can read it without a lock.</summary>
		public HashSet<string> Names { private get; set; } = new(StringComparer.OrdinalIgnoreCase);

		private void OnEvent(object sender, FileSystemEventArgs e)
		{
			var names = Names;
			if (Contains(e.Name) || (e is RenamedEventArgs renamed && Contains(renamed.OldName)))
			{
				_onChanged(e.FullPath);
			}

			bool Contains(string? name) => name is not null && names.Contains(name);
		}

		public void Dispose() => _watcher.Dispose();
	}
}
