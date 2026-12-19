namespace Uno.UI.Runtime {

	interface HiddenElement {
		element: HTMLElement;
		originalAriaHidden: string | null;
		originalTabIndex: string | null;
	}

	interface FocusTrapState {
		modalHandle: number;
		elementHandle: number;
		originalRole: string | null;
		originalAriaModal: string | null;
		triggerHandle: number;
		focusableHandles: number[];
		hiddenElements: HiddenElement[];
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
		 * elementHandle is the semantic element that exposes the modal, when it isn't the modal's own.
		 */
		public static activateFocusTrap(modalHandle: number, triggerHandle: number, focusableHandles: number[], elementHandle: number = modalHandle): void {
			const parentState = FocusTrap.activeTrap;

			// Hide all semantic elements outside the modal
			const semanticsRoot = document.getElementById("uno-semantics-root");
			const modalElement = document.getElementById(`uno-semantics-${elementHandle}`);
			const hiddenElements: HiddenElement[] = [];

			if (semanticsRoot && modalElement) {
				const allElements = semanticsRoot.querySelectorAll("[id^='uno-semantics-']");
				allElements.forEach((el: HTMLElement) => {
					// Its ancestors (at least the application root) aren't outside it: hiding them would hide the modal too.
					if (el !== modalElement && !modalElement.contains(el) && !el.contains(modalElement)) {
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

			// Dialogs made modal together (accessibility enabled with several open) were hidden by the traps below:
			// this modal's own elements get their state back.
			if (modalElement) {
				FocusTrap.takeBack(modalElement, parentState);
			}

			// Set role="dialog" on modal element
			const originalRole = modalElement?.getAttribute("role") ?? null;
			const originalAriaModal = modalElement?.getAttribute("aria-modal") ?? null;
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
				elementHandle,
				originalRole,
				originalAriaModal,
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

			// Focus left on what was just hidden (nothing in the modal to focus) moves to the modal itself: like every
			// semantic element, it has a tabindex.
			const active = document.activeElement;
			if (modalElement && active instanceof HTMLElement && FocusTrap.isHiddenBehindModal(active)) {
				modalElement.focus({ preventScroll: true });
			}
		}

		/**
		 * Whether an element is hidden behind the active modal (or another hidden part of the page).
		 */
		public static isHiddenBehindModal(element: HTMLElement): boolean {
			return FocusTrap.activeTrap !== null && element.closest("[aria-hidden='true']") !== null;
		}

		/**
		 * The element to give browser focus for focus moved to the given one: the active modal's own element when
		 * the given one is hidden behind it, so browser focus never lands on content assistive technology can't see.
		 */
		public static getFocusTarget(element: HTMLElement): HTMLElement {
			const trap = FocusTrap.activeTrap;
			if (trap && FocusTrap.isHiddenBehindModal(element)) {
				return document.getElementById(`uno-semantics-${trap.elementHandle}`) ?? element;
			}

			return element;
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
						FocusTrap.restoreDialogRole(target);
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

			// Restore the modal element's own role
			FocusTrap.restoreDialogRole(trap);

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
		 * Hides an element added while traps are active, with the semantic elements it was created with (a split
		 * button's two buttons). inHiddenOnly: only when it lies in a hidden subtree (popup content: a popup opened over
		 * the top modal stays exposed).
		 */
		public static hideBehindModals(handle: number, inHiddenOnly: boolean = false): void {
			const element = document.getElementById(`uno-semantics-${handle}`);
			if (element) {
				FocusTrap.hideElementBehindModals(element, inHiddenOnly);
				element.querySelectorAll<HTMLElement>("[id^='uno-semantics-']").forEach(part => FocusTrap.hideElementBehindModals(part, true));
			}
		}

		/**
		 * Hides an element that got into a hidden subtree without a record of its own (a list item realized or moved
		 * there), so it is no tab stop while hidden.
		 */
		public static hideIfInHiddenSubtree(element: HTMLElement): void {
			FocusTrap.hideElementBehindModals(element, true);
		}

		/**
		 * Gives a popup's elements back their state from every trap: the popup lies over the active modal (it was open
		 * when accessibility was enabled), as it does when it opens after that modal.
		 */
		public static exposeAboveModals(handle: number): void {
			const element = document.getElementById(`uno-semantics-${handle}`);
			if (element) {
				FocusTrap.takeBack(element, FocusTrap.activeTrap);
			}
		}

		// Hides an element as each trap would have, had it been there when they opened, so it is restored once, when
		// the last of them closes: the lowest of those records its own state, the others the hidden state. Outside
		// popups that is every trap. In a hidden subtree it is the traps that hid its nearest hidden ancestor (they are
		// the top ones): a lower dialog, or a flyout opened from one, was hidden only by the traps opened after it.
		private static hideElementBehindModals(element: HTMLElement, inHiddenOnly: boolean): void {
			if (!FocusTrap.activeTrap || element.getAttribute("aria-hidden") === "true") {
				return;
			}

			const hiddenAncestor = inHiddenOnly ? element.parentElement?.closest("[aria-hidden='true']") : null;
			if (inHiddenOnly && !hiddenAncestor) {
				return;
			}

			const traps: FocusTrapState[] = [];
			for (let trap: FocusTrapState | null = FocusTrap.activeTrap; trap; trap = trap.parentState) {
				if (inHiddenOnly && !trap.hiddenElements.some(item => item.element === hiddenAncestor)) {
					break;
				}

				traps.unshift(trap);
			}

			for (const trap of traps) {
				trap.hiddenElements.push({
					element,
					originalAriaHidden: element.getAttribute("aria-hidden"),
					originalTabIndex: element.getAttribute("tabindex")
				});
				element.setAttribute("aria-hidden", "true");
				element.setAttribute("tabindex", "-1");
			}
		}

		// Restores, and forgets, the records of the container and its elements in the given trap and every trap below
		// it. The lowest trap's record holds an element's own state, and goes last.
		private static takeBack(container: HTMLElement, from: FocusTrapState | null): void {
			for (let trap = from; trap; trap = trap.parentState) {
				trap.hiddenElements = trap.hiddenElements.filter(item => {
					if (!container.contains(item.element)) {
						return true;
					}

					FocusTrap.restoreHiddenElement(item);
					return false;
				});
			}
		}

		/**
		 * Sets an element's tabindex. While traps hide the element, it sets the tabindex it gets back once they close.
		 */
		public static setTabIndex(element: HTMLElement, tabIndex: number): void {
			let own = FocusTrap.getOwnState(element);
			if (!own && FocusTrap.activeTrap) {
				// Hidden only through an ancestor, it becomes hidden itself, so it is no tab stop either.
				FocusTrap.hideElementBehindModals(element, true);
				own = FocusTrap.getOwnState(element);
			}

			if (own) {
				own.originalTabIndex = String(tabIndex);
			} else {
				element.tabIndex = tabIndex;
			}
		}

		/**
		 * An element's tabindex. While traps hide the element, the tabindex it gets back once they close.
		 */
		public static getTabIndex(element: HTMLElement): number {
			const own = FocusTrap.getOwnState(element);
			if (!own) {
				return element.tabIndex;
			}

			// Without one (a heading, a row), a semantic element is no tab stop.
			return own.originalTabIndex === null ? -1 : Number(own.originalTabIndex);
		}

		// The record of an element hidden by traps that holds its own state: the lowest trap's (the ones above it
		// recorded the hidden state).
		private static getOwnState(element: HTMLElement): HiddenElement | undefined {
			if (!FocusTrap.activeTrap || element.getAttribute("aria-hidden") !== "true") {
				return undefined;
			}

			let own: HiddenElement | undefined;
			for (let trap: FocusTrapState | null = FocusTrap.activeTrap; trap; trap = trap.parentState) {
				own = trap.hiddenElements.find(item => item.element === element) ?? own;
			}

			return own;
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

		private static restoreHiddenElement(item: HiddenElement): void {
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

		private static restoreDialogRole(trap: FocusTrapState): void {
			const modalElement = document.getElementById(`uno-semantics-${trap.elementHandle}`);
			if (modalElement) {
				FocusTrap.restoreAttribute(modalElement, "role", trap.originalRole);
				FocusTrap.restoreAttribute(modalElement, "aria-modal", trap.originalAriaModal);
			}
		}

		private static restoreAttribute(element: HTMLElement, name: string, value: string | null): void {
			if (value !== null) {
				element.setAttribute(name, value);
			} else {
				element.removeAttribute(name);
			}
		}
	}
}
