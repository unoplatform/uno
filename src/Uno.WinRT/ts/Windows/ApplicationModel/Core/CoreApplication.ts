namespace Windows.ApplicationModel.Core {
	/**
	 * Support file for the Windows.ApplicationModel.Core 
	 * */
	export class CoreApplication {

		public static initialize() {
			Uno.UI.Dispatching.NativeDispatcher.initialize();
		}

		public static async initializeExports() {

			if ((<any>Module).getAssemblyExports !== undefined) {
				const unoExports = await (<any>Module).getAssemblyExports("Uno.WinRT");
				const unoUIDispatchingExports = await (<any>Module).getAssemblyExports("Uno.UI.Dispatching");

				const runtimeWasmExports = await (<any>Module).getAssemblyExports("Uno.Foundation.Runtime.WebAssembly");

				if (Object.entries(unoExports).length > 0) {

					// DotnetExports may already have been initialized
					(<any>globalThis).DotnetExports = (<any>globalThis).DotnetExports || {};

					(<any>globalThis).DotnetExports.Uno = unoExports;
					(<any>globalThis).DotnetExports.UnoUIDispatching = unoUIDispatchingExports;
					(<any>globalThis).DotnetExports.UnoFoundationRuntimeWebAssembly = runtimeWasmExports;
				}
			}
		}
	}
}
