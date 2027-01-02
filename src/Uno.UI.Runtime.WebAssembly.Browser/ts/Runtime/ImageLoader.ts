namespace Uno.UI.Runtime {
	export class ImageLoader {
		static workerScriptUrl = URL.createObjectURL(new Blob([`
const offscreenCanvas = new OffscreenCanvas(0, 0);
const context = offscreenCanvas.getContext("2d", { willReadFrequently: true });
const readPixels = async (array) => {
	const imageBitmap = await createImageBitmap(new Blob([array]), { premultiplyAlpha: "premultiply" });
	try {
		offscreenCanvas.width = imageBitmap.width;
		offscreenCanvas.height = imageBitmap.height;
		context.drawImage(imageBitmap, 0, 0);
		return context.getImageData(0, 0, imageBitmap.width, imageBitmap.height);
	} finally {
		// Workers live as long as the app: without this, each one keeps the last image's pixels in its
		// canvas (until the next decode resizes it) and in the bitmap (until the worker's own GC).
		imageBitmap.close();
		offscreenCanvas.width = 0;
		offscreenCanvas.height = 0;
	}
};
onmessage = async (e) => {
	const [array, seqNo] = e.data;
	try {
		const imageData = await readPixels(array);

		// Due to a bug in Skia on WASM, we need the pixels to be
		// alpha-premultiplied because using SKAlphaType.Unpremul is not working
		// correctly (see also https://github.com/unoplatform/uno/issues/20727),
		// so we multiply the RGB values by the alpha by hand instead.
		// This is somehow a LOT faster than doing it with webgl in a fragment shader.
		// The same pass swaps R and B (the canvas gives RGBA, the image seam takes BGRA),
		// so the UI thread makes no per-pixel pass of its own.
		const buffer = imageData.data;
		for (let i = 0; i < buffer.byteLength; i += 4) {
			const r = buffer[i];
			const a = buffer[i + 3];
			buffer[i] = (buffer[i + 2] * a) / 255;
			buffer[i + 1] = (buffer[i + 1] * a) / 255;
			buffer[i + 2] = (r * a) / 255;
		}
		postMessage({
			seqNo: seqNo,
			response: {
				error: null,
				bytes: new Uint8Array(imageData.data.buffer), // does not copy
				width: imageData.width,
				height: imageData.height
			}
		},
		[imageData.data.buffer]);
	} catch (e) {
		postMessage({seqNo: seqNo, response: { error: e.toString() }});
	}
};`], { type: 'application/javascript' }));
		// Workers are created on demand, up to one per logical processor: each one is an isolate with its own heap
		// and canvas, so creating them all up front costs every app memory whether or not it decodes an image.
		static maxWorkers = Math.max(1, navigator.hardwareConcurrency || 1);
		static workerCount = 0;
		// Set once a worker fails to start (e.g. a Content-Security-Policy that blocks blob: workers): from then on
		// every load reports it at once, and the caller decodes on the .NET side instead.
		static workersUnavailable = false;
		static readonly workersUnavailableResponse = { error: "The image decoding worker could not start.", workersUnavailable: true };
		static availableWorkers: Worker[] = [];
		static pendingJobs = new Array<(worker: Worker) => void>();
		static sequenceNumber = 0;
		static pendingPromiseResolvers = new Map<Number, (value: (PromiseLike<object> | object)) => void>();

		private static createWorker(): Worker | null {
			let worker: Worker;
			try {
				worker = new Worker(ImageLoader.workerScriptUrl);
			} catch {
				// Thrown at once where the page may not create workers at all (e.g. a sandboxed frame).
				ImageLoader.onWorkersUnavailable();
				return null;
			}

			ImageLoader.workerCount++;
			let answered = false;
			// Decode errors are posted back as messages, so an error event before the first answer means the worker
			// never started; the page won't start any other one either.
			worker.addEventListener("error", () => {
				if (!answered) {
					ImageLoader.onWorkersUnavailable();
				}
			});
			worker.addEventListener("message", (ev: MessageEvent) => {
				answered = true;
				ImageLoader.settle(ev.data.seqNo, ev.data.response);
				ImageLoader.release(worker);
			});
			return worker;
		}

		private static settle(seqNo: number, response: object) {
			const resolve = ImageLoader.pendingPromiseResolvers.get(seqNo);
			ImageLoader.pendingPromiseResolvers.delete(seqNo);
			// Absent when the workers failed meanwhile: that load was already answered.
			resolve?.(response);
		}

		private static release(worker: Worker) {
			if (ImageLoader.workersUnavailable) {
				return;
			}

			if (ImageLoader.pendingJobs.length == 0) {
				ImageLoader.availableWorkers.push(worker);
			} else {
				const job = ImageLoader.pendingJobs.pop();
				(<any>window).setImmediate(() => job(worker));
			}
		}

		private static post(worker: Worker, array: Uint8Array, seqNo: number) {
			try {
				worker.postMessage([array, seqNo], [array.buffer]);
			} catch (e) {
				// Fails this image only: the caller decodes it on the .NET side, and the worker stays in use.
				ImageLoader.settle(seqNo, { error: String(e) });
				ImageLoader.release(worker);
			}
		}

		private static onWorkersUnavailable() {
			ImageLoader.workersUnavailable = true;
			const resolvers = Array.from(ImageLoader.pendingPromiseResolvers.values());
			ImageLoader.pendingPromiseResolvers.clear();
			ImageLoader.pendingJobs.length = 0;
			ImageLoader.availableWorkers.length = 0;
			for (const resolve of resolvers) {
				resolve(ImageLoader.workersUnavailableResponse);
			}
		}

		// Copies a decode's pixels into memory the app allocated. The destination is a .NET span: it is only valid during
		// this call, so the copy must stay synchronous.
		public static copyPixels(source: Uint8Array, destination: { length: number; set(source: Uint8Array): void }): void {
			if (source.length !== destination.length) {
				throw new Error(`Expected ${destination.length} bytes of pixels, got ${source.length}.`);
			}

			destination.set(source);
		}

		public static loadFromArray(array: Uint8Array): Promise<object> {
			if (ImageLoader.workersUnavailable) {
				return Promise.resolve(ImageLoader.workersUnavailableResponse);
			}

			const seqNo = ++ImageLoader.sequenceNumber;
			return new Promise<object>((resolve) => {
				ImageLoader.pendingPromiseResolvers.set(seqNo, resolve);
				if (ImageLoader.availableWorkers.length != 0) {
					ImageLoader.post(ImageLoader.availableWorkers.pop(), array, seqNo);
				} else if (ImageLoader.workerCount < ImageLoader.maxWorkers) {
					const worker = ImageLoader.createWorker();
					if (worker) {
						ImageLoader.post(worker, array, seqNo);
					}
				} else {
					ImageLoader.pendingJobs.push(worker => ImageLoader.post(worker, array, seqNo));
				}
			});
		}
	}
}
