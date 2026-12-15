using System;
using System.Linq;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Windows.Foundation;
using System.Collections.Generic;
using Uno.UI.StartScreen.Extensions;
using Uno.Extensions;
using AndroidX.Core.Content.PM;
using Uno.Foundation.Logging;
using Uno.UI;

namespace Windows.UI.StartScreen
{
	public partial class JumpList
	{
		private void Init()
		{
			LoadItems();
		}

		public static bool IsSupported() => Build.VERSION.SdkInt >= BuildVersionCodes.NMr1;

		private void LoadItems()
		{
			// Shortcuts the app registered outside of JumpList cannot be converted, and would
			// otherwise throw out of LoadCurrentAsync.
			var shortcuts = ShortcutManagerCompat.GetDynamicShortcuts(ContextHelper.ApplicationContext)
				.Where(s => s.IsUnoShortcut())
				.ToArray();
			Items.Clear();
			foreach (var shortcut in shortcuts)
			{
				Items.Add(shortcut.ToJumpListItem());
			}
		}

		private IAsyncAction InternalSaveAsync()
		{
			return AsyncAction.FromTask(async ct =>
			{
				var nonUnoShortcuts = ShortcutManagerCompat.GetDynamicShortcuts(ContextHelper.ApplicationContext).Where(s => !s.IsUnoShortcut()).ToArray();
				var convertedItems = new List<ShortcutInfoCompat>();
				foreach (var item in Items)
				{
					convertedItems.Add(await item.ToShortcutInfoCompatAsync());
				}

				// The launcher caps the number of dynamic shortcuts per activity
				// (ShortcutManager.GetMaxShortcutCountPerActivity, typically 4-5) and throws
				// IllegalArgumentException when they exceed it. Windows has no such limit, so keep
				// the first items (non-Uno shortcuts come first, then the JumpList items in display
				// order) and drop the rest instead of faulting SaveAsync.
				var shortcuts = nonUnoShortcuts.Union(convertedItems).ToArray();
				// A launcher can report 0 before it is ready to load shortcuts; capping to that
				// would drop every shortcut, so treat a non-positive limit as "at least one".
				var maxShortcuts = Math.Max(1, ShortcutManagerCompat.GetMaxShortcutCountPerActivity(ContextHelper.ApplicationContext));
				if (shortcuts.Length > maxShortcuts)
				{
					if (typeof(JumpList).Log().IsEnabled(LogLevel.Warning))
					{
						typeof(JumpList).Log().Warn(
							$"JumpList.SaveAsync: {shortcuts.Length} shortcuts exceed the launcher's limit of {maxShortcuts}, only the first {maxShortcuts} will be saved.");
					}

					shortcuts = shortcuts.Take(maxShortcuts).ToArray();
				}

				ShortcutManagerCompat.SetDynamicShortcuts(ContextHelper.ApplicationContext, shortcuts);
			});
		}
	}
}
