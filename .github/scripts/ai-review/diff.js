'use strict';

// Minimal unified-diff parser for the GitHub PR diff. It only needs to know,
// per file, which new-side (RIGHT) lines exist, so inline comments are only
// placed where the API accepts them.

const MAX_LINE_CHARS = 500;
const HUNK_RE = /^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@/;
// Extended headers: renames, copies and mode changes have no hunk to show them.
const META_RE = /^(old mode|new mode|new file mode|deleted file mode|rename from|rename to|copy from|copy to|similarity index|dissimilarity index) /;

function stripPrefix(path, prefix) {
	if (path === '/dev/null') {
		return null;
	}
	if (path.startsWith('"')) {
		// Quoted (unusual characters): don't try to unescape, just make it uncommentable.
		return null;
	}
	return path.startsWith(prefix) ? path.slice(prefix.length) : path;
}

function parseDiff(text) {
	const files = [];
	let file = null;
	let newLine = 0;
	let oldLine = 0;
	let inHunk = false;

	for (const raw of String(text).split('\n')) {
		const line = raw.endsWith('\r') ? raw.slice(0, -1) : raw;
		if (line.startsWith('diff --git ')) {
			const m = /^diff --git a\/(\S+) b\/(\S+)$/.exec(line);
			file = { path: null, oldPath: null, headerPath: m ? m[2] : null, deleted: false, binary: false, meta: [], lines: [] };
			files.push(file);
			inHunk = false;
			continue;
		}
		if (!file) {
			continue;
		}
		if (!inHunk) {
			if (line.startsWith('--- ')) {
				file.oldPath = stripPrefix(line.slice(4), 'a/');
			} else if (line.startsWith('+++ ')) {
				file.path = stripPrefix(line.slice(4), 'b/');
				file.deleted = line === '+++ /dev/null';
			} else if (line.startsWith('Binary files ')) {
				file.binary = true;
			} else if (META_RE.test(line)) {
				file.meta.push(clip(line));
			}
		}
		const hunk = HUNK_RE.exec(line);
		if (hunk) {
			oldLine = Number(hunk[1]);
			newLine = Number(hunk[3]);
			inHunk = true;
			file.lines.push({ kind: 'hunk', text: line });
			continue;
		}
		if (!inHunk) {
			continue;
		}
		if (line.startsWith('+')) {
			file.lines.push({ kind: 'add', newLine, text: line.slice(1) });
			newLine++;
		} else if (line.startsWith('-')) {
			file.lines.push({ kind: 'del', oldLine, text: line.slice(1) });
			oldLine++;
		} else if (line.startsWith(' ')) {
			file.lines.push({ kind: 'ctx', newLine, oldLine, text: line.slice(1) });
			newLine++;
			oldLine++;
		}
	}
	return files;
}

// Map of path -> Set of RIGHT-side line numbers that can carry an inline comment.
function commentableLines(files) {
	const map = new Map();
	for (const f of files) {
		if (!f.path || f.binary) {
			continue;
		}
		const set = map.get(f.path) || new Set();
		for (const l of f.lines) {
			if (l.kind === 'add' || l.kind === 'ctx') {
				set.add(l.newLine);
			}
		}
		map.set(f.path, set);
	}
	return map;
}

function clip(text) {
	return text.length > MAX_LINE_CHARS ? `${text.slice(0, MAX_LINE_CHARS)} [... ${text.length - MAX_LINE_CHARS} more characters]` : text;
}

function fileKey(f) {
	return f.path ?? f.oldPath ?? f.headerPath;
}

function countTexts(lines, kind) {
	const counts = new Map();
	for (const l of lines) {
		if (l.kind === kind) {
			counts.set(l.text, (counts.get(l.text) || 0) + 1);
		}
	}
	return counts;
}

function takeNew(lines, kind, oldCounts) {
	const fresh = [];
	for (const l of lines) {
		if (l.kind !== kind) {
			continue;
		}
		const left = oldCounts.get(l.text) || 0;
		if (left > 0) {
			oldCounts.set(l.text, left - 1);
		} else {
			fresh.push(l);
		}
	}
	return fresh;
}

// What the PR's own changes gained since an earlier version of its diff. Lines
// are matched by content, not number, so a rebase or a merge from the base
// branch that leaves the PR's changes alone counts as no change.
// Returns { changed: Map<key, { added: Set<newLine>, deleted: number }>, unchanged: [key], dropped: [key] }.
function deltaSince(oldFiles, newFiles) {
	const oldByKey = new Map(oldFiles.map(f => [fileKey(f), f]));
	const changed = new Map();
	const unchanged = [];
	for (const f of newFiles) {
		const key = fileKey(f);
		const old = oldByKey.get(key);
		oldByKey.delete(key);
		const added = takeNew(f.lines, 'add', old ? countTexts(old.lines, 'add') : new Map());
		const deleted = takeNew(f.lines, 'del', old ? countTexts(old.lines, 'del') : new Map());
		if (!old || added.length > 0 || deleted.length > 0 || f.binary !== old.binary || f.deleted !== old.deleted || f.meta.join('\n') !== old.meta.join('\n')) {
			changed.set(key, { added: new Set(added.map(l => l.newLine)), deleted: deleted.length, deletedLines: new Set(deleted) });
		} else {
			unchanged.push(key);
		}
	}
	return { changed, unchanged, dropped: [...oldByKey.keys()] };
}

// Diff rendered for the model with new-file line numbers in a left gutter,
// so it can cite lines without counting. Very long (minified) lines are clipped.
// With a delta, lines that changed since the previous review start with `>`.
function annotate(files, delta = null) {
	const out = [];
	for (const f of files) {
		const name = f.path ?? (f.deleted ? `${f.oldPath} (deleted)` : f.headerPath ?? '(unknown path)');
		out.push(`=== FILE: ${name}${f.binary ? ' (binary)' : ''}`);
		out.push(...f.meta.map(m => `(${m})`));
		const fresh = delta?.changed.get(fileKey(f));
		const mark = l => (!delta ? '' : (l.kind === 'add' && fresh?.added.has(l.newLine)) || (l.kind === 'del' && fresh?.deletedLines.has(l)) ? '> ' : '  ');
		for (const l of f.lines) {
			switch (l.kind) {
				case 'hunk':
					out.push(l.text);
					break;
				case 'add':
					out.push(`${mark(l)}${String(l.newLine).padStart(6)} + ${clip(l.text)}`);
					break;
				case 'ctx':
					out.push(`${mark(l)}${String(l.newLine).padStart(6)}   ${clip(l.text)}`);
					break;
				case 'del':
					out.push(`${mark(l)}${''.padStart(6)} - ${clip(l.text)}`);
					break;
			}
		}
	}
	return out.join('\n');
}

module.exports = { parseDiff, commentableLines, annotate, deltaSince, fileKey, MAX_LINE_CHARS };
