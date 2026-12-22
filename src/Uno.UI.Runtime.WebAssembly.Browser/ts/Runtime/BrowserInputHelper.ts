namespace Uno.UI.Runtime {
	export class BrowserInputHelper {
		// Read by BrowserPointerInputSource.onPointerEventReceived
		public static isBrowserZoomEnabled: boolean = true;

		// iPadOS 13+ reports itself as a Mac, so touch support is what tells it apart from macOS Safari.
		public static readonly isIOS = /iP(ad|hone|od)/.test(navigator?.platform ?? "")
			|| (navigator?.platform === "MacIntel" && (navigator.maxTouchPoints ?? 0) > 1);

		// "Desktop site" takes Android out of the user agent. Chromium still reports this fixed platform there, and
		// only on Android.
		public static readonly isAndroid = /Android/.test(navigator?.userAgent ?? "")
			|| navigator?.platform === "Linux armv81";

		// Keeps typed text out of the browser's form history. autocomplete="off" does, but on Android it also asks the
		// keyboard for no suggestions. There, Chromium keeps no history for a field with a generated-looking name
		// (AutocompleteHistoryManager::IsFieldNameMeaningfulForAutocomplete), which leaves autocomplete to the keyboard.
		public static disableFormHistory(input: HTMLInputElement | HTMLTextAreaElement, isTextPredictionEnabled: boolean): void {
			if (BrowserInputHelper.isAndroid) {
				input.name = "input-1";
				input.autocomplete = isTextPredictionEnabled ? "on" : "off";
			} else {
				input.autocomplete = "off";
			}
		}

		public static setBrowserZoomEnabled(enabled: boolean): void {
			BrowserInputHelper.isBrowserZoomEnabled = enabled;
		}

		public static async lockKeys(keyCodes: string[]): Promise<void> {
			if (!BrowserInputHelper.isKeyboardLockSupported()) {
				throw new Error("Keyboard lock is not supported by this browser.");
			}

			const kb = (navigator as any).keyboard;
			await kb.lock(
				keyCodes.length > 0 ? keyCodes : undefined
			);
		}

		public static isKeyboardLockSupported(): boolean {
			const kb = (navigator as any).keyboard;
			return !!kb && typeof kb.lock === "function" && typeof kb.unlock === "function";
		}

		public static unlockKeys(): void {
			(navigator as any).keyboard?.unlock();
		}
	}
}
