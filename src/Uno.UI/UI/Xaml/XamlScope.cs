using System.Collections.Immutable;
using Uno.UI.DataBinding;

namespace Microsoft.UI.Xaml
{
	/// <summary>
	/// This is a helper to support resolution of StaticResource/ThemeResource references using the 'Xaml-tree scope' similar to UWP, as
	/// opposed to the visual tree. In particular it allows correct resolution during template resolution, where the visual tree may be
	/// arbitrarily distant from the xaml tree.
	/// </summary>
	/// <param name="IsFrameworkImplicitStyle">True while one of Uno.UI's implicit styles (or a template it holds) is built.</param>
	internal readonly record struct XamlScope(ImmutableStack<ManagedWeakReference> Sources, bool IsFrameworkImplicitStyle = false)
	{
		public XamlScope Push(ManagedWeakReference source)
			=> this with { Sources = Sources.Push(source) };

		public XamlScope Pop()
			=> this with { Sources = Sources.Pop() };

		public static XamlScope Create()
			=> new(ImmutableStack.Create<ManagedWeakReference>());
	}
}
