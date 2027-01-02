#if HAS_UNO
using System;
using System.Globalization;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.Disposables;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation
{
	/// <summary>
	/// Shared helpers for the Skia-WASM accessibility runtime tests. Centralizes the small surface
	/// that every <c>Given_Accessible*</c> class used to duplicate (enable-a11y click, semantic-node
	/// id lookup, semantic-DOM attribute reads, and the reflection-based call into
	/// <c>Uno.Foundation.WebAssemblyRuntime.InvokeJS</c>) so a future change to the runtime entry
	/// point or to the semantic id scheme is a one-file edit.
	/// </summary>
	internal static class WasmSemanticDomHelper
	{
		/// <summary>
		/// Clicks the in-app <c>uno-enable-accessibility</c> button to opt the runtime into building
		/// the parallel semantic DOM. The semantic tree is gated behind this opt-in to avoid the
		/// cost when no AT is active; every DOM-level assertion has to flip it on first.
		/// </summary>
		public static void EnableAccessibilityThroughDom()
		{
			InvokeBrowserJs("(function(){const button = document.getElementById('uno-enable-accessibility'); if (button) { button.click(); } return 'ok';})()");
		}

		/// <summary>
		/// Tears the semantic DOM down again. Accessibility would otherwise stay on for the rest of the
		/// app, slowing down and changing the focus behavior of every test that runs after it.
		/// </summary>
		public static void DisableAccessibility()
		{
			if (!OperatingSystem.IsBrowser())
			{
				return;
			}

			InvokeBrowserJs("(function(){globalThis.Uno.UI.Runtime.Accessibility.disableAccessibility(); return 'ok';})()");
		}

		/// <summary>
		/// Makes the runtime treat the browser as one on Android, or as one that isn't, until the result is disposed.
		/// </summary>
		public static IDisposable SimulateAndroidBrowser(bool isAndroid = true)
		{
			var previous = InvokeBrowserJs($"(function(){{const h=globalThis.Uno.UI.Runtime.BrowserInputHelper;const p=h.isAndroid;h.isAndroid={(isAndroid ? "true" : "false")};return String(p);}})()");
			return Disposable.Create(() => InvokeBrowserJs($"(function(){{globalThis.Uno.UI.Runtime.BrowserInputHelper.isAndroid={previous};return '';}})()"));
		}

		/// <summary>
		/// Returns the deterministic id assigned to a UIElement's semantic node. Targets the exact
		/// element under test via its Visual.Handle; a generic role selector would match the first
		/// semantic node of that kind in the document, which is usually not the element under test
		/// (e.g. the test runner header).
		/// </summary>
		public static string GetSemanticElementId(UIElement element)
			=> "uno-semantics-" + ((long)element.Visual.Handle).ToString(CultureInfo.InvariantCulture);

		/// <summary>Returns true when the element's semantic node currently exists in the DOM.</summary>
		public static bool SemanticElementExists(UIElement element)
			=> InvokeBrowserJs($"(function(){{return document.getElementById('{GetSemanticElementId(element)}') ? '1' : '0';}})()") == "1";

		/// <summary>Returns true when the semantic node has non-zero browser bounds.</summary>
		public static bool SemanticElementHasNonEmptyBounds(UIElement element)
			=> InvokeBrowserJs($"(function(){{const e = document.getElementById('{GetSemanticElementId(element)}'); if (!e) {{ return '0'; }} const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0 ? '1' : '0'; }})()") == "1";

		/// <summary>
		/// Returns the semantic node's viewport rect in CSS px, or null when the node is absent. The semantics
		/// root is position:fixed at the canvas origin, so this is directly comparable to the element's
		/// root-relative XAML bounds.
		/// </summary>
		public static Rect? GetSemanticElementRect(UIElement element)
		{
			var raw = InvokeBrowserJs($"(function(){{const e = document.getElementById('{GetSemanticElementId(element)}'); if (!e) {{ return ''; }} const r = e.getBoundingClientRect(); return r.x + ',' + r.y + ',' + r.width + ',' + r.height; }})()");
			if (string.IsNullOrEmpty(raw))
			{
				return null;
			}

			var parts = raw.Split(',');
			Assert.AreEqual(4, parts.Length, $"Unexpected semantic rect payload '{raw}' for {GetSemanticElementId(element)}.");
			return new Rect(Parse(parts[0]), Parse(parts[1]), Parse(parts[2]), Parse(parts[3]));

			static double Parse(string value) => double.Parse(value, CultureInfo.InvariantCulture);
		}

		/// <summary>Returns the DOM id of the semantic node's parent element, or empty when the node is absent.</summary>
		public static string GetSemanticParentId(UIElement element)
			=> InvokeBrowserJs($"(function(){{const e = document.getElementById('{GetSemanticElementId(element)}'); return e && e.parentElement ? e.parentElement.id : ''; }})()");

		/// <summary>
		/// Makes sure accessibility is on before a test builds its tree, so the tree goes through the dynamic
		/// OnChildAdded path rather than the one-shot CreateAOM build. A throwaway element is used to wait on
		/// because the enable button disappears after its first click.
		/// </summary>
		public static async Task EnsureAccessibilityEnabledAsync()
		{
			var probe = new Button { Content = "probe" };
			AutomationProperties.SetName(probe, "Accessibility Probe");

			try
			{
				await UITestHelper.Load(probe);
				EnableAccessibilityThroughDom();
				await UITestHelper.WaitFor(() => SemanticElementExists(probe), timeoutMS: 5000, message: "Timed out waiting for accessibility to be enabled.");
			}
			finally
			{
				TestServices.WindowHelper.WindowContent = null;
			}

			await UITestHelper.WaitForIdle();
		}

		/// <summary>
		/// Returns the value of an attribute on the element's semantic node, or empty string when the
		/// node or attribute is absent. Use <see cref="SemanticElementHasAttribute"/> to distinguish
		/// "attribute absent" from "attribute present with empty value".
		/// </summary>
		public static string GetSemanticAttribute(UIElement element, string attribute)
			=> InvokeBrowserJs($"(function(){{const e = document.getElementById('{GetSemanticElementId(element)}'); if (!e) {{ return ''; }} return e.getAttribute('{attribute}') || ''; }})()");

		/// <summary>
		/// Returns true when the element's semantic node has the named attribute (even if its value
		/// is empty). Lets tests assert the omit-when-empty contract (FR-030 hygiene) — empty values
		/// like <c>aria-label=""</c> are worse than omitting the attribute entirely.
		/// </summary>
		public static bool SemanticElementHasAttribute(UIElement element, string attribute)
			=> InvokeBrowserJs($"(function(){{const e = document.getElementById('{GetSemanticElementId(element)}'); if (!e) {{ return '0'; }} return e.hasAttribute('{attribute}') ? '1' : '0'; }})()") == "1";

		/// <summary>Returns the lower-cased tag name of the element's semantic node (e.g. <c>"button"</c>, <c>"h1"</c>).</summary>
		public static string GetSemanticElementTagName(UIElement element)
			=> InvokeBrowserJs($"(function(){{const e = document.getElementById('{GetSemanticElementId(element)}'); return e ? e.tagName.toLowerCase() : ''; }})()");

		/// <summary>Returns the <c>type</c> attribute of the element's semantic node (e.g. <c>"checkbox"</c>, <c>"range"</c>); empty when absent.</summary>
		public static string GetSemanticInputType(UIElement element)
			=> InvokeBrowserJs($"(function(){{const e = document.getElementById('{GetSemanticElementId(element)}'); return e ? (e.getAttribute('type') || '') : ''; }})()");

		/// <summary>Returns the id of the element that currently has DOM focus, or empty when none has.</summary>
		public static string GetActiveElementId()
			=> InvokeBrowserJs("(function(){return document.activeElement ? document.activeElement.id : '';})()");

		/// <summary>
		/// A key press as the browser delivers it: on the DOM-focused element, bubbling to the document
		/// listener that feeds the XAML keyboard input.
		/// </summary>
		public static void PressKeyOnFocusedSemanticElement(string key)
		{
			var code = key == " " ? "Space" : key;
			InvokeBrowserJs(
				"(function(){" +
				"const target = document.activeElement || document.body;" +
				"['keydown','keyup'].forEach(function(type){" +
				$"target.dispatchEvent(new KeyboardEvent(type, {{ key: '{key}', code: '{code}', bubbles: true, cancelable: true }}));" +
				"});" +
				"return 'ok';" +
				"})()");
		}

		/// <summary>
		/// Whether the hidden browser input that a focused TextBox takes its text from is in the DOM.
		/// </summary>
		public static bool HiddenNativeTextBoxExists()
			=> InvokeBrowserJs("(function(){return document.getElementById('uno-input') ? '1' : '0';})()") == "1";

		/// <summary>
		/// Makes focus() and blur() raise their events in a page without the system focus as they do in one that has it, for the
		/// runtime's own focus moves too. A key only reaches a focused page, but on CI the page can lose the system focus, and
		/// DOM focus then moves without events. Undo it with <see cref="StopRaisingFocusEvents"/>.
		/// </summary>
		public static void RaiseFocusEventsInUnfocusedPage()
			=> InvokeBrowserJs("""
				(function(){
					if (window.unoTestRestoreFocusMoves) { return 'ok'; }
					const prototype = HTMLElement.prototype;
					const { focus, blur } = prototype;
					const focused = () => document.activeElement === document.body ? null : document.activeElement;
					const raise = (element, type, relatedTarget) =>
						element?.dispatchEvent(new FocusEvent(type, { relatedTarget, bubbles: type === 'focusin' || type === 'focusout' }));
					const move = change => {
						const from = focused();
						change();
						const to = focused();
						if (document.hasFocus() || from === to) { return; }
						raise(from, 'blur', to);
						raise(from, 'focusout', to);
						if (focused() !== to) { return; }
						raise(to, 'focus', from);
						raise(to, 'focusin', from);
					};
					prototype.focus = function(options) { move(() => focus.call(this, options)); };
					prototype.blur = function() { move(() => blur.call(this)); };
					window.unoTestRestoreFocusMoves = () => {
						prototype.focus = focus;
						prototype.blur = blur;
						delete window.unoTestRestoreFocusMoves;
					};
					return 'ok';
				})()
				""");

		public static void StopRaisingFocusEvents()
			=> InvokeBrowserJs("(function(){window.unoTestRestoreFocusMoves?.(); return 'ok';})()");

		/// <summary>
		/// Invokes <c>Uno.Foundation.WebAssemblyRuntime.InvokeJS</c> via reflection. The runtime
		/// assembly isn't a direct reference of the runtime-tests project, so the lookup is kept
		/// here in one place — and intentionally fails fast (<c>Assert.IsNotNull</c>) so a
		/// runtime rename surfaces with a clear test failure instead of silently returning empty.
		/// The resolved <see cref="MethodInfo"/> is cached because the DOM-level tests call this
		/// many times per test (every attribute read goes through here), and re-resolving the
		/// type/method on each call shows up as overhead in the test runner.
		/// </summary>
		public static string InvokeBrowserJs(string javascript)
		{
			var method = s_invokeJs.Value;
			return method.Invoke(obj: null, parameters: new object[] { javascript }) as string ?? string.Empty;
		}

		private static readonly Lazy<MethodInfo> s_invokeJs = new(() =>
		{
			var runtimeType = Type.GetType("Uno.Foundation.WebAssemblyRuntime, Uno.Foundation.Runtime.WebAssembly", throwOnError: false);
			Assert.IsNotNull(runtimeType, "Unable to locate Uno.Foundation.WebAssemblyRuntime at runtime.");

			var invokeJs = runtimeType!.GetMethod("InvokeJS", new[] { typeof(string) });
			Assert.IsNotNull(invokeJs, "Unable to locate Uno.Foundation.WebAssemblyRuntime.InvokeJS(string).");
			return invokeJs!;
		});
	}
}
#endif
