'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const config = require('./config');
const designGate = require('./checks/design-gate');

const file = (filename, lines, extra = {}) => ({ filename, status: 'modified', additions: lines, deletions: 0, patch: '', ...extra });

/**
 * `issues`: 'owner/repo#N' -> labels array, or 'denied' (403/404 for the token).
 * `existingDirs`: directories that exist on the base branch.
 */
function ctx({ files = [], body = '', labels = [], issues = {}, existingDirs = ['src/Uno.UI'], contents = {} } = {}) {
	const lookups = [];
	return {
		lookups,
		pr: { number: 7, body, labels, baseRef: 'master' },
		files,
		config,
		repo: { owner: 'unoplatform', repo: 'uno' },
		getFileContent: async path => contents[path] ?? null,
		github: {
			rest: {
				issues: {
					get: async ({ owner, repo, issue_number }) => {
						const key = `${owner}/${repo}#${issue_number}`;
						lookups.push(key);
						const found = issues[key];
						if (!found || found === 'denied') {
							const err = new Error('Not Found');
							err.status = 404;
							throw err;
						}
						return { data: { labels: found.map(name => ({ name })) } };
					},
				},
				repos: {
					getContent: async ({ path, ref }) => {
						assert.equal(ref, 'master');
						if (existingDirs.includes(path)) {
							return { data: [] };
						}
						const err = new Error('Not Found');
						err.status = 404;
						throw err;
					},
				},
			},
		},
	};
}

test('design-gate: registered, not waivable, label configured', () => {
	assert.ok(require('./checks').CHECKS.some(c => c.id === 'design-gate'));
	assert.equal(designGate.waivable, false);
	assert.equal(config.designGate.label, 'design-approved');
	assert.equal(config.designGate.maxChangedLines, 1000);
});

test('design-gate: small changes skip without lookups', async () => {
	const c = ctx({ files: [file('src/Uno.UI/a.cs', 600, { deletions: 300 })] });
	const result = await designGate.evaluate(c);
	assert.equal(result.status, 'skip');
	assert.deepEqual(c.lookups, []);
});

test('design-gate: size excludes generated code, golden files, ported tests and docs', () => {
	const files = [
		file('src/Uno.UI/Generated/3.0.0.0/X.cs', 5000),
		file('src/Uno.UI/Foo.g.cs', 5000),
		file('src/SourceGenerators/Uno.UI.SourceGenerators.Tests/Out/Grid/X.cs', 5000),
		file('src/SamplesApp/SamplesApp.UITests/Foo_ExpectedResults/a.png', 5000),
		file('src/Uno.UI.RuntimeTests/MUX/Helpers/A.cs', 5000),
		file('src/Uno.UI.RuntimeTests/Tests/Microsoft_UI_Xaml_Controls/Given_TabView.cs', 5000, { status: 'added', patch: '@@ -0,0 +1,3 @@\n+// Copyright (c) Microsoft Corporation.\n+// MUX Reference: TabViewTests.cs\n+namespace X;' }),
		file('doc/articles/big.md', 5000),
		file('src/Uno.UI/Real.cs', 999),
	];
	assert.equal(designGate.countedLines(files, config.designGate), 999);
	assert.equal(designGate.countedLines([...files, file('src/Uno.UI.RuntimeTests/Tests/Given_Mine.cs', 2, { patch: '+// mine' })], config.designGate), 1001);
});

test('design-gate: a large PR without a linked issue fails', async () => {
	const result = await designGate.evaluate(ctx({ files: [file('src/Uno.UI/a.cs', 1200)] }));
	assert.equal(result.status, 'fail');
	assert.match(result.summary, /1200 changed lines/);
});

test('design-gate: passes with a design-approved issue (same repo, cross-repo, URL) or PR label', async () => {
	const files = [file('src/Uno.UI/a.cs', 1200)];
	for (const [body, issues] of [
		['closes #12', { 'unoplatform/uno#12': ['kind/enhancement', 'Design-Approved'] }],
		['closes unoplatform/uno.toolkit.ui#5', { 'unoplatform/uno.toolkit.ui#5': ['design-approved'] }],
		['see https://github.com/unoplatform/uno/issues/13 and #12', { 'unoplatform/uno#12': [], 'unoplatform/uno#13': ['design-approved'] }],
	]) {
		assert.equal((await designGate.evaluate(ctx({ files, body, issues }))).status, 'pass', body);
	}
	assert.equal((await designGate.evaluate(ctx({ files, labels: ['design-approved'] }))).status, 'pass');
});

test('design-gate: an unlabelled issue fails; references in comments are ignored', async () => {
	const files = [file('src/Uno.UI/a.cs', 1200)];
	const unlabelled = await designGate.evaluate(ctx({ files, body: 'closes #12', issues: { 'unoplatform/uno#12': ['kind/bug'] } }));
	assert.equal(unlabelled.status, 'fail');
	assert.match(unlabelled.summary, /#12/);

	const commented = ctx({ files, body: '<!-- closes #12 -->', issues: { 'unoplatform/uno#12': ['design-approved'] } });
	assert.equal((await designGate.evaluate(commented)).status, 'fail');
	assert.deepEqual(commented.lookups, []);
});

test('design-gate: an issue the token cannot read skips instead of failing', async () => {
	const result = await designGate.evaluate(ctx({ files: [file('src/Uno.UI/a.cs', 1200)], body: 'closes unoplatform/uno-private#2839', issues: { 'unoplatform/uno-private#2839': 'denied' } }));
	assert.equal(result.status, 'skip');
	assert.match(result.summary, /unoplatform\/uno-private#2839/);
});

test('design-gate: a new top-level directory under src/ is a new subsystem', async () => {
	const files = [file('src/Uno.UI.Charts/Chart.cs', 10, { status: 'added' }), file('src/Uno.UI/a.cs', 1, { status: 'added' })];
	const c = ctx({ files });
	const result = await designGate.evaluate(c);
	assert.equal(result.status, 'fail');
	assert.match(result.summary, /new subsystem `src\/Uno\.UI\.Charts`/);
	assert.doesNotMatch(result.summary, /`src\/Uno\.UI`/);
});

test('design-gate: new non-WinUI public API needs approval, WinUI API does not', async () => {
	const patch = '@@ -1,1 +1,2 @@\n+public class Shiny { }';
	const files = [file('src/Uno.UI/Shiny.cs', 1, { status: 'added', patch })];
	const uno = await designGate.evaluate(ctx({ files, contents: { 'src/Uno.UI/Shiny.cs': 'namespace Uno.UI.Shiny;' } }));
	assert.equal(uno.status, 'fail');
	assert.match(uno.summary, /new Uno API/);

	const winui = await designGate.evaluate(ctx({ files, contents: { 'src/Uno.UI/Shiny.cs': 'namespace Microsoft.UI.Xaml.Controls;' } }));
	assert.equal(winui.status, 'skip');
});
