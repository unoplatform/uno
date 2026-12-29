'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { parseDiff, commentableLines, annotate, deltaSince, MAX_LINE_CHARS } = require('./diff');

const DIFF = [
	'diff --git a/src/A.cs b/src/A.cs',
	'index 111..222 100644',
	'--- a/src/A.cs',
	'+++ b/src/A.cs',
	'@@ -10,4 +10,5 @@ class A',
	' context 10',
	'-removed 11',
	'+added 11',
	'+added 12',
	' context 13',
	'--- not a header, a removed line starting with dashes',
	'diff --git a/old.txt b/old.txt',
	'deleted file mode 100644',
	'--- a/old.txt',
	'+++ /dev/null',
	'@@ -1,2 +0,0 @@',
	'-a',
	'-b',
	'diff --git a/img.png b/img.png',
	'Binary files a/img.png and b/img.png differ',
	'diff --git a/new.md b/new.md',
	'new file mode 100644',
	'--- /dev/null',
	'+++ b/new.md',
	'@@ -0,0 +1,2 @@',
	'+# Title',
	'+',
	'\\ No newline at end of file',
	'',
].join('\n');

test('parseDiff tracks new-side line numbers', () => {
	const files = parseDiff(DIFF);
	assert.equal(files.length, 4);
	assert.equal(files[0].path, 'src/A.cs');
	const lines = commentableLines(files);
	assert.deepEqual([...lines.get('src/A.cs')].sort((a, b) => a - b), [10, 11, 12, 13]);
	assert.equal(lines.has('old.txt'), false);
	assert.equal(lines.has('img.png'), false);
	assert.deepEqual([...lines.get('new.md')], [1, 2]);
});

test('parseDiff handles CRLF input', () => {
	const lines = commentableLines(parseDiff(DIFF.replace(/\n/g, '\r\n')));
	assert.deepEqual([...lines.get('new.md')], [1, 2]);
});

test('quoted paths are not commentable', () => {
	const files = parseDiff('diff --git "a/x\\ty" "b/x\\ty"\n--- "a/x\\ty"\n+++ "b/x\\ty"\n@@ -1 +1 @@\n-a\n+b\n');
	assert.equal(commentableLines(files).size, 0);
});

test('annotate puts new line numbers in the gutter', () => {
	const text = annotate(parseDiff(DIFF));
	assert.match(text, /=== FILE: src\/A\.cs/);
	assert.match(text, /^ {4}11 \+ added 11$/m);
	assert.match(text, /^ {6} - removed 11$/m);
	assert.match(text, /=== FILE: old\.txt \(deleted\)/);
	assert.match(text, /=== FILE: img\.png \(binary\)/);
});

test('annotate clips minified lines', () => {
	const long = 'x'.repeat(MAX_LINE_CHARS * 4);
	const text = annotate(parseDiff(['diff --git a/m.js b/m.js', '--- a/m.js', '+++ b/m.js', '@@ -0,0 +1 @@', `+${long}`, ''].join('\n')));
	assert.ok(text.length < MAX_LINE_CHARS + 200);
	assert.match(text, /more characters/);
});

function fileDiff(path, start, lines) {
	return [`diff --git a/${path} b/${path}`, `--- a/${path}`, `+++ b/${path}`, `@@ -${start},1 +${start},${lines.length} @@`, ...lines].join('\n');
}

const OLD = [fileDiff('a.cs', 1, [' context', '+first']), fileDiff('b.cs', 10, [' ctx', '+bee']), fileDiff('gone.cs', 1, [' x', '+y'])].join('\n');

test('deltaSince: a rebase that only moves the PR changes is no change', () => {
	const moved = [fileDiff('a.cs', 7, [' context', '+first']), fileDiff('b.cs', 30, [' ctx', '+bee']), fileDiff('gone.cs', 1, [' x', '+y'])].join('\n');
	const delta = deltaSince(parseDiff(OLD), parseDiff(moved));
	assert.equal(delta.changed.size, 0);
	assert.deepEqual(delta.unchanged, ['a.cs', 'b.cs', 'gone.cs']);
});

test('deltaSince: finds new lines by content, new files and dropped files', () => {
	const next = [fileDiff('a.cs', 1, [' context', '+first', '+second', '-removed']), fileDiff('b.cs', 20, [' ctx', '+bee']), fileDiff('new.cs', 1, ['+n'])].join('\n');
	const delta = deltaSince(parseDiff(OLD), parseDiff(next));
	assert.deepEqual([...delta.changed.keys()], ['a.cs', 'new.cs']);
	assert.deepEqual([...delta.changed.get('a.cs').added], [3]);
	assert.equal(delta.changed.get('a.cs').deleted, 1);
	assert.deepEqual(delta.unchanged, ['b.cs']);
	assert.deepEqual(delta.dropped, ['gone.cs']);
});

test('deltaSince: a duplicated line counts as new', () => {
	const next = fileDiff('a.cs', 1, [' context', '+first', '+first']);
	const delta = deltaSince(parseDiff(fileDiff('a.cs', 1, [' context', '+first'])), parseDiff(next));
	assert.deepEqual([...delta.changed.get('a.cs').added], [3]);
});

test('annotate marks lines changed since the previous review', () => {
	const files = parseDiff(fileDiff('a.cs', 1, [' context', '+first', '+second', '-removed']));
	const delta = deltaSince(parseDiff(fileDiff('a.cs', 1, [' context', '+first'])), files);
	const lines = annotate(files, delta).split('\n');
	assert.ok(lines.some(l => /^> +3 \+ second$/.test(l)));
	assert.ok(lines.some(l => /^> +- removed$/.test(l)));
	assert.ok(lines.some(l => /^ {2} +2 \+ first$/.test(l)));
	assert.ok(!annotate(files).includes('>'));
});

test('extended headers reach the model and count as changes', () => {
	const renamed = 'diff --git a/old.cs b/new.cs\nsimilarity index 100%\nrename from old.cs\nrename to new.cs\n';
	const mode = 'diff --git a/run.sh b/run.sh\nold mode 100644\nnew mode 100755\n';
	const files = parseDiff(renamed + mode);
	const text = annotate(files);
	assert.match(text, /\(rename from old\.cs\)/);
	assert.match(text, /\(rename to new\.cs\)/);
	assert.match(text, /\(new mode 100755\)/);
	const before = parseDiff('diff --git a/run.sh b/run.sh\nold mode 100644\nnew mode 100644\n');
	assert.ok(deltaSince(before, parseDiff(mode)).changed.has('run.sh'));
	assert.deepEqual(deltaSince(parseDiff(mode), parseDiff(mode)).unchanged, ['run.sh']);
});
