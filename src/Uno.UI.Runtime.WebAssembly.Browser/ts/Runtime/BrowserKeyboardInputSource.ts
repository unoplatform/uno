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
			window.addEventListener("pointerdown", evt => {
				BrowserKeyboardInputSource._pointerSinceTab = true;
				Accessibility.releaseEnableButtonFocus(evt.target);
			}, true);
		}

		private static onKeyboardEvent(evt: KeyboardEvent): void {
			// While the hidden "Enable accessibility" button exists, some Tabs aren't the app's (see keepsTabFromApp).
			const isTabWithEnableButton = evt.key === "Tab" && Accessibility.isEnableAccessibilityButtonActive();
			if (isTabWithEnableButton && Accessibility.keepsTabFromApp(evt)) {
				return;
			}

			// Inside hosted content Tab is the browser's, unless the app handles it.
			const isTabInNativeElement = isTabWithEnableButton && evt.type === "keydown" && Uno.UI.NativeElementHosting.BrowserHtmlElement.isFocusInNativeElement();
			if (isTabWithEnableButton && evt.type === "keydown" && !isTabInNativeElement) {
				// The browser's own Tab never runs: when the app's tab order ends, the managed side calls leaveApp.
				evt.preventDefault();
				BrowserKeyboardInputSource.onTabStarted();
			}

			// The hidden input of a TextBox raises some presses of Enter itself, release included. It goes by
			// which presses are raised from here, and such a release is not raised again.
			if (evt.type === "keydown") {
				BrowserInvisibleTextBoxViewExtension.onKeyDownAtDocument(evt);
			} else if (BrowserInvisibleTextBoxViewExtension.onKeyUpAtDocument(evt)) {
				return;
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
					evt.repeat,
					isTabInNativeElement);

				// preventDefault() is always called because we cannot wait for the C# result. A Tab inside hosted content is the
				// exception: only the browser can move focus there, so the app is told about it but can't keep it.
				if (!isTabInNativeElement) {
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
					evt.repeat,
					isTabInNativeElement);

				if (result == HtmlEventDispatchResult.PreventDefault) {
					evt.preventDefault();
				}
			}
		}

		public static onTabStarted(): void {
			BrowserKeyboardInputSource._pointerSinceTab = false;
		}

		/**
		 * Called by the managed side when a Tab ended the app's tab order. With threads, that is after the key event: a click
		 * since then has placed focus already.
		 */
		public static leaveApp(forward: boolean): void {
			if (!BrowserKeyboardInputSource._pointerSinceTab) {
				Accessibility.leaveApp(forward);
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
