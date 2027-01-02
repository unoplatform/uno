namespace Uno.UI.Runtime {

	/**
	 * Type of semantic HTML element to create.
	 */
	export type SemanticElementType =
		| 'generic'      // <div> with ARIA role
		| 'button'       // <button>
		| 'togglebutton' // <button aria-pressed>
		| 'switch'       // <button role="switch" aria-checked>
		| 'heading'      // <h1>-<h6> (VoiceOver rotor heading navigation)
		| 'text'         // <p> (block) / <span> (inline) non-interactive body text
		| 'checkbox'     // <input type="checkbox">
		| 'radio'        // <input type="radio">
		| 'slider'       // <input type="range">
		| 'textbox'      // <input type="text">
		| 'textarea'     // <textarea>
		| 'password'     // <input type="password">
		| 'combobox'     // <div role="combobox">
		| 'listbox'      // <div role="listbox">
		| 'listitem'     // <div role="option">
		| 'link';        // <a>

	/**
	 * Slider orientation.
	 */
	export type SliderOrientation = 'horizontal' | 'vertical';

	/**
	 * Checkbox/Toggle state.
	 */
	export type CheckedState = 'true' | 'false' | 'mixed';

	/**
	 * Factory for creating semantic DOM elements.
	 * Each element type has specific event handlers that call back to managed code.
	 */
	export class SemanticElements {

		/**
		 * Gets the semantics root element.
		 */
		private static getSemanticsRoot(): HTMLElement | null {
			return document.getElementById("uno-semantics-root");
		}

		/**
		 * Gets callbacks from Accessibility class.
		 */
		private static getCallbacks() {
			return Accessibility.getCallbacks();
		}

		/**
		 * Sets an ARIA string attribute only when the value has meaningful (non-whitespace)
		 * content; otherwise the attribute is removed/omitted entirely.
		 *
		 * Emitting an empty (or whitespace-only) value such as `aria-label=""` is worse than
		 * omitting it: some screen readers announce "blank", and an empty value explicitly
		 * clears the accessible name rather than letting other name sources apply. A control
		 * with no accessible name must therefore have NO such attribute at all. This mirrors
		 * the omit-when-empty guard used by the generic Accessibility.ts setters.
		 */
		private static setAriaStringAttribute(
			element: HTMLElement,
			name: string,
			value: string | null | undefined
		): void {
			// Normalize: set the trimmed value (not the raw input). Leading/trailing whitespace
			// in aria-label causes inconsistent AT announcements (e.g. "  Name  " announces
			// differently across screen readers) and is never the author's intent.
			const trimmed = value ? value.trim() : "";
			if (trimmed.length > 0) {
				element.setAttribute(name, trimmed);
			} else {
				element.removeAttribute(name);
			}
		}

		/**
		 * Removes any existing DOM element with the given id to prevent duplicates.
		 * Returns the removed element (for potential reuse) or null.
		 */
		private static removeExistingById(id: string): HTMLElement | null {
			const existing = document.getElementById(id);
			if (existing) {
				existing.remove();
			}
			return existing;
		}

		/**
		 * Appends a created semantic element to its proper parent in the tree,
		 * or falls back to the semantics root if the parent is not found.
		 * Automatically removes any pre-existing element with the same id.
		 */
		private static appendToParent(
			element: HTMLElement,
			parentHandle: number,
			index: number | null
		): void {
			// Remove any pre-existing element with this id to prevent duplicates
			SemanticElements.removeExistingById(element.id);

			let parent: HTMLElement | null = null;
			if (parentHandle !== 0) {
				parent = document.getElementById(`uno-semantics-${parentHandle}`);
			}
			if (!parent) {
				Accessibility.debugWarn(`[A11y] TS appendToParent: parent NOT FOUND handle=${parentHandle} for element=${element.id} — falling back to semanticsRoot`);
				parent = SemanticElements.getSemanticsRoot();
			}
			if (parent) {
				if (index != null && index < parent.childElementCount) {
					parent.insertBefore(element, parent.children[index]);
				} else {
					parent.appendChild(element);
				}
			}
		}

		/**
		 * Applies common positioning and styling to all semantic elements.
		 */
		private static applyCommonStyles(
			element: HTMLElement,
			x: number,
			y: number,
			width: number,
			height: number,
			handle: number
		): void {
			element.style.position = 'absolute';
			element.style.left = `${x}px`;
			element.style.top = `${y}px`;
			element.style.width = `${width}px`;
			element.style.height = `${height}px`;
			element.id = `uno-semantics-${handle}`;

			const callbacks = this.getCallbacks();

			// Common event handlers
			element.addEventListener('focus', () => {
				if (callbacks.onFocus) {
					callbacks.onFocus(handle);
				}
			});

			element.addEventListener('blur', () => {
				if (callbacks.onBlur) {
					callbacks.onBlur(handle);
				}
			});

			// Apply debug styling if debug mode is enabled
			if (Accessibility.isDebugModeEnabled()) {
				element.style.outline = "2px solid rgba(0, 255, 0, 0.7)";
				element.style.backgroundColor = "rgba(0, 255, 0, 0.1)";
			}
		}

		/**
		 * Creates a button semantic element and appends it to the semantics root.
		 * Called from C# via JSImport.
		 */
		public static createButtonElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			label: string | null,
			disabled: boolean,
			isFocusable: boolean
		): void {
			const element = document.createElement('button');
			this.applyCommonStyles(element, x, y, width, height, handle);

			// A disabled control must not be a tab stop (T017), regardless of the peer focusability.
			Accessibility.updateElementFocusability(element, isFocusable && !disabled);

			this.setAriaStringAttribute(element, 'aria-label', label);

			if (disabled) {
				element.disabled = true;
				element.setAttribute('aria-disabled', 'true');
			}

			const callbacks = this.getCallbacks();

			// Click handler for button activation.
			// <button> natively fires 'click' on both Enter and Space,
			// so no separate keydown handler is needed.
			element.addEventListener('click', (e) => {
				e.preventDefault();
				if (callbacks.onInvoke) {
					callbacks.onInvoke(handle);
				}
			});

			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a split button: a group of a primary button (or toggle button, when pressed is not null)
		 * and a menu button. Both act on the split button's own peer, through its handle. As in WinUI, the
		 * split button is a single tab stop (the primary button); Alt+Down / F4 opens the menu through the
		 * managed keyboard handling, and assistive technology activates the menu button directly.
		 */
		public static createSplitButtonElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			label: string | null,
			primaryLabel: string | null,
			secondaryLabel: string | null,
			secondaryWidth: number,
			expanded: boolean,
			pressed: string | null,
			primaryDisabled: boolean,
			secondaryDisabled: boolean,
			isFocusable: boolean
		): void {
			const group = document.createElement('div');
			this.applyCommonStyles(group, x, y, width, height, handle);
			group.setAttribute('role', 'group');
			group.dataset.unoFocusDelegate = 'true';
			group.dataset.unoFocusable = String(isFocusable);
			group.dataset.unoSecondaryWidth = String(secondaryWidth);
			group.tabIndex = -1;
			this.setAriaStringAttribute(group, 'aria-label', label);

			const callbacks = this.getCallbacks();

			const primary = this.createSplitButtonPart(handle, 'primary', primaryLabel);
			if (pressed !== null) {
				primary.setAttribute('aria-pressed', pressed);
			}
			primary.addEventListener('click', (e) => {
				e.preventDefault();
				if (primary.hasAttribute('aria-pressed')) {
					callbacks.onToggle?.(handle);
				} else {
					callbacks.onInvoke?.(handle);
				}
			});

			const secondary = this.createSplitButtonPart(handle, 'secondary', secondaryLabel);
			secondary.setAttribute('aria-haspopup', 'menu');
			secondary.setAttribute('aria-expanded', String(expanded));
			secondary.addEventListener('click', (e) => {
				e.preventDefault();
				callbacks.onExpandCollapse?.(handle);
			});

			group.appendChild(primary);
			group.appendChild(secondary);
			SemanticElements.layoutSplitButtonParts(group);
			SemanticElements.applySplitButtonState(group, primaryDisabled, secondaryDisabled);
			this.appendToParent(group, parentHandle, index);
		}

		private static createSplitButtonPart(handle: number, part: string, label: string | null): HTMLButtonElement {
			const element = document.createElement('button');
			element.id = `uno-semantics-${handle}-${part}`;
			element.dataset.unoSplitPart = part;
			element.style.position = 'absolute';
			element.style.top = '0px';
			element.style.bottom = '0px';
			this.setAriaStringAttribute(element, 'aria-label', label);

			const handleActivationKey = part === 'primary'
				// The managed SplitButton handles Enter/Space as a primary click (Click, Command and, for a
				// ToggleSplitButton, the toggle), so only the duplicate native click is suppressed.
				? (e: KeyboardEvent) => {
					if (e.key === 'Enter' || e.key === ' ') {
						e.preventDefault();
					}
				}
				// The menu part opens the menu through its native click; the managed SplitButton would run the
				// primary action instead.
				: (e: KeyboardEvent) => {
					if (e.key === 'Enter' || e.key === ' ') {
						e.stopPropagation();
					}
				};
			element.addEventListener('keydown', handleActivationKey);
			element.addEventListener('keyup', handleActivationKey);

			// Focus on either part is focus on the split button.
			const callbacks = this.getCallbacks();
			element.addEventListener('focus', () => callbacks.onFocus?.(handle));
			element.addEventListener('blur', () => callbacks.onBlur?.(handle));
			return element;
		}

		/**
		 * Lays the parts out against the group's current width and the menu part's measured width
		 * (data-uno-secondary-width), falling back to a default menu width until it is measured.
		 */
		public static layoutSplitButtonParts(group: HTMLElement): void {
			const primary = SemanticElements.getSplitButtonPart(group, 'primary');
			const secondary = SemanticElements.getSplitButtonPart(group, 'secondary');
			if (!primary || !secondary) {
				return;
			}

			const width = parseFloat(group.style.width) || 0;
			const secondaryWidth = Number(group.dataset.unoSecondaryWidth) || 0;
			const menuWidth = secondaryWidth > 0 && secondaryWidth < width ? secondaryWidth : Math.min(width / 2, 32);
			primary.style.left = '0px';
			primary.style.right = `${menuWidth}px`;
			secondary.style.right = '0px';
			secondary.style.width = `${menuWidth}px`;
		}

		/**
		 * Updates the menu part's measured width, unknown when the node was created before layout.
		 */
		public static updateSplitButtonGeometry(handle: number, secondaryWidth: number): void {
			const group = document.getElementById(`uno-semantics-${handle}`);
			if (group && group.dataset.unoFocusDelegate === 'true') {
				group.dataset.unoSecondaryWidth = String(secondaryWidth);
				SemanticElements.layoutSplitButtonParts(group);
			}
		}

		/**
		 * Updates the enabled state of each part; the primary part can be disabled alone (CanExecute == false).
		 */
		public static updateSplitButtonPartsDisabled(handle: number, primaryDisabled: boolean, secondaryDisabled: boolean): void {
			const group = document.getElementById(`uno-semantics-${handle}`);
			if (group && group.dataset.unoFocusDelegate === 'true') {
				SemanticElements.applySplitButtonState(group, primaryDisabled, secondaryDisabled);
			}
		}

		/**
		 * Applies each part's enabled state. The split button is a single tab stop while it is focusable
		 * (kept in data-uno-focusable, also while disabled): the primary part, or the menu part while only the
		 * primary part is disabled.
		 */
		public static applySplitButtonState(group: HTMLElement, primaryDisabled: boolean, secondaryDisabled: boolean): void {
			const focusable = group.dataset.unoFocusable === 'true';
			const tabStop = primaryDisabled ? 'secondary' : 'primary';
			for (const [part, disabled] of [['primary', primaryDisabled], ['secondary', secondaryDisabled]] as [string, boolean][]) {
				const button = SemanticElements.getSplitButtonPart(group, part);
				if (!button) {
					continue;
				}

				button.disabled = disabled;
				if (disabled) {
					button.setAttribute('aria-disabled', 'true');
				} else {
					button.removeAttribute('aria-disabled');
				}
				Accessibility.updateElementFocusability(button, part === tabStop && focusable && !disabled);
			}
		}

		/**
		 * Re-applies the parts' current enabled state, e.g. after the split button's focusability changed.
		 */
		public static refreshSplitButtonState(group: HTMLElement): void {
			SemanticElements.applySplitButtonState(
				group,
				SemanticElements.getSplitButtonPart(group, 'primary')?.disabled ?? false,
				SemanticElements.getSplitButtonPart(group, 'secondary')?.disabled ?? false);
		}

		/**
		 * Returns the part that takes focus for a split button node: the primary part, or the menu part while
		 * only the primary part is disabled.
		 */
		public static getSplitButtonFocusTarget(group: HTMLElement): HTMLButtonElement | null {
			const primary = SemanticElements.getSplitButtonPart(group, 'primary');
			if (primary && !primary.disabled) {
				return primary;
			}
			const secondary = SemanticElements.getSplitButtonPart(group, 'secondary');
			return secondary && !secondary.disabled ? secondary : primary;
		}

		/**
		 * Updates the names of a split button: the group's explicit name and its two parts.
		 */
		public static updateSplitButtonLabels(handle: number, label: string | null, primaryLabel: string | null, secondaryLabel: string | null): void {
			const group = document.getElementById(`uno-semantics-${handle}`);
			if (!group) {
				return;
			}

			SemanticElements.setOrRemoveLabel(group, label);
			const primary = SemanticElements.getSplitButtonPart(group, 'primary');
			if (primary) {
				SemanticElements.setOrRemoveLabel(primary, primaryLabel);
			}
			const secondary = SemanticElements.getSplitButtonPart(group, 'secondary');
			if (secondary) {
				SemanticElements.setOrRemoveLabel(secondary, secondaryLabel);
			}
		}

		private static setOrRemoveLabel(element: HTMLElement, label: string | null): void {
			if (label) {
				element.setAttribute('aria-label', label);
			} else {
				element.removeAttribute('aria-label');
			}
		}

		/**
		 * Returns the named part of a split button node ("primary" or "secondary"), or null for other nodes.
		 */
		public static getSplitButtonPart(element: HTMLElement, part: string): HTMLButtonElement | null {
			return element.dataset.unoFocusDelegate === 'true'
				? element.querySelector<HTMLButtonElement>(`:scope > [data-uno-split-part="${part}"]`)
				: null;
		}

		/**
		 * Creates a toggle button semantic element (button with aria-pressed).
		 * Used for ToggleButton, AppBarToggleButton, etc.
		 * Called from C# via JSImport.
		 */
		public static createToggleButtonElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			label: string | null,
			pressed: string,
			disabled: boolean,
			isFocusable: boolean
		): void {
			const element = document.createElement('button');
			this.applyCommonStyles(element, x, y, width, height, handle);

			// A disabled control must not be a tab stop (T017).
			Accessibility.updateElementFocusability(element, isFocusable && !disabled);

			// aria-pressed for toggle button pattern (distinct from aria-checked for checkboxes)
			element.setAttribute('aria-pressed', pressed);

			this.setAriaStringAttribute(element, 'aria-label', label);

			if (disabled) {
				element.disabled = true;
				element.setAttribute('aria-disabled', 'true');
			}

			const callbacks = this.getCallbacks();

			// <button> natively fires 'click' on both Enter and Space,
			// so no separate keydown handler is needed.
			element.addEventListener('click', (e) => {
				e.preventDefault();
				if (callbacks.onToggle) {
					callbacks.onToggle(handle);
				}
			});

			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a switch semantic element (role="switch" with aria-checked).
		 * Used for ToggleSwitch which maps to the ARIA switch pattern.
		 * Called from C# via JSImport.
		 */
		public static createSwitchElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			label: string | null,
			isOn: string,
			disabled: boolean,
			isFocusable: boolean
		): void {
			const element = document.createElement('button');
			this.applyCommonStyles(element, x, y, width, height, handle);

			// A disabled control must not be a tab stop (T017).
			Accessibility.updateElementFocusability(element, isFocusable && !disabled);

			// role="switch" with aria-checked for ToggleSwitch (ARIA switch pattern)
			element.setAttribute('role', 'switch');
			element.setAttribute('aria-checked', isOn);

			this.setAriaStringAttribute(element, 'aria-label', label);

			if (disabled) {
				element.disabled = true;
				element.setAttribute('aria-disabled', 'true');
			}

			const callbacks = this.getCallbacks();

			// <button> natively fires 'click' on both Enter and Space,
			// so no separate keydown handler is needed.
			element.addEventListener('click', (e) => {
				e.preventDefault();
				if (callbacks.onToggle) {
					callbacks.onToggle(handle);
				}
			});

			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a slider (range input) semantic element.
		 * Called from C# via JSImport.
		 */
		public static createSliderElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			value: number,
			min: number,
			max: number,
			step: number,
			orientation: string,
			valueText: string | null,
			isFocusable: boolean
		): void {
			const element = document.createElement('input');
			element.type = 'range';
			this.applyCommonStyles(element, x, y, width, height, handle);

			Accessibility.updateElementFocusability(element, isFocusable);

			// Set range properties
			element.min = String(min);
			element.max = String(max);
			element.value = String(value);
			element.step = String(step);

			// Set ARIA value attributes for screen readers
			element.setAttribute('aria-valuenow', String(value));
			element.setAttribute('aria-valuemin', String(min));
			element.setAttribute('aria-valuemax', String(max));

			// aria-valuetext: VoiceOver reads this instead of the raw number
			// when a human-readable value description is available
			this.setAriaStringAttribute(element, 'aria-valuetext', valueText);

			// aria-orientation reflects the XAML Slider.Orientation so screen readers
			// announce the axis. Emitted for both axes (the implicit default is
			// horizontal, but being explicit is clearer for AT and tests).
			element.setAttribute('aria-orientation', orientation === 'vertical' ? 'vertical' : 'horizontal');

			if (orientation === 'vertical') {
				// CSS still drives the native vertical rendering; this is presentational
				// only and complements the semantic aria-orientation above.
				element.style.writingMode = 'bt-lr';
				element.style.webkitAppearance = 'slider-vertical';
			}

			const callbacks = this.getCallbacks();

			// Input event handler for value changes (T030)
			element.addEventListener('input', () => {
				if (callbacks.onRangeValueChange) {
					callbacks.onRangeValueChange(handle, parseFloat(element.value));
				}
			});

			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a checkbox semantic element.
		 * Called from C# via JSImport.
		 */
		public static createCheckboxElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			checkedState: string | null,
			label: string | null,
			isFocusable: boolean
		): void {
			const element = document.createElement('input');
			element.type = 'checkbox';
			this.applyCommonStyles(element, x, y, width, height, handle);

			Accessibility.updateElementFocusability(element, isFocusable);

			this.setAriaStringAttribute(element, 'aria-label', label);

			// Set checked state (WCAG 4.1.2: aria-checked must match visual state)
			if (checkedState === 'true') {
				element.checked = true;
				element.setAttribute('aria-checked', 'true');
			} else if (checkedState === 'mixed') {
				element.indeterminate = true;
				element.setAttribute('aria-checked', 'mixed');
			} else {
				element.setAttribute('aria-checked', 'false');
			}

			const callbacks = this.getCallbacks();

			// Change event handler for toggle events (T040)
			element.addEventListener('change', () => {
				if (callbacks.onToggle) {
					callbacks.onToggle(handle);
				}
			});

			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a radio button semantic element.
		 * Called from C# via JSImport.
		 */
		public static createRadioElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			checked: boolean,
			label: string | null,
			groupName: string | null,
			isFocusable: boolean
		): void {
			const element = document.createElement('input');
			element.type = 'radio';
			this.applyCommonStyles(element, x, y, width, height, handle);

			// Roving tabindex: only the checked radio in a group is a tab stop; others are
			// reachable via arrow keys. A non-focusable (e.g. disabled) radio is never a
			// tab stop (T017). When no radio in the group is checked yet, the APG roving
			// pattern requires exactly one tab stop -- promote this radio if it is the
			// first focusable one in its name group (checked below, after append).
			element.tabIndex = (isFocusable && checked) ? 0 : -1;
			element.style.pointerEvents = 'none';

			this.setAriaStringAttribute(element, 'aria-label', label);

			if (groupName) {
				element.name = groupName;
			}

			element.checked = checked;

			const callbacks = this.getCallbacks();

			// RadioButton exposes ISelectionItemProvider (not Toggle); route DOM activation to
			// OnSelection -> Select(). onToggle would be a no-op (the radio peer has no Toggle pattern).
			element.addEventListener('change', () => {
				if (callbacks.onSelection) {
					callbacks.onSelection(handle);
				}
			});

			this.appendToParent(element, parentHandle, index);

			// APG roving-tabindex fallback: if this focusable, unchecked radio joined a
			// named group that still has no tab stop, promote it to tabIndex=0 so the
			// group can be reached via Tab. Without this, a group where nothing is
			// initially checked would be entirely unreachable from the keyboard.
			if (isFocusable && !checked && groupName) {
				const groupRadios = document.querySelectorAll<HTMLInputElement>(
					`input[type="radio"][name="${CSS.escape(groupName)}"]`);
				let hasTabStop = false;
				for (let i = 0; i < groupRadios.length; i++) {
					const r = groupRadios[i];
					if (r !== element && r.tabIndex === 0) {
						hasTabStop = true;
						break;
					}
				}
				if (!hasTabStop) {
					element.tabIndex = 0;
				}
			}
		}

		/**
		 * Creates a heading semantic element (h1-h6).
		 * VoiceOver uses headings for rotor navigation (VO+U → Headings).
		 * Called from C# via JSImport.
		 */
		public static createHeadingElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			level: number,
			label: string | null,
			_isFocusable: boolean
		): void {
			// HTML only has <h1>-<h6>, so the tag is clamped to that range, but the TRUE WinUI
			// level (1-9) is preserved on aria-level so assistive tech sees the real depth (FR-011).
			const trueLevel = Math.max(1, Math.min(9, level));
			const tagLevel = Math.min(6, trueLevel);
			const element = document.createElement(`h${tagLevel}`) as HTMLHeadingElement;
			this.applyCommonStyles(element, x, y, width, height, handle);

			// A heading is a structural/rotor landmark, not a tab stop: it gets NO tabindex (T014).
			// _isFocusable is accepted for interop-signature uniformity but intentionally unused here.
			element.style.pointerEvents = 'none';

			// Reset default heading styles so they don't affect layout
			element.style.margin = '0';
			element.style.padding = '0';
			element.style.fontSize = 'inherit';
			element.style.fontWeight = 'inherit';

			const trimmedLabel = (label ?? '').trim();
			this.setAriaStringAttribute(element, 'aria-label', label);
			if (trimmedLabel.length > 0) {
				element.textContent = trimmedLabel;
			}

			element.setAttribute('aria-level', String(trueLevel));

			this.appendToParent(element, parentHandle, index);
		}

		public static createTextElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			text: string,
			isBlock: boolean,
			_isFocusable: boolean
		): void {
			const element = document.createElement(isBlock ? 'p' : 'span');
			this.applyCommonStyles(element, x, y, width, height, handle);

			// Standalone body text: non-interactive, not a tab stop. Only textContent is exposed
			// (no aria-label, no role) so it is read once as plain text. _isFocusable is unused.
			element.style.pointerEvents = 'none';
			element.style.margin = '0';
			element.style.padding = '0';
			element.style.fontSize = 'inherit';
			element.style.fontWeight = 'inherit';

			element.textContent = text;
			// Lets live name updates target this node's content instead of aria-label.
			element.dataset.unoStandaloneText = "true";

			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a text input semantic element.
		 * Called from C# via JSImport.
		 */
		public static createTextBoxElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			value: string,
			multiline: boolean,
			password: boolean,
			isReadOnly: boolean,
			selectionStart: number,
			selectionEnd: number,
			selectionIsBackward: boolean,
			isSpellCheckEnabled: boolean,
			isFocusable: boolean
		): void {
			let element: HTMLInputElement | HTMLTextAreaElement;

			if (multiline) {
				element = document.createElement('textarea');
			} else {
				element = document.createElement('input');
				element.type = password ? 'password' : 'text';
			}

			this.applyCommonStyles(element, x, y, width, height, handle);

			Accessibility.updateElementFocusability(element, isFocusable);

			element.value = value;
			this.setTextSelection(element, selectionStart, selectionEnd, selectionIsBackward);
			const spellcheck = isSpellCheckEnabled && !password;
			element.spellcheck = spellcheck;
			element.setAttribute('spellcheck', String(spellcheck));

			if (isReadOnly) {
				element.readOnly = true;
			}

			const callbacks = this.getCallbacks();

			// Block native character insertion so the managed TextBox KeyDown path is the single
			// source of text edits. Without this, the key is inserted both by the browser (into
			// this <input>) and by managed OnKeyDownSkia, producing duplicated input once a11y
			// moves focus to the semantic element instead of the invisible TextBox <input>.
			BrowserInvisibleTextBoxViewExtension.attachTextInputKeyHandlers(element, multiline);

			let passwordEdit: { value: string; start: number; end: number } | null = null;
			let composingPassword = false;
			let suppressPasswordInput = false;
			const capturePasswordEdit = () => {
				passwordEdit = {
					value: element.value,
					start: element.selectionStart ?? 0,
					end: element.selectionEnd ?? 0
				};
			};
			const synchronizeText = () => {
				let value = element.value;
				const start = element.selectionStart ?? 0;
				const end = element.selectionEnd ?? start;
				const backward = element.selectionDirection === 'backward';
				let replacementStart = -1;
				let replacementLength = -1;
				if (passwordEdit) {
					// Preserve the managed password outside the edit; DOM bullets are not its text.
					const previous = passwordEdit;
					const prefixLimit = Math.min(previous.start, start);
					const suffixLimit = Math.min(previous.value.length - previous.end, value.length - end);
					let prefix = 0;
					let suffix = 0;
					while (prefix < prefixLimit && previous.value[prefix] === value[prefix]) {
						prefix++;
					}
					while (suffix < suffixLimit &&
						previous.value[previous.value.length - suffix - 1] === value[value.length - suffix - 1]) {
						suffix++;
					}
					replacementStart = prefix;
					replacementLength = previous.value.length - prefix - suffix;
					value = value.substring(prefix, value.length - suffix);
				}
				passwordEdit = null;
				if (callbacks.onTextInput) {
					callbacks.onTextInput(handle, value, start, end, backward, replacementStart, replacementLength);
				}
			};

			if (password) {
				element.addEventListener('beforeinput', (event: InputEvent) => {
					if (!composingPassword) {
						if (!event.inputType.toLowerCase().includes('composition')) {
							suppressPasswordInput = false;
						}
						capturePasswordEdit();
					}
				});
				element.addEventListener('compositionstart', () => {
					capturePasswordEdit();
					composingPassword = true;
				});
			}

			element.addEventListener('paste', (event: ClipboardEvent) => {
				const source = event.clipboardData?.getData('text') ?? '';
				if (WebAssemblyThreading.isThreadingEnabled()) {
					BrowserInvisibleTextBoxViewExtension.onNativePasteAsync(source);
				} else {
					const sourceLimit = BrowserInvisibleTextBoxViewExtension.getNativePasteSourceLimit();
					BrowserInvisibleTextBoxViewExtension.onNativePaste(
						source.length > sourceLimit ? source.substring(0, sourceLimit) : source);
				}
				event.preventDefault();
			});

			// Input event handler for text changes (T050)
			element.addEventListener('input', (ev: Event) => {
				if (password && (composingPassword || suppressPasswordInput)) {
					if (suppressPasswordInput) {
						suppressPasswordInput = false;
						passwordEdit = null;
					}
					return;
				}

				// Intermediate IME readings are not edits; compositionend reports the committed value once.
				if ((ev as InputEvent).isComposing) {
					return;
				}

				synchronizeText();
			});

			element.addEventListener('select', () => {
				if (callbacks.onTextSelectionChanged) {
					callbacks.onTextSelectionChanged(
						handle,
						element.selectionStart ?? 0,
						element.selectionEnd ?? 0,
						element.selectionDirection === 'backward'
					);
				}
			});

			// Handle IME composition events for international text input (T055)
			element.addEventListener('compositionstart', () => {
				SemanticElements.composingHandle = handle;
			});
			element.addEventListener('blur', () => {
				if (SemanticElements.composingHandle === handle) {
					SemanticElements.composingHandle = 0;
				}
			});
			element.addEventListener('compositionend', () => {
				// Cleared before the callback: managed code flushes re-adds it deferred while composing.
				if (SemanticElements.composingHandle === handle) {
					SemanticElements.composingHandle = 0;
				}
				if (password) {
					composingPassword = false;
					suppressPasswordInput = true;
				}
				synchronizeText();
			});

			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a combobox semantic element.
		 * Called from C# via JSImport.
		 */
		public static createComboBoxElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			expanded: boolean,
			selectedValue: string | null,
			isFocusable: boolean
		): void {
			const element = document.createElement('div');
			this.applyCommonStyles(element, x, y, width, height, handle);

			element.setAttribute('role', 'combobox');
			element.setAttribute('aria-expanded', String(expanded));
			// aria-haspopup is applied post-create from the C# value (AriaAttributes.HasPopup),
			// not hardcoded here (FR-028).
			Accessibility.updateElementFocusability(element, isFocusable);

			SemanticElements.setComboBoxValue(element, selectedValue);

			const callbacks = this.getCallbacks();

			// Keys are not handled here: they bubble to the document listener and reach the XAML ComboBox,
			// which opens, navigates, commits and cancels by itself. A handler here would act on the same
			// key press a second time.

			// Click handler for expand/collapse (assistive technology activation)
			element.addEventListener('click', (e) => {
				e.preventDefault();
				if (callbacks.onExpandCollapse) {
					callbacks.onExpandCollapse(handle);
				}
			});

			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a listbox semantic element.
		 * Called from C# via JSImport.
		 */
		public static createListBoxElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			multiselect: boolean,
			_isFocusable: boolean
		): void {
			const element = document.createElement('div');
			this.applyCommonStyles(element, x, y, width, height, handle);

			element.setAttribute('role', 'listbox');
			// Roving model (T015): the composite container is not itself a tab stop; focus rests on
			// the active descendant item. _isFocusable is accepted for signature uniformity.
			element.tabIndex = -1;
			element.style.pointerEvents = 'none';

			if (multiselect) {
				element.setAttribute('aria-multiselectable', 'true');
			}

			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a list item semantic element.
		 * Called from C# via JSImport.
		 */
		public static createListItemElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			selected: boolean,
			positionInSet: number,
			sizeOfSet: number,
			_isFocusable: boolean
		): void {
			const element = document.createElement('div');
			this.applyCommonStyles(element, x, y, width, height, handle);

			element.setAttribute('role', 'option');
			element.setAttribute('aria-selected', String(selected));
			element.setAttribute('aria-posinset', String(positionInSet));
			element.setAttribute('aria-setsize', String(sizeOfSet));
			// Composite item stays at -1 (parent listbox manages focus via roving / activedescendant).
			// _isFocusable is accepted for signature uniformity.
			element.tabIndex = -1;
			element.style.pointerEvents = 'none';

			const callbacks = this.getCallbacks();

			// Click handler for selection (T073)
			element.addEventListener('click', () => {
				if (callbacks.onSelection) {
					callbacks.onSelection(handle);
				}
			});

			// Keyboard handler for Enter/Space selection
			element.addEventListener('keydown', (e) => {
				if (e.key === 'Enter' || e.key === ' ') {
					e.preventDefault();
					if (callbacks.onSelection) {
						callbacks.onSelection(handle);
					}
				}
			});

			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Updates the value of a slider element and its ARIA attributes.
		 */
		public static updateSliderValue(handle: number, value: number, min: number, max: number, valueText: string | null): void {
			const element = document.getElementById(`uno-semantics-${handle}`) as HTMLInputElement;
			if (element && element.type === 'range') {
				element.min = String(min);
				element.max = String(max);
				element.value = String(value);
				element.setAttribute('aria-valuenow', String(value));
				element.setAttribute('aria-valuemin', String(min));
				element.setAttribute('aria-valuemax', String(max));
				if (valueText) {
					element.setAttribute('aria-valuetext', valueText);
				} else {
					element.removeAttribute('aria-valuetext');
				}
			}
		}

		// Accepts either an ordered range with an explicit direction, or a directed (anchor, caret) pair
		// where anchor > caret means a backward selection.
		private static setTextSelection(
			element: HTMLInputElement | HTMLTextAreaElement,
			selectionAnchor: number,
			selectionCaret: number,
			selectionIsBackward: boolean = false): boolean {
			const maxLen = element.value.length;
			const anchor = Math.max(0, Math.min(selectionAnchor, maxLen));
			const caret = Math.max(0, Math.min(selectionCaret, maxLen));
			try {
				element.setSelectionRange(
					Math.min(anchor, caret),
					Math.max(anchor, caret),
					selectionIsBackward || anchor > caret ? 'backward' : 'forward');
				return true;
			} catch {
				// Some input types may reject selection updates before focus.
				return false;
			}
		}

		/**
		 * Updates the value and directed selection of a text input element.
		 */
		public static updateTextBoxValue(
			handle: number,
			value: string,
			selectionStart: number,
			selectionEnd: number,
			selectionIsBackward: boolean
		): void {
			const element = document.getElementById(`uno-semantics-${handle}`) as HTMLInputElement | HTMLTextAreaElement;
			if (element && (element.tagName === 'INPUT' || element.tagName === 'TEXTAREA')) {
				// Skip no-op writes to avoid caret and IME churn when the DOM value already matches.
				if (element.value !== value) {
					element.value = value;
					BrowserInvisibleTextBoxViewExtension.countFocusedInputWrite(element);
				}

				// Negative sentinel from C# means "do not touch selection".
				// This preserves the browser-managed caret for browser-originated a11y text input.
				if (selectionStart >= 0 && selectionEnd >= 0) {
					if (this.setTextSelection(element, selectionStart, selectionEnd, selectionIsBackward)) {
						BrowserInvisibleTextBoxViewExtension.countFocusedInputWrite(element);
					}
				}
			}
		}

		/**
		 * Updates browser spell checking for a text input element.
		 */
		public static updateTextBoxSpellCheck(handle: number, isSpellCheckEnabled: boolean): void {
			const element = document.getElementById(`uno-semantics-${handle}`) as HTMLInputElement | HTMLTextAreaElement;
			if (element && (element.tagName === 'INPUT' || element.tagName === 'TEXTAREA')) {
				const spellcheck = isSpellCheckEnabled && element.getAttribute('type') !== 'password';
				element.spellcheck = spellcheck;
				element.setAttribute('spellcheck', String(spellcheck));
			}
		}

		/**
		 * Updates the read-only state of a text input element.
		 */
		public static updateTextBoxReadOnly(handle: number, isReadOnly: boolean): void {
			const element = document.getElementById(`uno-semantics-${handle}`) as HTMLInputElement | HTMLTextAreaElement;
			if (element && (element.tagName === 'INPUT' || element.tagName === 'TEXTAREA')) {
				element.readOnly = isReadOnly;
				if (isReadOnly) {
					element.setAttribute('aria-readonly', 'true');
				} else {
					element.removeAttribute('aria-readonly');
				}
			}
		}

		/**
		 * Updates the placeholder text of a text input element.
		 */
		public static updateTextBoxPlaceholder(handle: number, placeholder: string): void {
			const element = document.getElementById(`uno-semantics-${handle}`) as HTMLInputElement | HTMLTextAreaElement;
			if (element && (element.tagName === 'INPUT' || element.tagName === 'TEXTAREA')) {
				element.placeholder = placeholder ?? '';
			}
		}

		/**
		 * Updates the expanded/collapsed state of a combobox element.
		 */
		public static updateExpandCollapseState(handle: number, expanded: boolean): void {
			SemanticElements.applyItemStateWhenCreated(`uno-semantics-${handle}`, 'expanded', element => {
				(SemanticElements.getSplitButtonPart(element, 'secondary') ?? element).setAttribute('aria-expanded', String(expanded));
				// Clear activedescendant when collapsing
				if (!expanded) {
					SemanticElements.setActiveDescendant(element, null);
				}
			});
		}

		/**
		 * Updates aria-activedescendant on a combobox/listbox to point to the active option.
		 * Screen readers use this to announce the currently focused option without moving DOM focus.
		 */
		public static updateActiveDescendant(containerHandle: number, activeItemHandle: number): void {
			const activeId = activeItemHandle !== 0 ? `uno-semantics-${activeItemHandle}` : null;
			SemanticElements.applyItemStateWhenCreated(
				`uno-semantics-${containerHandle}`,
				'activedescendant',
				container => {
					// A reference to a missing option is ignored by the browser and never announced.
					if (activeId === null) {
						SemanticElements.setActiveDescendant(container, null);
					} else if (document.getElementById(activeId) && container.getAttribute('aria-expanded') !== 'false') {
						SemanticElements.setActiveDescendant(container, activeId);
					}
				},
				// The option may be created by a batched mutation; point at it once it exists.
				activeId === null || document.getElementById(activeId) !== null);
		}

		/**
		 * Updates aria-rowcount/aria-colcount on a grid; a count of 0 (unknown) omits the attribute.
		 */
		public static updateGridCounts(handle: number, rowCount: number, colCount: number): void {
			const element = document.getElementById(`uno-semantics-${handle}`);
			if (element) {
				SemanticElements.setOrRemoveCount(element, 'aria-rowcount', rowCount);
				SemanticElements.setOrRemoveCount(element, 'aria-colcount', colCount);
			}
		}

		private static setOrRemoveCount(element: HTMLElement, attribute: string, count: number): void {
			if (count > 0) {
				element.setAttribute(attribute, String(count));
			} else {
				element.removeAttribute(attribute);
			}
		}

		/**
		 * Re-applies a grid row's index and selection after it was recycled or its selection changed.
		 */
		public static updateGridRowState(handle: number, rowIndex: number, selectable: boolean, selected: boolean): void {
			const element = document.getElementById(`uno-semantics-${handle}`);
			if (element) {
				if (rowIndex > 0) {
					element.setAttribute('aria-rowindex', String(rowIndex));
				} else {
					element.removeAttribute('aria-rowindex');
				}
				if (selectable) {
					element.setAttribute('aria-selected', String(selected));
				} else {
					element.removeAttribute('aria-selected');
				}
			}
		}

		/**
		 * Re-applies a grid cell's name, indices and selection after its row was recycled or its selection changed.
		 */
		public static updateGridCellState(handle: number, label: string | null, rowIndex: number, colIndex: number, selectable: boolean, selected: boolean): void {
			const element = document.getElementById(`uno-semantics-${handle}`);
			if (element) {
				if (label) {
					element.setAttribute('aria-label', label);
				} else {
					element.removeAttribute('aria-label');
				}
				if (rowIndex > 0) {
					element.setAttribute('aria-rowindex', String(rowIndex));
				} else {
					element.removeAttribute('aria-rowindex');
				}
				if (colIndex > 0) {
					element.setAttribute('aria-colindex', String(colIndex));
				} else {
					element.removeAttribute('aria-colindex');
				}
				if (selectable) {
					element.setAttribute('aria-selected', String(selected));
				} else {
					element.removeAttribute('aria-selected');
				}
			}
		}

		/**
		 * Updates aria-sort on a column header; an empty value removes it.
		 */
		public static updateAriaSort(handle: number, sort: string): void {
			const element = document.getElementById(`uno-semantics-${handle}`);
			if (element) {
				if (sort) {
					element.setAttribute('aria-sort', sort);
				} else {
					element.removeAttribute('aria-sort');
				}
			}
		}

		/**
		 * Updates the selected state of a list item element.
		 */
		public static updateSelectionState(handle: number, selected: boolean): void {
			SemanticElements.applyItemStateWhenCreated(`uno-semantics-${handle}`, 'selected', element => {
				element.setAttribute('aria-selected', String(selected));
			});
		}

		/**
		 * Positions a realized item relative to its container and shows it. Its node may still be queued for
		 * creation; positioning it directly would then find nothing and the update would be lost.
		 */
		public static updateVirtualizedItemPositioning(handle: number, width: number, height: number, x: number, y: number): void {
			SemanticElements.applyItemStateWhenCreated(`uno-semantics-${handle}`, 'geometry', element => {
				element.hidden = false;
				element.style.left = `${x}px`;
				element.style.top = `${y}px`;
				element.style.width = `${width}px`;
				element.style.height = `${height}px`;
			});
		}

		/**
		 * Hides a realized item. Shares the 'geometry' state with the positioning above, so the latest wins.
		 */
		public static hideVirtualizedItem(handle: number): void {
			SemanticElements.applyItemStateWhenCreated(`uno-semantics-${handle}`, 'geometry', element => {
				element.hidden = true;
			});
		}

		public static updateVirtualizedAriaLive(handle: number, ariaLive: string): void {
			SemanticElements.applyItemStateWhenCreated(`uno-semantics-${handle}`, 'live', () => {
				Accessibility.updateAriaLive(handle, ariaLive);
			});
		}

		/**
		 * Applies a state to an element now, or after the virtualized mutations already queued: one of them may
		 * create the element, or carry a realization snapshot taken earlier that must not overwrite this state.
		 * Only the latest request per element and state runs, so a deferred one never overwrites a newer one.
		 */
		private static applyItemStateWhenCreated(id: string, state: string, apply: (element: HTMLElement) => void, canApplyNow: boolean = true): void {
			const key = `${state}:${id}`;
			const pending = SemanticElements.pendingItemStates;
			const element = document.getElementById(id);
			if (element && canApplyNow && SemanticElements.virtualizedMutationQueue.length === 0) {
				pending.delete(key);
				apply(element);
				return;
			}

			// Nothing was queued after the pending request: replaced in place, it still runs in the same order.
			// A flush swaps the queue before it runs, so a request made during it must not match an old position.
			const queue = SemanticElements.virtualizedMutationQueue;
			const queued = pending.get(key);
			if (queued && queued.queue === queue && queued.queuePosition === queue.length - 1) {
				queued.apply = apply;
				return;
			}

			const entry = { apply, queue, queuePosition: queue.length };
			pending.set(key, entry);
			SemanticElements.scheduleVirtualizedMutation(() => {
				if (pending.get(key) !== entry) {
					return;
				}

				pending.delete(key);
				const created = document.getElementById(id);
				if (created) {
					entry.apply(created);
				} else {
					Accessibility.debugWarn(`[A11y] ${state} of ${id} dropped: no element once the queued mutations ran`);
				}
			});
		}

		/**
		 * Updates the value of a combobox element: the text of its selected item.
		 */
		public static updateComboBoxValue(handle: number, value: string | null): void {
			const element = document.getElementById(`uno-semantics-${handle}`);
			if (element) {
				SemanticElements.setComboBoxValue(element, value);
			}
		}

		// A role="combobox" that is not an <input> takes its value from its text content. The value
		// is kept in a text node so the element children (e.g. an editable text box) stay untouched.
		private static setComboBoxValue(element: HTMLElement, value: string | null): void {
			let textNode: Text | null = null;
			for (let i = 0; i < element.childNodes.length; i++) {
				const node = element.childNodes[i];
				if (node.nodeType === Node.TEXT_NODE) {
					textNode = node as Text;
					break;
				}
			}

			if (value) {
				if (textNode) {
					textNode.data = value;
				} else {
					element.insertBefore(document.createTextNode(value), element.firstChild);
				}
			} else if (textNode) {
				textNode.remove();
			}
		}

		/**
		 * Updates the disabled state of an element.
		 */
		public static updateDisabledState(handle: number, disabled: boolean): void {
			const element = document.getElementById(`uno-semantics-${handle}`) as HTMLButtonElement | HTMLInputElement;
			if (element && element.dataset.unoFocusDelegate === 'true') {
				SemanticElements.applySplitButtonState(element, disabled, disabled);
				return;
			}
			if (element) {
				if ('disabled' in element) {
					element.disabled = disabled;
				}
				element.setAttribute('aria-disabled', String(disabled));
			}
		}

		/**
		 * Creates a link (anchor) semantic element and appends it to the semantics root.
		 * Called from C# via JSImport.
		 */
		public static createLinkElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			label: string | null,
			isFocusable: boolean
		): void {
			const element = document.createElement('a');
			this.applyCommonStyles(element, x, y, width, height, handle);

			Accessibility.updateElementFocusability(element, isFocusable);
			// Native <a> has implicit role="link" — no need to set explicitly

			this.setAriaStringAttribute(element, 'aria-label', label);

			const callbacks = this.getCallbacks();

			element.addEventListener('click', (e) => {
				e.preventDefault();
				if (callbacks.onInvoke) {
					callbacks.onInvoke(handle);
				}
			});

			// Enter/Space reach the XAML control through the document key listener, so no separate
			// keydown handler is needed.

			this.appendToParent(element, parentHandle, index);
		}

		// ===== Tab/Tree/Grid/Menu Semantic Elements =====

		/**
		 * Creates a tablist container element.
		 */
		public static createTabListElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			label: string | null,
			_isFocusable: boolean
		): void {
			const element = document.createElement('div');
			this.applyCommonStyles(element, x, y, width, height, handle);
			element.setAttribute('role', 'tablist');
			// Roving model (T015): the composite container is not itself a tab stop; the active tab is.
			// _isFocusable is accepted for signature uniformity.
			element.tabIndex = -1;
			element.style.pointerEvents = 'none';
			this.setAriaStringAttribute(element, 'aria-label', label);
			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a tab element with selection and keyboard support.
		 */
		public static createTabElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			label: string | null,
			selected: boolean,
			positionInSet: number,
			sizeOfSet: number,
			isFocusable: boolean
		): void {
			const element = document.createElement('div');
			this.applyCommonStyles(element, x, y, width, height, handle);
			element.setAttribute('role', 'tab');
			element.setAttribute('aria-selected', String(selected));
			// Roving tabindex: only the selected tab is a tab stop; a non-focusable tab is never one.
			element.tabIndex = (isFocusable && selected) ? 0 : -1;
			element.style.pointerEvents = 'none';
			this.setAriaStringAttribute(element, 'aria-label', label);
			if (positionInSet > 0 && sizeOfSet > 0) {
				element.setAttribute('aria-posinset', String(positionInSet));
				element.setAttribute('aria-setsize', String(sizeOfSet));
			}

			const callbacks = this.getCallbacks();
			element.addEventListener('click', () => {
				if (callbacks.onSelection) {
					callbacks.onSelection(handle);
				}
			});
			element.addEventListener('keydown', (e) => {
				if (e.key === 'Enter' || e.key === ' ') {
					e.preventDefault();
					if (callbacks.onSelection) {
						callbacks.onSelection(handle);
					}
				}
			});

			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a tree container element.
		 */
		public static createTreeElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			label: string | null,
			multiselectable: boolean,
			_isFocusable: boolean
		): void {
			const element = document.createElement('div');
			this.applyCommonStyles(element, x, y, width, height, handle);
			element.setAttribute('role', 'tree');
			// Roving model (T015): the composite container is not itself a tab stop; the active treeitem is.
			// _isFocusable is accepted for signature uniformity.
			element.tabIndex = -1;
			element.style.pointerEvents = 'none';
			this.setAriaStringAttribute(element, 'aria-label', label);
			if (multiselectable) {
				element.setAttribute('aria-multiselectable', 'true');
			}
			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a treeitem element with level, expanded state, and selection.
		 */
		public static createTreeItemElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			label: string | null,
			level: number,
			expanded: string,
			selected: boolean,
			positionInSet: number,
			sizeOfSet: number,
			_isFocusable: boolean
		): void {
			const element = document.createElement('div');
			this.applyCommonStyles(element, x, y, width, height, handle);
			element.setAttribute('role', 'treeitem');
			// Composite item stays at -1 (parent tree manages focus via roving / activedescendant).
			// _isFocusable is accepted for signature uniformity.
			element.tabIndex = -1;
			element.style.pointerEvents = 'none';
			this.setAriaStringAttribute(element, 'aria-label', label);
			if (level > 0) {
				element.setAttribute('aria-level', String(level));
			}
			// expanded: "true", "false", or "none" (leaf node)
			if (expanded !== 'none') {
				element.setAttribute('aria-expanded', expanded);
			}
			element.setAttribute('aria-selected', String(selected));
			if (positionInSet > 0 && sizeOfSet > 0) {
				element.setAttribute('aria-posinset', String(positionInSet));
				element.setAttribute('aria-setsize', String(sizeOfSet));
			}

			const callbacks = this.getCallbacks();
			element.addEventListener('click', () => {
				if (callbacks.onSelection) {
					callbacks.onSelection(handle);
				}
			});
			// WAI-ARIA tree item keyboard pattern
			element.addEventListener('keydown', (e) => {
				if (e.target !== element) {
					return;
				}
				const currentExpanded = element.getAttribute('aria-expanded');
				if (e.key === 'Enter' || e.key === ' ') {
					e.preventDefault();
					if (callbacks.onSelection) {
						callbacks.onSelection(handle);
					}
				} else if (e.key === 'ArrowRight') {
					if (currentExpanded === 'false') {
						// Expand collapsed node
						e.preventDefault();
						if (callbacks.onExpandCollapse) {
							callbacks.onExpandCollapse(handle);
						}
					} else if (currentExpanded === 'true') {
						// Move to first child
						e.preventDefault();
						const firstChild = SemanticElements.getNavigableTreeItems(element.closest('[role="tree"]'))
							.find(item => item !== element && element.contains(item));
						if (firstChild) {
							firstChild.focus();
						}
					}
				} else if (e.key === 'ArrowLeft') {
					if (currentExpanded === 'true') {
						// Collapse expanded node
						e.preventDefault();
						if (callbacks.onExpandCollapse) {
							callbacks.onExpandCollapse(handle);
						}
					} else {
						// Move to parent tree item
						e.preventDefault();
						const parentItem = element.parentElement?.closest('[role="treeitem"]') as HTMLElement;
						if (parentItem) {
							parentItem.focus();
						}
					}
				} else if (e.key === 'ArrowDown') {
					// Move to next visible tree item
					e.preventDefault();
					const allItems = SemanticElements.getNavigableTreeItems(element.closest('[role="tree"]'));
					const currentIndex = allItems.indexOf(element);
					if (currentIndex >= 0 && currentIndex < allItems.length - 1) {
						allItems[currentIndex + 1].focus();
					}
				} else if (e.key === 'ArrowUp') {
					// Move to previous visible tree item
					e.preventDefault();
					const allItems = SemanticElements.getNavigableTreeItems(element.closest('[role="tree"]'));
					const currentIndex = allItems.indexOf(element);
					if (currentIndex > 0) {
						allItems[currentIndex - 1].focus();
					}
				} else if (e.key === 'Home') {
					// Move to first tree item
					e.preventDefault();
					const firstItem = SemanticElements.getNavigableTreeItems(element.closest('[role="tree"]'))[0];
					if (firstItem) {
						firstItem.focus();
					}
				} else if (e.key === 'End') {
					// Move to last tree item
					e.preventDefault();
					const allItems = SemanticElements.getNavigableTreeItems(element.closest('[role="tree"]'));
					if (allItems.length > 0) {
						allItems[allItems.length - 1].focus();
					}
				}
			});

			this.appendToParent(element, parentHandle, index);
		}

		private static getNavigableTreeItems(tree: Element | null): HTMLElement[] {
			if (!tree) {
				return [];
			}

			return Array.from(tree.querySelectorAll<HTMLElement>('[role="treeitem"]')).filter(item => {
				if (item.closest('[role="tree"]') !== tree) {
					return false;
				}

				for (let ancestor: HTMLElement | null = item; ancestor; ancestor = ancestor.parentElement) {
					const style = getComputedStyle(ancestor);
					if (ancestor.hidden || ancestor.getAttribute('aria-hidden') === 'true' ||
						style.display === 'none' || style.visibility === 'hidden' || style.visibility === 'collapse' ||
						(ancestor !== item && ancestor.matches('[role="treeitem"][aria-expanded="false"]'))) {
						return false;
					}
				}

				return true;
			});
		}

		/**
		 * Creates a grid/table container element with row/column count.
		 */
		public static createGridElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			label: string | null,
			rowCount: number,
			colCount: number,
			multiSelectable: boolean,
			_isFocusable: boolean
		): void {
			const element = document.createElement('table');
			this.applyCommonStyles(element, x, y, width, height, handle);
			element.setAttribute('role', 'grid');
			// Roving model (T015): the composite container is not itself a tab stop; the active cell is.
			// _isFocusable is accepted for signature uniformity.
			element.tabIndex = -1;
			element.style.pointerEvents = 'none';
			this.setAriaStringAttribute(element, 'aria-label', label);
			if (rowCount > 0) {
				element.setAttribute('aria-rowcount', String(rowCount));
			}
			if (colCount > 0) {
				element.setAttribute('aria-colcount', String(colCount));
			}
			if (multiSelectable) {
				element.setAttribute('aria-multiselectable', 'true');
			}
			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a grid row element.
		 */
		public static createGridRowElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			rowIndex: number,
			selectable: boolean,
			selected: boolean,
			_isFocusable: boolean
		): void {
			const element = document.createElement('div');
			this.applyCommonStyles(element, x, y, width, height, handle);
			element.setAttribute('role', 'row');
			element.style.pointerEvents = 'none';
			// A row is a structural grouping, not a tab stop: it gets no tabindex.
			// _isFocusable is accepted for signature uniformity.
			if (rowIndex > 0) {
				element.setAttribute('aria-rowindex', String(rowIndex));
			}
			if (selectable) {
				element.setAttribute('aria-selected', String(selected));
			}
			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a grid cell element.
		 */
		public static createGridCellElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			label: string | null,
			rowIndex: number,
			colIndex: number,
			selectable: boolean,
			selected: boolean,
			_isFocusable: boolean
		): void {
			const element = document.createElement('div');
			this.applyCommonStyles(element, x, y, width, height, handle);
			element.setAttribute('role', 'gridcell');
			// Composite item stays at -1 (parent grid manages focus via roving / activedescendant).
			// _isFocusable is accepted for signature uniformity.
			element.tabIndex = -1;
			element.style.pointerEvents = 'none';
			this.setAriaStringAttribute(element, 'aria-label', label);
			if (rowIndex > 0) {
				element.setAttribute('aria-rowindex', String(rowIndex));
			}
			if (colIndex > 0) {
				element.setAttribute('aria-colindex', String(colIndex));
			}
			if (selectable) {
				element.setAttribute('aria-selected', String(selected));
			}
			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a column header element.
		 */
		public static createColumnHeaderElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			label: string | null,
			colIndex: number,
			sort: string | null,
			_isFocusable: boolean
		): void {
			const element = document.createElement('div');
			this.applyCommonStyles(element, x, y, width, height, handle);
			element.setAttribute('role', 'columnheader');
			// Composite item stays at -1 (parent grid manages focus via roving / activedescendant).
			// _isFocusable is accepted for signature uniformity.
			element.tabIndex = -1;
			element.style.pointerEvents = 'none';
			this.setAriaStringAttribute(element, 'aria-label', label);
			if (colIndex > 0) {
				element.setAttribute('aria-colindex', String(colIndex));
			}
			if (sort) {
				element.setAttribute('aria-sort', sort);
			}
			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a menu container element.
		 */
		public static createMenuElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			label: string | null,
			_isFocusable: boolean
		): void {
			const element = document.createElement('div');
			this.applyCommonStyles(element, x, y, width, height, handle);
			element.setAttribute('role', 'menu');
			// Roving model (T015): the composite container is not itself a tab stop; the active menuitem is.
			// _isFocusable is accepted for signature uniformity.
			element.tabIndex = -1;
			element.style.pointerEvents = 'none';
			this.setAriaStringAttribute(element, 'aria-label', label);
			this.appendToParent(element, parentHandle, index);
		}

		/**
		 * Creates a menuitem element.
		 */
		public static createMenuItemElement(
			parentHandle: number,
			handle: number,
			index: number | null,
			x: number,
			y: number,
			width: number,
			height: number,
			label: string | null,
			disabled: boolean,
			hasSubmenu: boolean,
			_isFocusable: boolean
		): void {
			const element = document.createElement('div');
			this.applyCommonStyles(element, x, y, width, height, handle);
			element.setAttribute('role', 'menuitem');
			// Composite item stays at -1 (parent menu manages focus via roving). A disabled menuitem
			// is likewise not a tab stop (T017). _isFocusable is accepted for signature uniformity.
			element.tabIndex = -1;
			element.style.pointerEvents = 'none';
			this.setAriaStringAttribute(element, 'aria-label', label);
			if (disabled) {
				element.setAttribute('aria-disabled', 'true');
			}
			if (hasSubmenu) {
				element.setAttribute('aria-haspopup', 'menu');
			}

			const callbacks = this.getCallbacks();
			element.addEventListener('click', () => {
				if (callbacks.onInvoke) {
					callbacks.onInvoke(handle);
				}
			});
			// WAI-ARIA menu item keyboard pattern
			element.addEventListener('keydown', (e) => {
				if (e.key === 'Enter' || e.key === ' ') {
					e.preventDefault();
					if (callbacks.onInvoke) {
						callbacks.onInvoke(handle);
					}
				} else if (e.key === 'ArrowDown') {
					// Move to next menu item
					e.preventDefault();
					const allItems = Array.from(element.parentElement?.querySelectorAll('[role="menuitem"]') ?? []) as HTMLElement[];
					const currentIndex = allItems.indexOf(element);
					if (currentIndex >= 0 && currentIndex < allItems.length - 1) {
						allItems[currentIndex + 1].focus();
					}
				} else if (e.key === 'ArrowUp') {
					// Move to previous menu item
					e.preventDefault();
					const allItems = Array.from(element.parentElement?.querySelectorAll('[role="menuitem"]') ?? []) as HTMLElement[];
					const currentIndex = allItems.indexOf(element);
					if (currentIndex > 0) {
						allItems[currentIndex - 1].focus();
					}
				} else if (e.key === 'ArrowRight' && hasSubmenu) {
					// Open submenu
					e.preventDefault();
					if (callbacks.onExpandCollapse) {
						callbacks.onExpandCollapse(handle);
					}
				} else if (e.key === 'Escape') {
					// Close menu (move focus to parent)
					e.preventDefault();
					const parentMenu = element.parentElement;
					if (parentMenu) {
						parentMenu.focus();
					}
				}
			});

			this.appendToParent(element, parentHandle, index);
		}

		// ===== Virtualized Container Functions =====

		/**
		 * Queue for batching virtualized item DOM mutations via requestAnimationFrame.
		 */
		private static virtualizedMutationQueue: (() => void)[] = [];
		private static virtualizedRafId: number = 0;
		private static pendingVirtualizedItems = new Map<number, number>();

		/** Handle of the text input with an IME composition in progress, or 0. */
		public static composingHandle: number = 0;

		/**
		 * Latest item state still waiting for its element, keyed by state and element id.
		 */
		private static pendingItemStates = new Map<string, { apply: (element: HTMLElement) => void; queue: (() => void)[]; queuePosition: number }>();

		/**
		 * Schedules a virtualized mutation to be flushed in the next animation frame.
		 */
		private static scheduleVirtualizedMutation(mutation: () => void, itemHandle?: number): void {
			if (itemHandle !== undefined) {
				const handle = itemHandle;
				SemanticElements.pendingVirtualizedItems.set(handle, (SemanticElements.pendingVirtualizedItems.get(handle) ?? 0) + 1);
				const itemMutation = mutation;
				mutation = () => {
					try {
						itemMutation();
					} finally {
						const remaining = SemanticElements.pendingVirtualizedItems.get(handle)! - 1;
						if (remaining === 0) {
							SemanticElements.pendingVirtualizedItems.delete(handle);
						} else {
							SemanticElements.pendingVirtualizedItems.set(handle, remaining);
						}
					}
				};
			}
			SemanticElements.virtualizedMutationQueue.push(mutation);
			if (SemanticElements.virtualizedRafId === 0) {
				SemanticElements.virtualizedRafId = requestAnimationFrame(() => {
					SemanticElements.flushVirtualizedMutations();
				});
			}
		}

		public static hasPendingVirtualizedMutation(itemHandle: number): boolean {
			return SemanticElements.pendingVirtualizedItems.has(itemHandle);
		}

		public static updateVirtualizedItemGeometry(itemHandle: number, width: number, height: number, x: number, y: number): void {
			SemanticElements.scheduleVirtualizedMutation(() => {
				Accessibility.applySemanticElementPositioning(itemHandle, width, height, x, y);
			});
		}

		/**
		 * Drops queued virtualized mutations; used when the semantic DOM is torn down.
		 */
		public static resetVirtualizedMutations(): void {
			if (SemanticElements.virtualizedRafId !== 0) {
				cancelAnimationFrame(SemanticElements.virtualizedRafId);
				SemanticElements.virtualizedRafId = 0;
			}
			SemanticElements.virtualizedMutationQueue = [];
			// The dropped mutations never run, so they would leave their items marked pending.
			SemanticElements.pendingVirtualizedItems.clear();
			SemanticElements.pendingItemStates.clear();
			// The whole semantic DOM goes with it, without a per-item removal to unindex its owners.
			SemanticElements.activeDescendantOwners.clear();
		}

		/**
		 * Flushes all queued virtualized mutations.
		 */
		private static flushVirtualizedMutations(): void {
			const queue = SemanticElements.virtualizedMutationQueue;
			SemanticElements.virtualizedMutationQueue = [];
			SemanticElements.virtualizedRafId = 0;
			for (const mutation of queue) {
				mutation();
			}
		}

		/**
		 * Registers a virtualized container (creates listbox/grid element).
		 */
		public static registerVirtualizedContainer(
			containerHandle: number,
			role: string,
			label: string,
			multiselectable: boolean
		): void {
			// If an element for this container already exists (created by CreateListBoxElement),
			// just update its attributes instead of creating a duplicate.
			const existing = document.getElementById(`uno-semantics-${containerHandle}`);
			if (existing) {
				if (label) {
					existing.setAttribute('aria-label', label);
				}
				if (multiselectable) {
					existing.setAttribute('aria-multiselectable', 'true');
				}
				return;
			}

			const root = SemanticElements.getSemanticsRoot();
			if (!root) {
				return;
			}

			const element = document.createElement('div');
			element.id = `uno-semantics-${containerHandle}`;
			element.setAttribute('role', role);
			element.style.position = 'absolute';
			// Roving model (T015): the virtualized composite container is not itself a tab stop;
			// focus rests on the active descendant item, consistent with createListBoxElement.
			element.tabIndex = -1;

			if (label) {
				element.setAttribute('aria-label', label);
			}
			if (multiselectable) {
				element.setAttribute('aria-multiselectable', 'true');
			}

			root.appendChild(element);
		}

		/**
		 * Inserts a new item node before the first sibling with a higher aria-posinset: browse mode reads the DOM
		 * order, and an item realized or shown after its siblings would otherwise be read last.
		 */
		private static insertInSetOrder(container: HTMLElement, element: HTMLElement, positionInSet: number): void {
			const last = container.lastElementChild;
			if (!last || Number(last.getAttribute('aria-posinset')) <= positionInSet) {
				container.appendChild(element);
				return;
			}

			for (let sibling = container.firstElementChild; sibling; sibling = sibling.nextElementSibling) {
				if (Number(sibling.getAttribute('aria-posinset')) > positionInSet) {
					container.insertBefore(element, sibling);
					return;
				}
			}
		}

		/**
		 * Adds a semantic element for a realized virtualized item.
		 * Batched via requestAnimationFrame.
		 */
		public static addVirtualizedItem(
			containerHandle: number,
			itemHandle: number,
			index: number,
			totalCount: number,
			x: number,
			y: number,
			width: number,
			height: number,
			role: string,
			label: string,
			ownsSelection: boolean,
			selectable: boolean,
			selected: boolean,
			active: boolean,
			automationId: string
		): void {
			SemanticElements.scheduleVirtualizedMutation(() => {
				const container = document.getElementById(`uno-semantics-${containerHandle}`);
				if (!container) {
					return;
				}

				// If an element for this item already exists (created by OnChildAdded→CreateListItemElement),
				// just update it instead of creating a duplicate.
				const existingItem = document.getElementById(`uno-semantics-${itemHandle}`);
				if (existingItem) {
					existingItem.setAttribute('aria-posinset', String(index + 1));
					existingItem.setAttribute('aria-setsize', String(totalCount));
					SemanticElements.setAriaStringAttribute(existingItem, 'aria-label', label);
					SemanticElements.setAriaStringAttribute(existingItem, 'xamlautomationid', automationId);
					// Moved only when re-parented: moving a node in place would take browser focus off it.
					if (existingItem.parentElement !== container) {
						SemanticElements.insertInSetOrder(container, existingItem, index + 1);
					}
					// Without a selection model (an ItemsRepeater) the node's own peer already set its state.
					if (ownsSelection) {
						SemanticElements.applyVirtualizedSelection(container, existingItem, selectable, selected, active);
					}
					return;
				}

				const element = document.createElement('div');
				SemanticElements.applyCommonStyles(element, x, y, width, height, itemHandle);
				element.setAttribute('role', role);
				// aria-posinset is 1-based, index is 0-based
				element.setAttribute('aria-posinset', String(index + 1));
				element.setAttribute('aria-setsize', String(totalCount));
				SemanticElements.setAriaStringAttribute(element, 'xamlautomationid', automationId);
				element.tabIndex = -1;
				element.style.pointerEvents = 'none';

				if (label) {
					element.setAttribute('aria-label', label);
				}

				const callbacks = SemanticElements.getCallbacks();
				element.addEventListener('click', (e) => {
					e.preventDefault();
					if (callbacks.onSelection) {
						callbacks.onSelection(itemHandle);
					}
				});

				SemanticElements.insertInSetOrder(container, element, index + 1);
				if (ownsSelection) {
					SemanticElements.applyVirtualizedSelection(container, element, selectable, selected, active);
				} else if (selectable) {
					element.setAttribute('aria-selected', String(selected));
				}
			}, itemHandle);
		}

		/**
		 * Updates a shifted item's position after any queued creation for that handle.
		 */
		public static updateVirtualizedItemIndex(itemHandle: number, index: number, totalCount: number): void {
			SemanticElements.scheduleVirtualizedMutation(() => {
				Accessibility.updatePositionInSet(itemHandle, index + 1, totalCount);
			});
		}

		/**
		 * Applies a realized item's selection. The container's aria-activedescendant follows its active
		 * item and is dropped when a recycled node now shows a different, inactive item.
		 */
		private static applyVirtualizedSelection(container: HTMLElement, item: HTMLElement, selectable: boolean, selected: boolean, active: boolean): void {
			if (selectable) {
				item.setAttribute('aria-selected', String(selected));
			} else {
				item.removeAttribute('aria-selected');
			}

			if (active) {
				SemanticElements.setActiveDescendant(container, item.id);
			} else if (container.getAttribute('aria-activedescendant') === item.id) {
				SemanticElements.setActiveDescendant(container, null);
			}
		}

		/**
		 * Owners of aria-activedescendant keyed by the referenced item id, so removing an item doesn't need a
		 * document-wide scan. An item can have two owners: its listbox and, for a ComboBox option, the head.
		 */
		private static activeDescendantOwners: Map<string, Set<HTMLElement>> = new Map();

		/**
		 * Sets or clears an owner's aria-activedescendant. Every write goes through here to keep the
		 * owner index in sync.
		 */
		private static setActiveDescendant(owner: HTMLElement, itemId: string | null): void {
			const previous = owner.getAttribute('aria-activedescendant');
			if (previous === itemId) {
				return;
			}

			if (previous) {
				const owners = SemanticElements.activeDescendantOwners.get(previous);
				if (owners) {
					owners.delete(owner);
					if (owners.size === 0) {
						SemanticElements.activeDescendantOwners.delete(previous);
					}
				}
			}

			if (itemId) {
				owner.setAttribute('aria-activedescendant', itemId);
				let owners = SemanticElements.activeDescendantOwners.get(itemId);
				if (!owners) {
					owners = new Set();
					SemanticElements.activeDescendantOwners.set(itemId, owners);
				}
				owners.add(owner);
			} else {
				owner.removeAttribute('aria-activedescendant');
			}
		}

		/**
		 * Removes every aria-activedescendant that references a node being removed: its container's, or for a
		 * ComboBox option, the head's (outside the listbox subtree).
		 */
		public static clearActiveDescendantTo(element: HTMLElement): void {
			const owners = element.id ? SemanticElements.activeDescendantOwners.get(element.id) : undefined;
			if (!owners) {
				return;
			}

			SemanticElements.activeDescendantOwners.delete(element.id);
			for (const owner of owners) {
				if (owner.getAttribute('aria-activedescendant') === element.id) {
					owner.removeAttribute('aria-activedescendant');
				}
			}
		}

		private static ownerPruneScheduled = false;

		/**
		 * Drops index entries for owners removed with a whole subtree (no per-item removal ran for them).
		 * Coalesced to one pass per synchronous batch, so a bulk teardown costs O(owners) once, not per node.
		 */
		public static schedulePruneDetachedActiveDescendantOwners(): void {
			if (SemanticElements.ownerPruneScheduled || SemanticElements.activeDescendantOwners.size === 0) {
				return;
			}

			SemanticElements.ownerPruneScheduled = true;
			queueMicrotask(() => {
				SemanticElements.ownerPruneScheduled = false;
				SemanticElements.pruneDetachedActiveDescendantOwners();
			});
		}

		private static pruneDetachedActiveDescendantOwners(): void {
			for (const [itemId, owners] of SemanticElements.activeDescendantOwners) {
				for (const owner of owners) {
					if (!owner.isConnected) {
						owners.delete(owner);
					}
				}
				if (owners.size === 0) {
					SemanticElements.activeDescendantOwners.delete(itemId);
				}
			}
		}

		/**
		 * Removes a semantic element for an unrealized virtualized item.
		 * Batched via requestAnimationFrame.
		 */
		public static removeVirtualizedItem(itemHandle: number): void {
			SemanticElements.scheduleVirtualizedMutation(() => {
				const element = document.getElementById(`uno-semantics-${itemHandle}`);
				if (element && element.parentElement) {
					SemanticElements.clearActiveDescendantTo(element);
					element.parentElement.removeChild(element);
				}
			}, itemHandle);
		}

		/**
		 * Updates the total item count on all realized items in a container.
		 */
		public static updateVirtualizedItemCount(containerHandle: number, totalCount: number): void {
			const container = document.getElementById(`uno-semantics-${containerHandle}`);
			if (!container) {
				return;
			}
			const items = container.querySelectorAll<HTMLElement>('[aria-posinset]');
			items.forEach((el) => {
				el.setAttribute('aria-setsize', String(totalCount));
			});
		}

		/**
		 * Unregisters a virtualized container and removes all its semantic elements.
		 */
		public static unregisterVirtualizedContainer(containerHandle: number): void {
			const element = document.getElementById(`uno-semantics-${containerHandle}`);
			if (element && element.parentElement) {
				element.parentElement.removeChild(element);
				SemanticElements.schedulePruneDetachedActiveDescendantOwners();
			}
		}
	}
}
