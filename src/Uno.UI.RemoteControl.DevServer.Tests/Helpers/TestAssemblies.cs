using System.Reflection;
using System.Reflection.Emit;

namespace Uno.UI.RemoteControl.DevServer.Tests.Helpers;

internal static class TestAssemblies
{
	/// <summary>Writes an assembly that defines one empty public class.</summary>
	public static void Emit(string path, string ns, string typeName)
	{
		var builder = new PersistedAssemblyBuilder(new AssemblyName(Path.GetFileNameWithoutExtension(path)), typeof(object).Assembly);
		builder.DefineDynamicModule("main").DefineType($"{ns}.{typeName}", TypeAttributes.Public | TypeAttributes.Class).CreateType();
		builder.Save(path);
	}
}
