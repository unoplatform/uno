namespace Uno.UI.Runtime {
	export class WebGlBrowserRenderer {
		private readonly canvas: HTMLCanvasElement;
		private readonly anyGL: any;
		private readonly glCtx: any;

		/** Set when the canvas is resized, which clears its drawing buffer even if the resize is undone before the next frame. */
		public static contentsLost = true;

		constructor(canvas: HTMLCanvasElement) {
			this.canvas = canvas;
			this.anyGL = EmscriptenWebGL.assertGL();

			// The preserved drawing buffer keeps the previous frame, so only the damaged regions are repainted. No MSAA:
			// Skia's coverage AA does not use it, and resolving it costs a full-canvas pass every frame. No depth either:
			// Skia only needs the stencil.
			this.glCtx = EmscriptenWebGL.createContext(this.canvas, { antialias: 0, depth: 0, stencil: 8, preserveDrawingBuffer: 1 });
			if (!this.glCtx || this.glCtx < 0)
				throw `Failed to create WebGL context: err ${this.glCtx}`;
		}

		public static tryCreateInstance(canvasId: any) {
			try {
				if (!canvasId)
					throw 'No <canvas> element or ID was provided';

				const canvas = <HTMLCanvasElement>document.getElementById(canvasId);
				if (!canvas)
					throw `No <canvas> with id ${canvasId} was found`;

				const instance = new WebGlBrowserRenderer(canvas);

				WebGlBrowserRenderer.makeCurrent(instance);

				// Starting from .NET 7 the GLctx is defined in an inaccessible scope
				// when the current GL context changes. We need to pick it up from the
				// GL.currentContext instead.
				let currentGLctx = instance.anyGL.currentContext && instance.anyGL.currentContext.GLctx;
				if (!currentGLctx)
					throw `Failed to get current WebGL context`;

				return {
					success: true,
					instance: instance,
					glCtxHandle: instance.glCtx,
					stencil: currentGLctx.getParameter(currentGLctx.STENCIL_BITS),
					depth: currentGLctx.getParameter(currentGLctx.DEPTH_BITS),
				};
			} catch (e) {
				return {
					success: false,
					error: e.toString()
				};
			}
		}

		public static makeCurrent(instance: WebGlBrowserRenderer) {
			instance.anyGL.makeContextCurrent(instance.glCtx);
		}

		/** False when the drawing buffer lost the previous frame. Resets that state, so call it once per frame. */
		public static isContentPreserved(instance: WebGlBrowserRenderer): boolean {
			const preserved = !WebGlBrowserRenderer.contentsLost;
			WebGlBrowserRenderer.contentsLost = false;

			const gl = instance.anyGL.getContext(instance.glCtx)?.GLctx;
			return preserved && !!gl && !gl.isContextLost();
		}
	}
}
