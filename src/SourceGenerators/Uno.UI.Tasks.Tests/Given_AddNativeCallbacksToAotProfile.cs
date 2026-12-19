using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using AwesomeAssertions;
using Microsoft.Build.Utilities;
using Uno.Sdk.Tasks;

namespace Uno.UI.Tasks.Tests;

/// <summary>
/// An AOT profile without an [UnmanagedCallersOnly] method crashes the WebAssembly app on the first native call to it,
/// so the Uno.Sdk adds those methods.
/// </summary>
[TestClass]
public unsafe class Given_AddNativeCallbacksToAotProfile
{
	private const string CallbacksType = "Uno.UI.Tasks.Tests.Given_AddNativeCallbacksToAotProfile/Callbacks";
	private static readonly string _assemblyPath = typeof(Given_AddNativeCallbacksToAotProfile).Assembly.Location;
	private static readonly string _assemblyName = typeof(Given_AddNativeCallbacksToAotProfile).Assembly.GetName().Name!;

	private string _directory = null!;

	[TestInitialize]
	public void Initialize() => _directory = Directory.CreateTempSubdirectory("uno-aot-profile-").FullName;

	[TestCleanup]
	public void Cleanup() => DotnetMSBuild.TryDeleteDirectory(_directory);

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27626")]
	public void When_Callbacks_Are_Missing_Then_They_Are_Added_With_Mono_Signatures()
	{
		var profile = CreateProfile(_assemblyName, (CallbacksType, "Register", 0, "void()"));

		var methods = ReadMethods(Run(profile));

		methods.Should().BeEquivalentTo(
		[
			(_assemblyName, CallbacksType, "Register", 0, "void()"),
			(_assemblyName, CallbacksType, "Release", 1, "void(void*)"),
			(_assemblyName, CallbacksType, "Primitives", 12, "int(sbyte,byte,int16,uint16,int,uint,long,ulong,single,double,intptr,uintptr)"),
			(_assemblyName, CallbacksType, "Types", 4, $"{CallbacksType}/Value*({CallbacksType}/Value,System.DayOfWeek,char**,*())"),
		]);
	}

	[TestMethod]
	public void When_A_Callback_Is_Already_In_The_Profile_Then_It_Is_Not_Duplicated()
	{
		var profile = CreateProfile(_assemblyName, (CallbacksType, "Release", 1, "void(void*)"));

		ReadMethods(Run(profile)).Should().ContainSingle(method => method.Name == "Release");
	}

	[TestMethod]
	public void When_Nothing_Is_Missing_Then_The_Profile_Is_Used_As_Is()
	{
		var complete = Run(CreateProfile(_assemblyName, (CallbacksType, "Register", 0, "void()")));

		Run(complete, "again.profile").Should().Be(complete);
		File.Exists(Path.Join(_directory, "again.profile")).Should().BeFalse();
	}

	[TestMethod]
	public void When_The_Assembly_Is_Not_In_The_Profile_Then_It_Is_Skipped()
	{
		var profile = CreateProfile("Another.Assembly", ("Another.Type", "Method", 0, "void()"));

		Run(profile).Should().Be(profile);
	}

	[TestMethod]
	[DataRow("")]
	[DataRow("not a profile")]
	[DataRow("AOTPROFILE\0\0\u0001\0\u0001")]
	public void When_The_Profile_Cannot_Be_Read_Then_It_Is_Used_As_Is(string content)
	{
		var profile = Path.Join(_directory, "aot.profile");
		File.WriteAllBytes(profile, Encoding.Latin1.GetBytes(content));

		Run(profile).Should().Be(profile);
	}

	private string Run(string profile, string output = "output.profile")
	{
		var task = new AddNativeCallbacksToAotProfile_v0
		{
			BuildEngine = new RecordingBuildEngine(),
			ProfilePath = profile,
			Assemblies = [new TaskItem(_assemblyPath)],
			OutputPath = Path.Join(_directory, output),
		};

		task.Execute().Should().BeTrue();
		return task.ResultPath;
	}

	// The format is described in https://github.com/dotnet/runtime/blob/release/11.0/src/mono/mono/profiler/aot.h
	private string CreateProfile(string assembly, (string Type, string Name, int ParameterCount, string Signature) method)
	{
		var path = Path.Join(_directory, "aot.profile");
		using var writer = new BinaryWriter(File.Create(path));
		writer.Write("AOTPROFILE"u8);
		writer.Write(0x00010000);

		Header(1, 0);
		String(assembly);
		String(Guid.Empty.ToString());

		Header(2, 1);
		writer.Write((byte)0x12);
		writer.Write(0);
		writer.Write(-1);
		String(method.Type);

		// A generic instance, which has to be read past.
		Header(3, 2);
		writer.Write(1);
		writer.Write(1);

		Header(4, 3);
		writer.Write(1);
		writer.Write(-1);
		writer.Write(method.ParameterCount);
		String(method.Name);
		String(method.Signature);

		Header(0, 0);
		return path;

		void Header(byte type, int id)
		{
			writer.Write(type);
			writer.Write(id);
		}

		void String(string value)
		{
			var bytes = Encoding.UTF8.GetBytes(value);
			writer.Write(bytes.Length);
			writer.Write(bytes);
		}
	}

	private static List<(string Assembly, string Type, string Name, int ParameterCount, string Signature)> ReadMethods(string path)
	{
		using var reader = new BinaryReader(File.OpenRead(path));
		reader.ReadBytes(14);

		var images = new Dictionary<int, string>();
		var types = new Dictionary<int, (string Assembly, string Name)>();
		var methods = new List<(string, string, string, int, string)>();
		while (true)
		{
			var (record, id) = (reader.ReadByte(), reader.ReadInt32());
			switch (record)
			{
				case 0:
					reader.BaseStream.Position.Should().Be(reader.BaseStream.Length);
					return methods;
				case 1:
					images.Add(id, String());
					String();
					break;
				case 2:
					reader.ReadByte().Should().Be(0x12);
					var image = images[reader.ReadInt32()];
					reader.ReadInt32();
					types.Add(id, (image, String()));
					break;
				case 3:
					reader.ReadBytes(reader.ReadInt32() * 4);
					break;
				case 4:
					var type = types[reader.ReadInt32()];
					reader.ReadInt32();
					var parameterCount = reader.ReadInt32();
					methods.Add((type.Assembly, type.Name, String(), parameterCount, String()));
					break;
				default:
					throw new InvalidDataException($"Unknown record {record}");
			}
		}

		string String() => Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32()));
	}

	private static class Callbacks
	{
		internal struct Value
		{
		}

		[UnmanagedCallersOnly]
		private static void Release(void* context) { }

		[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
		private static int Primitives(sbyte a, byte b, short c, ushort d, int e, uint f, long g, ulong h, float i, double j, nint k, nuint l) => 0;

		[UnmanagedCallersOnly]
		private static Value* Types(Value a, DayOfWeek b, char** c, delegate* unmanaged<void> d) => null;

		private static void NotACallback() { }
	}
}
