using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.Extensions.Logging;

namespace Uno.UI.DevServer.Cli.Helpers;

/// <summary>Reads an assembly's metadata without loading it.</summary>
internal static class AssemblyMetadata
{
	/// <summary>
	/// Whether the assembly at <paramref name="path"/> defines <paramref name="ns"/>.<paramref name="name"/>; false,
	/// logged at Debug, when it can't be read.
	/// </summary>
	public static bool DefinesType(string path, string ns, string name, ILogger? logger = null)
	{
		try
		{
			using var stream = File.OpenRead(path);
			using var pe = new PEReader(stream);
			var metadata = pe.GetMetadataReader();
			foreach (var type in metadata.TypeDefinitions.Select(metadata.GetTypeDefinition))
			{
				if (metadata.StringComparer.Equals(type.Name, name) && metadata.StringComparer.Equals(type.Namespace, ns))
				{
					return true;
				}
			}

			return false;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidOperationException)
		{
			logger?.LogDebug(ex, "Couldn't read {Path} to look for {Namespace}.{Type}; treating it as not defined.", path, ns, name);
			return false;
		}
	}
}
