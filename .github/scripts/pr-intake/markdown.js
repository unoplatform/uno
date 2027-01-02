'use strict';

const oneLine = text => String(text ?? '').replace(/[\r\n]+/g, ' ');

/** Untrusted text as a code span, fenced with more backticks than it contains so it can't close the span. */
function code(untrusted) {
	const content = oneLine(untrusted);
	const longest = Math.max(0, ...(content.match(/`+/g) ?? []).map(run => run.length));
	return longest === 0 ? `\`${content}\`` : `${'`'.repeat(longest + 1)} ${content} ${'`'.repeat(longest + 1)}`;
}

/** Untrusted text as plain text: entities are shown as the character but never start Markdown. */
function text(untrusted) {
	return oneLine(untrusted).replace(/[\\`*_[\]|]/g, c => `&#${c.charCodeAt(0)};`);
}

/** For each line, whether it belongs to a code fence (its delimiters included). */
function fencedLines(lines) {
	let fence = null;
	return lines.map(raw => {
		const line = raw.trim();
		if (fence) {
			// Only a run of the same character, at least as long and with nothing after it, closes the fence.
			if (/^(`+|~+)$/.test(line) && line.startsWith(fence)) {
				fence = null;
			}
			return true;
		}
		fence = /^(`{3,}(?=[^`]*$)|~{3,})/.exec(line)?.[1] ?? null;
		return fence !== null;
	});
}

module.exports = { code, text, fencedLines };
