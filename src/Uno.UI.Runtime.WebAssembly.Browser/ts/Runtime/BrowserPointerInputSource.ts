namespace Uno.UI.Runtime {
	//import PointerDeviceType = Windows.Devices.Input.PointerDeviceType;

	export enum HtmlPointerEvent {
		pointerover = 1,
		pointerout = 1 << 1,
		pointerdown = 1 << 2,
		pointerup = 1 << 3,
		pointercancel = 1 << 4,

		// Optional pointer events
		pointermove = 1 << 5,
		lostpointercapture = 1 << 6,
		wheel = 1 << 7,
	}

	// TODO: Duplicate of Uno.UI.HtmlEventDispatchResult to merge!
	export enum HtmlEventDispatchResult {
		Ok = 0,
		StopPropagation = 1,
		PreventDefault = 2,
		NotDispatched = 128
	}

	// TODO: Duplicate of Windows.Devices.Input.PointerDeviceType to import instead of duplicate!
	export enum PointerDeviceType {
		Touch = 0,
		Pen = 1,
		Mouse = 2,
	}

	export enum NativeElementInputPolicy {
		NativeOnly = 0,
		Negotiated = 1,
	}

	interface NativeScrollGesture {
		pointerId: number;
		root: HTMLElement;
		unoElementId: number;
		scrollTarget: HTMLElement | null;
		startX: number;
		startY: number;
		lastX: number;
		lastY: number;
		lastTimestamp: number;
		velocityX: number;
		velocityY: number;
		started: boolean;
		primaryAxis: "horizontal" | "vertical" | null;
		unoOwnsGesture: boolean;
	}

	export class BrowserPointerInputSource {

		private static _exports: any;
		private static _instance: BrowserPointerInputSource | null = null;
		
		public static async initialize(inputSource: any) {
			if (BrowserPointerInputSource._exports == undefined) {
				const browserExports = WebAssemblyWindowWrapper.getAssemblyExports();

				BrowserPointerInputSource._exports = browserExports.Uno.UI.Runtime.BrowserPointerInputSource;
			}

			const instance = new BrowserPointerInputSource(inputSource);

			await instance.initializeManaged();

			BrowserPointerInputSource._instance = instance;
		}

		public static setPointerCapture(pointerId: number): void {
			// Capture disabled for now on skia for wasm
			//document.body.setPointerCapture(pointerId);
		}

		public static releasePointerCapture(pointerId: number): void {
			// Capture disabled for now on skia for wasm
			//document.body.releasePointerCapture(pointerId);
		}

		private _source: any;
		private _bootTime: Number;
		// Cached reference to #uno-native-element-host. Refreshed if detached/replaced.
		private _nativeElementHost: HTMLElement | null = null;
		private _nativeScrollGesture: NativeScrollGesture | null = null;
		private _nativeScrollInertiaFrame: number | null = null;
		private _nativeScrollInertiaSession = 0;
		private _nativeScrollInertiaGesture: NativeScrollGesture | null = null;

		private _hasNativeScrollAnswer = false;
		private _lastNativeScrollElementId = 0;
		private _lastNativeScrollAxis: "horizontal" | "vertical" | null = null;
		private _lastNativeScrollSign = 0;
		private _lastNativeScrollAnswerTimestamp = 0;
		private _lastNativeScrollAccepted = true;

		private constructor(manageSource: any) {
			this._bootTime = Date.now() - performance.now();
			this._source = manageSource;
		}

		private async initializeManaged() {
			if (WebAssemblyThreading.isThreadingEnabled()) {
				await BrowserPointerInputSource._exports.OnInitializedAsync(this._source, this._bootTime);
			} else {
				BrowserPointerInputSource._exports.OnInitialized(this._source, this._bootTime);
			}
			this.subscribePointerEvents(); // Subscribe only after the managed initialization is done
		}

		private subscribePointerEvents() {
			const element = document.body;

			element.addEventListener("pointerover", this.onPointerEventReceived.bind(this), { capture: true });
			element.addEventListener("pointerout", this.onPointerEventReceived.bind(this), { capture: true });
			element.addEventListener("pointerdown", this.onPointerEventReceived.bind(this), { capture: true });
			element.addEventListener("pointerup", this.onPointerEventReceived.bind(this), { capture: true });
			//element.addEventListener("lostpointercapture", this.onPointerEventReceived.bind(this), { capture: true });
			element.addEventListener("pointercancel", this.onPointerEventReceived.bind(this), { capture: true });
			element.addEventListener("pointermove", this.onPointerEventReceived.bind(this), { capture: true, passive: false });
			element.addEventListener("wheel", this.onPointerEventReceived.bind(this), { capture: true, passive: false });
		}


		// Retrieve and cache the native element host reference.
		// Refreshes if the node was detached or replaced (e.g., during hot reload).
		private getNativeElementHostCached(): HTMLElement | null {
			if (this._nativeElementHost === null || this._nativeElementHost.isConnected === false) {
				this._nativeElementHost = document.getElementById("uno-native-element-host") as HTMLElement | null;
			}
			return this._nativeElementHost;
		}


		// Returns true if the event originated from within the native host subtree.
		// Traverses regular DOM first, then crosses Shadow DOM boundaries when required.
		// Uses identity comparisons only; avoids selector matching, allocations, and redundant lookups.
		private isEventFromNativeElementHost(eventTarget: EventTarget | null) {
			const hostElement = this.getNativeElementHostCached();
			if (hostElement === null) {
				return false; // No host exists; nothing to filter.
			}

			let currentNode = eventTarget as Node | null;

			while (currentNode !== null) {
				// Fast identity comparison.
				if (currentNode === hostElement) {
					return true;
				}

				// Normal DOM climb first (fastest path)
				const parent = (currentNode as any).parentNode as Node | null;
				if (parent) {
					currentNode = parent;
					continue;
				}

				// Only if parentNode is null, check for a shadow boundary.
				const rootNode = currentNode.getRootNode();

				// If we're inside a shadow root, jump to its host to continue traversal
				if (rootNode instanceof ShadowRoot && rootNode.host) {
					currentNode = rootNode.host as Node; // cross shadow boundary
					continue;
				}

				// Reached the top (Document or no further nodes)
				break;
			}

			return false;
		}

		/**
		 * Returns the hosted element the event originated from - the direct child of #uno-native-element-host -
		 * together with the policy managed code registered for it. Resolution is by position in the tree and by
		 * element identity, never by reading an attribute off the event target: hosted HTML can carry any
		 * attribute it likes and must not be able to opt itself into a policy the app did not set.
		 */
		private getNativeInputHost(eventTarget: EventTarget | null): { root: HTMLElement, policy: NativeElementInputPolicy, unoElementId: number } | null {
			const hostElement = this.getNativeElementHostCached();
			if (hostElement === null) {
				return null;
			}

			let currentNode = eventTarget as Node | null;

			while (currentNode !== null) {
				if (currentNode instanceof HTMLElement && currentNode.parentNode === hostElement) {
					const registration = Uno.UI.NativeElementHosting.BrowserHtmlElement.getInputPolicy(currentNode);

					return registration === null
						? null
						: {
							root: currentNode,
							policy: registration.policy === NativeElementInputPolicy.Negotiated
								? NativeElementInputPolicy.Negotiated
								: NativeElementInputPolicy.NativeOnly,
							unoElementId: registration.unoElementId,
						};
				}

				const parent = currentNode.parentNode;
				if (parent) {
					currentNode = parent;
					continue;
				}

				const root = currentNode.getRootNode();
				if (root instanceof ShadowRoot && root.host) {
					currentNode = root.host;
					continue;
				}

				break;
			}

			return null;
		}

		// Mirrors the exclusions in uno.css: these keep their native touch-action, so the browser still pans
		// and selects in them. A gesture anywhere inside one stays entirely native - negotiating it here as
		// well would apply the browser's own panning a second time. Iframes are in the list because pointer
		// events do not cross the frame boundary: the embedded document stays native-only until it explicitly
		// registers a bridge capable of reporting its scroll residual.
		private static readonly nativeInputSelector = "input, textarea, select, iframe, [contenteditable]";

		private findScrollableElement(target: EventTarget | null, root: HTMLElement): HTMLElement | null {
			let current = target instanceof HTMLElement ? target : null;
			while (current !== null) {
				if (current instanceof HTMLIFrameElement) {
					return null;
				}

				const style = window.getComputedStyle(current);
				if ((style.overflowX === "auto" || style.overflowX === "scroll" || style.overflowY === "auto" || style.overflowY === "scroll")
					&& (current.scrollWidth > current.clientWidth || current.scrollHeight > current.clientHeight)) {
					return current;
				}

				if (current === root) {
					break;
				}

				current = current.parentElement;
			}

			return null;
		}

		private applyNativeScrollDelta(gesture: NativeScrollGesture, horizontalDelta: number, verticalDelta: number, isIntermediate: boolean = true, isInertial: boolean = false): boolean {
			if (gesture.primaryAxis === "horizontal") {
				verticalDelta = 0;
			} else if (gesture.primaryAxis === "vertical") {
				horizontalDelta = 0;
			}

			let remainingHorizontalDelta = horizontalDelta;
			let remainingVerticalDelta = verticalDelta;

			// Non-scrollable native content has nothing to consume the gesture, so Uno takes it immediately.
			if (!gesture.unoOwnsGesture && gesture.scrollTarget === null) {
				gesture.unoOwnsGesture = true;
			}

			if (!gesture.unoOwnsGesture && gesture.scrollTarget !== null) {
				const initialScrollLeft = gesture.scrollTarget.scrollLeft;
				const initialScrollTop = gesture.scrollTarget.scrollTop;
				const scrollRange = Math.max(gesture.scrollTarget.scrollWidth - gesture.scrollTarget.clientWidth, 0);
				const maximumScrollTop = Math.max(gesture.scrollTarget.scrollHeight - gesture.scrollTarget.clientHeight, 0);

				// In a right-to-left scroller scrollLeft runs from -scrollRange (fully scrolled) to 0, so the
				// clamping bounds - not just the sign of the delta - depend on the direction.
				const isRightToLeft = window.getComputedStyle(gesture.scrollTarget).direction === "rtl";
				const minimumScrollLeft = isRightToLeft ? -scrollRange : 0;
				const maximumScrollLeft = isRightToLeft ? 0 : scrollRange;

				const requestedScrollLeft = initialScrollLeft + horizontalDelta;
				const requestedScrollTop = initialScrollTop + verticalDelta;
				const nextScrollLeft = Math.min(Math.max(requestedScrollLeft, minimumScrollLeft), maximumScrollLeft);
				const nextScrollTop = Math.min(Math.max(requestedScrollTop, 0), maximumScrollTop);

				gesture.scrollTarget.scrollLeft = nextScrollLeft;
				gesture.scrollTarget.scrollTop = nextScrollTop;

				// Do not use the observed scroll offset to calculate residual input: browsers may
				// round it. That would incorrectly hand a fractional drag to Uno before the
				// native scroller reaches an actual boundary.
				remainingHorizontalDelta = requestedScrollLeft - nextScrollLeft;
				remainingVerticalDelta = requestedScrollTop - nextScrollTop;

				if (Math.abs(remainingHorizontalDelta) > 0.01 || Math.abs(remainingVerticalDelta) > 0.01) {
					gesture.unoOwnsGesture = true;
				}
			}

			if (gesture.unoOwnsGesture) {
				if (WebAssemblyThreading.isThreadingEnabled()) {
					return this.postNativeScrollDelta(gesture, remainingHorizontalDelta, remainingVerticalDelta, isIntermediate, isInertial);
				}

				return BrowserPointerInputSource._exports.OnNativeScrollDelta(
					gesture.unoElementId,
					remainingHorizontalDelta,
					remainingVerticalDelta,
					isIntermediate,
					isInertial);
			}

			return remainingHorizontalDelta !== horizontalDelta || remainingVerticalDelta !== verticalDelta;
		}

		// A stream quiet for longer than this is treated as new.
		private static readonly nativeScrollAnswerLifetime = 200;

		// WASM-MT only: the managed answer to a scroll delta arrives after the event handler has returned,
		// so postNativeScrollDelta stands in the answer given to the previous delta.
		private postNativeScrollDelta(gesture: NativeScrollGesture, horizontalDelta: number, verticalDelta: number, isIntermediate: boolean, isInertial: boolean): boolean {
			const elementId = gesture.unoElementId;
			const axis = gesture.primaryAxis;
			const sign = Math.sign(Math.abs(horizontalDelta) > Math.abs(verticalDelta) ? horizontalDelta : verticalDelta);
			const timestamp = performance.now();

			// Another element, axis or direction is another stream: a boundary reached scrolling one way must
			// not suppress the first delta going back the other way.
			const isSameStream = this._hasNativeScrollAnswer
				&& this._lastNativeScrollElementId === elementId
				&& this._lastNativeScrollAxis === axis
				&& this._lastNativeScrollSign === sign
				&& timestamp - this._lastNativeScrollAnswerTimestamp <= BrowserPointerInputSource.nativeScrollAnswerLifetime;

			if (!isSameStream) {
				this._hasNativeScrollAnswer = true;
				this._lastNativeScrollElementId = elementId;
				this._lastNativeScrollAxis = axis;
				this._lastNativeScrollSign = sign;
				this._lastNativeScrollAccepted = true;
			}

			// Every delta keeps the stream alive, so a continuous scroll never expires mid-gesture.
			this._lastNativeScrollAnswerTimestamp = timestamp;

			BrowserPointerInputSource._exports.OnNativeScrollDeltaAsync(
				elementId,
				horizontalDelta,
				verticalDelta,
				isIntermediate,
				isInertial)
			.then((result: boolean) => {
				// The stream may have ended or turned around while this delta was in flight.
				if (this._hasNativeScrollAnswer
					&& this._lastNativeScrollElementId === elementId
					&& this._lastNativeScrollAxis === axis
					&& this._lastNativeScrollSign === sign) {
						this._lastNativeScrollAccepted = result;
						this._lastNativeScrollAnswerTimestamp = performance.now();
					}
			})
			.catch((e: any) => console.warn(`Failed to apply negotiated native scroll: ${e}`));

			return this._lastNativeScrollAccepted;
		}

		private cancelNativeScrollInertia(): void {
			this._nativeScrollInertiaSession++;
			if (this._nativeScrollInertiaFrame !== null) {
				cancelAnimationFrame(this._nativeScrollInertiaFrame);
				this._nativeScrollInertiaFrame = null;

				if (this._nativeScrollInertiaGesture !== null) {
					this.completeNativeScroll(this._nativeScrollInertiaGesture);
				}
			}

			this._nativeScrollInertiaGesture = null;
		}

		/** Public entry point so a detached element cannot leave a fling running against it. */
		public static cancelNativeScrollInertiaFor(elementId: string): void {
			const instance = BrowserPointerInputSource._instance;
			if (instance !== null && instance._nativeScrollInertiaGesture?.root.id === elementId) {
				instance.cancelNativeScrollInertia();
			}
		}

		/**
		 * Closes a chained scroll sequence so the ScrollViewers see a final non-intermediate view change.
		 * Every delta during a drag or fling is reported as intermediate; without this, consumers that treat
		 * IsIntermediate=false as "the scroll ended" would never observe the end.
		 */
		private completeNativeScroll(gesture: NativeScrollGesture): void {
			if (!gesture.unoOwnsGesture) {
				return;
			}

			this._hasNativeScrollAnswer = false;

			try {
				if (WebAssemblyThreading.isThreadingEnabled()) {
					BrowserPointerInputSource._exports.OnNativeScrollCompletedAsync(gesture.unoElementId)
						.catch((e: any) => console.warn(`Failed to complete negotiated native scroll: ${e}`));
				} else {
					BrowserPointerInputSource._exports.OnNativeScrollCompleted(gesture.unoElementId);
				}
			} catch (e) {
				console.warn(`Failed to complete negotiated native scroll: ${e}`);
			}
		}

		private startNativeScrollInertia(gesture: NativeScrollGesture): void {
			const minimumVelocity = 0.01;
			if (Math.abs(gesture.velocityX) < minimumVelocity && Math.abs(gesture.velocityY) < minimumVelocity) {
				return;
			}

			this.cancelNativeScrollInertia();
			const session = this._nativeScrollInertiaSession;
			this._nativeScrollInertiaGesture = gesture;
			let lastTimestamp = performance.now();

			const stop = () => {
				this._nativeScrollInertiaFrame = null;
				this._nativeScrollInertiaGesture = null;
				this.completeNativeScroll(gesture);
			};

			const step = (timestamp: number) => {
				if (session !== this._nativeScrollInertiaSession) {
					return;
				}

				// The element can be removed or the app torn down mid-fling; keep flinging only what is
				// still on screen.
				if (!gesture.root.isConnected) {
					stop();
					return;
				}

				const elapsed = Math.min(timestamp - lastTimestamp, 64);
				lastTimestamp = timestamp;
				gesture.velocityX *= Math.pow(0.95, elapsed / (1000 / 60));
				gesture.velocityY *= Math.pow(0.95, elapsed / (1000 / 60));

				if (Math.abs(gesture.velocityX) < minimumVelocity && Math.abs(gesture.velocityY) < minimumVelocity) {
					stop();
					return;
				}

				try {
					// isInertial lets the managed side honor ScrollViewer.IsScrollInertiaEnabled: a delta refused
					// there stops the fling, while the native scrollTarget keeps its own momentum until then.
					if (this.applyNativeScrollDelta(gesture, gesture.velocityX * elapsed, gesture.velocityY * elapsed, /* isIntermediate */ true, /* isInertial */ true)) {
						this._nativeScrollInertiaFrame = requestAnimationFrame(step);
					} else {
						stop();
					}
				} catch (e) {
					console.warn(`Failed to apply negotiated native scroll inertia: ${e}`);
					stop();
				}
			};

			this._nativeScrollInertiaFrame = requestAnimationFrame(step);
		}

		private tryHandleNegotiatedNativeInput(evt: PointerEvent | WheelEvent): boolean {
			const host = this.getNativeInputHost(evt.target);
			if (host === null || host.policy === NativeElementInputPolicy.NativeOnly) {
				return false;
			}

			const root = host.root;

			if (evt.target instanceof Element && evt.target.closest(BrowserPointerInputSource.nativeInputSelector) !== null) {
				return false;
			}

			if (evt instanceof WheelEvent) {
				// Ctrl+wheel is browser zoom, not scroll - leave it to the normal pipeline, which already
				// carves it out when BrowserInputHelper.isBrowserZoomEnabled.
				if (evt.ctrlKey && BrowserInputHelper.isBrowserZoomEnabled) {
					return false;
				}

				// A wheel burst is not a touch gesture, but it still supersedes a fling that is still running.
				this.cancelNativeScrollInertia();

				const scrollTarget = this.findScrollableElement(evt.target, root);
				const delta = BrowserPointerInputSource.getWheelDeltaInPixels(evt, scrollTarget ?? root);

				const gesture: NativeScrollGesture = {
					pointerId: 0,
					root,
					unoElementId: host.unoElementId,
					scrollTarget,
					startX: evt.clientX,
					startY: evt.clientY,
					lastX: evt.clientX,
					lastY: evt.clientY,
					lastTimestamp: evt.timeStamp,
					velocityX: 0,
					velocityY: 0,
					started: true,
					primaryAxis: Math.abs(delta.x) > Math.abs(delta.y) ? "horizontal" : "vertical",
					unoOwnsGesture: false,
				};

				const didScroll = this.applyNativeScrollDelta(gesture, delta.x, delta.y);
				if (didScroll) {
					evt.preventDefault();
				}
				return true;
			}

			if (evt.pointerType !== "touch" && evt.pointerType !== "pen") {
				return false;
			}

			if (evt.type === "pointerdown") {
				if (this._nativeScrollGesture !== null && this._nativeScrollGesture.pointerId !== evt.pointerId) {
					// A second finger means a multi-touch gesture (pinch/zoom) which this negotiation does not
					// arbitrate. Drop our single-pointer gesture and leave the whole interaction to the browser,
					// which still has pinch-zoom available (see the touch-action rule in uno.css).
					this.completeNativeScroll(this._nativeScrollGesture);
					this._nativeScrollGesture = null;
					return false;
				}

				this.cancelNativeScrollInertia();
				this._nativeScrollGesture = {
					pointerId: evt.pointerId,
					root,
					unoElementId: host.unoElementId,
					scrollTarget: this.findScrollableElement(evt.target, root),
					startX: evt.clientX,
					startY: evt.clientY,
					lastX: evt.clientX,
					lastY: evt.clientY,
					lastTimestamp: evt.timeStamp,
					velocityX: 0,
					velocityY: 0,
					started: false,
					primaryAxis: null,
					unoOwnsGesture: false,
				};
				return true;
			}

			const gesture = this._nativeScrollGesture;
			if (gesture === null || gesture.pointerId !== evt.pointerId) {
				return true;
			}

			if (evt.type === "pointercancel") {
				this._nativeScrollGesture = null;
				this.completeNativeScroll(gesture);
				return true;
			}

			if (evt.type === "pointermove") {
				let horizontalDelta = gesture.lastX - evt.clientX;
				let verticalDelta = gesture.lastY - evt.clientY;
				if (!gesture.started) {
					if (Math.hypot(evt.clientX - gesture.startX, evt.clientY - gesture.startY) < 8) {
						gesture.lastX = evt.clientX;
						gesture.lastY = evt.clientY;
						gesture.lastTimestamp = evt.timeStamp;
						return true;
					}

					gesture.started = true;
					horizontalDelta = gesture.startX - evt.clientX;
					verticalDelta = gesture.startY - evt.clientY;
					gesture.primaryAxis = Math.abs(horizontalDelta) > Math.abs(verticalDelta) ? "horizontal" : "vertical";
				}

				const elapsed = Math.max(evt.timeStamp - gesture.lastTimestamp, 1);
				gesture.velocityX = gesture.velocityX * 0.7 + horizontalDelta / elapsed * 0.3;
				gesture.velocityY = gesture.velocityY * 0.7 + verticalDelta / elapsed * 0.3;
				gesture.lastX = evt.clientX;
				gesture.lastY = evt.clientY;
				gesture.lastTimestamp = evt.timeStamp;
				this.applyNativeScrollDelta(gesture, horizontalDelta, verticalDelta);
				evt.preventDefault();
				return true;
			}

			if (evt.type === "pointerup") {
				this._nativeScrollGesture = null;

				// startNativeScrollInertia reports the completion itself once the fling decays, so only close
				// the sequence here when no fling is taking over.
				if (gesture.started) {
					this.startNativeScrollInertia(gesture);
					if (this._nativeScrollInertiaGesture === null) {
						this.completeNativeScroll(gesture);
					}
				} else {
					this.completeNativeScroll(gesture);
				}
			}

			return true;
		}

		private onPointerEventReceived(evt: PointerEvent | WheelEvent): void {
			let id = (evt.target as HTMLElement)?.id;
			if (id === "uno-enable-accessibility" || id === "uno-enable-accessibility-end") {
				// We have a div to enable accessibility (see enableA11y in WebAssemblyWindowWrapper).
				// Pressing space on keyboard to click it will trigger pointer event which we want to ignore.
				return;
			}

			if (this.isEventFromNativeElementHost(evt.target)) {
				if (this.tryHandleNegotiatedNativeInput(evt)) {
					return;
				}

				// Events from the native host are handled by the native control directly.
				// We don't want to interfere with them.
				return;
			}

			const event = BrowserPointerInputSource.toHtmlPointerEvent(evt.type);

			let pointerId: number, pointerType: PointerDeviceType, pressure: number;
			let wheelDeltaX: number, wheelDeltaY: number;
			if (evt instanceof WheelEvent) {
				pointerId = (evt as any).mozInputSource ? 0 : 1; // Try to match the mouse pointer ID 0 for FF, 1 for others
				pointerType = PointerDeviceType.Mouse;
				pressure = 0.5; // like WinUI
				const delta = BrowserPointerInputSource.getWheelDeltaInPixels(evt);
				wheelDeltaX = delta.x;
				wheelDeltaY = delta.y;
			} else {
				pointerId = evt.pointerId;
				pointerType = BrowserPointerInputSource.toPointerDeviceType(evt.pointerType);
				pressure = evt.pressure;
				wheelDeltaX = 0;
				wheelDeltaY = 0;
			}

			if (WebAssemblyThreading.isThreadingEnabled()) {
				BrowserPointerInputSource._exports.OnNativeEventAsync(
					this._source,
					event, evt.timeStamp, pointerType, pointerId,
					evt.clientX, evt.clientY, evt.ctrlKey, evt.shiftKey, evt.altKey, evt.metaKey,
					evt.buttons, evt.button, pressure,
					wheelDeltaX, wheelDeltaY, evt.relatedTarget !== null
				);

				// preventDefault() is called regardless of the result, because we cannot wait for the C# result.

				const isZooming = BrowserInputHelper.isBrowserZoomEnabled && evt instanceof WheelEvent && evt.ctrlKey;

				if (!isZooming) {
					evt.preventDefault();
				}

				return;
			}

			const result = BrowserPointerInputSource._exports.OnNativeEvent(
				this._source,
				event, //byte @event, // ONE of NativePointerEvent
				evt.timeStamp, //double timestamp,
				pointerType, //int deviceType, // ONE of _PointerDeviceType
				pointerId, //double pointerId, // Warning: This is a Number in JS, and it might be negative on safari for iOS
				evt.clientX, //double x,
				evt.clientY, //double y,
				evt.ctrlKey, //bool ctrl,
				evt.shiftKey, //bool shift,
				evt.altKey, //bool alt,
				evt.metaKey, //bool meta,
				evt.buttons, //int buttons,
				evt.button, //int buttonUpdate,
				pressure, //double pressure,
				wheelDeltaX, //double wheelDeltaX,
				wheelDeltaY, //double wheelDeltaY,
				evt.relatedTarget !== null //bool hasRelatedTarget)
			);

			// pointer events may have some side effects (like changing focus or opening a context menu on right clicking)
			// We blanket-disable all the native behaviour so we don't have to whack-a-mole all the edge cases.
			// We only allow wheel events with ctrl key pressed to allow zooming in/out when BrowserInputHelper.isBrowserZoomEnabled is true.
			const isZooming = BrowserInputHelper.isBrowserZoomEnabled && evt instanceof WheelEvent && evt.ctrlKey;
			if (result == HtmlEventDispatchResult.PreventDefault ||
				!isZooming) {
				evt.preventDefault();
			}
		}

		// WinUI works only with pixels, so line and page deltas are converted. A page is the size of the element that scrolls.
		private static getWheelDeltaInPixels(evt: WheelEvent, page: Element = document.documentElement): { x: number, y: number } {
			switch (evt.deltaMode) {
				case WheelEvent.DOM_DELTA_LINE: { // Actually this is supported only by FF
					const lineSize = BrowserPointerInputSource.wheelLineSize;
					return { x: evt.deltaX * lineSize, y: evt.deltaY * lineSize };
				}
				case WheelEvent.DOM_DELTA_PAGE:
					return { x: evt.deltaX * page.clientWidth, y: evt.deltaY * page.clientHeight };
				default:
					return { x: evt.deltaX, y: evt.deltaY };
			}
		}

		//#region WheelLineSize
		private static _wheelLineSize: number = undefined;
		private static get wheelLineSize(): number {
			// In web browsers, scroll might happen by pixels, line or page.
			// But WinUI works only with pixels, so we have to convert it before send the value to the managed code.
			// The issue is that there is no easy way get the "size of a line", instead we have to determine the CSS "line-height"
			// defined in the browser settings. 
			// https://stackoverflow.com/questions/20110224/what-is-the-height-of-a-line-in-a-wheel-event-deltamode-dom-delta-line
			if (this._wheelLineSize == undefined) {
				const el = document.createElement("div");
				el.style.fontSize = "initial";
				el.style.display = "none";
				document.body.appendChild(el);
				const fontSize = window.getComputedStyle(el).fontSize;
				document.body.removeChild(el);

				this._wheelLineSize = fontSize ? parseInt(fontSize) : 16; /* 16 = The current common default font size */

				// Based on observations, even if the event reports 3 lines (the settings of windows),
				// the browser will actually scroll of about 6 lines of text.
				this._wheelLineSize *= 2.0;
			}

			return this._wheelLineSize;
		}
		//#endregion

		//#region Helpers
		private static toHtmlPointerEvent(eventName: string): HtmlPointerEvent {
			switch (eventName) {
				case "pointerover":
					return HtmlPointerEvent.pointerover;
				case "pointerout":
					return HtmlPointerEvent.pointerout;
				case "pointerdown"	 :
					return HtmlPointerEvent.pointerdown;
				case "pointerup"	 :
					return HtmlPointerEvent.pointerup;
				case "pointercancel" :
					return HtmlPointerEvent.pointercancel;
				case "pointermove"	 :
					return HtmlPointerEvent.pointermove;
				case "wheel":
					return HtmlPointerEvent.wheel;
				default:
					return undefined;
			}
		}

		private static toPointerDeviceType(type: string): PointerDeviceType {
			switch (type) {
				case "touch":
					return PointerDeviceType.Touch;
				case "pen":
					// Note: As of 2019-11-28, once pen pressed events pressed/move/released are reported as TOUCH on Firefox
					//		 https://bugzilla.mozilla.org/show_bug.cgi?id=1449660
					return PointerDeviceType.Pen;
				case "mouse":
				default:
					return PointerDeviceType.Mouse;
			}
		}
		//#endregion
	}
}
