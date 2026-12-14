using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Microsoft.UI.Windowing.Native;

internal interface INativeOverlappedPresenter
{
	void SetIsResizable(bool isResizable);

	void SetIsModal(bool isModal);

	void SetIsMinimizable(bool isMinimizable);

	void SetIsMaximizable(bool isMaximizable);

	void SetIsAlwaysOnTop(bool isAlwaysOnTop);

	OverlappedPresenterState State { get; }

	/// <summary>
	/// Whether the window reports each change of <see cref="State"/> itself (raising AppWindow.Changed), so the
	/// presenter must not raise it again after a Maximize, Minimize or Restore.
	/// </summary>
	bool ReportsStateChanges => false;

	void Maximize();

	void Minimize(bool activateWindow);

	void SetBorderAndTitleBar(bool hasBorder, bool hasTitleBar);

	void Restore(bool activateWindow);

	void SetSizeConstraints(int? minWidth, int? minHeight, int? maxWidth, int? maxHeight);
}
