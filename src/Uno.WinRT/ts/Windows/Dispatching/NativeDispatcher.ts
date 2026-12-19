namespace Uno.UI.Dispatching {
	export class NativeDispatcher {
		static _dispatcherCallback: any;

		static _isReady: boolean;

		private static _schedule: (callback: () => void) => void = NativeDispatcher.createScheduler();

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
				NativeDispatcher._schedule(() => {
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

		// Every path queues a macrotask (never a microtask), so rendering and input still run between wake-ups.
		private static createScheduler(): (callback: () => void) => void {
			const global = <any>globalThis;
			const scheduler = global.scheduler;

			if (scheduler?.postTask instanceof Function) {
				// postTask turns a throwing callback into a rejected promise: rethrow it so it surfaces as an uncaught error like the other paths.
				return callback => scheduler.postTask(callback).catch((e: any) => global.setTimeout(() => { throw e; }, 0));
			}

			if (global.MessageChannel instanceof Function) {
				const channel = new global.MessageChannel();
				const callbacks: (() => void)[] = [];

				channel.port1.onmessage = () => callbacks.shift()?.();

				return callback => {
					callbacks.push(callback);
					channel.port2.postMessage(undefined);
				};
			}

			if (global.setImmediate instanceof Function) {
				return callback => global.setImmediate(callback);
			}

			return callback => global.setTimeout(callback, 0);
		}
	}
}
