namespace Uno.UI.Dispatching {
	export class NativeDispatcher {
		static _dispatcherCallback: any;

		static _isReady: boolean;

		public static initialize() {
			const exports = (<any>globalThis).DotnetExports?.UnoUIDispatching?.Uno.UI.Dispatching.NativeDispatcher;

			if (!exports) {
				throw new Error("NativeDispatcher.initialize() was called before CoreApplication.initializeExports().");
			}

			NativeDispatcher._dispatcherCallback = (<any>globalThis).Uno.UI.Runtime.WebAssemblyThreading.isThreadingEnabled()
				? exports.DispatcherCallbackAsync
				: exports.DispatcherCallback;

			NativeDispatcher.WakeUp(true);
			NativeDispatcher._isReady = true;
		}

		// Queues a dispatcher callback on the event loop
		public static WakeUp(force: boolean) {

			if (NativeDispatcher._isReady || force) {
				(<any>window).setImmediate(() => {
					try {
						NativeDispatcher._dispatcherCallback();
					}
					catch (e) {
						console.error(`Unhandled dispatcher exception: ${e} (${e.stack})`);
						throw e;
					}
				});
			}
		}
	}
}
