namespace Uno.UI.Runtime {
	export class BrowserKeyboardInputSource {
		private static _exports: any;
		private static _source: any;
		private static _pointerSinceTab = false;
		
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
			window.addEventListener("pointerdown", () => BrowserKeyboardInputSource._pointerSinceTab = true, true);
		}

		private static onKeyboardEvent(evt: KeyboardEvent): void {
			// While the hidden "Enable accessibility" button exists, some Tabs aren't the app's (see keepsTabFromApp).
			const isTabWithEnableButton = evt.key === "Tab" && Accessibility.isEnableAccessibilityButtonActive();
			if (isTabWithEnableButton && Accessibility.keepsTabFromApp(evt)) {
				return;
			}

			if (WebAssemblyThreading.isThreadingEnabled()) {
				if (isTabWithEnableButton && evt.type === "keydown") {
					BrowserKeyboardInputSource._pointerSinceTab = false;
				}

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

				// preventDefault() is always called because we cannot wait for the C# result.
				// For a Tab, the managed side reports what it did through onTabProcessed.
				evt.preventDefault();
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

				if (result == HtmlEventDispatchResult.PreventDefault) {
					evt.preventDefault();
				}

				if (isTabWithEnableButton && evt.type === "keydown") {
					evt.preventDefault();
					Accessibility.onAppTabProcessed(result == HtmlEventDispatchResult.PreventDefault, evt.shiftKey);
				}
			}
		}

		/**
		 * Called by the managed side with threads, where the browser's Tab is always cancelled before the app answers.
		 * A click since the Tab has placed focus already: the late answer must not move DOM focus to the button.
		 */
		public static onTabProcessed(handled: boolean, shift: boolean): void {
			if (Accessibility.isEnableAccessibilityButtonActive() && !BrowserKeyboardInputSource._pointerSinceTab) {
				Accessibility.onAppTabProcessed(handled, shift);
			}
		}

		/**
		 * Moves XAML focus into the app as a host does when Tab enters it: to its first control, or its last one for Shift+Tab.
		 */
		public static enterApp(first: boolean): void {
			if (WebAssemblyThreading.isThreadingEnabled()) {
				BrowserKeyboardInputSource._exports.EnterAppAsync(first);
			}
			else {
				BrowserKeyboardInputSource._exports.EnterApp(first);
			}
		}
	}
}
