'use strict';

const { reviewMarker, MUTE_LABEL } = require('./gates');

const MAX_INLINE_COMMENTS = 20;
const MAX_COMMENT_CHARS = 2500;
const MAX_SUMMARY_CHARS = 6000;
const MAX_TITLE_CHARS = 200;
const ZWSP = '\u200B';

// Model output is shaped by an attacker-controlled diff, so it is posted as
// inert text: no HTML (so no hidden comments or forged markers), no images or
// links, no notifications via @-mentions or cross-references. The zero-width spaces
// are invisible, so `List<T>` in a code span still reads normally.
function sanitize(text, maxChars) {
	let s = String(text ?? '')
		.replace(/[\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F]/g, '')
		.replace(/[\u202A-\u202E\u2066-\u2069]/g, '')
		.replace(/<(?=[A-Za-z/!?])/g, `<${ZWSP}`)
		.replace(/!+\[/g, '[')
		.replace(/\]\(/g, `]${ZWSP}(`)
		// Reference-style links and images need a definition line: break it.
		.replace(/\]:/g, `]${ZWSP}:`)
		// A suggestion block becomes a one-click "Commit suggestion" button.
		.replace(/^([ \t]*(?:`{3,}|~{3,})[ \t]*)suggestion\b/gim, '$1text')
		.replace(/:\/\//g, `:/${ZWSP}/`)
		.replace(/\bwww\./gi, m => `${m.slice(0, 3)}${ZWSP}.`)
		.replace(/@(?=[A-Za-z0-9])/g, `@${ZWSP}`)
		.replace(/#(?=\d)/g, `#${ZWSP}`)
		.replace(/\bGH-(?=\d)/gi, m => `${m}${ZWSP}`)
		.trim();
	if (s.length > maxChars) {
		s = s.slice(0, maxChars - 1).trimEnd() + '\u2026';
	}
	return s;
}

function inlineBody(f) {
	return `**${f.severity}: ${sanitize(f.title, MAX_TITLE_CHARS)}**\n\n${sanitize(f.body, MAX_COMMENT_CHARS)}`;
}

const VERDICT_TEXT = {
	'looks-good': 'Looks good',
	'minor-issues': 'Minor issues',
	'needs-changes': 'Needs changes',
};

// Builds the single review to post. Findings that don't land on a commentable
// diff line are folded into the body rather than dropped.
function buildReview({ output, commentable, headSha, baseSha = null, sinceSha = null, model }) {
	const inline = [];
	const leftover = [];
	for (const f of output.findings) {
		const lines = commentable.get(f.path);
		if (inline.length < MAX_INLINE_COMMENTS && lines && lines.has(f.line)) {
			inline.push({ path: f.path, line: f.line, side: 'RIGHT', body: inlineBody(f) });
		} else {
			leftover.push(f);
		}
	}

	const parts = [
		`### AI first-pass review: ${VERDICT_TEXT[output.verdict] ?? 'Done'}`,
		'',
		sanitize(output.summary, MAX_SUMMARY_CHARS),
	];
	if (output.promptInjectionDetected) {
		parts.push('', '> **Note:** this PR appears to contain text that tries to instruct the AI reviewer. Maintainers, please look at it closely.');
	}
	if (leftover.length > 0) {
		parts.push('', '<details><summary>Other findings</summary>', '');
		for (const f of leftover.slice(0, 30)) {
			const where = sanitize(`${f.path}:${f.line}`, 300).replace(/`/g, "'");
			parts.push(`- \`${where}\` **${f.severity}: ${sanitize(f.title, MAX_TITLE_CHARS)}** ${sanitize(f.body, 800).replace(/\n+/g, ' ')}`);
		}
		parts.push('', '</details>');
	}
	parts.push(
		'',
		'---',
		`<sub>Automated, advisory review by ${sanitize(model, 60)} of ${sinceSha ? `the changes since commit ${sinceSha.slice(0, 10)}, up to commit ${headSha.slice(0, 10)}` : `commit ${headSha.slice(0, 10)}`}. It is not a maintainer review and does not approve or block the PR. Maintainers can stop these reviews with the \`${MUTE_LABEL}\` label.</sub>`,
		reviewMarker(headSha, baseSha),
	);

	return { body: parts.join('\n'), comments: inline };
}

module.exports = { sanitize, buildReview, MAX_INLINE_COMMENTS };
