using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace Uno.Sdk.Tasks;

/// <summary>
/// Adds the [UnmanagedCallersOnly] methods an AOT profile lacks to a copy of it.
///
/// Mono never initializes the AOT-compiled wrapper of such a method when the method itself isn't in the profile, so
/// the first native call through it traps with "null function" (https://github.com/dotnet/runtime/issues/139435).
/// </summary>
public sealed class AddNativeCallbacksToAotProfile_v0 : Task
{
	/// <summary>The app's AOT profile. It is only read.</summary>
	[Required]
	public string ProfilePath { get; set; } = string.Empty;

	/// <summary>The assemblies to AOT compile.</summary>
	[Required]
	public ITaskItem[] Assemblies { get; set; } = Array.Empty<ITaskItem>();

	[Required]
	public string OutputPath { get; set; } = string.Empty;

	/// <summary>The profile to compile with: <see cref="OutputPath"/>, or <see cref="ProfilePath"/> when nothing was missing.</summary>
	[Output]
	public string ResultPath { get; private set; } = string.Empty;

	public override bool Execute()
	{
		ResultPath = ProfilePath;

		var original = File.ReadAllBytes(ProfilePath);
		if (AotProfile.TryRead(original) is not { } profile)
		{
			Log.LogMessage(MessageImportance.High, $"The format of the AOT profile '{ProfilePath}' isn't known, so it is used as is.");
			return true;
		}

		var added = 0;
		foreach (var path in Assemblies.Select(a => a.GetMetadata("FullPath")).Where(File.Exists))
		{
			try
			{
				added += AddCallbacks(path, profile);
			}
			catch (BadImageFormatException)
			{
				// Not a managed assembly.
			}
		}

		if (added > 0)
		{
			var content = profile.ToArray();
			if (!File.Exists(OutputPath) || !File.ReadAllBytes(OutputPath).SequenceEqual(content))
			{
				Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(OutputPath))!);
				File.WriteAllBytes(OutputPath, content);
			}

