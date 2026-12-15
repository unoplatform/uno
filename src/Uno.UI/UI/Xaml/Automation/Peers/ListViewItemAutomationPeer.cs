using Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Xaml.Automation.Peers
{
	public partial class ListViewItemAutomationPeer : ListViewBaseItemAutomationPeer
	{
		public ListViewItemAutomationPeer(ListViewItem owner) : base(owner)
		{
		}

		protected override string GetClassNameCore()
		{
			return "ListViewItem";
		}

		protected override void SetFocusCore()
		{
			if ((Owner as ListViewBaseItem)?.GetParentListView() is ListView parentListView && !parentListView.ItemAllowFocusFromUIA())
			{
				// does not allow setting focus by UIA, just return S_OK
				return;
			}

			base.SetFocusCore();
		}
	}
}
