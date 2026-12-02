'use strict';

// Matched against the text of a "PR Type" line, emoji and wording changes aside.
// `label` is applied only when it exists in the repository (see `labelsForTypes`).
const PR_TYPES = [
	{ id: 'bugfix', title: 'Bugfix', pattern: /\bbug\s*fix/i, label: 'kind/bug', needsTests: true },
	{ id: 'feature', title: 'Feature', pattern: /\bfeature\b/i, label: 'kind/enhancement', needsTests: true },
	{ id: 'style', title: 'Code style update', pattern: /\bcode\s*style\b/i, label: 'kind/code-style' },
	{ id: 'refactoring', title: 'Refactoring', pattern: /\brefactor/i, label: 'kind/refactoring' },
	{ id: 'performance', title: 'Performance improvement', pattern: /\bperformance\b/i, label: 'kind/performance' },
	{ id: 'tests', title: 'Tests only', pattern: /\btests?\s+only\b/i, label: 'kind/tests' },
	{ id: 'dependency', title: 'Dependency update', pattern: /\bdependenc(y|ies)\b/i, label: 'kind/dependency' },
	{ id: 'build', title: 'Build or CI related changes', pattern: /\bbuild\b|\bCI\b/, label: 'kind/build' },
	{ id: 'docs', title: 'Documentation content changes', pattern: /\bdocumentation\b/i, label: 'kind/documentation', docsOnly: true },
	{ id: 'automation', title: 'Project automation', pattern: /\bautomation\b/i, label: 'kind/automation' },
	{ id: 'other', title: 'Other', pattern: /\bother\b/i },
];

const CHECKBOX = /^\s*[-*+]\s*\[([ xX])\]\s*(.*)$/;

function stripComments(text) {
	return text.replace(/<!--[\s\S]*?(-->|$)/g, '');
}

function prTypeSection(body) {
	const lines = stripComments(String(body ?? '').replace(/\r\n?/g, '\n')).split('\n');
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
	return PR_TYPES.find(t => t.pattern.test(text)) ?? null;
}

/**
 * Reads the "PR Type" section of a PR body.
 * Checkbox templates count ticked boxes; older bodies, where the type was pasted
 * as plain text under the heading, are read line by line.
 * @returns {{ found: boolean, types: string[], format: 'checkbox' | 'legacy' | 'none' }}
 */
function parsePrType(body) {
	const section = prTypeSection(body);
	if (!section) {
		return { found: false, types: [], format: 'none' };
	}

	const boxes = section.map(l => CHECKBOX.exec(l)).filter(Boolean);
	if (boxes.length > 0) {
		const types = [];
		for (const [, mark, text] of boxes) {
			if (mark.toLowerCase() !== 'x') {
				continue;
			}
			const type = matchType(text);
			const id = type ? type.id : 'other';
			if (!types.includes(id)) {
				types.push(id);
			}
		}
		return { found: true, types, format: 'checkbox' };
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
	return { found: true, types, format: 'legacy' };
}

function getType(id) {
	return PR_TYPES.find(t => t.id === id) ?? null;
}

/** Labels to add for the ticked types, limited to labels that exist. Only a single ticked type is labeled. */
function labelsForTypes(types, existingLabels) {
	if (types.length !== 1) {
		return [];
	}
	const label = getType(types[0])?.label;
	return label && existingLabels.includes(label) ? [label] : [];
}

module.exports = { PR_TYPES, parsePrType, getType, labelsForTypes };
