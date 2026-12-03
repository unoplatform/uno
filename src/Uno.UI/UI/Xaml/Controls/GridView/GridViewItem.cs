using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Microsoft.UI.Xaml.Controls
{
	public partial class GridViewItem : ListViewBaseItem
	{
		public GridViewItem()
		{
			Initialize();

			DefaultStyleKey = typeof(GridViewItem);
		}

		partial void Initialize();

		// Uno: a plain property instead of WinUI's read-only DP, which PrepareState sets once.
		public GridViewItemTemplateSettings TemplateSettings { get; } = new();

		protected override Automation.Peers.AutomationPeer OnCreateAutomationPeer()
			=> new Automation.Peers.GridViewItemAutomationPeer(this);
	}
}
