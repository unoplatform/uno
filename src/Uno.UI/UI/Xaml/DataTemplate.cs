#nullable enable

using System;
using System.ComponentModel;

using View = Microsoft.UI.Xaml.UIElement;

namespace Microsoft.UI.Xaml
{
	public partial class DataTemplate : FrameworkTemplate
	{
		public DataTemplate() : base(null, (global::Uno.UI.FrameworkTemplateBuilder?)null) { }

		/// <summary>
		/// Build a DataTemplate with an optional <paramref name="owner"/> to be provided during the call of <paramref name="factory"/>
		/// </summary>
		/// <param name="owner">The owner of the DataTemplate</param>
		/// <param name="factory">The factory to be called to build the template content</param>
		public DataTemplate(object? owner, global::Uno.UI.FrameworkTemplateBuilder? factory)
			: base(owner, factory)
		{
		}

		public DataTemplate(object? owner, global::Microsoft.UI.Xaml.FrameworkTemplateBuilder? factory)
			: this(owner, FrameworkTemplateBuilderCompat.Wrap(factory))
		{
		}

		public DependencyObject? LoadContent() => ((IFrameworkTemplateInternal)this).LoadContent(templatedParent: null);

		[EditorBrowsable(EditorBrowsableState.Never)]
		public DependencyObject? LoadContent(DependencyObject templatedParent) => ((IFrameworkTemplateInternal)this).LoadContent(templatedParent);

		internal View? LoadContentCached(DependencyObject? templatedParent = null) => base.LoadContentCachedCore(templatedParent);
	}
}

