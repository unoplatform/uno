'use strict';

// Matched against the start of a "PR Type" line once the emoji is stripped, so explanatory
// text after the label ("Other: documentation tooling") never changes the type.
// Several types may be ticked. `label` is applied only when it exists in the repository.
const PR_TYPES = [
	{ id: 'bugfix', title: 'Bugfix', pattern: /^bug\s*fix/i, label: 'kind/bug', needsTests: true },
	{ id: 'feature', title: 'Feature', pattern: /^feature\b/i, label: 'kind/enhancement', needsTests: true },
	{ id: 'winui', title: 'WinUI port or alignment', pattern: /^winui\b/i, label: 'area/porting 🖨️', needsTests: true },
	{ id: 'performance', title: 'Performance improvement', pattern: /^performance\b/i, label: 'area/performance 📈' },
	// "Code style update" is the previous template's wording.
	{ id: 'refactoring', title: 'Refactoring or code style', pattern: /^(refactor|code\s*style\b)/i, label: 'kind/refactoring' },
	{ id: 'tests', title: 'Tests', pattern: /^tests?\b/i, label: 'area/tests 🧪' },
	// "Project automation" was a separate type in the previous template.
	{ id: 'build', title: 'Build, CI or project automation', pattern: /^(build|ci|(project\s+)?automation)\b/i, label: 'area/build' },
	{ id: 'dependency', title: 'Dependency update', pattern: /^dependenc(y|ies)\b/i, label: 'kind/dependency' },
	{ id: 'docs', title: 'Documentation', pattern: /^documentation\b/i, label: 'kind/documentation' },
	{ id: 'breaking', title: 'Breaking change', pattern: /^breaking\b/i, label: 'kind/breaking-change 💥' },
	{ id: 'other', title: 'Other', pattern: /^other\b/i },
];

const CHECKBOX = /^\s*[-*+]\s*\[([ xX])\]\s*(.*)$/;

function stripComments(text) {
	return text.replace(/<!--[\s\S]*?(-->|$)/g, '');
}

function stripFences(lines) {
	const kept = [];
	let fence = null;
	for (const line of lines) {
		const marker = /^\s*(`{3,}|~{3,})/.exec(line);
		if (fence) {
			if (marker && marker[1][0] === fence[0] && marker[1].length >= fence.length) {
				fence = null;
			}
		} else if (marker) {
			fence = marker[1];
		} else {
			kept.push(line);
		}
	}
	return kept;
}

function prTypeSection(body) {
	const lines = stripFences(stripComments(String(body ?? '').replace(/\r\n?/g, '\n')).split('\n'));
	const start = lines.findIndex(l => /^#{1,6}\s*PR Type\b/i.test(l));
	if (start < 0) {
		return null;
	}
	let end = lines.findIndex((l, i) => i > start && /^#{1,6}\s/.test(l));
	if (end < 0) {
		end = lines.length;
	}
	return lines.slice(start + 1, end);
}

function matchType(text) {
	const label = text.replace(/^[^\p{L}\p{N}]+/u, '');
	return PR_TYPES.find(t => t.pattern.test(label)) ?? null;
}

function result(found, types, format) {
	return { found, types, format, error: types.length === 0 ? 'none' : null };
}

/**
 * Reads the "PR Type" section of a PR body.
 * The section may be anywhere in the body. Ticked boxes count; with nothing ticked,
 * the boxes left after deleting the others do. Older bodies, where the type was
 * pasted as plain text under the heading, are read line by line.
 * @returns {{ found: boolean, types: string[], format: 'checkbox' | 'legacy' | 'none', error: 'none' | null }}
 */
function parsePrType(body) {
	const section = prTypeSection(body);
	if (!section) {
		return result(false, [], 'none');
	}

	const boxes = section.map(l => CHECKBOX.exec(l)).filter(Boolean);
	if (boxes.length > 0) {
		const ticked = boxes.filter(([, mark]) => mark.toLowerCase() === 'x');
		// Authors may delete the boxes that don't apply instead of ticking; what is left is the choice.
		const chosen = ticked.length > 0 || boxes.length >= PR_TYPES.length ? ticked : boxes;
		const types = [];
		for (const [, , text] of chosen) {
			const type = matchType(text);
			const id = type ? type.id : 'other';
			if (!types.includes(id)) {
				types.push(id);
			}
		}
		return result(true, types, 'checkbox');
	}

	const types = [];
	for (const line of section) {
		if (!line.trim()) {
			continue;
		}
		const type = matchType(line);
		if (type && !types.includes(type.id)) {
			types.push(type.id);
		}
	}
	return result(true, types, 'legacy');
}

function getType(id) {
	return PR_TYPES.find(t => t.id === id) ?? null;
}

/** Labels for every type in `prType` (any number of parsed types), limited to labels that exist when `existingLabels` is given. */
function labelsForPrType(prType, existingLabels) {
	return prType.types
		.map(id => getType(id)?.label)
		.filter(label => label && (!existingLabels || existingLabels.includes(label)));
}

/** A bug fix, feature or WinUI port is expected to come with a test or sample. */
function needsTests(prType) {
	return prType.types.some(id => getType(id)?.needsTests);
}

/** Documentation is the only type ticked. */
function isDocsOnly(prType) {
	return prType.types.length === 1 && prType.types[0] === 'docs';
}

module.exports = { PR_TYPES, parsePrType, getType, labelsForPrType, needsTests, isDocsOnly };
