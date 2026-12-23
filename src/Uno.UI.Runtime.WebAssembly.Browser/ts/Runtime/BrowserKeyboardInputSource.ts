namespace Uno.UI.Runtime {
	export class BrowserKeyboardInputSource {
		private static _exports: any;
		private static _source: any;
		
		public static initialize(inputSource: any): any {
			if (BrowserKeyboardInputSource._exports == undefined) {
				const browserExports = WebAssemblyWindowWrapper.getAssemblyExports();
				BrowserKeyboardInputSource._exports = browserExports.Uno.UI.Runtime.BrowserKeyboardInputSource;
			}

			BrowserKeyboardInputSource._source = inputSource;
			BrowserKeyboardInputSource.subscribeKeyboardEvents();
		}

		private static subscribeKeyboardEvents() {
			document.addEventListener("keydown", BrowserKeyboardInputSource.onKeyboardEvent);
			document.addEventListener("keyup", BrowserKeyboardInputSource.onKeyboardEvent);
		}

		private static onKeyboardEvent(evt: KeyboardEvent): void {
			// When the Enable Accessibility button is still in the DOM,
			// allow Tab to reach it via native browser focus navigation
			// before the managed FocusManager intercepts it.
			if (evt.key === "Tab" && Accessibility.isEnableAccessibilityButtonActive()) {
				const active = document.activeElement;
				const isOnButton = active instanceof HTMLElement && active.id === "uno-enable-accessibility";

				if (evt.type === "keydown") {
					// No element focused yet — let browser Tab to the prepended button
					const isUnfocused = !active || active === document.body || active === document.documentElement;
					if (isUnfocused) {
						return;
					}

					// Button focused + Shift+Tab — let browser move focus back naturally
					if (isOnButton && evt.shiftKey) {
						return;
					}

					// Button focused + Tab (no shift) — fall through to managed FocusManager
				}

				// Don't route keyup to managed code while on the button
				if (evt.type === "keyup" && isOnButton) {
					return;
				}
			}

			if (WebAssemblyThreading.isThreadingEnabled()) {
				BrowserKeyboardInputSource._exports.OnNativeKeyboardEventAsync(
					BrowserKeyboardInputSource._source,
					evt.type == "keydown",
					evt.ctrlKey,
					evt.shiftKey,
					evt.altKey,
					evt.metaKey,
					evt.code,
					evt.key,
					evt.repeat);

				// preventDefault() is always called because we cannot wait for the C# result, except for the paste shortcut
				// (see isPasteShortcut).
				if (!BrowserKeyboardInputSource.isPasteShortcut(evt)) {
					evt.preventDefault();
				}
			}
			else {
				let result = BrowserKeyboardInputSource._exports.OnNativeKeyboardEvent(
					BrowserKeyboardInputSource._source,
					evt.type == "keydown",
					evt.ctrlKey,
					evt.shiftKey,
					evt.altKey,
					evt.metaKey,
					evt.code,
					evt.key,
					evt.repeat);

				if (result == HtmlEventDispatchResult.PreventDefault && !BrowserKeyboardInputSource.isPasteShortcut(evt)) {
					evt.preventDefault();
				}
			}
		}

		// The browser paste event is the only channel through which pasted files reach the
		// clipboard API, so the paste action must never be suppressed, even when managed
		// code handles the key (e.g. a Ctrl+V KeyboardAccelerator).
		private static isPasteShortcut(evt: KeyboardEvent): boolean {
			return evt.type == "keydown" &&
				(((evt.ctrlKey || evt.metaKey) && (evt.key == "v" || evt.key == "V")) ||
					(evt.shiftKey && evt.key == "Insert"));
		}
	}
}
