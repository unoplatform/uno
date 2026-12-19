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
	 * Manages aria-hidden on background, keeps Tab inside the modal,
	 * nested modal support, and focus restoration on close.
	 */
	export class FocusTrap {
		private static activeTrap: FocusTrapState | null = null;

		/**
		 * Activates a focus trap for a modal dialog.
		 * Hides background elements and keeps Tab inside the modal.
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

			// Managed focus navigation owns Tab (it cycles inside the dialog's popup); this only cancels the browser's own
			// Tab navigation, which would leave the modal. Capture phase, so app handlers can't stop it first.
			const keydownHandler = (e: KeyboardEvent) => {
				if (e.key === "Tab") {
					e.preventDefault();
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
