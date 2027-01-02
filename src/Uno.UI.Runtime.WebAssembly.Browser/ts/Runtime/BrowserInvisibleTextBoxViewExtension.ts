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
		// Whether it is a TextBox (or PasswordBox) and not a RichEditBox, which takes the browser's undo and redo as typing.
		private static isTextBoxInput: boolean = false;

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
		// The composition text last reported, so a preedit WebKit removes and puts back unchanged isn't reported again.
		private static reportedText: string | null = null;
		// The commit a compositionend announced before the input event that applies it (see awaitsCommitInput).
		private static pendingCommit: string | null = null;
		// WebKit removed the preedit with an input event of its own; it is reported with what follows (see syncCompositionInput).
		private static preeditRemoved: boolean = false;
		// The TextBox's text, set while the browser owns the value during a composition (see setText).
		private static pendingText: string | null = null;
		// The input's value as last synced with the TextBox, either way. A commit the browser applied without an input
		// event yet leaves the value ahead of it.
		private static syncedValue: string | null = null;
		// Counts the UI thread's writes to the focused input (text, selection), by the TextBox or by accessibility for
		// the semantic input. A notification queued for the UI thread carries the count it was taken at, so the TextBox
		// can tell it is behind one of them (see getSelectionState).
		private static pushGeneration: number = 0;
		// The value the TextBox was last told the input holds, and its version: a keystroke travels as an edit of that value
		// only (see applyEdit and syncEditFromInput). Any other change of the value goes through the whole text.
		private static managedValue: string | null = null;
		private static managedVersion: number = 0;
		// Set while applyEdit or keepHistoryCommands edits the input: the input events that raises aren't the user's.
		private static isWritingEdit: boolean;
		// Longer edits (a word replaced by a TextChanging handler, say) are written whole.
		private static readonly maxEditLength = 256;
		// Whether this engine writes a keystroke as an edit (see writesEditsFor).
		public static readonly writesEdits: boolean = BrowserInvisibleTextBoxViewExtension.writesEditsFor(
			navigator.userAgent,
			((navigator as any).userAgentData?.brands as { brand: string }[] | undefined)?.map(b => b.brand) ?? null);
		private static enterHandledByKeyDown: boolean;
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

		// The engines whose editing (execCommand) writes an edit exactly and lays out only around it, so a keystroke is
		// cheaper as an edit than as a whole value; any other engine keeps the whole write:
		// - Blink (Chrome, Edge, Opera, Samsung Internet): about 25 ms against 1.7 ms per keystroke at 200,000 characters.
		// - Gecko (Firefox): about 8 ms against 0.7 ms; its execCommand raises input synchronously and keeps \n line breaks.
		// userAgentData names Blink, but exists only on HTTPS and localhost; elsewhere the user agent decides: a "Chrome/"
		// token for Blink, "Gecko/" with "Firefox/" for Gecko. Every iOS browser is WebKit, whatever its token. A forged user
		// agent can't corrupt text: applyEdit checks the result of every edit it writes.
		public static writesEditsFor(userAgent: string, brands: string[] | null): boolean {
			if (/\b(iPhone|iPad|iPod|CriOS|EdgiOS|FxiOS|OPiOS)\b/.test(userAgent)) {
				return false;
			}
			if (brands !== null) {
				return brands.includes("Chromium");
			}
			return /\bChrom(e|ium)\/\d/.test(userAgent)
				|| /\bGecko\/\d.*\bFirefox\/\d/.test(userAgent);
		}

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

						if (BrowserInvisibleTextBoxViewExtension.keepsTextBoxCaret()) {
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

		// While the TextBox keeps other text than the composition's (MaxLength), the input's selection doesn't index
		// the TextBox's text: the TextBox keeps its caret until the composition ends and is reconciled.
		private static keepsTextBoxCaret(): boolean {
			return BrowserInvisibleTextBoxViewExtension.isCompositionReported && BrowserInvisibleTextBoxViewExtension.pendingText !== null;
		}

		// [pushGeneration, start, length, keepsTextBoxCaret] of the focused input (the hidden one, or the semantic one
		// under accessibility), or empty. The UI thread applies the input's notifications later than the browser
		// sends them, and may have written to the input in between.
		public static getSelectionState(): number[] {
			const input = BrowserInvisibleTextBoxViewExtension.focusedInput();
			if (input == null) {
				return [];
			}
			const [start, length] = BrowserInvisibleTextBoxViewExtension.selectionOf(input);
			return [BrowserInvisibleTextBoxViewExtension.pushGeneration, start, length, BrowserInvisibleTextBoxViewExtension.keepsTextBoxCaret() ? 1 : 0];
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

		private static createInput(isPasswordBox: boolean, text: string, acceptsReturn: boolean, inputMode: string, enterKeyHint: string, isReadOnly: boolean) {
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
			BrowserInvisibleTextBoxViewExtension.managedValue = null;
			BrowserInvisibleTextBoxViewExtension.pushGeneration++;
			input.readOnly = isReadOnly;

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
				if (input !== BrowserInvisibleTextBoxViewExtension.inputElement || BrowserInvisibleTextBoxViewExtension.isWritingEdit) {
					// A replaced input would push its text into the TextBox that now owns the shared input.
					return;
				}
				const { inputType, isComposing } = ev as InputEvent;
				const isHistoryCommand = BrowserInvisibleTextBoxViewExtension.isTextBoxInput
					&& (inputType === "historyUndo" || inputType === "historyRedo");
				// Chrome's undo ends an open composition with no compositionend: only its input event tells.
				if (BrowserInvisibleTextBoxViewExtension.isComposing && isActiveComposition() && (isComposing || !isHistoryCommand)) {
					BrowserInvisibleTextBoxViewExtension.syncCompositionInput(input, ev as InputEvent, isActiveComposition);
				} else if (isHistoryCommand) {
					BrowserInvisibleTextBoxViewExtension.syncHistoryCommand(input, inputType === "historyRedo");
				} else if (WebAssemblyThreading.isThreadingEnabled()
					// The ranged read needs the TextBox's answer at once, which a queued call can't give.
					|| !BrowserInvisibleTextBoxViewExtension.syncEditFromInput(input)) {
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

						BrowserInvisibleTextBoxViewExtension.enqueue(() => BrowserInvisibleTextBoxViewExtension._exports.OnEnterKeyPressedAsync());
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
					if ((ev.inputType === "insertLineBreak" || ev.inputType === "insertParagraph") && !BrowserInvisibleTextBoxViewExtension.acceptsReturn
						&& !BrowserInvisibleTextBoxViewExtension.isWritingEdit) {
						ev.preventDefault();

						BrowserInvisibleTextBoxViewExtension._exports.OnEnterKeyPressed();
					}
				});
			}

			BrowserInvisibleTextBoxViewExtension.attachTextInputKeyHandlers(input, acceptsReturn);

			input.addEventListener("compositionstart", () => {
				if (input !== BrowserInvisibleTextBoxViewExtension.inputElement) {
					return;
				}
				const announcedCommit = BrowserInvisibleTextBoxViewExtension.pendingCommit;
				if (announcedCommit !== null && isActiveComposition()) {
					// The commit a compositionend announced never came: that composition ends as it would have there.
					BrowserInvisibleTextBoxViewExtension.completeComposition(input, announcedCommit);
					if (input !== BrowserInvisibleTextBoxViewExtension.inputElement) {
						return;
					}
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
				const committed = ev.data ?? "";
				const removed = BrowserInvisibleTextBoxViewExtension.preeditRemoved;
				// Firefox dispatches the commit's input event after compositionend. The committed value still belongs
				// to the composition: the TextBox ends it with its final text, and RichEditBox keeps one undo step.
				// A preedit WebKit removed on its way to putting a commit in place waits for that commit instead.
				if (input.value !== BrowserInvisibleTextBoxViewExtension.syncedValue && !(removed && committed.length > 0)) {
					if (removed) {
						BrowserInvisibleTextBoxViewExtension.preeditRemoved = false;
						BrowserInvisibleTextBoxViewExtension.compositionText = "";
					}
					BrowserInvisibleTextBoxViewExtension.syncCompositionFromInput(input);
					if (!isActiveComposition()) {
						return;
					}
				}

				if (BrowserInvisibleTextBoxViewExtension.isCompositionReported && BrowserInvisibleTextBoxViewExtension.awaitsCommitInput(input, committed, removed)) {
					BrowserInvisibleTextBoxViewExtension.compositionText = committed;
					BrowserInvisibleTextBoxViewExtension.pendingCommit = committed;
					// The input event that applies the commit comes in the same task as compositionend, if at all. Blink
					// cancels a composition whose text is selected with a compositionend alone, keeping the text: the
					// composition then ends once this task is over, as it would have at compositionend, with a preedit
					// removed in between synced first.
					const generation = BrowserInvisibleTextBoxViewExtension.compositionGeneration;
					setTimeout(() => {
						if (BrowserInvisibleTextBoxViewExtension.pendingCommit === committed
							&& BrowserInvisibleTextBoxViewExtension.isSyncTarget(input, generation)) {
							BrowserInvisibleTextBoxViewExtension.endWithoutCommitInput(input, committed);
						}
					}, 0);
					return;
				}
				BrowserInvisibleTextBoxViewExtension.completeComposition(input, committed);
			});

			document.body.appendChild(input);
			BrowserInvisibleTextBoxViewExtension.inputElement = input;
		}

		// Some WebKit orders (not current WebKit's) deliver compositionend before the input event that applies the commit:
		// with the preedit still in the input, selected for the commit (or a cancel) to replace, or with the preedit just
		// removed. The composition then ends with that input event, so TextCompositionEnded comes after the text change, as
		// on WinUI. A commit no input event will apply still ends at compositionend.
		private static awaitsCommitInput(input: HTMLInputElement | HTMLTextAreaElement, committed: string, removed: boolean): boolean {
			if (removed) {
				return committed.length > 0;
			}
			const preedit = BrowserInvisibleTextBoxViewExtension.compositionText;
			const start = BrowserInvisibleTextBoxViewExtension.compositionStart;
			return preedit.length > 0
				&& committed !== preedit
				&& input.selectionStart === start
				&& input.selectionEnd === start + preedit.length;
		}

		// Ends a composition whose announced commit no input event applied, as it would have ended at compositionend.
		private static endWithoutCommitInput(input: HTMLInputElement | HTMLTextAreaElement, committed: string) {
			const generation = BrowserInvisibleTextBoxViewExtension.compositionGeneration;
			let commit = committed;
			if (input.value !== BrowserInvisibleTextBoxViewExtension.syncedValue) {
				// The preedit was removed and nothing put in its place: the composition was cancelled.
				commit = "";
				BrowserInvisibleTextBoxViewExtension.preeditRemoved = false;
				BrowserInvisibleTextBoxViewExtension.compositionText = "";
				BrowserInvisibleTextBoxViewExtension.syncCompositionFromInput(input);
				if (!BrowserInvisibleTextBoxViewExtension.isSyncTarget(input, generation)) {
					return;
				}
			}
			BrowserInvisibleTextBoxViewExtension.completeComposition(input, commit);
		}

		// WebKit commits through input events of its own, with no compositionupdate for the committed text: the preedit
		// is removed (deleteCompositionText), then the committed text put in place (insertFromComposition), then
		// compositionend. The removal is reported with the insertion, so handlers don't see the composition emptied and
		// refilled; when compositionend comes next instead, the composition was emptied, and once compositionend
		// announced a cancel, the removal is all that comes.
		private static syncCompositionInput(input: HTMLInputElement | HTMLTextAreaElement, ev: InputEvent, isActiveComposition: () => boolean) {
			const inputType = ev.inputType;
			const pendingCommit = BrowserInvisibleTextBoxViewExtension.pendingCommit;
			if (inputType === "deleteCompositionText" && BrowserInvisibleTextBoxViewExtension.isCompositionReported && pendingCommit !== "") {
				BrowserInvisibleTextBoxViewExtension.preeditRemoved = true;
				// What follows the removal comes in the same task. When nothing does, the preedit was emptied: it is synced once
				// the task is over, so the TextBox doesn't keep it. A commit compositionend announced has its own fallback.
				const generation = BrowserInvisibleTextBoxViewExtension.compositionGeneration;
				setTimeout(() => {
					if (!BrowserInvisibleTextBoxViewExtension.preeditRemoved
						|| BrowserInvisibleTextBoxViewExtension.pendingCommit !== null
						|| !BrowserInvisibleTextBoxViewExtension.isSyncTarget(input, generation)) {
						return;
					}
					BrowserInvisibleTextBoxViewExtension.preeditRemoved = false;
					BrowserInvisibleTextBoxViewExtension.compositionText = "";
					BrowserInvisibleTextBoxViewExtension.syncCompositionFromInput(input);
				}, 0);
				return;
			}

			if (pendingCommit !== null && !ev.isComposing
				&& inputType !== "insertCompositionText" && inputType !== "insertFromComposition" && inputType !== "deleteCompositionText") {
				// The commit compositionend announced never came, and this is the next keystroke: the composition ends as it
				// would have there, and the keystroke is a plain edit.
				const generation = BrowserInvisibleTextBoxViewExtension.compositionGeneration;
				BrowserInvisibleTextBoxViewExtension.completeComposition(input, pendingCommit);
				if (BrowserInvisibleTextBoxViewExtension.isSyncTarget(input, generation)) {
					BrowserInvisibleTextBoxViewExtension.syncTextFromInput(input);
				}
				return;
			}

			const removed = BrowserInvisibleTextBoxViewExtension.preeditRemoved;
			BrowserInvisibleTextBoxViewExtension.preeditRemoved = false;
			if (inputType === "insertFromComposition" && ev.data) {
				BrowserInvisibleTextBoxViewExtension.compositionText = ev.data;
			}
			if (!removed
				|| input.value !== BrowserInvisibleTextBoxViewExtension.syncedValue
				|| BrowserInvisibleTextBoxViewExtension.compositionText !== BrowserInvisibleTextBoxViewExtension.reportedText) {
				BrowserInvisibleTextBoxViewExtension.syncCompositionFromInput(input);
			}

			if (pendingCommit !== null && isActiveComposition()) {
				BrowserInvisibleTextBoxViewExtension.completeComposition(input, BrowserInvisibleTextBoxViewExtension.compositionText);
			}
		}

		// Ends the composition with its commit; an empty one cancels it.
		private static completeComposition(input: HTMLInputElement | HTMLTextAreaElement, committed: string) {
			const generation = BrowserInvisibleTextBoxViewExtension.compositionGeneration;
			const wasReported = BrowserInvisibleTextBoxViewExtension.isCompositionReported;
			const textDiffers = BrowserInvisibleTextBoxViewExtension.pendingText !== null;
			BrowserInvisibleTextBoxViewExtension.resetComposition();
			if (wasReported) {
				if (WebAssemblyThreading.isThreadingEnabled()) {
					BrowserInvisibleTextBoxViewExtension.enqueue(() => textDiffers
						? BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionEndedAsync()
						: committed.length > 0
							? BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionCompletedAsync(committed)
							: BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionCanceledAsync());
				} else if (textDiffers) {
					// The TextBox holds other text than the commit: the composition ends with its range in that text.
					BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionEnded();
				} else if (committed.length > 0) {
					BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionCompleted(committed);
				} else {
					BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionCanceled();
				}
			}
			if (textDiffers && BrowserInvisibleTextBoxViewExtension.isSyncTarget(input, generation)) {
				// The TextBox re-applies its edits (a TextChanging filter, MaxLength) to the committed value and
				// pushes the result to the input.
				BrowserInvisibleTextBoxViewExtension.syncTextFromInput(input);
			}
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
			BrowserInvisibleTextBoxViewExtension.reportedText = text;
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
			const generation = BrowserInvisibleTextBoxViewExtension.compositionGeneration;
			// Before the text sync, so the TextBox knows the change belongs to the composition.
			BrowserInvisibleTextBoxViewExtension.reportComposition(input);
			if (BrowserInvisibleTextBoxViewExtension.isSyncTarget(input, generation)) {
				BrowserInvisibleTextBoxViewExtension.syncTextFromInput(input);
			}
		}

		// A handler of a composition event (TextCompositionStarted, TextCompositionEnded) may have moved focus, replacing the
		// input or handing it to another TextBox, which ends the composition: the input's value isn't that TextBox's.
		private static isSyncTarget(input: HTMLInputElement | HTMLTextAreaElement, generation: number) {
			return input === BrowserInvisibleTextBoxViewExtension.inputElement && generation === BrowserInvisibleTextBoxViewExtension.compositionGeneration;
		}

		// A keystroke the browser applied outside a composition, sent as the edit it made to the value the TextBox holds:
		// the whole text doesn't cross to .NET, and nothing comes back when the TextBox takes the edit as is. Returns false
		// when the TextBox needs the whole text instead (the value it holds is unknown here, or another element has focus).
		private static syncEditFromInput(input: HTMLInputElement | HTMLTextAreaElement): boolean {
			const before = BrowserInvisibleTextBoxViewExtension.managedValue;
			const value = input.value;
			if (before === null || before === value) {
				return false;
			}

			const caret = input.selectionStart === input.selectionEnd ? input.selectionEnd : null;
			const [start, removed, inserted] = BrowserInvisibleTextBoxViewExtension.findEdit(before, value, caret);
			const fromVersion = BrowserInvisibleTextBoxViewExtension.managedVersion;
			BrowserInvisibleTextBoxViewExtension.syncedValue = value;
			const toVersion = BrowserInvisibleTextBoxViewExtension.markManaged(input);
			const backward = input.selectionDirection == "backward";
			return BrowserInvisibleTextBoxViewExtension._exports.OnInputTextEdited(
				fromVersion,
				toVersion,
				before.length,
				start,
				removed,
				inserted,
				backward ? input.selectionEnd : input.selectionStart,
				backward ? input.selectionStart - input.selectionEnd : input.selectionEnd - input.selectionStart);
		}

		// The edit that turns before into after: the range of before it replaces, and what it puts there. A keyboard's edit
		// ends at the caret: two string comparisons confirm it, and only the edited characters are scanned. A surrogate pair
		// stays whole on both sides: a lone surrogate doesn't survive the trip between JavaScript and .NET.
		private static findEdit(before: string, after: string, caret: number | null): [number, number, string] {
			const delta = after.length - before.length;
			let start = -1;
			let endBefore = 0;
			let endAfter = 0;
			if (caret !== null && caret <= after.length && caret - delta >= 0 && caret - delta <= before.length
				&& after.substring(caret) === before.substring(caret - delta)) {
				let s = Math.min(caret, caret - delta);
				while (s > 0 && before.charCodeAt(s - 1) !== after.charCodeAt(s - 1)) {
					s--;
				}
				if (before.substring(0, s) === after.substring(0, s)) {
					start = s;
					endBefore = caret - delta;
					endAfter = caret;
				}
			}

			if (start < 0) {
				const shorter = Math.min(before.length, after.length);
				start = 0;
				while (start < shorter && before.charCodeAt(start) === after.charCodeAt(start)) {
					start++;
				}
				let suffix = 0;
				const maxSuffix = shorter - start;
				while (suffix < maxSuffix && before.charCodeAt(before.length - 1 - suffix) === after.charCodeAt(after.length - 1 - suffix)) {
					suffix++;
				}
				endBefore = before.length - suffix;
				endAfter = after.length - suffix;
			}

			if (start > 0 && BrowserInvisibleTextBoxViewExtension.isHighSurrogate(before.charCodeAt(start - 1))) {
				start--;
			}
			if (endBefore < before.length && BrowserInvisibleTextBoxViewExtension.isLowSurrogate(before.charCodeAt(endBefore))) {
				endBefore++;
				endAfter++;
			}

			return [start, endBefore - start, after.substring(start, endAfter)];
		}

		private static isHighSurrogate(c: number) {
			return c >= 0xD800 && c <= 0xDBFF;
		}

		private static isLowSurrogate(c: number) {
			return c >= 0xDC00 && c <= 0xDFFF;
		}

		// Records the input's value as the one the TextBox holds, under a new version.
		private static markManaged(input: HTMLInputElement | HTMLTextAreaElement): number {
			BrowserInvisibleTextBoxViewExtension.managedValue = input.value;
			return ++BrowserInvisibleTextBoxViewExtension.managedVersion;
		}

		private static syncTextFromInput(input: HTMLInputElement | HTMLTextAreaElement) {
			// The TextBox gets the whole text and decides what the input holds next (see setText).
			BrowserInvisibleTextBoxViewExtension.managedValue = null;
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

		// The browser undid or redid something in the input (its Edit menu, a keyboard's undo key, a page's execCommand). Its
		// history doesn't know what the TextBox changed or refused, so the event only says which way to go: the TextBox steps
		// through its own history, as on WinUI, and its text goes back to the input. Cancelling beforeinput instead would
		// leave the browser nothing to redo, and execCommand doesn't raise it.
		private static syncHistoryCommand(input: HTMLInputElement | HTMLTextAreaElement, redo: boolean) {
			const owner = BrowserInvisibleTextBoxViewExtension.currentHandle;
			if (BrowserInvisibleTextBoxViewExtension.isComposing) {
				// The composition ends with the text the TextBox has, which the step then starts from. A compositionend that
				// still comes is ignored.
				const wasReported = BrowserInvisibleTextBoxViewExtension.isCompositionReported;
				BrowserInvisibleTextBoxViewExtension.compositionGeneration++;
				BrowserInvisibleTextBoxViewExtension.resetComposition();
				if (wasReported) {
					if (WebAssemblyThreading.isThreadingEnabled()) {
						BrowserInvisibleTextBoxViewExtension.enqueue(() => BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionEndedAsync());
					} else {
						BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionEnded();
					}
				}
				// A TextCompositionEnded handler may have moved focus: the command isn't for the TextBox that has the input now.
				if (input !== BrowserInvisibleTextBoxViewExtension.inputElement || owner !== BrowserInvisibleTextBoxViewExtension.currentHandle) {
					return;
				}
			}
			BrowserInvisibleTextBoxViewExtension.managedValue = null;
			BrowserInvisibleTextBoxViewExtension.syncedValue = input.value;
			if (WebAssemblyThreading.isThreadingEnabled()) {
				// Focus may move before the UI thread applies it, in the handler above for example: it checks the owner itself.
				BrowserInvisibleTextBoxViewExtension.enqueue(() => BrowserInvisibleTextBoxViewExtension._exports.OnHistoryCommandAsync(redo, owner));
			} else {
				BrowserInvisibleTextBoxViewExtension._exports.OnHistoryCommand(redo);
			}
		}

		// Keeps the browser's Undo and Redo enabled while the TextBox has a step for them: the browser's history has other
		// steps than the TextBox's, and Firefox empties it when the value is written. An edit that is taken back at once
		// leaves an entry, whose content doesn't matter (see syncHistoryCommand).
		public static keepHistoryCommands(canUndo: boolean, canRedo: boolean) {
			const input = BrowserInvisibleTextBoxViewExtension.inputElement;
			const value = input?.value;
			// Later in this task: browsers refuse an execCommand inside the one that raised the input event.
			queueMicrotask(() => {
				if (input == null
					|| input !== BrowserInvisibleTextBoxViewExtension.inputElement
					|| input.value !== value
					|| BrowserInvisibleTextBoxViewExtension.isComposing
					// An edit may pan the page to the off-screen input (see applyEdit).
					|| BrowserInvisibleTextBoxViewExtension.keepsInputOffscreen
					|| document.activeElement !== input
					|| input.readOnly) {
					return;
				}

				const selectionStart = input.selectionStart;
				const selectionEnd = input.selectionEnd;
				const selectionDirection = input.selectionDirection;
				BrowserInvisibleTextBoxViewExtension.isWritingEdit = true;
				try {
					const addsUndo = canUndo && !document.queryCommandEnabled("undo");
					// Adding an undo entry drops the redo entries.
					const addsRedo = canRedo && (addsUndo || !document.queryCommandEnabled("redo"));
					if (!addsUndo && !addsRedo) {
						return;
					}

					input.setSelectionRange(value.length, value.length);
					if (addsUndo) {
						document.execCommand("insertText", false, "x");
						document.execCommand("delete", false);
					}
					if (addsRedo) {
						document.execCommand("insertText", false, "x");
						document.execCommand("undo", false);
					}
				} catch {
					// Removed or wrapped by the page: the browser's command stays disabled.
				} finally {
					BrowserInvisibleTextBoxViewExtension.isWritingEdit = false;
				}

				BrowserInvisibleTextBoxViewExtension.pushGeneration++;
				if (input.value !== value) {
					input.value = value;
				}
				input.setSelectionRange(selectionStart, selectionEnd, selectionDirection);
			});
		}

		// Every composition field except compositionGeneration, which superseded composition events are checked against.
		private static resetComposition() {
			BrowserInvisibleTextBoxViewExtension.isComposing = false;
			BrowserInvisibleTextBoxViewExtension.isCompositionReported = false;
			BrowserInvisibleTextBoxViewExtension.compositionText = "";
			BrowserInvisibleTextBoxViewExtension.pendingCompositionStart = -1;
			BrowserInvisibleTextBoxViewExtension.pendingText = null;
			BrowserInvisibleTextBoxViewExtension.reportedText = null;
			BrowserInvisibleTextBoxViewExtension.pendingCommit = null;
			BrowserInvisibleTextBoxViewExtension.preeditRemoved = false;
		}

		// A textarea normalizes line breaks to \n, and an input strips them.
		private static asInputValue(input: HTMLInputElement | HTMLTextAreaElement, text: string) {
			return input instanceof HTMLTextAreaElement ? text.replace(/\r\n?/g, "\n") : text.replace(/[\r\n]/g, "");
		}

		// Applies the same keydown/keyup guards used on the invisible <input> to any text input
		// that must delegate character insertion to managed TextBox KeyDown handling.
		// Without these guards, focused text inputs (e.g. the a11y semantic <input>) would insert
		// the character natively AND via the managed path, producing duplicated input.
		public static attachTextInputKeyHandlers(input: HTMLInputElement | HTMLTextAreaElement, acceptsReturn: boolean) {
			input.addEventListener("keydown", (ev: KeyboardEvent) => {
				const acceptsReturnNow = input === BrowserInvisibleTextBoxViewExtension.inputElement
					? BrowserInvisibleTextBoxViewExtension.acceptsReturn
					: acceptsReturn;

				// During IME composition, let the browser/IME handle all keys.
				// stopPropagation prevents BrowserKeyboardInputSource from calling preventDefault.
				if (ev.isComposing) {
					ev.stopPropagation();
					return;
				}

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
				// BrowserKeyboardInputSource raises the managed KeyDown. The flag prevents the
				// keyup branch below from dispatching a duplicate OnEnterKeyPressed.
				// This enables focus navigation (e.g., Uno.Toolkit's AutoFocusNext) on mobile browsers
				if ((ev.key === "Enter" || ev.keyCode === 13) && !acceptsReturnNow) {
					// Don't call preventDefault() to allow the key event to propagate to document listeners
					BrowserInvisibleTextBoxViewExtension.enterHandledByKeyDown = true;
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

				// A key comes up in a task after compositionend's, so the input event that would apply the announced commit
				// will no longer come: the composition ends first, and the key isn't held back as part of it.
				const announcedCommit = BrowserInvisibleTextBoxViewExtension.pendingCommit;
				if (announcedCommit !== null && input === BrowserInvisibleTextBoxViewExtension.inputElement) {
					BrowserInvisibleTextBoxViewExtension.endWithoutCommitInput(input, announcedCommit);
				}

				// Android virtual keyboards (Gboard/SwiftKey/Samsung/AOSP) report keydown
				// with keyCode 229 ("Unidentified") for Enter, which is stopPropagation'd
				// above so it never reaches BrowserKeyboardInputSource. They DO report keyup
				// with key === "Enter" though - use that to raise the managed KeyDown so
				// focus-navigation patterns (Uno.Toolkit AutoFocusNext, FocusManager) work
				// on Android browsers. The flag guards against double-dispatch on desktop/iOS,
				// where the keydown branch already routed Enter through the document listener.
				if (!acceptsReturnNow
					&& ev.key === "Enter"
					&& !BrowserInvisibleTextBoxViewExtension.enterHandledByKeyDown
					&& !ev.isComposing) {
					ev.preventDefault();
					// OnEnterKeyPressed raises both KeyDown and KeyUp: the document listener must not raise another KeyUp.
					ev.stopPropagation();
					if (WebAssemblyThreading.isThreadingEnabled()) {
						BrowserInvisibleTextBoxViewExtension.enqueue(() => BrowserInvisibleTextBoxViewExtension._exports.OnEnterKeyPressedAsync());
					} else {
						BrowserInvisibleTextBoxViewExtension._exports.OnEnterKeyPressed();
					}
				}

				if (ev.key === "Enter" || ev.keyCode === 13) {
					BrowserInvisibleTextBoxViewExtension.enterHandledByKeyDown = false;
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

		// A read-only input still takes focus, a caret, a selection, key events and copy, which the TextBox needs; it
		// only refuses edits, so mobile browsers don't open the soft keyboard for it.
		public static setReadOnly(isReadOnly: boolean) {
			const input = BrowserInvisibleTextBoxViewExtension.inputElement;
			if (input) {
				input.readOnly = isReadOnly;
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

		public static focus(handle: number, isTextBox: boolean, isPassword: boolean, text: string, acceptsReturn: boolean, inputMode: string, enterKeyHint: string, isReadOnly: boolean): boolean {
			// Supersede any detach a preceding managed blur scheduled: focus is moving between
			// TextBoxes, and detaching in between would dismiss the soft keyboard (see blur).
			BrowserInvisibleTextBoxViewExtension.detachGeneration++;

			const semanticElement = document.getElementById(`uno-semantics-${handle}`);
			if (semanticElement && document.activeElement === semanticElement) {
				BrowserInvisibleTextBoxViewExtension.detach();
				return false;
			}

			const existingInput = BrowserInvisibleTextBoxViewExtension.inputElement;
			const wasComposing = BrowserInvisibleTextBoxViewExtension.isCompositionReported;
			if (existingInput != null && BrowserInvisibleTextBoxViewExtension.canRetarget(existingInput, isPassword, acceptsReturn, isReadOnly)) {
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
				this.createInput(isPassword, text, acceptsReturn, inputMode, enterKeyHint, isReadOnly);
				BrowserInvisibleTextBoxViewExtension.runSuppressingBlur(() => {
					BrowserInvisibleTextBoxViewExtension.inputElement.focus(BrowserInvisibleTextBoxViewExtension.focusOptions);
					existingInput?.remove();
				});
			}

			BrowserInvisibleTextBoxViewExtension.currentHandle = Number(handle);
			BrowserInvisibleTextBoxViewExtension.isTextBoxInput = isTextBox;

			// The replaced input's compositionend is ignored (see isActiveComposition), so a composition still open on it
			// ends here: the same TextBox re-entered (a tap changing its focus state mid-word) would otherwise stay composing.
			if (wasComposing) {
				if (WebAssemblyThreading.isThreadingEnabled()) {
					BrowserInvisibleTextBoxViewExtension.enqueue(() => BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionEndedAsync());
				} else {
					BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionEnded();
				}
			}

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
		private static canRetarget(input: HTMLInputElement | HTMLTextAreaElement, isPassword: boolean, acceptsReturn: boolean, isReadOnly: boolean): boolean {
			// Mobile browsers show or hide the soft keyboard when an element takes focus, not when readOnly flips on the
			// focused one: moving between a read-only and an editable TextBox focuses a new input.
			if (BrowserInvisibleTextBoxViewExtension.isComposing || input.readOnly !== isReadOnly) {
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
			const wasComposing = BrowserInvisibleTextBoxViewExtension.isCompositionReported;
			// Blur explicitly before removing: the .blur() method dispatches synchronously, so it
			// lands inside the suppression window. WebKit can otherwise defer the implicit blur that
			// fires on element removal past that window, which would clear the wrong TextBox's focus.
			BrowserInvisibleTextBoxViewExtension.inputElement?.blur();
			BrowserInvisibleTextBoxViewExtension.inputElement?.remove();
			BrowserInvisibleTextBoxViewExtension.inputElement = null;
			BrowserInvisibleTextBoxViewExtension.managedValue = null;
			// The removed input's compositionend is ignored, so a composition still open on it ends here: when the TextBox
			// keeps focus (accessibility handing it over to its semantic element), nothing else would end it.
			if (wasComposing) {
				BrowserInvisibleTextBoxViewExtension.resetComposition();
				if (WebAssemblyThreading.isThreadingEnabled()) {
					BrowserInvisibleTextBoxViewExtension.enqueue(() => BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionEndedAsync());
				} else {
					BrowserInvisibleTextBoxViewExtension._imeExports.OnCompositionEnded();
				}
			}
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

		// Returns the version under which the input holds the text (see applyEdit), or -1 while a composition keeps its value.
		public static setText(text: string): number {
			const input = BrowserInvisibleTextBoxViewExtension.inputElement;
			if (input != null) {
				// While a composition edits the text, the browser owns the value: overwriting it would destroy the
				// composition. A TextBox text that differs from it (an app edit, MaxLength) is reconciled once it ends,
				// unless the TextBox refused the edit or cut its text before the composition: it then ends the composition first.
				if (BrowserInvisibleTextBoxViewExtension.isCompositionReported) {
					BrowserInvisibleTextBoxViewExtension.pendingText = BrowserInvisibleTextBoxViewExtension.asInputValue(input, text) === input.value ? null : text;
					BrowserInvisibleTextBoxViewExtension.managedValue = null;
					return -1;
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
				return BrowserInvisibleTextBoxViewExtension.markManaged(input);
			}
			return -1;
		}

		// Writes a keystroke the TextBox applied as an edit of the value it was last told the input holds (version), through
		// the browser's editing: assigning the whole value makes the browser lay out all of it again, a cost that grows with
		// the text. Returns the new version, or -1 when the TextBox must write the whole text: the input's value isn't that
		// one any more, a composition owns it, or the browser didn't apply the edit exactly.
		public static applyEdit(version: number, length: number, start: number, removed: number, inserted: string): number {
			const input = BrowserInvisibleTextBoxViewExtension.inputElement;
			const before = input?.value;
			if (!(input instanceof HTMLTextAreaElement)
				|| !BrowserInvisibleTextBoxViewExtension.writesEdits
				// Threaded: the TextBox's text is written whole, as every other write there.
				|| WebAssemblyThreading.isThreadingEnabled()
				|| version !== BrowserInvisibleTextBoxViewExtension.managedVersion
				|| before !== BrowserInvisibleTextBoxViewExtension.managedValue
				|| before.length !== length
				|| BrowserInvisibleTextBoxViewExtension.isComposing
				|| BrowserInvisibleTextBoxViewExtension.isCompositionReported
				// WebKit may reveal the caret after an edit, which on iOS would pan the page to the off-screen input.
				|| BrowserInvisibleTextBoxViewExtension.keepsInputOffscreen
				|| document.activeElement !== input
				|| input.readOnly
				|| start < 0 || removed < 0 || start + removed > length
				|| removed > BrowserInvisibleTextBoxViewExtension.maxEditLength
				|| inserted.length > BrowserInvisibleTextBoxViewExtension.maxEditLength) {
				return -1;
			}

			// The TextBox's line breaks are one \r each, a textarea's one \n: an edit whose text changes length here (an input
			// strips line breaks) doesn't index the value the same way.
			const text = BrowserInvisibleTextBoxViewExtension.asInputValue(input, inserted);
			if (text.length !== inserted.length) {
				return -1;
			}

			const selectionStart = input.selectionStart;
			const selectionEnd = input.selectionEnd;
			const selectionDirection = input.selectionDirection;
			const end = start + removed;
			let applied = false;
			BrowserInvisibleTextBoxViewExtension.isWritingEdit = true;
			try {
				input.setSelectionRange(start, end);
				applied = typeof document.execCommand === "function"
					&& (text.length > 0
						? document.execCommand("insertText", false, text)
						: document.execCommand("delete", false));
			} catch {
				// Removed or wrapped by the page: the whole text is written instead.
				applied = false;
			} finally {
				BrowserInvisibleTextBoxViewExtension.isWritingEdit = false;
			}
			BrowserInvisibleTextBoxViewExtension.pushGeneration++;

			const after = input.value;
			if (!applied
				|| after.length !== length - removed + text.length
				|| !after.startsWith(text, start)
				|| after.substring(0, start) !== before.substring(0, start)
				|| after.substring(start + text.length) !== before.substring(end)) {
				// The setText that follows puts the whole text back.
				BrowserInvisibleTextBoxViewExtension.managedValue = null;
				return -1;
			}

			// Where the TextBox's caret was: it moves it on its own if the keystroke moved it.
			if (selectionStart !== null && selectionEnd !== null) {
				const restoredStart = Math.min(selectionStart, after.length);
				input.setSelectionRange(restoredStart, Math.max(restoredStart, Math.min(selectionEnd, after.length)), selectionDirection);
			}
			BrowserInvisibleTextBoxViewExtension.syncedValue = after;
			return BrowserInvisibleTextBoxViewExtension.markManaged(input);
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
			BrowserInvisibleTextBoxViewExtension.managedValue = null;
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
