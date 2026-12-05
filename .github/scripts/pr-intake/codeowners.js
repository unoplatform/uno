'use strict';

// Copied from .github/scripts/pr-labels/codeowners.js (PR #26987); share one copy once both are merged.

// CODEOWNERS matching per GitHub's rules: gitignore-style patterns, last match wins,
// no `!` negation and no `[]` ranges.

const CATCH_ALL_PATTERNS = new Set(['*', '**', '/**', '**/*', '/**/*']);

function escapeRegExp(c) {
	return c.replace(/[.*+?^${}()|[\]\\/]/g, '\\$&');
}

function patternToRegExp(pattern) {
	let p = pattern;
	let anchored = false;
	if (p.startsWith('/')) {
		anchored = true;
		p = p.slice(1);
	}

	let directoryOnly = false;
	if (p.endsWith('/')) {
		directoryOnly = true;
		p = p.slice(0, -1);
	}

	if (p.includes('/')) {
		anchored = true;
	}

	let body = '';
	for (let i = 0; i < p.length;) {
		if (p.startsWith('**/', i)) {
			body += '(?:.*/)?';
			i += 3;
		} else if (p.startsWith('**', i)) {
			body += '.*';
			i += 2;
		} else if (p[i] === '*') {
			body += '[^/]*';
			i++;
		} else if (p[i] === '?') {
			body += '[^/]';
			i++;
		} else if (p[i] === '\\' && i + 1 < p.length) {
			body += escapeRegExp(p[i + 1]);
			i += 2;
		} else {
			body += escapeRegExp(p[i]);
			i++;
		}
	}

	// `docs/*` covers direct children only; any other pattern also covers what is below a matched directory.
	let suffix;
	if (directoryOnly) {
		suffix = '/.*$';
	} else if (p.split('/').pop() === '*') {
		suffix = '$';
	} else {
		suffix = '(?:/.*)?$';
	}

	return new RegExp((anchored ? '^' : '^(?:.*/)?') + body + suffix);
}

function parseCodeowners(text) {
	const rules = [];
	for (const rawLine of text.split(/\r?\n/)) {
		const line = rawLine.trim();
		if (!line || line.startsWith('#')) {
			continue;
		}

		// Split on unescaped whitespace only, so `My\ Guide.md` stays one pattern.
		const tokens = line.match(/(?:\\.|\S)+/g);
		const commentAt = tokens.findIndex((t, i) => i > 0 && t.startsWith('#'));
		const [pattern, ...owners] = commentAt > 0 ? tokens.slice(0, commentAt) : tokens;

		rules.push({
			pattern,
			owners,
			catchAll: CATCH_ALL_PATTERNS.has(pattern),
			regex: patternToRegExp(pattern),
		});
	}
	return rules;
}

function ownersFor(rules, path, { ignoreCatchAll = false } = {}) {
	for (let i = rules.length - 1; i >= 0; i--) {
		const rule = rules[i];
		if (rule.regex.test(path)) {
			return ignoreCatchAll && rule.catchAll ? [] : rule.owners;
		}
	}
	return [];
}

module.exports = { parseCodeowners, ownersFor, patternToRegExp };
