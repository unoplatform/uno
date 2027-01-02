namespace Uno.UI.Runtime {
	export class BrowserRenderer {
		private readonly managedHandle: number;
		private readonly canvas: HTMLCanvasElement;
		private readonly requestRender: () => void;

		constructor(managedHandle: number, canvas: HTMLCanvasElement) {
			this.canvas = canvas;
			this.managedHandle = managedHandle;
			const skiaSharpExports = WebAssemblyWindowWrapper.getAssemblyExports();

			if (WebAssemblyThreading.isThreadingEnabled()) {
				this.requestRender = () => skiaSharpExports.Uno.UI.Runtime.BrowserRenderer.RenderFrameAsync(this.managedHandle);
			}
			else {
				this.requestRender = () => skiaSharpExports.Uno.UI.Runtime.BrowserRenderer.RenderFrame(this.managedHandle);
				this.setCanvasSize();
				window.addEventListener("resize", x => this.setCanvasSize());
			}
		}

		public static createInstance(managedHandle: number, canvasId: string) {
			if (!canvasId)
				throw 'No <canvas> element or ID was provided';

			const canvas = <HTMLCanvasElement>document.getElementById(canvasId);
			if (!canvas)
				throw `No <canvas> with id ${canvasId} was found`;

			return new BrowserRenderer(managedHandle, canvas);
		}

		private setCanvasSize() {
			// A float, as the managed scale is: in double precision, 315px at 1.1 would round to the other side.
			var scale = Math.fround(window.devicePixelRatio || 1);
			var rect = document.documentElement.getBoundingClientRect();
			var width = rect.width;
			var height = rect.height;
			// Whole device pixels, as the canvas stores them: assigning a size clears the preserved buffer, even an unchanged one.
			var w = BrowserRenderer.toDevicePixels(width * scale);
			var h = BrowserRenderer.toDevicePixels(height * scale);

			if (this.canvas.width !== w || this.canvas.height !== h)
				WebGlBrowserRenderer.contentsLost = true;
			if (this.canvas.width !== w)
				this.canvas.width = w;
			if (this.canvas.height !== h)
				this.canvas.height = h;

			// We request to repaint on the next frame. Without this, the first frame after resizing the window will be
			// blank and will cause a flickering effect when you drag the window's border to resize.
			// See also https://github.com/unoplatform/uno-private/issues/902.
			BrowserRenderer.invalidate(this);
		}

		// Half to even, like the Math.Round that sizes the compositor's target: a canvas one pixel off would be resampled or cut.
		private static toDevicePixels(value: number): number {
			const rounded = Math.round(value);
			return rounded - value === 0.5 && rounded % 2 !== 0 ? rounded - 1 : rounded;
		}

		static invalidate(instance: BrowserRenderer) {
			window.requestAnimationFrame(() => {
				instance.requestRender();
			});
		}
	}
}
