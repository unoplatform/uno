'use strict';

// Minimal unified-diff parser for the GitHub PR diff. It only needs to know,
// per file, which new-side (RIGHT) lines exist, so inline comments are only
// placed where the API accepts them.

const MAX_LINE_CHARS = 500;
const HUNK_RE = /^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@/;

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
			file = { path: null, oldPath: null, headerPath: m ? m[2] : null, deleted: false, binary: false, lines: [] };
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

// Diff rendered for the model with new-file line numbers in a left gutter,
// so it can cite lines without counting. Very long (minified) lines are clipped.
function annotate(files) {
	const out = [];
	for (const f of files) {
		const name = f.path ?? (f.deleted ? `${f.oldPath} (deleted)` : f.headerPath ?? '(unknown path)');
		out.push(`=== FILE: ${name}${f.binary ? ' (binary)' : ''}`);
		for (const l of f.lines) {
			switch (l.kind) {
				case 'hunk':
					out.push(l.text);
					break;
				case 'add':
					out.push(`${String(l.newLine).padStart(6)} + ${clip(l.text)}`);
					break;
				case 'ctx':
					out.push(`${String(l.newLine).padStart(6)}   ${clip(l.text)}`);
					break;
				case 'del':
					out.push(`${''.padStart(6)} - ${clip(l.text)}`);
					break;
			}
		}
	}
	return out.join('\n');
}

module.exports = { parseDiff, commentableLines, annotate, MAX_LINE_CHARS };
