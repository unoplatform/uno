#nullable enable

using System.Linq;
using System.Numerics;
using Microsoft.UI.Composition;

namespace Microsoft.UI.Xaml.Hosting;

/// <summary>
/// Enables access to composition visual objects that back XAML elements in the XAML composition tree.
/// </summary>
public partial class ElementCompositionPreview
{
	internal ElementCompositionPreview()
	{
	}

#if __SKIA__
	internal static void SetElementVisualCompositor(UIElement element, Compositor compositor)
		=> element.SetElementVisualCompositor(compositor);
#endif

#if __SKIA__
	private const string ChildVisualName = "childVisual";
#else
	static readonly Compositor _compositor = new Compositor();
#endif

	/// <summary>
	/// Retrieves the Microsoft.UI.Composition.Visual object that backs a XAML element in the XAML composition tree.
	/// </summary>
	/// <param name="element">The element for which to retrieve the Visual.</param>
	/// <returns>The Microsoft.UI.Composition.Visual object that backs the XAML element.</returns>
	public static Visual GetElementVisual(UIElement element)
	{
#if __SKIA__
		return element.Visual;
#else
		return new Composition.Visual(_compositor)
		{
			NativeOwner = element,
			// TODO: Switch to CompositionTargetGetter and assign a lambda instead.
			// This will make the Visual usable even if GetElementVisual is called when
			// the element is not loaded (note that XamlRoot is null when element isn't yet loaded)
			CompositionTarget = element.XamlRoot?.VisualTree?.ContentRoot.CompositionTarget,
		};
#endif
	}

	/// <summary>
	/// Sets a custom Microsoft.UI.Composition.Visual as the last child of the element's visual tree.
	/// </summary>
	/// <param name="element">The element to add the child Visual to.</param>
	/// <param name="visual">The Visual to add to the element's visual tree, or <c>null</c> to remove the previously set child visual.</param>
	public static void SetElementChildVisual(UIElement element, Visual? visual)
	{
#if __SKIA__
		if (element.Visual.Children.FirstOrDefault(v => v.Comment == ChildVisualName) is Composition.ContainerVisual cv)
		{
			if (visual is not null && visual.Parent == cv)
			{
				return;
			}

			// Releases the replaced visual, so it can be used elsewhere.
			cv.Children.RemoveAll();
			element.Visual.Children.Remove(cv);
		}

		element.HasCompositionChildVisual = visual is not null;

		if (visual is null)
		{
			return;
		}

		// Sized like the element, so a child visual's relative size and offset are relative to the element, as on WinUI.
		var container = new Composition.ContainerVisual(element.Visual.Compositor) { Comment = ChildVisualName, RelativeSizeAdjustment = Vector2.One };
		// WinUI doesn't throw for a visual that is already in a tree: it leaves it where it is.
		if (visual.Parent is null)
		{
			container.Children.InsertAtTop(visual);
		}
		element.Visual.Children.InsertAtTop(container);

		// Drawn after every child element, however it was added or its Canvas.ZIndex.
		container.IsDrawnLast = true;
#endif
	}

#if __SKIA__
	/// <summary>
	/// Retrieves the custom Microsoft.UI.Composition.Visual previously set by a call to <see cref="SetElementChildVisual"/>.
	/// </summary>
	/// <param name="element">The element to retrieve the child Visual from.</param>
	/// <returns>The Visual set by <see cref="SetElementChildVisual"/>, or <c>null</c> if none is set.</returns>
	public static Visual? GetElementChildVisual(UIElement element)
		=> element.Visual.Children.FirstOrDefault(v => v.Comment == ChildVisualName) is Composition.ContainerVisual cv
			? cv.Children.FirstOrDefault()
			: null;
#endif

#if __SKIA__
	public static void SetIsTranslationEnabled(UIElement element, bool value)
	{
		var visual = element.Visual;
		visual.IsTranslationEnabled = value;

		// Like WinUI (CUIElement::EnsureTranslationInitialized), expose "Translation" in the property set as soon as
		// translation is enabled, so reads and expressions see (0,0,0) before anything animates it.
		// An existing value is kept, and the entry stays when translation is disabled, as in WinUI.
		if (value && visual.Properties.TryGetVector3("Translation", out _) == CompositionGetValueStatus.NotFound)
		{
			visual.Properties.InsertVector3("Translation", Vector3.Zero);
		}
	}
#endif
}
