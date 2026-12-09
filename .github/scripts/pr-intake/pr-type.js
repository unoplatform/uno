'use strict';

// Matched against the start of a "PR Type" line once the emoji is stripped, so explanatory
// text after the label ("Other: documentation tooling") never changes the type.
// `label` is applied only when it exists in the repository (see `labelsForPrType`).
// A `companion` type may be ticked next to the primary type; ticked alone, it is the primary type.
const PR_TYPES = [
	{ id: 'bugfix', title: 'Bugfix', pattern: /^bug\s*fix/i, label: 'kind/bug', needsTests: true },
	{ id: 'feature', title: 'Feature', pattern: /^feature\b/i, label: 'kind/enhancement', needsTests: true },
	{ id: 'style', title: 'Code style update', pattern: /^code\s*style\b/i, label: 'kind/code-style' },
	{ id: 'refactoring', title: 'Refactoring', pattern: /^refactor/i, label: 'kind/refactoring' },
	{ id: 'performance', title: 'Performance improvement', pattern: /^performance\b/i, label: 'kind/performance' },
	{ id: 'tests', title: 'Tests only', pattern: /^tests?\s+only\b/i, label: 'kind/tests' },
	{ id: 'dependency', title: 'Dependency update', pattern: /^dependenc(y|ies)\b/i, label: 'kind/dependency' },
	{ id: 'build', title: 'Build or CI related changes', pattern: /^(build|ci)\b/i, label: 'kind/build' },
	{ id: 'docs', title: 'Documentation content changes', pattern: /^documentation\b/i, label: 'kind/documentation', companion: true },
	{ id: 'automation', title: 'Project automation', pattern: /^(project\s+)?automation\b/i, label: 'kind/automation' },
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

/**
 * Splits ticked types into one primary type and companions (docs next to a feature, say).
 * `error` is 'none' when nothing is ticked and 'multiple' when more than one non-companion type is.
 */
function classify(found, types, format) {
	const primaries = types.filter(id => !getType(id)?.companion);
	let primary = null;
	let error = null;
	if (primaries.length > 1) {
		error = 'multiple';
	} else if (primaries.length === 1) {
		primary = primaries[0];
	} else if (types.length > 0) {
		primary = types[0];
	} else {
		error = 'none';
	}
	const companions = primary ? types.filter(id => id !== primary && getType(id)?.companion) : [];
	return { found, types, format, primary, companions, error };
}

/**
 * Reads the "PR Type" section of a PR body.
 * The section may be anywhere in the body. Ticked boxes count; with nothing ticked,
 * the boxes left after deleting the others do. Older bodies, where the type was
 * pasted as plain text under the heading, are read line by line.
 * @returns {{ found: boolean, types: string[], format: 'checkbox' | 'legacy' | 'none', primary: string | null, companions: string[], error: 'none' | 'multiple' | null }}
 */
function parsePrType(body) {
	const section = prTypeSection(body);
	if (!section) {
		return classify(false, [], 'none');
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
		return classify(true, types, 'checkbox');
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
	return classify(true, types, 'legacy');
}

function getType(id) {
	return PR_TYPES.find(t => t.id === id) ?? null;
}

/** Labels for the primary type and its companions, limited to labels that exist. Nothing when the type is invalid. */
function labelsForPrType(prType, existingLabels) {
	if (!prType.primary) {
		return [];
	}
	return [prType.primary, ...prType.companions]
		.map(id => getType(id)?.label)
		.filter(label => label && existingLabels.includes(label));
}

module.exports = { PR_TYPES, parsePrType, getType, labelsForPrType };
