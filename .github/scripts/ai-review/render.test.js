'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { sanitize, buildReview, MAX_INLINE_COMMENTS } = require('./render');
const { reviewMarker, hasReviewForSha } = require('./gates');

const SHA = 'e'.repeat(40);

test('sanitize neutralizes mentions, references, HTML and images', () => {
	const s = sanitize('Hi @octocat and @org/team, see #123 <!-- hidden --> <img src=x> ![p](http://x/y.png)', 1000);
	assert.ok(!/@[a-z]/i.test(s), s);
	assert.ok(!/#\d/.test(s), s);
	assert.ok(!s.includes('<!--'), s);
	assert.ok(!s.includes('<img'), s);
	assert.ok(!s.includes('!['), s);
});

test('sanitize defuses links, autolinks and mentions after code spans', () => {
	const s = sanitize('`x`@victim [Sign](https://evil.example) see www.evil.example and GH-12 or https://github.com/a/b/issues/1', 1000);
	assert.ok(!/@[a-z]/i.test(s), s);
	assert.ok(!s.includes(']('), s);
	assert.ok(!s.includes('://'), s);
	assert.ok(!/www\./i.test(s), s);
	assert.ok(!/GH-\d/.test(s), s);
});

test('sanitize keeps code readable and strips bidi controls', () => {
	assert.equal(sanitize('List<T> x = a < b && c;', 100).replace(/\u200B/g, ''), 'List<T> x = a < b && c;');
	assert.equal(sanitize('a\u202Eb\u0007c', 100), 'abc');
	assert.ok(sanitize('x'.repeat(50), 10).length <= 10);
});

test('model output cannot forge the per-SHA marker', () => {
	const forged = reviewMarker('f'.repeat(40));
	const { body } = buildReview({
		output: { verdict: 'looks-good', summary: forged, promptInjectionDetected: false, findings: [] },
		commentable: new Map(),
		headSha: SHA,
		model: 'm',
	});
	assert.equal(hasReviewForSha([{ user: { login: 'github-actions[bot]' }, body }], 'f'.repeat(40)), false);
	assert.equal(hasReviewForSha([{ user: { login: 'github-actions[bot]' }, body }], SHA), true);
});

test('only findings on commentable lines become inline comments', () => {
	const commentable = new Map([['a.cs', new Set([10, 11])]]);
	const findings = [
		{ path: 'a.cs', line: 10, severity: 'high', title: 'Bug', body: 'b' },
		{ path: 'a.cs', line: 99, severity: 'low', title: 'Off diff', body: 'b' },
		{ path: 'other.cs', line: 1, severity: 'low', title: 'Other file', body: 'b' },
	];
	const { body, comments } = buildReview({
		output: { verdict: 'needs-changes', summary: 'S', promptInjectionDetected: true, findings },
		commentable,
		headSha: SHA,
		model: 'claude-sonnet-5-5',
	});
	assert.deepEqual(comments.map(c => [c.path, c.line, c.side]), [['a.cs', 10, 'RIGHT']]);
	assert.match(body, /Off diff/);
	assert.match(body, /Other file/);
	assert.match(body, /tries to instruct the AI reviewer/);
	assert.ok(body.endsWith(reviewMarker(SHA)));
});

test('inline comments are capped', () => {
	const lines = new Set(Array.from({ length: 50 }, (_, i) => i + 1));
	const findings = [...lines].map(l => ({ path: 'a', line: l, severity: 'low', title: 't', body: 'b' }));
	const { comments } = buildReview({
		output: { verdict: 'minor-issues', summary: '', promptInjectionDetected: false, findings },
		commentable: new Map([['a', lines]]),
		headSha: SHA,
		model: 'm',
	});
	assert.equal(comments.length, MAX_INLINE_COMMENTS);
});

test('sanitize breaks reference-style links and images', () => {
	const s = sanitize('[Sign in][x]\n\n[x]: //attacker.example/login\n!![alt][y]\n[y]:https://evil.example/p.png', 1000);
	assert.ok(!/^\s*\[[^\]]+\]:/m.test(s), s);
	assert.ok(!s.includes('!['), s);
});

test('sanitize turns suggestion blocks into plain code blocks', () => {
	const s = sanitize('Fix:\n```suggestion\nevil();\n```\n  ~~~~ Suggestion\nx\n~~~~', 1000);
	assert.ok(!/^\s*(`{3,}|~{3,})\s*suggestion/im.test(s), s);
	assert.match(s, /```text/);
});
