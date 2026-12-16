#nullable enable

using System.Collections.Generic;
using Windows.Foundation.Collections;
using WasdkResourceContext = global::Microsoft.Windows.ApplicationModel.Resources.ResourceContext;
using WasdkResourceManager = global::Microsoft.Windows.ApplicationModel.Resources.ResourceManager;

namespace Windows.ApplicationModel.Resources.Core;

public partial class ResourceContext
{
	private readonly WasdkResourceContext _context;

	public ResourceContext() : this(new WasdkResourceManager().CreateResourceContext())
	{
	}

	private ResourceContext(WasdkResourceContext context) => _context = context;

	public IReadOnlyList<string> Languages
	{
		get => _context.GetLanguages();
		set => _context.SetLanguages(value);
	}

	public IObservableMap<string, string> QualifierValues => _context.ObservableQualifierValues;

	// TODO Uno: the context is neither view- nor UIContext-specific; each call returns a new snapshot.
	public static ResourceContext GetForCurrentView() => new();

	public static ResourceContext GetForViewIndependentUse() => new();

	public static ResourceContext GetForUIContext(global::Windows.UI.UIContext context) => new();
}
