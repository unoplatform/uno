namespace Uno.UI.Runtime {
	export class BrowserInvisibleTextBoxViewExtension {
		private static _exports: any;
		private static _imeExports: any;
		private static readonly isMacOS = navigator?.platform.toUpperCase().includes('MAC') ?? false;

		// iOS WebKit scrolls the page to reveal the focused editable, on focus and on every keyboard frame
		// change. The page is position:fixed, so that scroll pans the whole canvas and shifts hit-testing by
		// the same amount. Off-screen there is nothing to reveal; the TextBox draws its own caret, selection
		// and grippers, so the input's position and size are unused there.
		// A getter, so this class doesn't depend on the order the runtime scripts are emitted in.
		private static get keepsInputOffscreen(): boolean {
			return BrowserInputHelper.isIOS;
		}
		private static readonly offscreenTop = "-10000px";

		// The InputPane drives the bring-into-view of the focused TextBox; the browser's own scroll-to-focus
		// would only pan the visual viewport (see keepsInputOffscreen).
		private static readonly focusOptions: FocusOptions = { preventScroll: true };
		private static inputElement: HTMLInputElement | HTMLTextAreaElement | null;

		// Issue-1 trailing-click guard state (see installTrailingClickGuard).
		private static swallowNextCanvasClick: boolean;
		private static lastPointerType: string;

		// Set while a managed-initiated blur/detach is in progress so the input's own blur
		// listener doesn't report it back to the FocusManager (that would be redundant and
		// could clear focus on the wrong TextBox during a focus switch). Genuine, browser-
		// initiated blurs happen with this false and ARE reported (see OnNativeBlur).
		private static suppressBlurNotification: boolean;

		// Visual handle of the TextBox that currently owns the shared input, so a stale managed
		// blur from a TextBox that already lost it cannot detach its successor's input.
		private static currentHandle: number = 0;

		// Bumped by focus()/detachCore() to supersede the deferred detach scheduled by blur():
		// a blur immediately followed by a focus is a TextBox-to-TextBox move, and detaching
		// would needlessly dismiss the soft keyboard (see blur).
		private static detachGeneration: number = 0;
		private static acceptsReturn: boolean;
		private static isComposing: boolean;
		// Set once the composition changes the text: Gboard marks an existing word as composing (to offer
		// corrections) without editing it, and the TextBox must not treat that word as new composition text.
		private static isCompositionReported: boolean;
		private static compositionText: string = "";
		private static compositionStart: number = 0;
		private static pendingCompositionStart: number = -1;
		// The TextBox's text, set while the browser owns the value during a composition (see setText).
		private static pendingText: string | null = null;
		// The input's value as last synced with the TextBox, either way. A commit the browser applied without an input
		// event yet leaves the value ahead of it.
		private static syncedValue: string | null = null;
		// Counts the UI thread's writes to the focused input (text, selection), by the TextBox or by accessibility for
		// the semantic input. A notification queued for the UI thread carries the count it was taken at, so the TextBox
		// can tell it is behind one of them (see getSelectionState).
		private static pushGeneration: number = 0;
		// The presses of Enter that are down, by the code of their key ("" for an event that has none, as a
		// soft keyboard's), so that each is raised once: those whose keydown was seen as Enter's (the ones
		// BrowserKeyboardInputSource tells the key of are raised by it), and those the line break raised,
		// release included. A press can outlive the input it started on (a handler moving focus off it),
		// so an entry lasts until the keyup of its key, wherever that goes, or its next keydown. A keyup that
		// never comes (the page losing focus while the key is down) leaves the entry until that keydown; a
		// keyup of the key that comes before it, with no keydown of its own, is taken for the lost one.
		private static enterKeyDowns = new Set<string>();
		private static enterLineBreaks = new Set<string>();
		// The code of the last keydown when it can be Enter's: the line break that follows is that key's.
		private static lastKeyDownEnterCode: string = "";
		// Whether BrowserKeyboardInputSource raised the last keydown as Enter's by its key, as it has no code.
		private static lastKeyDownNamedEnter: boolean;
		// Whether a press of Enter without a code (a soft keyboard's) was released, with no keydown of Enter and no end
		// of a composition since (the Enter that ends one is released after it). Gboard showing its keys sends its own
		// Enter on a hardware keyboard's keydown, and passes the hardware keyup on when the key is released, after any
		// key pressed meanwhile: a keyup of Enter that has a code and comes then, with no press of the key down, is that
		// press released again.
		private static softEnterReleased: boolean;
		// Whether that release was the input's last key event, with no keydown since: a keyup of Enter without a code
		// that comes then (an injected hardware key's) is that press released again too.
		private static softEnterReleasedLast: boolean;
		// The codes of the keys whose press an IME took (to compose, pick a candidate, commit or cancel), until their
		// release, which is the IME's too: the confirming Enter's comes after compositionend, as a plain Enter.
		private static imeKeyDowns = new Set<string>();
		// Whether a composition ended on the focused text input since the last keydown or the release of a key the IME
		// took: WebKit sends the key that commits it then.
		private static imeCompositionEndedSinceKeyDown: boolean;
		private static compositionGeneration: number = 0;

		private static waitingAsyncOnSelectionChange: boolean;
		private static waitingSelectionValue: string;
		private static nextSelectionStart: number;
		private static nextSelectionEnd: number;
		private static nextSelectionDirection: "forward" | "backward" | "none";

		// Single ordered chain for all JS→managed text interop in MT mode.
		// Guarantees callbacks reach managed code in the exact order the browser dispatched the events.
		// Not used in ST mode.
		private static interopQueue: Promise<any> = Promise.resolve();

		// Android soft keyboards report all key events with keyCode 229 ("Unidentified").
		// Text changes are synced via the oninput handler instead.
		private static readonly ANDROID_IME_KEYCODE = 229;

		public static getNativePasteSourceLimit(): number {
			BrowserInvisibleTextBoxViewExtension.initialize();
			return BrowserInvisibleTextBoxViewExtension._exports.GetNativePasteSourceLimit();
		}

		public static onNativePaste(source: string): void {
			BrowserInvisibleTextBoxViewExtension.initialize();
			BrowserInvisibleTextBoxViewExtension._exports.OnNativePaste(source);
		}

		public static onNativePasteAsync(source: string): void {
			BrowserInvisibleTextBoxViewExtension.initialize();
			BrowserInvisibleTextBoxViewExtension.enqueue(async () => {
				const sourceLimit = await BrowserInvisibleTextBoxViewExtension._exports.GetNativePasteSourceLimitAsync();

				await BrowserInvisibleTextBoxViewExtension._exports.OnNativePasteAsync(
					source.length > sourceLimit ? source.substring(0, sourceLimit) : source);
			});
		}

		public static initialize() {
			if (BrowserInvisibleTextBoxViewExtension._exports == undefined) {
				const browserExports = WebAssemblyWindowWrapper.getAssemblyExports();

				BrowserInvisibleTextBoxViewExtension._exports = browserExports.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension;
				BrowserInvisibleTextBoxViewExtension._imeExports = browserExports.Uno.UI.Runtime.WasmImeTextBoxExtension;

				BrowserInvisibleTextBoxViewExtension.installTrailingClickGuard();

				document.onselectionchange = () => {
					const input = document.activeElement;
					if (input instanceof HTMLInputElement || input instanceof HTMLTextAreaElement) {
						const restoresSelection = BrowserInvisibleTextBoxViewExtension.waitingAsyncOnSelectionChange
							&& BrowserInvisibleTextBoxViewExtension.isAssignedValueCaret(input);
						BrowserInvisibleTextBoxViewExtension.waitingAsyncOnSelectionChange = false;
						if (restoresSelection) {
							input.setSelectionRange(BrowserInvisibleTextBoxViewExtension.nextSelectionStart, BrowserInvisibleTextBoxViewExtension.nextSelectionEnd, BrowserInvisibleTextBoxViewExtension.nextSelectionDirection);
							return;
						}

						const [start, length] = BrowserInvisibleTextBoxViewExtension.selectionOf(input);
						if (WebAssemblyThreading.isThreadingEnabled()) {
							// Runs later on the UI thread; carries the write count so a notification older than a TextBox write is dropped.
							const generation = BrowserInvisibleTextBoxViewExtension.pushGeneration;
							BrowserInvisibleTextBoxViewExtension.enqueue(() => BrowserInvisibleTextBoxViewExtension._exports.OnSelectionChangedAsync(start, length, generation));
						} else {
							BrowserInvisibleTextBoxViewExtension._exports.OnSelectionChanged(start, length);
						}
					}
				}
			}
		}

		public static enqueue(work: () => any): void {
			// catch() keeps the chain alive if one notification rejects.
			BrowserInvisibleTextBoxViewExtension.interopQueue =
				BrowserInvisibleTextBoxViewExtension.interopQueue.then(work).catch(() => { });
		}

		// Resolves once the UI thread has applied every queued notification, including those a notification queues.
		public static async whenInteropIdle(): Promise<void> {
			let tail: Promise<any>;
			do {
				tail = BrowserInvisibleTextBoxViewExtension.interopQueue;
				await tail;
			} while (tail !== BrowserInvisibleTextBoxViewExtension.interopQueue);
		}

		private static selectionOf(input: HTMLInputElement | HTMLTextAreaElement): [number, number] {
			const backward = input.selectionDirection == "backward";
			const start = backward ? input.selectionEnd : input.selectionStart;
			const length = backward ? input.selectionStart - input.selectionEnd : input.selectionEnd - input.selectionStart;
			return [start, length];
		}

		// [pushGeneration, start, length] of the focused input (the hidden one, or the semantic one under
		// accessibility), or empty. The UI thread applies the input's notifications later than the browser
		// sends them, and may have written to the input in between.
		public static getSelectionState(): number[] {
			const input = BrowserInvisibleTextBoxViewExtension.focusedInput();
			if (input == null) {
				return [];
			}
			const [start, length] = BrowserInvisibleTextBoxViewExtension.selectionOf(input);
			return [BrowserInvisibleTextBoxViewExtension.pushGeneration, start, length];
		}

		private static focusedInput(): HTMLInputElement | HTMLTextAreaElement | null {
			const active = document.activeElement;
			return active instanceof HTMLInputElement || active instanceof HTMLTextAreaElement ? active : null;
		}

		// Counts a write to the focused semantic input: like the hidden input's, it raises its own selectionchange.
		public static countFocusedInputWrite(input: HTMLInputElement | HTMLTextAreaElement): void {
			if (document.activeElement === input) {
				BrowserInvisibleTextBoxViewExtension.pushGeneration++;
			}
		}

		public static getValue(): string {
			return (BrowserInvisibleTextBoxViewExtension.focusedInput() ?? BrowserInvisibleTextBoxViewExtension.inputElement)?.value ?? "";
		}

		// Assigning the value moves the caret to its end, which the pending restore undoes. Chrome fires no
		// selectionchange for that, so the restore can still be pending when the user or the IME moves on.
		private static isAssignedValueCaret(input: HTMLInputElement | HTMLTextAreaElement) {
			const end = input.value.length;
			return input.value === BrowserInvisibleTextBoxViewExtension.waitingSelectionValue
				&& input.selectionStart === end
				&& input.selectionEnd === end;
		}

		// A modified deletion (Shift+Delete cuts in Chromium) keeps going through the TextBox.
		private static isSoftKeyboardDeletion(ev: KeyboardEvent) {
			return ev.code === ""
				&& (ev.key === "Backspace" || ev.key === "Delete")
				&& !ev.ctrlKey && !ev.altKey && !ev.metaKey && !ev.shiftKey;
		}

		// Neutralizes the touch-only, WebKit-internal race that dismisses the soft keyboard right
		// after a TextBox tap (see swallowNextCanvasClick). Uno already preventDefaults pointer
		// events, but per the Pointer Events spec that does NOT suppress the compatibility
		// mouse events touch browsers synthesize, so the trailing mousedown still reaches the
		// canvas and blurs #uno-input. We can't preventDefault it from the pointer path, so we
		// intercept the mouse event itself, scoped to a touch/pen tap that focused the input or landed
		// while it was focused.
		private static installTrailingClickGuard() {
			// Every new pointer gesture re-decides the flag, so only the mouse events synthesized from
			// a tap the guard covers are ever swallowed. Also records the pointer
			// type: the bug is exclusive to touch/pen, where the compat mousedown is deferred until
			// after focus. With a mouse, mousedown precedes focus, so there is nothing to guard.
			document.addEventListener("pointerdown", (ev: PointerEvent) => {
				BrowserInvisibleTextBoxViewExtension.lastPointerType = ev.pointerType;
				// A touch while the input already has focus (a tap that moves the caret in the focused TextBox)
				// gets the same deferred compat mousedown, which blurs the input and dismisses the keyboard, so
				// every other tap would close it. No focusin fires to arm the guard for that tap: arm it here.
				// A tap that moves focus elsewhere is still honored, since managed code blurs the input itself.
				BrowserInvisibleTextBoxViewExtension.swallowNextCanvasClick =
					(ev.pointerType === "touch" || ev.pointerType === "pen")
					&& document.activeElement?.id === UnoDomIds.input;
			}, { capture: true });

			// focusin bubbles (unlike focus), so a single document-level listener catches the
			// invisible input regardless of when it is (re)created.
			document.addEventListener("focusin", (ev: FocusEvent) => {
				const target = ev.target as HTMLElement;
				if (target?.id === UnoDomIds.input
					&& (BrowserInvisibleTextBoxViewExtension.lastPointerType === "touch"
						|| BrowserInvisibleTextBoxViewExtension.lastPointerType === "pen")) {
					BrowserInvisibleTextBoxViewExtension.swallowNextCanvasClick = true;
				}
			}, { capture: true });

			const swallow = (ev: Event) => {
				if (BrowserInvisibleTextBoxViewExtension.swallowNextCanvasClick
					&& (ev.target as HTMLElement)?.id === UnoDomIds.canvas) {
					ev.preventDefault();
					ev.stopImmediatePropagation();
					BrowserInvisibleTextBoxViewExtension.swallowNextCanvasClick = false;
				}
			};
			document.addEventListener("mousedown", swallow, { capture: true });
			document.addEventListener("click", swallow, { capture: true });
		}

		private static createInput(isPasswordBox: boolean, text: string, acceptsReturn: boolean, inputMode: string, enterKeyHint: string) {
			BrowserInvisibleTextBoxViewExtension.acceptsReturn = acceptsReturn;
			// A previous input may have been removed mid-composition without a compositionend;
			// never carry that state over to a fresh element.
			BrowserInvisibleTextBoxViewExtension.resetComposition();
			const input = document.createElement(acceptsReturn && !isPasswordBox ? "textarea" : "input");
			// The keydown/keyup handlers capture acceptsReturn by closure; record it so canRetarget
			// only reuses the element when the captured behavior still matches.
			(input as any).__unoAcceptsReturn = acceptsReturn;
			if (isPasswordBox) {
				(input as HTMLInputElement).type = "password";
				input.autocomplete = "current-password";
			}

			input.id = UnoDomIds.input;
			input.dataset.unoAcceptsReturn = acceptsReturn ? "true" : "false";
			input.tabIndex = -1;
			input.spellcheck = false;
			input.style.whiteSpace = "pre-wrap";
			input.style.position = "absolute";
			input.style.padding = "0px";
			input.style.opacity = "0";
			input.style.color = "transparent";
			input.style.background = "transparent";
			input.style.caretColor = "transparent";
			input.style.outline = "none";
			input.style.border = "none";
			input.style.resize = "none";
			input.style.textShadow = "none";
			input.style.overflow = "hidden";
			input.style.pointerEvents = "none";
			input.style.zIndex = "99";
			// Placed before focus() so WebKit never sees an on-screen rect to reveal. Only top goes off-screen:
			// a negative left would be scrollable overflow in a right-to-left document.
			input.style.top = BrowserInvisibleTextBoxViewExtension.keepsInputOffscreen ? BrowserInvisibleTextBoxViewExtension.offscreenTop : "0px";
			input.style.left = "0px";
			input.value = text;
			BrowserInvisibleTextBoxViewExtension.pushGeneration++;

			input.setAttribute("inputmode", inputMode);
			input.setAttribute("enterkeyhint", enterKeyHint);

			let activeCompositionGeneration = 0;
			// A replaced input, or a composition superseded by invalidateComposition, must not reach the TextBox that
			// now owns the shared input.
			const isActiveComposition = () => input === BrowserInvisibleTextBoxViewExtension.inputElement
				&& activeCompositionGeneration === BrowserInvisibleTextBoxViewExtension.compositionGeneration;

			// The input's value is the source of truth for the text, composition included: browsers apply the
			// composition to the value themselves, and event order around compositionend varies by browser.
			input.oninput = ev => {
				let input = ev.target as HTMLInputElement;
				if (input !== BrowserInvisibleTextBoxViewExtension.inputElement) {
					// A replaced input would push its text into the TextBox that now owns the shared input.
					return;
				}
				if (BrowserInvisibleTextBoxViewExtension.isComposing && isActiveComposition()) {
					BrowserInvisibleTextBoxViewExtension.syncCompositionFromInput(input);
				} else {
					BrowserInvisibleTextBoxViewExtension.syncTextFromInput(input);
				}
			};

			if (WebAssemblyThreading.isThreadingEnabled()) {
				input.onpaste = ev => {
					ev.preventDefault();

					BrowserInvisibleTextBoxViewExtension.onNativePasteAsync(ev.clipboardData.getData("text"));
				};

				input.addEventListener("blur", (ev: FocusEvent) => {
					if (BrowserInvisibleTextBoxViewExtension.suppressBlurNotification
						|| BrowserInvisibleTextBoxViewExtension.isMovingToOwnSemanticInput(ev)) {
						return;
					}

					// Captured now: by the time the UI thread applies it, another TextBox may own the input.
					const ownerHandle = BrowserInvisibleTextBoxViewExtension.currentHandle;
					BrowserInvisibleTextBoxViewExtension.enqueue(() => BrowserInvisibleTextBoxViewExtension._exports.OnNativeBlurAsync(ownerHandle));
				});

				// See below.
				input.addEventListener("beforeinput", (ev: InputEvent) => {
					if ((ev.inputType === "insertLineBreak" || ev.inputType === "insertParagraph") && !BrowserInvisibleTextBoxViewExtension.acceptsReturn) {
						ev.preventDefault();

						// The line break the browser sets out to insert for a keydown BrowserKeyboardInputSource
						// raised is not another press of the key.
						const enterCode = BrowserInvisibleTextBoxViewExtension.lastKeyDownEnterCode;
						const raisedByKeyDown = enterCode === ""
							? BrowserInvisibleTextBoxViewExtension.lastKeyDownNamedEnter
							: BrowserInvisibleTextBoxViewExtension.enterKeyDowns.has(enterCode);
						BrowserInvisibleTextBoxViewExtension.lastKeyDownEnterCode = "";
						BrowserInvisibleTextBoxViewExtension.lastKeyDownNamedEnter = false;
						if (!raisedByKeyDown) {
							BrowserInvisibleTextBoxViewExtension.enterLineBreaks.add(enterCode);
							BrowserInvisibleTextBoxViewExtension.enqueue(() => BrowserInvisibleTextBoxViewExtension._exports.OnEnterKeyPressedAsync());
						}
					}
				});
			} else {
				input.onpaste = ev => {
					const source = ev.clipboardData.getData("text");
					const sourceLimit = BrowserInvisibleTextBoxViewExtension._exports.GetNativePasteSourceLimit();
					BrowserInvisibleTextBoxViewExtension._exports.OnNativePaste(
						source.length > sourceLimit ? source.substring(0, sourceLimit) : source);
					ev.preventDefault();
				};

				// C# drives focus one-way (StartEntry/EndEntry call focus()/blur()), so a blur the
				// browser initiates on its own — e.g. tapping outside, or the touch-synthesized
				// mousedown in issue 1 — is otherwise invisible to the FocusManager and LostFocus
				// never fires. Report only those; managed-initiated blurs set suppressBlurNotification.
				input.addEventListener("blur", (ev: FocusEvent) => {
					if (BrowserInvisibleTextBoxViewExtension.suppressBlurNotification
						|| BrowserInvisibleTextBoxViewExtension.isMovingToOwnSemanticInput(ev)) {
						return;
					}
					BrowserInvisibleTextBoxViewExtension._exports.OnNativeBlur();
				});

				// Handle Enter key from Android virtual keyboards which don't fire keydown events.
				// Android keyboards typically fire beforeinput with inputType "insertLineBreak" or "insertParagraph" instead.
				input.addEventListener("beforeinput", (ev: InputEvent) => {
					if ((ev.inputType === "insertLineBreak" || ev.inputType === "insertParagraph") && !BrowserInvisibleTextBoxViewExtension.acceptsReturn) {
						ev.preventDefault();

						// The line break the browser sets out to insert for a keydown BrowserKeyboardInputSource
						// raised is not another press of the key.
						const enterCode = BrowserInvisibleTextBoxViewExtension.lastKeyDownEnterCode;
						const raisedByKeyDown = enterCode === ""
							? BrowserInvisibleTextBoxViewExtension.lastKeyDownNamedEnter
							: BrowserInvisibleTextBoxViewExtension.enterKeyDowns.has(enterCode);
						BrowserInvisibleTextBoxViewExtension.lastKeyDownEnterCode = "";
						BrowserInvisibleTextBoxViewExtension.lastKeyDownNamedEnter = false;
						if (!raisedByKeyDown) {
							BrowserInvisibleTextBoxViewExtension.enterLineBreaks.add(enterCode);
							BrowserInvisibleTextBoxViewExtension._exports.OnEnterKeyPressed();
						}
					}
				});
			}

			BrowserInvisibleTextBoxViewExtension.attachTextInputKeyHandlers(input, acceptsReturn);

			input.addEventListener("compositionstart", () => {
				if (input !== BrowserInvisibleTextBoxViewExtension.inputElement) {
					return;
				}
				activeCompositionGeneration = ++BrowserInvisibleTextBoxViewExtension.compositionGeneration;
				BrowserInvisibleTextBoxViewExtension.resetComposition();
				// The IME now drives the selection; a restore pending from an earlier value assignment is stale.
				BrowserInvisibleTextBoxViewExtension.waitingAsyncOnSelectionChange = false;
				BrowserInvisibleTextBoxViewExtension.isComposing = true;
				BrowserInvisibleTextBoxViewExtension.compositionStart = input.selectionStart ?? 0;
				BrowserInvisibleTextBoxViewExtension.syncedValue = input.value;
			});

			input.addEventListener("compositionupdate", (ev: CompositionEvent) => {
				if (!isActiveComposition()) {
					return;
				}
				BrowserInvisibleTextBoxViewExtension.compositionText = ev.data ?? "";
				// Chromium selects the range the composition replaces before dispatching this event, which locates a
				// re-composed word; reportComposition validates it against the applied text.
				if (input.selectionStart !== null && input.selectionEnd !== null) {
					BrowserInvisibleTextBoxViewExtension.pendingCompositionStart = Math.min(input.selectionStart, input.selectionEnd);
				}
			});

			input.addEventListener("compositionend", (ev: CompositionEvent) => {
				if (!isActiveComposition()) {
					return;
				}
				// Firefox dispatches the commit's input event after compositionend. The committed value still belongs
				// to the composition: the TextBox ends it with its final text, and RichEditBox keeps one undo step.
				if (input.value !== BrowserInvisibleTextBoxViewExtension.syncedValue) {
					BrowserInvisibleTextBoxViewExtension.syncCompositionFromInput(input);
				}

				const wasReported = BrowserInvisibleTextBoxViewExtension.isCompositionReported;
				const textDiffers = BrowserInvisibleTextBoxViewExtension.pendingText !== null;
				BrowserInvisibleTextBoxViewExtension.resetComposition();
				if (wasReported) {
					const data = ev.data;
					if (WebAssemblyThreading.isThreadingEnabled()) {
						BrowserInvisibleTextBoxViewExtension.enqueue(() => data.length > 0
							? BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionCompletedAsync(data)
							: BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionCanceledAsync());
					} else if (data.length > 0) {
						BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionCompleted(data);
					} else {
						BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionCanceled();
					}
				}
				if (textDiffers) {
					// The TextBox re-applies its edits (a TextChanging filter, MaxLength) to the committed value and
					// pushes the result to the input.
					BrowserInvisibleTextBoxViewExtension.syncTextFromInput(input);
				}
			});

			document.body.appendChild(input);
			BrowserInvisibleTextBoxViewExtension.inputElement = input;
		}

		// Tells the TextBox which part of the input's value is being composed. The composition is applied to the
		// value by the browser and synced as text, so this only places the composition range (and its underline).
		private static reportComposition(input: HTMLInputElement | HTMLTextAreaElement) {
			const text = BrowserInvisibleTextBoxViewExtension.compositionText;
			if (!BrowserInvisibleTextBoxViewExtension.isCompositionReported && text.length === 0) {
				return;
			}

			const value = input.value;
			const caret = input.selectionStart ?? value.length;
			const pending = BrowserInvisibleTextBoxViewExtension.pendingCompositionStart;
			BrowserInvisibleTextBoxViewExtension.pendingCompositionStart = -1;
			const known = BrowserInvisibleTextBoxViewExtension.compositionStart;
			// Outside Chromium the selection may not mark the replaced range, and repeated text could match it, so a
			// composition keeps the start it was first reported at.
			const candidates = BrowserInvisibleTextBoxViewExtension.isCompositionReported
				? [known, pending, caret - text.length]
				: [pending, known, caret - text.length];
			const start = candidates.find(s => s >= 0 && value.startsWith(text, s)) ?? Math.min(known, value.length);
			BrowserInvisibleTextBoxViewExtension.compositionStart = start;

			const starts = !BrowserInvisibleTextBoxViewExtension.isCompositionReported;
			BrowserInvisibleTextBoxViewExtension.isCompositionReported = true;
			const cursorPosition = Math.max(0, Math.min(caret - start, text.length));
			if (WebAssemblyThreading.isThreadingEnabled()) {
				BrowserInvisibleTextBoxViewExtension.enqueue(async () => {
					if (starts) {
						await BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionStartedAsync();
					}
					await BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionUpdatedAsync(text, cursorPosition, start);
				});
			} else {
				if (starts) {
					BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionStarted();
				}
				BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionUpdated(text, cursorPosition, start);
			}
		}

		private static syncCompositionFromInput(input: HTMLInputElement | HTMLTextAreaElement) {
			// Before the text sync, so the TextBox knows the change belongs to the composition.
			BrowserInvisibleTextBoxViewExtension.reportComposition(input);
			BrowserInvisibleTextBoxViewExtension.syncTextFromInput(input);
		}

		private static syncTextFromInput(input: HTMLInputElement | HTMLTextAreaElement) {
			BrowserInvisibleTextBoxViewExtension.syncedValue = input.value;
			const [start, length] = BrowserInvisibleTextBoxViewExtension.selectionOf(input);
			if (WebAssemblyThreading.isThreadingEnabled()) {
				const value = input.value;
				const generation = BrowserInvisibleTextBoxViewExtension.pushGeneration;
				BrowserInvisibleTextBoxViewExtension.enqueue(() => BrowserInvisibleTextBoxViewExtension._exports.OnInputTextChangedAsync(value, start, length, generation));
			} else {
				BrowserInvisibleTextBoxViewExtension._exports.OnInputTextChanged(input.value, start, length);
			}
		}

		// Every composition field except compositionGeneration, which superseded composition events are checked against.
		private static resetComposition() {
			BrowserInvisibleTextBoxViewExtension.isComposing = false;
			BrowserInvisibleTextBoxViewExtension.isCompositionReported = false;
			BrowserInvisibleTextBoxViewExtension.compositionText = "";
			BrowserInvisibleTextBoxViewExtension.pendingCompositionStart = -1;
			BrowserInvisibleTextBoxViewExtension.pendingText = null;
		}

		// A textarea normalizes line breaks to \n, and an input strips them.
		private static asInputValue(input: HTMLInputElement | HTMLTextAreaElement, text: string) {
			return input instanceof HTMLTextAreaElement ? text.replace(/\r\n?/g, "\n") : text.replace(/[\r\n]/g, "");
		}

		private static isEnterKeyEvent(ev: KeyboardEvent): boolean {
			return ev.key === "Enter" || ev.keyCode === 13 || ev.code === "Enter" || ev.code === "NumpadEnter";
		}

		// The code BrowserKeyboardInputSource tells Enter by, or "" for an event that has none of them.
		private static enterCodeOf(ev: KeyboardEvent): string {
			return ev.code === "Enter" || ev.code === "NumpadEnter" ? ev.code : "";
		}

		// Whether BrowserKeyboardInputSource raises the event as Enter's: by its code, or by its key when it has no
		// code (a soft keyboard's Enter).
		private static isEnterForKeyboardSource(ev: KeyboardEvent): boolean {
			return BrowserInvisibleTextBoxViewExtension.enterCodeOf(ev) !== "" || (ev.code === "" && ev.key === "Enter");
		}

		// Called by BrowserKeyboardInputSource for a keydown that reached the document. It raises the one
		// it tells Enter by, so the press is recorded here too: it may have started off the
		// TextBox inputs, and whatever an earlier press of the key left behind is over.
		public static onKeyDownAtDocument(ev: KeyboardEvent) {
			BrowserInvisibleTextBoxViewExtension.imeKeyDowns.delete(ev.code);
			BrowserInvisibleTextBoxViewExtension.imeCompositionEndedSinceKeyDown = false;
			const enterCode = BrowserInvisibleTextBoxViewExtension.enterCodeOf(ev);
			BrowserInvisibleTextBoxViewExtension.lastKeyDownEnterCode = enterCode;
			BrowserInvisibleTextBoxViewExtension.lastKeyDownNamedEnter = enterCode === "" && ev.key === "Enter";
			BrowserInvisibleTextBoxViewExtension.endSoftEnterRelease(ev);
			if (BrowserInvisibleTextBoxViewExtension.isEnterForKeyboardSource(ev)) {
				BrowserInvisibleTextBoxViewExtension.enterLineBreaks.delete(enterCode);
				BrowserInvisibleTextBoxViewExtension.enterKeyDowns.add(enterCode);
			}
		}

		// Called by BrowserKeyboardInputSource for a keyup that reached the document: ends the press of
		// Enter, and returns whether its release must not be raised: it was raised along with the press,
		// or an IME took the press. The input a press started on may be gone by its keyup, which then does
		// not pass the input's handler.
		public static onKeyUpAtDocument(ev: KeyboardEvent): boolean {
			if (BrowserInvisibleTextBoxViewExtension.endImeKeyPress(ev)) {
				return true;
			}

			if (!BrowserInvisibleTextBoxViewExtension.isEnterKeyEvent(ev)) {
				return false;
			}

			const enterCode = BrowserInvisibleTextBoxViewExtension.enterCodeOf(ev);
			if (enterCode !== "" && BrowserInvisibleTextBoxViewExtension.isEnterReleasedAgain(enterCode)) {
				// The input the press was raised on can be gone by now, its handler having moved focus.
				BrowserInvisibleTextBoxViewExtension.softEnterReleased = false;
				return true;
			}

			const raised = BrowserInvisibleTextBoxViewExtension.isEnterForKeyboardSource(ev)
				&& BrowserInvisibleTextBoxViewExtension.enterLineBreaks.has(enterCode);
			BrowserInvisibleTextBoxViewExtension.endEnterPress(enterCode);
			if (enterCode === "") {
				BrowserInvisibleTextBoxViewExtension.softEnterReleased = true;
			}
			return raised;
		}

		private static hasKeyCode(ev: KeyboardEvent): boolean {
			return ev.code !== "" && ev.code !== "Unidentified";
		}

		// Whether an IME took this press of a physical key to compose, pick a candidate, commit or cancel: the keydown is
		// sent while composing, or, as WebKit sends the key that commits a composition, as the IME's key (keyCode 229,
		// "Process") right after compositionend. Otherwise the IME's key is left to the other handling, as are Android
		// soft keyboards' keys, which have keyCode 229 but no code.
		private static isImeKeyDown(ev: KeyboardEvent): boolean {
			return ev.isComposing
				|| (BrowserInvisibleTextBoxViewExtension.hasKeyCode(ev)
					&& (ev.keyCode === BrowserInvisibleTextBoxViewExtension.ANDROID_IME_KEYCODE || ev.key === "Process")
					&& BrowserInvisibleTextBoxViewExtension.imeCompositionEndedSinceKeyDown);
		}

		// Ends the press of the key this keyup releases if an IME took it, and returns whether it did.
		private static endImeKeyPress(ev: KeyboardEvent): boolean {
			if (!BrowserInvisibleTextBoxViewExtension.hasKeyCode(ev) || !BrowserInvisibleTextBoxViewExtension.imeKeyDowns.delete(ev.code)) {
				return false;
			}

			// The composition this key ended is done with: Chromium and Gecko release the key after compositionend.
			BrowserInvisibleTextBoxViewExtension.imeCompositionEndedSinceKeyDown = false;

			if (BrowserInvisibleTextBoxViewExtension.isEnterKeyEvent(ev)) {
				BrowserInvisibleTextBoxViewExtension.endEnterPress(BrowserInvisibleTextBoxViewExtension.enterCodeOf(ev));
				BrowserInvisibleTextBoxViewExtension.softEnterReleased = false;
				BrowserInvisibleTextBoxViewExtension.softEnterReleasedLast = false;
			}
			return true;
		}

		// Whether a keyup of Enter that has this code releases again a press raised and released already.
		private static isEnterReleasedAgain(enterCode: string): boolean {
			return BrowserInvisibleTextBoxViewExtension.enterKeyDowns.size === 0
				&& BrowserInvisibleTextBoxViewExtension.enterLineBreaks.size === 0
				&& (enterCode !== ""
					? BrowserInvisibleTextBoxViewExtension.softEnterReleased
					: BrowserInvisibleTextBoxViewExtension.softEnterReleasedLast);
		}

		// A keydown ends what the last release of a soft keyboard's Enter left, if it is Enter's: another key can go
		// down while a hardware Enter is held.
		private static endSoftEnterRelease(ev: KeyboardEvent) {
			BrowserInvisibleTextBoxViewExtension.softEnterReleasedLast = false;
			if (BrowserInvisibleTextBoxViewExtension.isEnterKeyEvent(ev)) {
				BrowserInvisibleTextBoxViewExtension.softEnterReleased = false;
			}
		}

		// The key that has this code is released: its press is over, and a line break that comes after
		// this does not belong to its keydown.
		private static endEnterPress(enterCode: string) {
			BrowserInvisibleTextBoxViewExtension.enterKeyDowns.delete(enterCode);
			BrowserInvisibleTextBoxViewExtension.enterLineBreaks.delete(enterCode);
			if (BrowserInvisibleTextBoxViewExtension.lastKeyDownEnterCode === enterCode) {
				BrowserInvisibleTextBoxViewExtension.lastKeyDownEnterCode = "";
				BrowserInvisibleTextBoxViewExtension.lastKeyDownNamedEnter = false;
			}
		}

		// Applies the same keydown/keyup guards used on the invisible <input> to any text input
		// that must delegate character insertion to managed TextBox KeyDown handling.
		// Without these guards, focused text inputs (e.g. the a11y semantic <input>) would insert
		// the character natively AND via the managed path, producing duplicated input.
		public static attachTextInputKeyHandlers(input: HTMLInputElement | HTMLTextAreaElement, acceptsReturn: boolean) {
			input.addEventListener("compositionend", () => {
				// An input that lost focus mid-composition (replaced by focus()) ends it for no TextBox.
				BrowserInvisibleTextBoxViewExtension.imeCompositionEndedSinceKeyDown = input === document.activeElement;
				// An IME takes the hardware Enter that commits a composition, and its keyup that follows names the key.
				BrowserInvisibleTextBoxViewExtension.softEnterReleased = false;
				BrowserInvisibleTextBoxViewExtension.softEnterReleasedLast = false;
			});

			input.addEventListener("keydown", (ev: KeyboardEvent) => {
				const acceptsReturnNow = input === BrowserInvisibleTextBoxViewExtension.inputElement
					? BrowserInvisibleTextBoxViewExtension.acceptsReturn
					: acceptsReturn;

				// A key press starts here, and the line break that may follow belongs to this keydown.
				// Whatever an earlier press of the same key left behind is over. The keydown of another key
				// leaves an Enter that is still down alone. A keydown without a code may be a soft
				// keyboard's Enter, so it counts as a press of it, unless it names another key.
				const enterCode = BrowserInvisibleTextBoxViewExtension.enterCodeOf(ev);
				BrowserInvisibleTextBoxViewExtension.lastKeyDownEnterCode = enterCode;
				BrowserInvisibleTextBoxViewExtension.lastKeyDownNamedEnter = false;
				BrowserInvisibleTextBoxViewExtension.endSoftEnterRelease(ev);
				const hasCode = BrowserInvisibleTextBoxViewExtension.hasKeyCode(ev);
				const namesKey = ev.key !== "" && ev.key !== "Unidentified" && ev.key !== "Process";
				const isOtherKey = (hasCode || namesKey) && enterCode === ""
					&& ev.key !== "Enter" && ev.keyCode !== 13;
				if (!isOtherKey) {
					BrowserInvisibleTextBoxViewExtension.enterKeyDowns.delete(enterCode);
					BrowserInvisibleTextBoxViewExtension.enterLineBreaks.delete(enterCode);
				}

				// A key an IME takes is the IME's, release included: the browser and the IME handle it, and the TextBox
				// gets neither its press nor its release, so the Enter that commits a composition is not an Enter.
				// stopPropagation prevents BrowserKeyboardInputSource from raising it and calling preventDefault.
				const isImeKeyDown = BrowserInvisibleTextBoxViewExtension.isImeKeyDown(ev);
				BrowserInvisibleTextBoxViewExtension.imeCompositionEndedSinceKeyDown = false;
				if (isImeKeyDown) {
					if (hasCode) {
						BrowserInvisibleTextBoxViewExtension.imeKeyDowns.add(ev.code);
					}
					ev.stopPropagation();
					return;
				}
				BrowserInvisibleTextBoxViewExtension.imeKeyDowns.delete(ev.code);

				if (ev.ctrlKey || (ev.metaKey && BrowserInvisibleTextBoxViewExtension.isMacOS)) {
					// Due to browser security considerations, we need to let the clipboard operations be handled natively.
					// So, we do stopPropagation instead of preventDefault
					if (ev.key == "c" || ev.key == "C" || ev.key == "v" || ev.key == "V" || ev.key == "x" || ev.key == "X") {
						ev.stopPropagation();
						return;
					}
				}

				// Allow Enter key to propagate when the TextBox doesn't accept returns
				// Desktop/iOS path: keydown is the reliable signal; let it bubble to document so
				// BrowserKeyboardInputSource raises the managed KeyDown. Recording the keydown prevents
				// the keyup branch below from dispatching a duplicate OnEnterKeyPressed.
				// This enables focus navigation (e.g., Uno.Toolkit's AutoFocusNext) on mobile browsers
				if ((ev.key === "Enter" || ev.keyCode === 13) && !acceptsReturnNow) {
					// Don't call preventDefault() to allow the key event to propagate to document listeners
					BrowserInvisibleTextBoxViewExtension.enterKeyDowns.add(enterCode);
					return;
				}

				// Android soft keyboards fire all keys as keyCode 229 / key "Unidentified".
				// The C# side cannot identify these (maps to VirtualKey.None), so let the browser
				// handle them natively. Text changes sync via the oninput handler.
				// stopPropagation prevents the document-level BrowserKeyboardInputSource from
				// calling preventDefault() on the event.
				if (ev.keyCode === BrowserInvisibleTextBoxViewExtension.ANDROID_IME_KEYCODE) {
					ev.stopPropagation();
					return;
				}

				// Some soft keyboards (Samsung Keyboard) send Backspace and Delete as keys without a physical code. The
				// browser applies them too: an edit made by the TextBox would leave the keyboard's own copy of the text
				// stale, and its next suggestion would replace the wrong range.
				if (BrowserInvisibleTextBoxViewExtension.isSoftKeyboardDeletion(ev)) {
					ev.stopPropagation();
					return;
				}

				ev.preventDefault();
			});

			input.addEventListener("keyup", (ev: KeyboardEvent) => {
				const acceptsReturnNow = input === BrowserInvisibleTextBoxViewExtension.inputElement
					? BrowserInvisibleTextBoxViewExtension.acceptsReturn
					: acceptsReturn;

				if (BrowserInvisibleTextBoxViewExtension.endImeKeyPress(ev)) {
					// The IME took the press: the release is its too, even after compositionend, where it looks like a
					// release of a soft keyboard's Enter.
					ev.stopPropagation();
					return;
				}

				const enterCode = BrowserInvisibleTextBoxViewExtension.enterCodeOf(ev);
				if (BrowserInvisibleTextBoxViewExtension.isEnterKeyEvent(ev)
					&& BrowserInvisibleTextBoxViewExtension.isEnterReleasedAgain(enterCode)) {
					// The press this keyup releases was raised and released already: neither here nor from the document.
					BrowserInvisibleTextBoxViewExtension.softEnterReleased = false;
					BrowserInvisibleTextBoxViewExtension.softEnterReleasedLast = false;
					ev.stopPropagation();
					return;
				}

				// The line break raised the key, its release included. BrowserKeyboardInputSource raises the
				// release of a keyup it tells the key of.
				const raisedByLineBreak = BrowserInvisibleTextBoxViewExtension.enterLineBreaks.has(enterCode);
				if (raisedByLineBreak && BrowserInvisibleTextBoxViewExtension.isEnterForKeyboardSource(ev)) {
					// Released along with the line break's press: not to be raised again from the document.
					ev.stopPropagation();
				}

				// Android virtual keyboards (Gboard/SwiftKey/Samsung/AOSP) report keydown
				// with keyCode 229 ("Unidentified") for Enter, which is stopPropagation'd
				// in the keydown handler so it never reaches BrowserKeyboardInputSource. They DO report keyup
				// with key === "Enter" though - use that to raise the managed KeyDown so
				// focus-navigation patterns (Uno.Toolkit AutoFocusNext, FocusManager) work
				// on Android browsers. The recorded keydown guards against double-dispatch on desktop/iOS,
				// where the keydown branch already routed Enter through the document listener.
				if (!acceptsReturnNow
					&& ev.key === "Enter"
					&& !BrowserInvisibleTextBoxViewExtension.enterKeyDowns.has(enterCode)
					&& !raisedByLineBreak
					&& !ev.isComposing) {
					ev.preventDefault();
					// OnEnterKeyPressed raises the release along with the press: not to be raised again from the document.
					ev.stopPropagation();
					if (WebAssemblyThreading.isThreadingEnabled()) {
						BrowserInvisibleTextBoxViewExtension.enqueue(() => BrowserInvisibleTextBoxViewExtension._exports.OnEnterKeyPressedAsync());
					} else {
						BrowserInvisibleTextBoxViewExtension._exports.OnEnterKeyPressed();
					}
				}

				if (BrowserInvisibleTextBoxViewExtension.isEnterKeyEvent(ev)) {
					BrowserInvisibleTextBoxViewExtension.endEnterPress(enterCode);
					BrowserInvisibleTextBoxViewExtension.softEnterReleased = enterCode === "";
					BrowserInvisibleTextBoxViewExtension.softEnterReleasedLast = enterCode === "";
				}

				if (BrowserInvisibleTextBoxViewExtension.isComposing
					|| ev.keyCode === BrowserInvisibleTextBoxViewExtension.ANDROID_IME_KEYCODE
					|| BrowserInvisibleTextBoxViewExtension.isSoftKeyboardDeletion(ev)) {
					ev.stopPropagation();
				}
			});
		}

		public static setEnterKeyHint(enterKeyHint: string) {
			const input = BrowserInvisibleTextBoxViewExtension.inputElement;
			if (input) {
				input.setAttribute("enterkeyhint", enterKeyHint);
			}
		}

		public static setInputMode(inputMode: string) {
			const input = BrowserInvisibleTextBoxViewExtension.inputElement;
			if (input) {
				input.setAttribute("inputmode", inputMode);
			}
		}

		public static setTextPredictionEnabled(enabled: boolean) {
			const input = BrowserInvisibleTextBoxViewExtension.inputElement;
			if (input) {
				// Password inputs keep their password-manager hint.
				if (!(input instanceof HTMLInputElement && input.type === "password")) {
					input.autocomplete = enabled ? "on" : "off";
				}
				input.setAttribute("autocorrect", enabled ? "on" : "off");
			}
		}

		public static setSpellCheckEnabled(enabled: boolean) {
			const input = BrowserInvisibleTextBoxViewExtension.inputElement;
			if (input) {
				input.spellcheck = enabled;
			}
		}

		public static setAcceptsReturn(acceptsReturn: boolean) {
			BrowserInvisibleTextBoxViewExtension.acceptsReturn = acceptsReturn;
			const input = BrowserInvisibleTextBoxViewExtension.inputElement;
			if (input) {
				input.dataset.unoAcceptsReturn = acceptsReturn ? "true" : "false";
			}
		}

		public static focus(handle: number, isPassword: boolean, text: string, acceptsReturn: boolean, inputMode: string, enterKeyHint: string): boolean {
			// Supersede any detach a preceding managed blur scheduled: focus is moving between
			// TextBoxes, and detaching in between would dismiss the soft keyboard (see blur).
			BrowserInvisibleTextBoxViewExtension.detachGeneration++;
			// A composition that ended before this TextBox took the input (committed with the mouse, say) is not its.
			BrowserInvisibleTextBoxViewExtension.imeCompositionEndedSinceKeyDown = false;

			const semanticElement = document.getElementById(`uno-semantics-${handle}`);
			if (semanticElement && document.activeElement === semanticElement) {
				BrowserInvisibleTextBoxViewExtension.detach();
				return false;
			}

			const existingInput = BrowserInvisibleTextBoxViewExtension.inputElement;
			if (existingInput != null && BrowserInvisibleTextBoxViewExtension.canRetarget(existingInput, isPassword, acceptsReturn)) {
				// Reuse the shared input in place: mobile browsers keep the soft keyboard up across
				// a TextBox-to-TextBox move only while an editable element stays focused throughout.
				BrowserInvisibleTextBoxViewExtension.acceptsReturn = acceptsReturn;
				existingInput.setAttribute("inputmode", inputMode);
				existingInput.setAttribute("enterkeyhint", enterKeyHint);
				BrowserInvisibleTextBoxViewExtension.setText(text);

				// It's necessary to actually focus the native input, not just make it visible. This is particularly
				// important to mobile browsers (to open the software keyboard) and for assistive technology to not steal
				// events and properly recognize password inputs to not read it.
				if (document.activeElement !== existingInput) {
					existingInput.focus(BrowserInvisibleTextBoxViewExtension.focusOptions);
				}
			}
			else {
				// The element kind must change (input/textarea/password), or an IME composition is in
				// progress and must not leak into the next TextBox. Focus the new element BEFORE
				// removing the old one so focus hands off editable-to-editable without a gap that
				// would dismiss the soft keyboard. The implicit blur of the old element is
				// managed-initiated, so suppress its notification.
				existingInput?.removeAttribute("id");
				this.createInput(isPassword, text, acceptsReturn, inputMode, enterKeyHint);
				BrowserInvisibleTextBoxViewExtension.runSuppressingBlur(() => {
					BrowserInvisibleTextBoxViewExtension.inputElement.focus(BrowserInvisibleTextBoxViewExtension.focusOptions);
					existingInput?.remove();
				});
			}

			BrowserInvisibleTextBoxViewExtension.currentHandle = Number(handle);

			// Set for whichever element ends up live: the shared input is reused across TextBoxes, so tagging
			// it only on creation leaves the policy unreported for every retargeted entry session. Inspectable
			// from the Web Inspector when diagnosing keyboard or IME placement reports.
			BrowserInvisibleTextBoxViewExtension.inputElement.dataset.unoPlacement =
				BrowserInvisibleTextBoxViewExtension.keepsInputOffscreen ? "offscreen" : "tracking";

			// The retarget path keeps the input focused, so no focusin fires and the trailing-click
			// guard never arms; arm it here for both paths (see installTrailingClickGuard).
			if (BrowserInvisibleTextBoxViewExtension.lastPointerType === "touch"
				|| BrowserInvisibleTextBoxViewExtension.lastPointerType === "pen") {
				BrowserInvisibleTextBoxViewExtension.swallowNextCanvasClick = true;
			}
			return true;
		}

		// The shared input can be handed to another TextBox without being recreated only when the
		// element kind it was created with still matches the target TextBox.
		private static canRetarget(input: HTMLInputElement | HTMLTextAreaElement, isPassword: boolean, acceptsReturn: boolean): boolean {
			if (BrowserInvisibleTextBoxViewExtension.isComposing) {
				return false;
			}
			const needsTextArea = acceptsReturn && !isPassword;
			if (input instanceof HTMLTextAreaElement) {
				return needsTextArea;
			}
			return !needsTextArea
				&& (input.type === "password") === isPassword
				&& (input as any).__unoAcceptsReturn === acceptsReturn;
		}

		// Runs a managed-initiated focus mutation with the blur listener muted, so it isn't
		// reported back to the FocusManager (which already drove the change). Callers make the
		// blur dispatch synchronously inside the window: detachCore blurs explicitly before
		// removing, and the swap path in focus() focuses the successor (implicitly blurring the
		// old input) before removing it.
		public static runSuppressingBlur(action: () => void) {
			BrowserInvisibleTextBoxViewExtension.suppressBlurNotification = true;
			try {
				action();
			} finally {
				BrowserInvisibleTextBoxViewExtension.suppressBlurNotification = false;
			}
		}

		// The accessibility layer moving focus to the owner's semantic input hands it the entry: the TextBox keeps focus.
		private static isMovingToOwnSemanticInput(ev: FocusEvent): boolean {
			const handle = BrowserInvisibleTextBoxViewExtension.currentHandle;
			return handle !== 0 && (ev.relatedTarget as HTMLElement | null)?.id === `uno-semantics-${handle}`;
		}

		private static detachCore() {
			BrowserInvisibleTextBoxViewExtension.detachGeneration++;
			BrowserInvisibleTextBoxViewExtension.currentHandle = 0;
			// Focus left the text inputs: a line break that comes after this is not the last keydown's.
			BrowserInvisibleTextBoxViewExtension.lastKeyDownEnterCode = "";
			BrowserInvisibleTextBoxViewExtension.lastKeyDownNamedEnter = false;
			BrowserInvisibleTextBoxViewExtension.softEnterReleasedLast = false;
			// Blur explicitly before removing: the .blur() method dispatches synchronously, so it
			// lands inside the suppression window. WebKit can otherwise defer the implicit blur that
			// fires on element removal past that window, which would clear the wrong TextBox's focus.
			BrowserInvisibleTextBoxViewExtension.inputElement?.blur();
			BrowserInvisibleTextBoxViewExtension.inputElement?.remove();
			BrowserInvisibleTextBoxViewExtension.inputElement = null;
		}

		public static blur(handle: number) {
			// Managed-initiated blur (EndEntry): the FocusManager already knows focus is leaving.
			const blurredHandle = Number(handle);
			if (blurredHandle !== 0
				&& BrowserInvisibleTextBoxViewExtension.currentHandle !== 0
				&& blurredHandle !== BrowserInvisibleTextBoxViewExtension.currentHandle) {
				// Stale blur from a TextBox that no longer owns the shared input; detaching now
				// would tear down its successor's entry session.
				return;
			}

			// Don't detach synchronously: when focus is moving to another TextBox, EndEntry runs
			// before StartEntry in the same task, and detaching in between commits the soft-keyboard
			// dismissal on iOS even though another TextBox is about to take over. Defer by one
			// microtask; an intervening focus()/detach() supersedes this via detachGeneration.
			const generation = ++BrowserInvisibleTextBoxViewExtension.detachGeneration;
			queueMicrotask(() => {
				if (generation === BrowserInvisibleTextBoxViewExtension.detachGeneration) {
					BrowserInvisibleTextBoxViewExtension.runSuppressingBlur(BrowserInvisibleTextBoxViewExtension.detachCore);
				}
			});
		}

		public static detach() {
			BrowserInvisibleTextBoxViewExtension.runSuppressingBlur(BrowserInvisibleTextBoxViewExtension.detachCore);
		}

		public static hasInput(): boolean {
			return BrowserInvisibleTextBoxViewExtension.inputElement != null;
		}

		public static setText(text: string) {
			const input = BrowserInvisibleTextBoxViewExtension.inputElement;
			if (input != null) {
				// While a composition edits the text, the browser owns the value: overwriting it would destroy the
				// composition. A TextBox text that differs from it (an app edit, MaxLength) is reconciled once it ends.
				if (BrowserInvisibleTextBoxViewExtension.isCompositionReported) {
					BrowserInvisibleTextBoxViewExtension.pendingText = BrowserInvisibleTextBoxViewExtension.asInputValue(input, text) === input.value ? null : text;
					return;
				}
				BrowserInvisibleTextBoxViewExtension.pendingText = null;

				// input could be null beccause we could call setText without focusing first

				// Compared as the input holds it (a textarea's \n for the TextBox's \r): assigning an equivalent value
				// would look like an outside edit to the keyboard.
				if (BrowserInvisibleTextBoxViewExtension.asInputValue(input, text) !== input.value) {
					// When setting input.value, the browser will try to set the selection to the end, which isn't what we want.
					// The browser doesn't raise onselectionchange synchronously though, so we set a flag that we're waiting
					// for a future selection change that is the result of setting value.
					// And we set the existing values of selection start and selection end.
					// On the next onselectionchange event, we will ignore the browser provided selection and use these values.
					// Also, in case we got a managed selection in between here and the next onselectionchange, we will
					// use that instead (see updateSelection below).
					BrowserInvisibleTextBoxViewExtension.waitingAsyncOnSelectionChange = true;
					BrowserInvisibleTextBoxViewExtension.nextSelectionStart = input.selectionStart;
					BrowserInvisibleTextBoxViewExtension.nextSelectionEnd = input.selectionEnd;
					BrowserInvisibleTextBoxViewExtension.nextSelectionDirection = input.selectionDirection;
					input.value = text;
					BrowserInvisibleTextBoxViewExtension.pushGeneration++;
					BrowserInvisibleTextBoxViewExtension.waitingSelectionValue = input.value;
					BrowserInvisibleTextBoxViewExtension.syncedValue = input.value;
				}
			}
		}

		public static replaceText(start: number, length: number, replacement: string) {
			const input = BrowserInvisibleTextBoxViewExtension.inputElement;
			if (input == null || BrowserInvisibleTextBoxViewExtension.isCompositionReported) {
				return;
			}

			start = Math.max(0, Math.min(start, input.value.length));
			const end = Math.max(start, Math.min(start + length, input.value.length));
			input.setRangeText(replacement, start, end, "preserve");
			BrowserInvisibleTextBoxViewExtension.pushGeneration++;
			BrowserInvisibleTextBoxViewExtension.syncedValue = input.value;
		}

		public static invalidateComposition() {
			// The TextBox ended the composition, so its text wins over the value the composition left.
			const text = BrowserInvisibleTextBoxViewExtension.pendingText;
			BrowserInvisibleTextBoxViewExtension.compositionGeneration++;
			BrowserInvisibleTextBoxViewExtension.resetComposition();
			if (text !== null) {
				BrowserInvisibleTextBoxViewExtension.setText(text);
			}
		}

		public static restartComposition() {
			BrowserInvisibleTextBoxViewExtension.invalidateComposition();
			const input = BrowserInvisibleTextBoxViewExtension.inputElement;
			if (input == null || document.activeElement !== input) {
				return;
			}

			const selectionStart = input.selectionStart;
			const selectionEnd = input.selectionEnd;
			const selectionDirection = input.selectionDirection;
			// Managed-initiated: reporting this blur would unfocus the TextBox that owns the session.
			BrowserInvisibleTextBoxViewExtension.runSuppressingBlur(() => {
				input.blur();
				input.focus({ preventScroll: true });
			});
			if (selectionStart !== null && selectionEnd !== null) {
				input.setSelectionRange(selectionStart, selectionEnd, selectionDirection);
			}
		}

		public static updateSize(width: number, height: number) {
			const input = BrowserInvisibleTextBoxViewExtension.inputElement;
			// Sized like the TextBox only where the input is positioned over it: a multi-line TextBox reports
			// its full content height, which would stretch an off-screen input back into the viewport.
			if (input != null && !BrowserInvisibleTextBoxViewExtension.keepsInputOffscreen) {
				input.style.width = `${width}px`;
				input.style.height = `${height}px`;
			}
		}

		public static updatePosition(x: number, y: number) {
			const input = BrowserInvisibleTextBoxViewExtension.inputElement;
			if (input != null && !BrowserInvisibleTextBoxViewExtension.keepsInputOffscreen) {
				input.style.top = `${Math.round(y)}px`;
				input.style.left = `${Math.round(x)}px`;
			}
		}

		// syncingFromNative: the TextBox is applying a change the input reported, so this echoes the input's own state.
		public static updateSelection(start: number, length: number, direction: "forward" | "backward", syncingFromNative: boolean) {
			const input = BrowserInvisibleTextBoxViewExtension.inputElement;

			// While a composition edits the text, only a caret the user moved elsewhere (a tap) is pushed, which
			// lets the IME commit the composition. Echoes of the input's own selection would disturb it.
			if (BrowserInvisibleTextBoxViewExtension.isCompositionReported
				&& (syncingFromNative || (input?.selectionStart === start && input?.selectionEnd === start + length))) {
				return;
			}

			// See comment in setText.
			if (BrowserInvisibleTextBoxViewExtension.waitingAsyncOnSelectionChange) {
				BrowserInvisibleTextBoxViewExtension.nextSelectionStart = start;
				BrowserInvisibleTextBoxViewExtension.nextSelectionEnd = start + length;
				BrowserInvisibleTextBoxViewExtension.nextSelectionDirection = direction;
			}

			BrowserInvisibleTextBoxViewExtension.pushGeneration++;
			input?.setSelectionRange(start, start + length, direction);
		}
	}
}
