'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { parseCodeowners, ownersFor, patternToRegExp } = require('./codeowners');

function matches(pattern, path) {
	return patternToRegExp(pattern).test(path);
}

test('unanchored file name matches at any depth', () => {
	assert.ok(matches('*.js', 'a.js'));
	assert.ok(matches('*.js', 'src/deep/a.js'));
	assert.ok(!matches('*.js', 'src/a.jsx'));
	assert.ok(matches('README.md', 'doc/README.md'));
});

test('unanchored directory name matches its contents at any depth', () => {
	assert.ok(matches('apps/', 'apps/a.cs'));
	assert.ok(matches('apps/', 'src/apps/x/a.cs'));
	assert.ok(!matches('apps/', 'src/apps'));
	assert.ok(matches('docs', 'src/docs/a.md'));
});

test('leading slash anchors to the root', () => {
	assert.ok(matches('/build/', 'build/a.yml'));
	assert.ok(!matches('/build/', 'src/build/a.yml'));
	assert.ok(matches('/CLAUDE.md', 'CLAUDE.md'));
	assert.ok(!matches('/CLAUDE.md', 'src/CLAUDE.md'));
});

test('a slash in the middle anchors to the root', () => {
	assert.ok(matches('src/Uno.UI', 'src/Uno.UI/a.cs'));
	assert.ok(!matches('src/Uno.UI', 'x/src/Uno.UI/a.cs'));
	assert.ok(!matches('src/Uno.UI', 'src/Uno.UI.Composition/a.cs'));
});

test('dir/* matches direct children only', () => {
	assert.ok(matches('docs/*', 'docs/a.md'));
	assert.ok(!matches('docs/*', 'docs/sub/a.md'));
});

test('double star spans directories', () => {
	assert.ok(matches('**/logs', 'logs/a.txt'));
	assert.ok(matches('**/logs', 'a/b/logs/c.txt'));
	assert.ok(matches('src/**/Button.cs', 'src/Button.cs'));
	assert.ok(matches('src/**/Button.cs', 'src/a/b/Button.cs'));
	assert.ok(matches('/src/**', 'src/a/b.cs'));
	assert.ok(!matches('/src/**', 'other/src/b.cs'));
});

test('question mark matches one non-slash character', () => {
	assert.ok(matches('a?.cs', 'ab.cs'));
	assert.ok(!matches('a?.cs', 'a/.cs'));
	assert.ok(!matches('a?.cs', 'abc.cs'));
});

test('regex metacharacters are literal', () => {
	assert.ok(matches('/src/Uno.UI/', 'src/Uno.UI/a.cs'));
	assert.ok(!matches('/src/Uno.UI/', 'src/UnoXUI/a.cs'));
	assert.ok(matches('a+b(c).txt', 'a+b(c).txt'));
});

test('parse skips comments and blanks, keeps owners and escaped hash', () => {
	const rules = parseCodeowners([
		'# comment',
		'',
		'*   @org/team',
		'/src/Uno.UI/   @Alice @bob  # trailing comment',
		'\\#odd   @carol',
		'/unowned/',
	].join('\n'));
	assert.deepEqual(rules.map(r => r.pattern), ['*', '/src/Uno.UI/', '\\#odd', '/unowned/']);
	assert.deepEqual(rules[1].owners, ['@Alice', '@bob']);
	assert.deepEqual(rules[3].owners, []);
	assert.ok(rules[2].regex.test('#odd'));
});

test('escaped spaces stay in the pattern', () => {
	const rules = parseCodeowners(String.raw`/doc/My\ Guide.md   @alice`);
	assert.equal(rules[0].pattern, String.raw`/doc/My\ Guide.md`);
	assert.deepEqual(rules[0].owners, ['@alice']);
	assert.deepEqual(ownersFor(rules, 'doc/My Guide.md'), ['@alice']);
});

test('last matching rule wins', () => {
	const rules = parseCodeowners([
		'/src/   @alice',
		'/src/Uno.UI/   @bob',
		'*.md   @carol',
	].join('\n'));
	assert.deepEqual(ownersFor(rules, 'src/x.cs'), ['@alice']);
	assert.deepEqual(ownersFor(rules, 'src/Uno.UI/x.cs'), ['@bob']);
	assert.deepEqual(ownersFor(rules, 'src/Uno.UI/x.md'), ['@carol']);
	assert.deepEqual(ownersFor(rules, 'other/x.cs'), []);
});

test('a later rule without owners clears ownership', () => {
	const rules = parseCodeowners('/src/ @alice\n/src/generated/\n');
	assert.deepEqual(ownersFor(rules, 'src/generated/a.cs'), []);
});

test('catch-all rule can be excluded', () => {
	const rules = parseCodeowners('* @org/core\n/src/ @alice\n');
	assert.deepEqual(ownersFor(rules, 'README.md'), ['@org/core']);
	assert.deepEqual(ownersFor(rules, 'README.md', { ignoreCatchAll: true }), []);
	assert.deepEqual(ownersFor(rules, 'src/a.cs', { ignoreCatchAll: true }), ['@alice']);
});

test('catch-all that wins over a specific rule still yields no owners when excluded', () => {
	const rules = parseCodeowners('/src/ @alice\n** @org/core\n');
	assert.deepEqual(ownersFor(rules, 'src/a.cs', { ignoreCatchAll: true }), []);
});

test('the repository CODEOWNERS parses', () => {
	const fs = require('node:fs');
	const path = require('node:path');
	const text = fs.readFileSync(path.join(__dirname, '..', '..', 'CODEOWNERS'), 'utf8');
	const rules = parseCodeowners(text);
	assert.ok(rules.length > 0);
	assert.ok(ownersFor(rules, 'AGENTS.md', { ignoreCatchAll: true }).length > 0);
});
