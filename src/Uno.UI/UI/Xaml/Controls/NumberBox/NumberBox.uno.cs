using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Uno.Disposables;

namespace Microsoft.UI.Xaml.Controls;

partial class NumberBox
{
	private const int LocaleNameMaxLength = 85;

	private readonly SerialDisposable _eventSubscriptions = new();

	private void ReApplyTemplate()
	{
		// No need to reapply template on initial load.
		if (_eventSubscriptions.Disposable is null)
		{
			InitializeTemplate();
		}
	}

	private void DisposeRegistrations() => UnhookEvents();

	/// <summary>
	/// Gets the regional format locale (Settings > Language &amp; region > Regional format), which can differ from the UI language.
	/// </summary>
	/// <remarks>
	/// Application sets CurrentCulture from the UI language list, so Windows asks the OS like WinUI does.
	/// </remarks>
	private static string GetUserDefaultLocaleName()
	{
		if (OperatingSystem.IsWindows())
		{
			var localeName = new StringBuilder(LocaleNameMaxLength);
			return NativeMethods.GetUserDefaultLocaleName(localeName, localeName.Capacity) > 0 ? localeName.ToString() : null;
		}

		return CultureInfo.CurrentCulture.Name;
	}

	private static class NativeMethods
	{
		[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
		public static extern int GetUserDefaultLocaleName(StringBuilder localeName, int localeNameLength);
	}
}