			ResultPath = Path.GetFullPath(OutputPath);
			Log.LogMessage(MessageImportance.Normal, $"Added {added} native callbacks missing from the AOT profile '{ProfilePath}'.");
		}

		return true;
	}

	private int AddCallbacks(string path, AotProfile profile)
	{
		using var stream = File.OpenRead(path);
		using var pe = new PEReader(stream);
		if (!pe.HasMetadata)
		{
			return 0;
		}

		var reader = pe.GetMetadataReader();

		// Without any method in the profile, the assembly is interpreted and so has no AOT-compiled wrapper.
		if (!reader.IsAssembly || profile.FindImage(reader.GetString(reader.GetAssemblyDefinition().Name)) is not { } image)
		{
			return 0;
		}

		var added = 0;
		foreach (var attributeHandle in reader.CustomAttributes)
		{
			var attribute = reader.GetCustomAttribute(attributeHandle);
			if (attribute.Parent.Kind != HandleKind.MethodDefinition || !IsUnmanagedCallersOnly(reader, attribute))
			{
				continue;
			}

			var method = reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Parent);
			var name = reader.GetString(method.Name);
			var typeName = MonoTypeNames.GetFullName(reader, method.GetDeclaringType());
			var signature = method.DecodeSignature(MonoTypeNames.Instance, null);

			// The profile always has a namespace separator, even in the global namespace.
			if (profile.AddMethod(
				image,
				typeName.Contains('.') ? typeName : "." + typeName,
				name,
				signature.ParameterTypes.Length,
				$"{signature.ReturnType}({string.Join(",", signature.ParameterTypes)})"))
			{
				Log.LogMessage(MessageImportance.Low, $"Adding {typeName}.{name} to the AOT profile.");
				added++;
			}
		}

		return added;
	}

	private static bool IsUnmanagedCallersOnly(MetadataReader reader, CustomAttribute attribute)
	{
		StringHandle name, ns;
		switch (attribute.Constructor.Kind)
		{
			case HandleKind.MemberReference
				when reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent is { Kind: HandleKind.TypeReference } parent:
				var reference = reader.GetTypeReference((TypeReferenceHandle)parent);
				(name, ns) = (reference.Name, reference.Namespace);
				break;

			// In the assembly that defines the attribute
			case HandleKind.MethodDefinition:
				var definition = reader.GetTypeDefinition(reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType());
				(name, ns) = (definition.Name, definition.Namespace);
				break;

			default:
				return false;
		}

		return reader.StringComparer.Equals(name, "UnmanagedCallersOnlyAttribute")
			&& reader.StringComparer.Equals(ns, "System.Runtime.InteropServices");
	}

	/// <summary>
	/// A Mono AOT profile, see https://github.com/dotnet/runtime/blob/release/11.0/src/mono/mono/profiler/aot.h.
	/// </summary>
	private sealed class AotProfile
	{
		private const string Magic = "AOTPROFILE";
		private const int Version = 0x00010000;
		private const byte EndRecord = 0, ImageRecord = 1, TypeRecord = 2, GenericInstanceRecord = 3, MethodRecord = 4;
		private const byte MonoTypeClass = 0x12;
		private const int NoGenericInstance = -1;

		private readonly Dictionary<string, int> _images = new(StringComparer.Ordinal);
		private readonly Dictionary<(int Image, string Name), int> _types = new();
		private readonly HashSet<(int Type, string Name, string Signature)> _methods = new();
		private readonly MemoryStream _stream = new();
		private readonly BinaryWriter _writer;
		private int _nextId;

		private AotProfile() => _writer = new BinaryWriter(_stream);

		/// <summary>Null when the content isn't a profile this can extend.</summary>
		public static AotProfile? TryRead(byte[] content)
		{
			try
			{
				using var reader = new BinaryReader(new MemoryStream(content));
				if (Encoding.ASCII.GetString(reader.ReadBytes(Magic.Length)) != Magic || reader.ReadInt32() != Version)
				{
					return null;
				}

				var profile = new AotProfile();
				while (true)
				{
					var start = (int)reader.BaseStream.Position;
					var type = reader.ReadByte();
					var id = reader.ReadInt32();
					if (type == EndRecord)
					{
						// The new records go in front of the end record.
						profile._writer.Write(content, 0, start);
						return profile;
					}

					if (!profile.ReadRecord(reader, type, id))
					{
						return null;
					}

					profile._nextId = Math.Max(profile._nextId, id + 1);
				}
			}
			catch (Exception e) when (e is EndOfStreamException or ArgumentException)
			{
				return null;
			}
		}

		public int? FindImage(string name) => _images.TryGetValue(name, out var id) ? id : null;

		/// <summary>False when the profile already has the method.</summary>
		public bool AddMethod(int image, string typeName, string name, int parameterCount, string signature)
		{
			if (!_types.TryGetValue((image, typeName), out var type))
			{
				type = WriteRecordHeader(TypeRecord);
				_writer.Write(MonoTypeClass);
				_writer.Write(image);
				_writer.Write(NoGenericInstance);
				WriteString(typeName);
				_types.Add((image, typeName), type);
			}

			if (!_methods.Add((type, name, signature)))
			{
				return false;
			}

			WriteRecordHeader(MethodRecord);
			_writer.Write(type);
			_writer.Write(NoGenericInstance);
			_writer.Write(parameterCount);
			WriteString(name);
			WriteString(signature);
			return true;
		}

		public byte[] ToArray()
		{
			_writer.Write(EndRecord);
			_writer.Write(0);
			_writer.Flush();
			return _stream.ToArray();
		}

		private bool ReadRecord(BinaryReader reader, byte recordType, int id)
		{
			switch (recordType)
			{
				case ImageRecord:
					_images[ReadString(reader)] = id;
					ReadString(reader); // MVID
					return true;

				case TypeRecord when reader.ReadByte() == MonoTypeClass:
					var image = reader.ReadInt32();
					var typeInstance = reader.ReadInt32();
					var typeName = ReadString(reader);
					if (typeInstance == NoGenericInstance)
					{
						_types[(image, typeName)] = id;
					}

					return true;

				case GenericInstanceRecord:
					for (var count = reader.ReadInt32(); count > 0; count--)
					{
						reader.ReadInt32();
					}

					return true;

				case MethodRecord:
					var type = reader.ReadInt32();
					reader.ReadInt32(); // Generic instance
					reader.ReadInt32(); // Parameter count
					_methods.Add((type, ReadString(reader), ReadString(reader)));
					return true;

				default:
					return false;
			}
		}

		private int WriteRecordHeader(byte recordType)
		{
			_writer.Write(recordType);
			_writer.Write(_nextId);
			return _nextId++;
		}

		private static string ReadString(BinaryReader reader)
		{
			var length = reader.ReadInt32();
			var bytes = reader.ReadBytes(length);
			return bytes.Length == length ? Encoding.UTF8.GetString(bytes) : throw new EndOfStreamException();
		}

		private void WriteString(string value)
		{
			var bytes = Encoding.UTF8.GetBytes(value);
			_writer.Write(bytes.Length);
			_writer.Write(bytes);
		}
	}

	/// <summary>
	/// Spells types like Mono's mono_type_get_desc, as the AOT compiler looks methods up by the text of their signature.
	/// </summary>
	private sealed class MonoTypeNames : ISignatureTypeProvider<string, object?>
	{
		public static MonoTypeNames Instance { get; } = new();

		public static string GetFullName(MetadataReader reader, TypeDefinitionHandle handle)
		{
			var type = reader.GetTypeDefinition(handle);
			var declaringType = type.GetDeclaringType();
			return Combine(reader, type.Namespace, type.Name, declaringType.IsNil ? null : GetFullName(reader, declaringType));
		}

		public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
			=> GetFullName(reader, handle);

		public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
		{
			var type = reader.GetTypeReference(handle);
			return Combine(
				reader,
				type.Namespace,
				type.Name,
				type.ResolutionScope.Kind == HandleKind.TypeReference
					? GetTypeFromReference(reader, (TypeReferenceHandle)type.ResolutionScope, rawTypeKind)
					: null);
		}

		public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
			=> reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

		public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode switch
		{
			PrimitiveTypeCode.Void => "void",
			PrimitiveTypeCode.Boolean => "bool",
			PrimitiveTypeCode.Char => "char",
			PrimitiveTypeCode.SByte => "sbyte",
			PrimitiveTypeCode.Byte => "byte",
			PrimitiveTypeCode.Int16 => "int16",
			PrimitiveTypeCode.UInt16 => "uint16",
			PrimitiveTypeCode.Int32 => "int",
			PrimitiveTypeCode.UInt32 => "uint",
			PrimitiveTypeCode.Int64 => "long",
			PrimitiveTypeCode.UInt64 => "ulong",
			PrimitiveTypeCode.Single => "single",
			PrimitiveTypeCode.Double => "double",
			PrimitiveTypeCode.IntPtr => "intptr",
			PrimitiveTypeCode.UIntPtr => "uintptr",
			PrimitiveTypeCode.String => "string",
			PrimitiveTypeCode.Object => "object",
			_ => "typedbyref",
		};

		public string GetPointerType(string elementType) => elementType + "*";
		public string GetByReferenceType(string elementType) => elementType + "&";
		public string GetSZArrayType(string elementType) => elementType + "[]";
		public string GetArrayType(string elementType, ArrayShape shape) => $"{elementType}[{new string(',', shape.Rank - 1)}]";
		public string GetFunctionPointerType(MethodSignature<string> signature) => "*()";
		public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => $"{genericType}<{string.Join(", ", typeArguments)}>";
		public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index;
		public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index;
		public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
		public string GetPinnedType(string elementType) => elementType;

		private static string Combine(MetadataReader reader, StringHandle ns, StringHandle name, string? declaringType)
			=> declaringType is not null ? $"{declaringType}/{reader.GetString(name)}"
				: ns.IsNil ? reader.GetString(name)
				: $"{reader.GetString(ns)}.{reader.GetString(name)}";
	}
}
