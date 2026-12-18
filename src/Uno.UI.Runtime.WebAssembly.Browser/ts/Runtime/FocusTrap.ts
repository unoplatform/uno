namespace Uno.UI.Runtime {

	interface FocusTrapState {
		modalHandle: number;
		triggerHandle: number;
		focusableHandles: number[];
		hiddenElements: { element: HTMLElement; originalAriaHidden: string | null; originalTabIndex: string | null }[];
		keydownHandler: (e: KeyboardEvent) => void;
		parentState: FocusTrapState | null;
	}

	/**
	 * Modal focus trap for ContentDialog and modal overlays.
	 * Manages aria-hidden on background, Tab/Shift+Tab wrapping,
	 * nested modal support, and focus restoration on close.
	 */
	export class FocusTrap {
		private static activeTrap: FocusTrapState | null = null;

		/**
		 * Activates a focus trap for a modal dialog.
		 * Hides background elements and starts Tab wrapping.
		 */
		public static activateFocusTrap(modalHandle: number, triggerHandle: number, focusableHandles: number[]): void {
			const parentState = FocusTrap.activeTrap;

			// Hide all semantic elements outside the modal
			const semanticsRoot = document.getElementById("uno-semantics-root");
			const modalElement = document.getElementById(`uno-semantics-${modalHandle}`);
			const hiddenElements: FocusTrapState["hiddenElements"] = [];

			if (semanticsRoot && modalElement) {
				const allElements = semanticsRoot.querySelectorAll("[id^='uno-semantics-']");
				allElements.forEach((el: HTMLElement) => {
					if (el !== modalElement && !modalElement.contains(el)) {
						hiddenElements.push({
							element: el,
							originalAriaHidden: el.getAttribute("aria-hidden"),
							originalTabIndex: el.getAttribute("tabindex")
						});
						el.setAttribute("aria-hidden", "true");
						el.setAttribute("tabindex", "-1");
					}
				});
			}

			// Set role="dialog" on modal element
			if (modalElement) {
				modalElement.setAttribute("role", "dialog");
				modalElement.setAttribute("aria-modal", "true");
			}

			// Create keydown handler for Tab wrapping.
			// Use capture phase so user code cannot stopPropagation() to escape the trap.
			const keydownHandler = (e: KeyboardEvent) => {
				if (e.key === "Tab") {
					const wrapped = FocusTrap.handleTrapTab(modalHandle, e.shiftKey);
					if (wrapped) {
						e.preventDefault();
					}
				}
			};

			document.addEventListener("keydown", keydownHandler, true);

			FocusTrap.activeTrap = {
				modalHandle,
				triggerHandle,
				focusableHandles,
				hiddenElements,
				keydownHandler,
				parentState
			};

			// Focus the first focusable element in the modal
			if (focusableHandles.length > 0) {
				const firstElement = document.getElementById(`uno-semantics-${focusableHandles[0]}`);
				if (firstElement) {
					Accessibility.focusNode(firstElement, false);
				}
			}
		}

		/**
		 * Deactivates the focus trap for a modal dialog.
		 * Restores background elements and focus.
		 */
		public static deactivateFocusTrap(modalHandle: number): void {
			const trap = FocusTrap.activeTrap;
			if (!trap) {
				return;
			}

			// Handle out-of-order deactivation: if the requested modal is not
			// the topmost, walk the parent chain to find and remove it.
			if (trap.modalHandle !== modalHandle) {
				let current: FocusTrapState | null = trap;
				while (current) {
					if (current.parentState?.modalHandle === modalHandle) {
						const target = current.parentState;
						document.removeEventListener("keydown", target.keydownHandler, true);
						FocusTrap.handOverHiddenElements(target, current);
						FocusTrap.handOverTrigger(target, current);
						FocusTrap.removeDialogRole(target.modalHandle);
						// Splice out of linked list
						current.parentState = target.parentState;
						return;
					}
					current = current.parentState;
				}
				return;
			}

			// Remove keydown handler (must match capture phase used in activate)
			document.removeEventListener("keydown", trap.keydownHandler, true);

			// Restore hidden elements
			FocusTrap.restoreHiddenElements(trap);

			// Remove dialog role
			FocusTrap.removeDialogRole(modalHandle);

			// Reactivate parent trap or clear
			FocusTrap.activeTrap = trap.parentState;

			// Restore focus to trigger element, with fallback to parent trap or body
			if (trap.triggerHandle) {
				const triggerElement = document.getElementById(`uno-semantics-${trap.triggerHandle}`);
				if (triggerElement) {
					Accessibility.focusNode(triggerElement, false);
				} else if (trap.parentState && trap.parentState.focusableHandles.length > 0) {
					const fallback = document.getElementById(`uno-semantics-${trap.parentState.focusableHandles[0]}`);
					if (fallback) {
						Accessibility.focusNode(fallback, false);
					}
				}
			}
		}

		/**
		 * Updates the focusable children within a modal.
		 */
		public static updateFocusTrapChildren(modalHandle: number, focusableHandles: number[]): void {
			if (FocusTrap.activeTrap && FocusTrap.activeTrap.modalHandle === modalHandle) {
				FocusTrap.activeTrap.focusableHandles = focusableHandles;
			}
		}

		/**
		 * Handles Tab/Shift+Tab within a focus trap.
		 * Returns true if focus was wrapped.
		 */
		public static handleTrapTab(modalHandle: number, shiftKey: boolean): boolean {
			const trap = FocusTrap.activeTrap;
			if (!trap || trap.modalHandle !== modalHandle || trap.focusableHandles.length === 0) {
				return false;
			}

			// Focus on a part of a split button is focus on its node.
			const focused = document.activeElement;
			const activeElement = focused instanceof HTMLElement && focused.dataset.unoSplitPart
				? focused.parentElement
				: focused;
			const handles = trap.focusableHandles;

			// Find current position in focusable list
			let currentIndex = -1;
			for (let i = 0; i < handles.length; i++) {
				if (activeElement?.id === `uno-semantics-${handles[i]}`) {
					currentIndex = i;
					break;
				}
			}

			if (shiftKey) {
				// Shift+Tab: wrap from first to last
				if (currentIndex <= 0) {
					const lastElement = document.getElementById(`uno-semantics-${handles[handles.length - 1]}`);
					if (lastElement) {
						Accessibility.focusNode(lastElement, false);
						return true;
					}
				}
			} else {
				// Tab: wrap from last to first
				if (currentIndex >= handles.length - 1) {
					const firstElement = document.getElementById(`uno-semantics-${handles[0]}`);
					if (firstElement) {
						Accessibility.focusNode(firstElement, false);
						return true;
					}
				}
			}

			return false;
		}

		/**
		 * Returns whether a focus trap is currently active.
		 */
		public static isFocusTrapActive(): boolean {
			return FocusTrap.activeTrap !== null;
		}

		/**
		 * Returns the handle of the active modal, or 0 if no trap is active.
		 */
		public static getActiveTrapHandle(): number {
			return FocusTrap.activeTrap?.modalHandle ?? 0;
		}

		private static restoreHiddenElements(trap: FocusTrapState): void {
			for (const item of trap.hiddenElements) {
				FocusTrap.restoreHiddenElement(item);
			}
		}

		private static restoreHiddenElement(item: FocusTrapState["hiddenElements"][number]): void {
			if (item.originalAriaHidden !== null) {
				item.element.setAttribute("aria-hidden", item.originalAriaHidden);
			} else {
				item.element.removeAttribute("aria-hidden");
			}
			if (item.originalTabIndex !== null) {
				item.element.setAttribute("tabindex", item.originalTabIndex);
			} else {
				item.element.removeAttribute("tabindex");
			}
		}

		/**
		 * The trap above a closing one recorded, as the elements' original state, the state the closing trap gave them.
		 * It gets the closing trap's originals instead, and keeps the elements hidden while it is open.
		 */
		private static handOverHiddenElements(closing: FocusTrapState, above: FocusTrapState): void {
			for (const item of closing.hiddenElements) {
				const record = above.hiddenElements.find(r => r.element === item.element);
				if (record) {
					record.originalAriaHidden = item.originalAriaHidden;
					record.originalTabIndex = item.originalTabIndex;
				} else {
					FocusTrap.restoreHiddenElement(item);
				}
			}
		}

		/**
		 * A trap opened from inside a closing one would give focus back to an element that is gone:
		 * it gives it back where the closing one would have instead.
		 */
		private static handOverTrigger(closing: FocusTrapState, above: FocusTrapState): void {
			if (!document.getElementById(`uno-semantics-${above.triggerHandle}`)) {
				above.triggerHandle = closing.triggerHandle;
			}
		}

		private static removeDialogRole(modalHandle: number): void {
			const modalElement = document.getElementById(`uno-semantics-${modalHandle}`);
			if (modalElement) {
				modalElement.removeAttribute("role");
				modalElement.removeAttribute("aria-modal");
			}
		}
	}
}
