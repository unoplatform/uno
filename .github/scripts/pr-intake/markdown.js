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

module.exports = { code, text };
