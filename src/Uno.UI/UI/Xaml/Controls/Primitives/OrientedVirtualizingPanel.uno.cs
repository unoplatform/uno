using Uno.Foundation.Logging;

namespace Microsoft.UI.Xaml.Controls.Primitives;

partial class OrientedVirtualizingPanel
{
	private bool _isUnsupportedLogged;

	// Panel.PhysicalOrientation stands in for IOrientedPanel::get_PhysicalOrientation.
	// It's read on every measure of the items presenter, so log here that items won't be laid out.
	internal override Orientation? PhysicalOrientation
	{
		get
		{
			if (!_isUnsupportedLogged)
			{
				_isUnsupportedLogged = true;

				if (this.Log().IsEnabled(LogLevel.Error))
				{
					this.Log().Error(
						$"{GetType().Name} is not supported in Uno Platform yet. " +
						"Use a non-virtualized panel (e.g. ItemsStackPanel) instead.");
				}
			}

			return GetPhysicalOrientation();
		}
	}
}
