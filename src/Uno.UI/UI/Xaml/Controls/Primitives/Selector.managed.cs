#if UNO_REFERENCE_API
using DirectUI;

namespace Microsoft.UI.Xaml.Controls.Primitives
{
	partial class Selector
	{
		private protected override bool ShouldItemsControlManageChildren => CustomItemsHost is null;

		partial void RefreshPartial()
		{
			if (CustomItemsHost is { } customItemsHost)
			{
				customItemsHost.Refresh();

				InvalidateMeasure();
			}
		}
	}
}
#endif
