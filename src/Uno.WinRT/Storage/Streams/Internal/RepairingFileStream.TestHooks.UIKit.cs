#nullable enable

using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Foundation;

namespace Uno.Storage.Streams.Internal;

// Lets the runtime tests put a file in the state iOS leaves an offloaded iCloud file in, which a simulator can't produce.
partial class RepairingFileStream
{
	private static RefusalForTests? _refusalForTests;

	/// <summary>
	/// Until <see cref="StopRefusingChangesForTests"/>, every change of the file now at <paramref name="path"/> fails with EEXIST. With
	/// <paramref name="replacedFileAcceptsChanges"/>, the file takes changes again once a repair replaced it; otherwise it stays refused.
	/// </summary>
	internal static void RefuseChangesForTests(string path, bool failRepairs, bool failNextReopen, bool replacedFileAcceptsChanges)
	{
		var refusal = _refusalForTests ??= new RefusalForTests();
		refusal.RefusedFiles.Add(GetFileNumber(path));
		refusal.FailRepairs = failRepairs;
		refusal.FailNextReopen = failNextReopen;
		refusal.ReplacedFileAcceptsChanges = replacedFileAcceptsChanges;
	}

	internal static void StopRefusingChangesForTests() => _refusalForTests = null;

	internal static ulong GetFileNumber(string path)
		=> NSFileManager.DefaultManager.GetAttributes(path, out var error)?.SystemFileNumber
			?? throw new IOException($"Can't read the file number of '{path}': {error}");

	partial void OnOpenedForTests(FileStream stream)
	{
		if (_refusalForTests is { } refusal)
		{
			refusal.OpenedFiles.AddOrUpdate(stream, new StrongBox<ulong>(GetFileNumber(_path)));
		}
	}

	partial void ThrowIfRefusedForTests()
	{
		if (_refusalForTests is { } refusal
			&& refusal.OpenedFiles.TryGetValue(_inner, out var fileNumber)
			&& refusal.RefusedFiles.Contains(fileNumber.Value))
		{
			// Creating the file that exists makes the system report EEXIST, and .NET turn it into its exception, as for the refused write.
			new FileStream(_path, FileMode.CreateNew, FileAccess.Write).Dispose();
		}
	}

	partial void ThrowIfRepairFailsForTests()
	{
		if (_refusalForTests is { FailRepairs: true })
		{
			throw new IOException("The repair failed, as the test asked.");
		}
	}

	partial void ThrowIfReopenFailsForTests()
	{
		if (_refusalForTests is { FailNextReopen: true } refusal)
		{
			refusal.FailNextReopen = false;
			throw new IOException("The reopen failed, as the test asked.");
		}
	}

	partial void OnReplacedForTests(FileIdentity file)
	{
		if (_refusalForTests is { ReplacedFileAcceptsChanges: true } refusal)
		{
			refusal.RefusedFiles.Remove(file.Inode);
		}
	}

	private sealed class RefusalForTests
	{
		public HashSet<ulong> RefusedFiles { get; } = new();

		public ConditionalWeakTable<FileStream, StrongBox<ulong>> OpenedFiles { get; } = new();

		public bool FailRepairs { get; set; }

		public bool FailNextReopen { get; set; }

		public bool ReplacedFileAcceptsChanges { get; set; }
	}
}
