namespace Uno.UI.Runtime {
	export class SoftwareBrowserRenderer {
		private readonly canvas: HTMLCanvasElement;
		private readonly ctx2D: CanvasRenderingContext2D;
		private pixelBuffer: number = -1;

		constructor(canvas: HTMLCanvasElement) {
			this.canvas = canvas;
			this.ctx2D = this.canvas.getContext("2d");
			if (!this.ctx2D) {
				throw 'Unable to acquire 2D rendering context for the provided <canvas> element';
			}
		}

		public static tryCreateInstance(canvasId: any) {
			try {
				if (!canvasId)
					throw 'No <canvas> element or ID was provided';

				const canvas = <HTMLCanvasElement>document.getElementById(canvasId);
				if (!canvas)
					throw `No <canvas> with id ${canvasId} was found`;

				const instance = new SoftwareBrowserRenderer(canvas);
				return {
					success: true,
					instance: instance,
				};
			} catch (e) {
				return {
					success: false,
					error: e.toString()
				};
			}
		}

		public static resizePixelBuffer(instance: SoftwareBrowserRenderer, width: number, height: number): number {
			if (instance.pixelBuffer !== -1) {
				Module._free(instance.pixelBuffer);
				instance.pixelBuffer = -1;
			}
			const pixelBuffer = Module._malloc(width * height * 4);
			if (!pixelBuffer) {
				throw `Unable to allocate a ${width}x${height} pixel buffer`;
			}
			instance.pixelBuffer = pixelBuffer;
			return pixelBuffer;
		}

		public static blitSoftware(instance: SoftwareBrowserRenderer, width: number, height: number) {
			// Never keep this view: any allocation can grow the heap, which detaches every view over it.
			const pixels = new Uint8ClampedArray(Module.HEAPU8.buffer, instance.pixelBuffer >>> 0, width * height * 4);
			instance.ctx2D.putImageData(new ImageData(pixels, width, height), 0, 0);
		}
	}
}
