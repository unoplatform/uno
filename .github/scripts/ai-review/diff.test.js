'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { parseDiff, commentableLines, annotate, MAX_LINE_CHARS } = require('./diff');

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
