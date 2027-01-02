/**
 * Modal Focus Trap API Contract
 * Manages focus trapping for ContentDialog and modal overlays.
 */

/**
 * Activates a modal focus trap.
 * Sets aria-hidden="true" on all semantic elements outside the modal (not on its ancestors),
 * and role="dialog" with aria-modal="true" on the modal's semantic element. The modal's own elements that traps
 * below it hid (modals activated together) get their state back.
 * Focus left on what was just hidden moves to the modal's semantic element.
 * Saves the trigger element handle for focus restoration.
 *
 * @param modalHandle - Handle of the modal container element
 * @param triggerHandle - Handle of the element that opened the modal (for focus restore)
 * @param focusableHandles - Ordered array of focusable element handles within the modal
 * @param elementHandle - Handle of the semantic element that exposes the modal (a ContentDialog's popup), if not the modal's own
 */
declare function activateFocusTrap(
    modalHandle: number,
    triggerHandle: number,
    focusableHandles: number[],
    elementHandle?: number
): void;

/**
 * Deactivates the current modal focus trap.
 * Removes aria-hidden from background elements.
 * Restores focus to the trigger element.
 * If nested, reactivates the parent modal's trap.
 *
 * @param modalHandle - Handle of the modal being closed
 */
declare function deactivateFocusTrap(modalHandle: number): void;

/**
 * Updates the list of focusable elements within the active modal.
 * Called when modal content changes (e.g., buttons enabled/disabled).
 *
 * @param modalHandle - Handle of the modal container
 * @param focusableHandles - Updated ordered array of focusable handles
 */
declare function updateFocusTrapChildren(
    modalHandle: number,
    focusableHandles: number[]
): void;

/**
 * Returns whether a focus trap is currently active.
 */
declare function isFocusTrapActive(): boolean;

/**
 * Returns the handle of the active modal, or 0 if no trap is active.
 */
declare function getActiveTrapHandle(): number;

/**
 * Hides a semantic element added while traps are active, with the semantic elements it was created with (a split
 * button's two buttons), as each trap would have had it been there when it opened, so it is restored once, when
 * the last of them closes. In a hidden subtree, only the traps that hid its nearest hidden ancestor record it.
 *
 * @param handle - Handle of the added semantic element
 * @param inHiddenOnly - Popup content: hidden only when it lies in a hidden subtree (a lower modal), as a popup
 *   opened over the top modal stays exposed
 */
declare function hideBehindModals(handle: number, inHiddenOnly?: boolean): void;

/**
 * Hides an element that got into a hidden subtree without being hidden itself (a list item realized or moved
 * there), so it is no tab stop while hidden.
 */
declare function hideIfInHiddenSubtree(element: HTMLElement): void;

/**
 * Exposes a popup that lies over the active modal (open when accessibility was enabled), as it is when it opens
 * after that modal. A modal activated after it hides it again.
 *
 * @param handle - Handle of the popup's semantic element
 */
declare function exposeAboveModals(handle: number): void;

/**
 * Returns whether an element is hidden behind the active modal.
 */
declare function isHiddenBehindModal(element: HTMLElement): boolean;

/**
 * Returns the element to give browser focus for focus moved to the given one: the active modal's semantic
 * element when the given one is hidden behind it.
 */
declare function getFocusTarget(element: HTMLElement): HTMLElement;

/**
 * Sets an element's tabindex. While traps hide the element, sets the tabindex it gets back once they close; an
 * element hidden only through an ancestor is hidden itself first. Every tabindex change of an existing semantic
 * element goes through it.
 */
declare function setTabIndex(element: HTMLElement, tabIndex: number): void;

/**
 * Returns an element's tabindex. While traps hide the element, the tabindex it gets back once they close.
 */
declare function getTabIndex(element: HTMLElement): number;
