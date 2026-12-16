#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using Uno.Dawn;

namespace Uno.UI.Composition.WebGpu;

/// <summary>
/// Answers Dawn's requests for compiled shaders, from the file that ships with the app (<see cref="FileName"/>) or from
/// what this process has already compiled: pipelines that share a shader would otherwise each compile it.
/// </summary>
/// <remarks>
/// The file only ever saves time. Dawn identifies a shader by its source, the options it is compiled with and its own
/// version, so one that isn't in the file, or a missing file, is compiled as if there were none.
/// The driver's pipelines are left to the driver's own cache.
/// </remarks>
internal static unsafe class WebGpuShaderCache
{
	// The file: this, the entry count, the entries (a 16-byte key, then the offset and length of the shader), the shaders.
	private static ReadOnlySpan<byte> Magic => "UNOWGSC1"u8;
	private const int KeySize = 16;
	private const int EntrySize = KeySize + (2 * sizeof(int));

	private static readonly object _gate = new();
	private static readonly ConcurrentDictionary<UInt128, ReadOnlyMemory<byte>> _compiled = new();
	private static Dictionary<UInt128, ReadOnlyMemory<byte>>? _shipped;
	private static int _hits, _misses;

	/// <summary>The shaders of the WebGPU backend Dawn uses on this platform, in the app's folder.</summary>
	public static string FileName => OperatingSystem.IsWindows() ? "uno-webgpu-shaders.d3d12.bin" : "uno-webgpu-shaders.vulkan.bin";

	/// <summary>Opens a file of the app, or returns null when it has no such file. Replaced where the app's folder isn't a directory.</summary>
	public static Func<string, Stream?> OpenAppFile { get; set; } = static name =>
	{
		var path = Path.Combine(AppContext.BaseDirectory, name);
		return File.Exists(path) ? File.OpenRead(path) : null;
	};

	/// <summary>Keeps every shader compiled from now on, for <see cref="Save"/>.</summary>
	public static bool IsRecording { get; set; }

	public static int Hits => _hits;

	public static int Misses => _misses;

	public static int DescriptorSize => DawnLibrary.DeviceCacheSize;

	/// <summary>Writes the descriptor that makes a Dawn device use this cache, in front of <paramref name="next"/>.</summary>
	public static void WriteDescriptor(nint destination, nint next)
		=> DawnLibrary.WriteDeviceCache(
			destination,
			next,
			(nint)(delegate* unmanaged[Cdecl]<nint, nuint, nint, nuint, nint, nuint>)&Load,
			(nint)(delegate* unmanaged[Cdecl]<nint, nuint, nint, nuint, nint, void>)&Store,
			0);

	/// <summary>Frees the shaders compiled here, once the pipelines that share them exist.</summary>
	public static void Trim()
	{
		if (!IsRecording)
		{
			_compiled.Clear();
		}
	}

	/// <summary>Writes the recorded shaders to <paramref name="path"/>, each distinct one once.</summary>
	public static int Save(string path)
	{
		using var writer = new BinaryWriter(File.Create(path));
		writer.Write(Magic);
		writer.Write(_compiled.Count);

		var keys = new List<UInt128>(_compiled.Keys);
		keys.Sort();   // the same shaders always make the same file
		var offsets = new Dictionary<string, int>();
		var shaders = new List<ReadOnlyMemory<byte>>();
		var offset = Magic.Length + sizeof(int) + (keys.Count * EntrySize);
		Span<byte> keyBytes = stackalloc byte[KeySize];
		foreach (var key in keys)
		{
			var shader = _compiled[key];
			var content = Convert.ToHexString(SHA256.HashData(shader.Span));
			if (!offsets.TryGetValue(content, out var at))
			{
				offsets.Add(content, at = offset);
				shaders.Add(shader);
				offset += shader.Length;
			}

			MemoryMarshal.Write(keyBytes, key);
			writer.Write(keyBytes);
			writer.Write(at);
			writer.Write(shader.Length);
		}

		foreach (var shader in shaders)
		{
			writer.Write(shader.Span);
		}

		return shaders.Count;
	}

	// The key names the kind of result it is for; every shader compilation's ends this way.
	private static bool IsShader(ReadOnlySpan<byte> key) => key.IndexOf("CompilationRequest"u8) >= 0;

	private static UInt128 Hash(ReadOnlySpan<byte> key)
	{
		Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
		SHA256.HashData(key, hash);
		return MemoryMarshal.Read<UInt128>(hash);
	}

	private static bool TryFind(ReadOnlySpan<byte> key, out ReadOnlyMemory<byte> shader)
	{
		var hash = Hash(key);
		return _compiled.TryGetValue(hash, out shader) || Shipped().TryGetValue(hash, out shader);
	}

	private static Dictionary<UInt128, ReadOnlyMemory<byte>> Shipped()
	{
		lock (_gate)
		{
			if (_shipped is null)
			{
				_shipped = new();   // kept if reading fails: it isn't retried
				if (!IsRecording)
				{
					Read(_shipped);
				}
			}

			return _shipped;
		}
	}

	private static void Read(Dictionary<UInt128, ReadOnlyMemory<byte>> entries)
	{
		using var stream = OpenAppFile(FileName);
		if (stream is null)
		{
			return;
		}

		using var memory = new MemoryStream();
		stream.CopyTo(memory);
		var file = memory.ToArray();
		if (!file.AsSpan().StartsWith(Magic))
		{
			return;
		}

		var count = BitConverter.ToInt32(file, Magic.Length);
		for (var i = 0; i < count; i++)
		{
			var at = Magic.Length + sizeof(int) + (i * EntrySize);
			entries[MemoryMarshal.Read<UInt128>(file.AsSpan(at, KeySize))] =
				file.AsMemory(BitConverter.ToInt32(file, at + KeySize), BitConverter.ToInt32(file, at + KeySize + sizeof(int)));
		}
	}

	// Dawn asks for the size first, with no destination. It calls from its worker threads, and an exception must not reach it.
	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	[SuppressMessage("Design", "CA1031", Justification = "An exception cannot cross into native code, and Dawn can always compile the shader.")]
	private static nuint Load(nint key, nuint keySize, nint value, nuint valueSize, nint userdata)
	{
		try
		{
			var keyBytes = new ReadOnlySpan<byte>((void*)key, (int)keySize);
			if (!IsShader(keyBytes))
			{
				return 0;
			}

			if (!TryFind(keyBytes, out var shader))
			{
				Interlocked.Increment(ref _misses);
				return 0;
			}

			if (value != 0 && valueSize >= (nuint)shader.Length)
			{
				shader.Span.CopyTo(new Span<byte>((void*)value, shader.Length));
				Interlocked.Increment(ref _hits);
			}

			return (nuint)shader.Length;
		}
		catch (Exception)
		{
			return 0;
		}
	}

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	[SuppressMessage("Design", "CA1031", Justification = "An exception cannot cross into native code, and the shader is only not reused.")]
	private static void Store(nint key, nuint keySize, nint value, nuint valueSize, nint userdata)
	{
		try
		{
			var keyBytes = new ReadOnlySpan<byte>((void*)key, (int)keySize);
			if (IsShader(keyBytes))
			{
				_compiled[Hash(keyBytes)] = new ReadOnlySpan<byte>((void*)value, (int)valueSize).ToArray();
			}
		}
		catch (Exception)
		{
		}
	}
}
