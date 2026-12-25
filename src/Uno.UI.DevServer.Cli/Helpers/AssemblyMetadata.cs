using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Uno.UI.DevServer.Cli.Helpers;

/// <summary>Reads an assembly's metadata without loading it.</summary>
internal static class AssemblyMetadata
{
	/// <summary>Whether the assembly at <paramref name="path"/> defines <paramref name="ns"/>.<paramref name="name"/>.</summary>
	public static bool DefinesType(string path, string ns, string name)
	{
		try
		{
			using var stream = File.OpenRead(path);
			using var pe = new PEReader(stream);
			var metadata = pe.GetMetadataReader();
			foreach (var handle in metadata.TypeDefinitions)
			{
				var type = metadata.GetTypeDefinition(handle);
				if (metadata.StringComparer.Equals(type.Name, name) && metadata.StringComparer.Equals(type.Namespace, ns))
				{
					return true;
				}
			}

			return false;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidOperationException)
		{
			return false;
		}
	}
}
