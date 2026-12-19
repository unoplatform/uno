namespace Uno.UI.NativeElementHosting {
	export class BrowserHtmlElement {
		private static clipPath: SVGPathElement;

		/** Native elements created with the BrowserHtmlElement class */
		private static nativeHandlersMap: { [id: string]: any } = {};

		private static dispatchEventNativeElementMethod: any;

		public static async initialize() {
			let anyModule = <any>window.Module;

			if (anyModule.getAssemblyExports !== undefined) {
				const browserExports = await anyModule.getAssemblyExports("Uno.UI");

				if ((<any>globalThis).Uno.UI.Runtime.WebAssemblyThreading.isThreadingEnabled()) {
					BrowserHtmlElement.dispatchEventNativeElementMethod = browserExports.Uno.UI.NativeElementHosting.BrowserHtmlElement.DispatchEventNativeElementMethodAsync;
				} else {
					BrowserHtmlElement.dispatchEventNativeElementMethod = browserExports.Uno.UI.NativeElementHosting.BrowserHtmlElement.DispatchEventNativeElementMethod;
				}
			} else {
				throw `BrowserHtmlElement: Unable to find dotnet exports`;
			}
		}

		public static setSvgClipPathForNativeElementHost(path: string, fillType: string) {
			if (!document.getElementById("unoNativeElementHostClipPath")) {
				const svgContainer = document.createElementNS("http://www.w3.org/2000/svg", "svg");
				svgContainer.setAttribute("width", "0");
				svgContainer.setAttribute("height", "0");
				const defs = document.createElementNS("http://www.w3.org/2000/svg", "defs");
				const clipPath = document.createElementNS("http://www.w3.org/2000/svg", "clipPath");
				clipPath.setAttribute("id", "unoNativeElementHostClipPath");
				this.clipPath = document.createElementNS("http://www.w3.org/2000/svg", "path");
				clipPath.appendChild(this.clipPath);
				defs.appendChild(clipPath);
				svgContainer.appendChild(defs);
				document.body.appendChild(svgContainer);
			}
			this.clipPath.setAttribute("d", path);
			this.clipPath.setAttribute("clip-rule", fillType);
		}

		public static setSvgClipPathForNativeElementHostAsync(path: string, fillType: string) : Promise<void> {
			BrowserHtmlElement.setSvgClipPathForNativeElementHost(path, fillType);
			return Promise.resolve();
		}

		private static getNativeElementHost(): HTMLElement {
			let nativeElementHost = document.getElementById("uno-native-element-host");
			if (!nativeElementHost) {
				nativeElementHost = document.createElement("div");
				nativeElementHost.id = "uno-native-element-host";
				nativeElementHost.style.position = "absolute";
				nativeElementHost.style.height = "100%";
				nativeElementHost.style.width = "100%";
				nativeElementHost.style.overflow = "hidden";
				nativeElementHost.style.clipPath = "url(#unoNativeElementHostClipPath)";
				let unoBody = document.getElementById("uno-body");
				// Before the second enable button, which is the app's last tab stop.
				unoBody.insertBefore(nativeElementHost, document.getElementById("uno-enable-accessibility-end"));
			}

			return nativeElementHost;
		}

		public static isNativeElement(content: string): boolean {
			for (let child of this.getNativeElementHost().children) {
				if (child.id === content) {
					return true;
				}
			}
			return false;
		}

		/** The managed UnoElementId of each attached element, keyed by element reference (not by the spoofable DOM id). */
		private static attachedElements = new WeakMap<HTMLElement, number>();

		private static onNativeElementFocusedMethod: (unoElementId: number) => void;
		private static onNativeElementBlurredMethod: (unoElementId: number) => void;

		/** The attached element whose iframe was reported focused, until this window gets focus back. */
		private static focusedIframeElementId: number | null = null;

		public static attachNativeElement(content: string, unoElementId: number) {
			let element = this.getElementOrThrow(content);
			element.hidden = false;

			BrowserHtmlElement.attachedElements.set(element, unoElementId);
			BrowserHtmlElement.ensureFocusListener();
		}

		public static detachNativeElement(content: string) {
			// A fling still running against this element would keep scrolling a ScrollViewer it is no
			// longer part of.
			Uno.UI.Runtime.BrowserPointerInputSource.cancelNativeScrollInertiaFor(content);

			let element = this.getElementOrThrow(content);
			element.hidden = true;

			BrowserHtmlElement.attachedElements.delete(element);
		}

		// The pointer events that move browser focus into a hosted element are left to the browser and never
		// reach XAML, so focus entering one is reported explicitly to move XAML focus along with it.
		private static ensureFocusListener() {
			if (BrowserHtmlElement.onNativeElementFocusedMethod) {
				return;
			}

			const exports = Uno.UI.Runtime.WebAssemblyWindowWrapper.getAssemblyExports().Uno.UI.Runtime.BrowserNativeElementHostingExtension;
			if (Uno.UI.Runtime.WebAssemblyThreading.isThreadingEnabled()) {
				BrowserHtmlElement.onNativeElementFocusedMethod = exports.OnNativeElementFocusedAsync;
				BrowserHtmlElement.onNativeElementBlurredMethod = exports.OnNativeElementBlurredAsync;
			} else {
				BrowserHtmlElement.onNativeElementFocusedMethod = exports.OnNativeElementFocused;
				BrowserHtmlElement.onNativeElementBlurredMethod = exports.OnNativeElementBlurred;
			}

			document.addEventListener("focusin", evt => {
				const unoElementId = BrowserHtmlElement.findAttachedElementId(evt.target);
				if (unoElementId !== null) {
					BrowserHtmlElement.onNativeElementFocusedMethod(unoElementId);
				}
			}, { capture: true });

			// Focus moving within the same hosted element isn't a loss.
			document.addEventListener("focusout", evt => {
				const unoElementId = BrowserHtmlElement.findAttachedElementId(evt.target);
				if (unoElementId !== null && BrowserHtmlElement.findAttachedElementId(evt.relatedTarget) !== unoElementId) {
					BrowserHtmlElement.onNativeElementBlurredMethod(unoElementId);
				}
			}, { capture: true });

			// Focus moving into an iframe raises no focusin in this document, only a blur of this window,
			// with the iframe already active. Focus leaving it again only raises a focus of this window.
			window.addEventListener("blur", evt => {
				if (evt.target === window && document.activeElement instanceof HTMLIFrameElement) {
					const unoElementId = BrowserHtmlElement.findAttachedElementId(document.activeElement);
					if (unoElementId !== null) {
						BrowserHtmlElement.focusedIframeElementId = unoElementId;
						BrowserHtmlElement.onNativeElementFocusedMethod(unoElementId);
					}
				}
			}, { capture: true });

			window.addEventListener("focus", evt => {
				const unoElementId = BrowserHtmlElement.focusedIframeElementId;
				if (evt.target === window && unoElementId !== null) {
					BrowserHtmlElement.focusedIframeElementId = null;
					if (BrowserHtmlElement.findAttachedElementId(document.activeElement) !== unoElementId) {
						BrowserHtmlElement.onNativeElementBlurredMethod(unoElementId);
					}
				}
			}, { capture: true });
		}

		private static findAttachedElementId(target: EventTarget | null): number | null {
			const hostElement = document.getElementById("uno-native-element-host");
			if (!hostElement) {
				return null;
			}

			let node = target as Node | null;
			while (node) {
				if (node.parentNode === hostElement) {
					return node instanceof HTMLElement
						? BrowserHtmlElement.attachedElements.get(node) ?? null
						: null;
				}

				node = node.parentNode ?? (node.getRootNode() instanceof ShadowRoot ? (node.getRootNode() as ShadowRoot).host : null);
			}

			return null;
		}

		public static arrangeNativeElement(content: string, x: number, y: number, width: number, height: number) {
			let element = this.getElementOrThrow(content);
			element.style.position = "absolute"
			element.style.left = `${x}px`;
			element.style.top = `${y}px`;
			element.style.width = `${width}px`;
			element.style.height = `${height}px`;
		}

		public static changeNativeElementOpacity(content: string, opacity: number) {
			let element = this.getElementOrThrow(content);
			element.style.opacity = opacity.toString();
		}

		public static createHtmlElement(id: string, tagName: string) {
			let element = document.createElement(tagName);
			element.id = id;
			element.hidden = true;
			this.getNativeElementHost().appendChild(element);
		}

		public static disposeHtmlElement(id: string) {
			this.getElementOrThrow(id).remove();
		}

		public static setZIndex(id: string, zIndex: number) {
			let element = this.getElementOrThrow(id);
			element.style.zIndex = zIndex.toString();
		}

		public static createSampleComponent(parentId: string, text: string) {
			let element = this.getElementOrThrow(parentId);

			let btn = document.createElement("button");
			btn.textContent = text;
			btn.style.display = "inline-block";
			btn.style.width = "100%";
			btn.style.height = "100%";
			btn.style.backgroundColor = "#ff69b4"; /* Hot pink */
			btn.style.color = "white";

			element.appendChild(btn);
			element.addEventListener("pointerdown", _ => alert(`button ${text} clicked`));
		}

		public static setStyleString(elementId: string, name: string, value: string) {
			const element = this.getElementOrThrow(elementId);

			element.style.setProperty(name, value);
		}

		public static resetStyle(elementId: string, names: string[]) {
			const element = this.getElementOrThrow(elementId);

			for (const name of names) {
				element.style.setProperty(name, "");
			}
		}

		public static setClasses(elementId: string, cssClassesList: string[], classIndex: number) {
			const element = this.getElementOrThrow(elementId);

			for (let i = 0; i < cssClassesList.length; i++) {
				if (i === classIndex) {
					element.classList.add(cssClassesList[i]);
				} else {
					element.classList.remove(cssClassesList[i]);
				}
			}
		}

		public static setUnsetCssClasses(elementId: string, classesToUnset: string[]) {
			const element = this.getElementOrThrow(elementId);

			classesToUnset.forEach(c => {
				element.classList.remove(c);
			});
		}

		public static setAttribute(elementId: string, name: string, value: string) {
			const element = this.getElementOrThrow(elementId);

			element.setAttribute(name, value);
		}

		public static getAttribute(elementId: string, name: string) {
			const element = this.getElementOrThrow(elementId);

			return element.getAttribute(name);
		}

		public static removeAttribute(elementId: string, name: string) {
			const element = this.getElementOrThrow(elementId);

			element.removeAttribute(name);
		}

		public static setContentHtml(elementId: string, html: string) {
			const element = this.getElementOrThrow(elementId);

			element.innerHTML = html;
		}

		/**
		 * Input policies of the hosted elements, keyed by element reference.
		 * The map - not the DOM attribute - is the source of truth: hosted HTML is app- or third-party-supplied
		 * and could otherwise carry a data-uno-native-input-policy attribute of its own to opt itself in.
		 * The attribute is still written because uno.css keys the touch-action override off it.
		 */
		private static inputPolicies = new WeakMap<HTMLElement, { policy: number, unoElementId: number }>();

		public static setInputPolicy(elementId: string, unoElementId: number, value: number) {
			const element = this.getElementOrThrow(elementId);
			BrowserHtmlElement.inputPolicies.set(element, { policy: value, unoElementId: unoElementId });
			element.dataset.unoNativeInputPolicy = value.toString();
		}

		/** Returns the policy registered by managed code for this exact element, or null if it has none. */
		public static getInputPolicy(element: HTMLElement): { policy: number, unoElementId: number } | null {
			return BrowserHtmlElement.inputPolicies.get(element) ?? null;
		}

		public static registerNativeHtmlEvent(owner: any, elementId: string, eventName: string, managedHandler: string) {
			const element = this.getElementOrThrow(elementId);

			if (!BrowserHtmlElement.dispatchEventNativeElementMethod) {
				throw `BrowserHtmlElement: The initialize method has not been called`;
			}

			const eventHandler = (event: Event) => {
				BrowserHtmlElement.dispatchEventNativeElementMethod(owner, eventName, managedHandler, event);
			};

			// Register the handler using a string representation of the managed handler
			// the managed representation assumes that the string contains a unique id.
			BrowserHtmlElement.nativeHandlersMap["" + managedHandler] = eventHandler;

			element.addEventListener(eventName, eventHandler);
		}

		public static unregisterNativeHtmlEvent(elementId: string, eventName: string, managedHandler: any) {
			const element = this.getElementOrThrow(elementId);

			if (!BrowserHtmlElement.dispatchEventNativeElementMethod) {
				throw `BrowserHtmlElement: The initialize method has not been called`;
			}

			const key = "" + managedHandler;
			const eventHandler = BrowserHtmlElement.nativeHandlersMap[key];
			if (eventHandler) {
				element.removeEventListener(eventName, eventHandler);
				delete BrowserHtmlElement.nativeHandlersMap[key];
			}
		}

		public static invokeJS(command: string): string {
			return String(eval(command) || "");
		}

		public static async invokeAsync(command: string): Promise<string> {
			// Preseve the original emscripten marshalling semantics
			// to always return a valid string.
			var result = await eval(command);

			return String(result || "");

		}

		/**
		 * Returns the element with the given id, or throws an error if not found.
		 */
		private static getElementOrThrow(id: string): HTMLElement {
			const element = document.getElementById(id);
			if (!element) {
				throw new Error(`BrowserHtmlElement: Element with id '${id}' not found.`);
			}
			return element as HTMLElement;
		}
	}
}
