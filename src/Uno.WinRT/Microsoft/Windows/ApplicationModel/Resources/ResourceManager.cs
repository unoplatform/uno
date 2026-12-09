#nullable enable

namespace Microsoft.Windows.ApplicationModel.Resources;

public partial class ResourceManager
{
	/// <summary>
	/// Initializes a new instance of the ResourceManager class for the currently running app.
	/// </summary>
	public ResourceManager()
	{
	}

	/// <summary>
	/// Creates a ResourceContext with the default settings.
	/// </summary>
	/// <returns>A ResourceContext.</returns>
	public ResourceContext CreateResourceContext() => new();
}
