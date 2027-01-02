'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { parseCodeowners } = require('./codeowners');
const {
	LABELS,
	SMALL_PR_MAX_LINES,
	isTestPath,
	isExcludedFromSize,
	computeLabels,
	planLabelChanges,
	run,
} = require('./cost-labels');

const file = (filename, changes, extra = {}) => ({ filename, changes, ...extra });

test('test paths', () => {
	for (const p of [
		'src/Uno.UI.RuntimeTests/Tests/Foo.cs',
		'src/Uno.UI.UnitTests/Foo.cs',
		'src/SamplesApp/SamplesApp.Samples/Foo.xaml',
		'src/Uno.Analyzers.Tests/Foo.cs',
		'src/SourceGenerators/Uno.UI.SourceGenerators.Tests/Out/x.cs',
		'src/SourceGenerators/System.Xaml.Tests.MS/x.cs',
		'src/SourceGenerators/XamlGenerationTests/x.xaml',
	]) {
		assert.ok(isTestPath(p), p);
	}
	for (const p of [
		'src/Uno.UI/UI/Xaml/Controls/Button.cs',
		'src/Uno.UI.TestComparer/Program.cs',
		'src/Uno.UI.RemoteControl.TestProcessor/x.cs',
		'doc/articles/creating-tests.md',
	]) {
		assert.ok(!isTestPath(p), p);
	}
});

test('size exclusions', () => {
	for (const p of [
		'src/Uno.UI.RuntimeTests/MUX/Foo.cs',
		'src/SamplesApp/Foo.cs',
		'src/Uno.UI/Generated/3.0.0.0/Foo.cs',
		'src/Uno.UI/Foo.g.cs',
		'src/Uno.UI/Foo.g.i.cs',
		'src/Lib/Snapshots/Foo.verified.txt',
		'src/Lib/Goldens/foo.png',
	]) {
		assert.ok(isExcludedFromSize(p), p);
	}
	assert.ok(!isExcludedFromSize('src/Uno.UI/UI/Xaml/Controls/Button.cs'));
	assert.ok(!isExcludedFromSize('src/Uno.UI/Generator.cs'));
});

test('small-pr counts only non-excluded lines', () => {
	const files = [
		file('src/Uno.UI/a.cs', 60),
		file('src/Uno.UI/b.cs', 40),
		file('src/Uno.UI.RuntimeTests/t.cs', 900),
		file('src/Uno.UI/Generated/g.cs', 5000),
	];
	assert.equal(computeLabels({ files, changedFiles: 4, author: 'x', rules: [] })[LABELS.small], true);
	files.push(file('src/Uno.UI/c.cs', 1));
	assert.equal(computeLabels({ files, changedFiles: 5, author: 'x', rules: [] })[LABELS.small], false);
	assert.equal(SMALL_PR_MAX_LINES, 100);
});

test('has-tests from either side of a rename', () => {
	const r = computeLabels({
		files: [file('src/Uno.UI/a.cs', 2, { previous_filename: 'src/Uno.UI.UnitTests/a.cs' })],
		changedFiles: 1,
		author: 'x',
		rules: [],
	});
	assert.equal(r[LABELS.tests], true);
	assert.equal(computeLabels({ files: [file('src/Uno.UI/a.cs', 2)], changedFiles: 1, author: 'x', rules: [] })[LABELS.tests], false);
});

test('by-area-owner matches the author case-insensitively and ignores the catch-all', () => {
	const rules = parseCodeowners('* @Author\n/src/Uno.UI/Controls/ @org/team @Author\n');
	const owned = computeLabels({ files: [file('src/Uno.UI/Controls/a.cs', 1)], changedFiles: 1, author: 'author', rules });
	assert.equal(owned[LABELS.owner], true);
	const catchAllOnly = computeLabels({ files: [file('src/Other/a.cs', 1)], changedFiles: 1, author: 'author', rules });
	assert.equal(catchAllOnly[LABELS.owner], false);
});

test('truncated file list: not small, and positive-only for the rest', () => {
	const files = Array.from({ length: 3000 }, (_, i) => file(`src/Uno.UI/f${i}.cs`, 0));
	const r = computeLabels({ files, changedFiles: 3500, author: 'x', rules: [] });
	assert.equal(r[LABELS.small], false);
	assert.equal(r[LABELS.tests], null);
	assert.equal(r[LABELS.owner], null);

	files[0] = file('src/Uno.UI.UnitTests/a.cs', 1);
	assert.equal(computeLabels({ files, changedFiles: 3500, author: 'x', rules: [] })[LABELS.tests], true);
});

test('plan adds missing, removes stale, leaves unknown alone', () => {
	const plan = planLabelChanges(
		{ [LABELS.small]: true, [LABELS.tests]: false, [LABELS.owner]: null },
		[LABELS.tests, LABELS.owner, 'area/build'],
	);
	assert.deepEqual(plan, { add: [LABELS.small], remove: [LABELS.tests] });
});

function fakeGitHub({ current, files }) {
	const calls = { add: [], remove: [], paginateArgs: null };
	const github = {
		rest: {
			pulls: {
				get: async () => ({ data: current }),
				listFiles: 'listFiles',
			},
			issues: {
				addLabels: async args => calls.add.push(args),
				removeLabel: async args => calls.remove.push(args),
			},
		},
		paginate: async (method, args) => {
			assert.equal(method, 'listFiles');
			calls.paginateArgs = args;
			return files;
		},
	};
	return { github, calls };
}

function prState({ sha = 'head1', changedFiles = 2, labels = [] } = {}) {
	return { number: 7, head: { sha }, changed_files: changedFiles, user: { login: 'dev' }, labels: labels.map(name => ({ name })) };
}

const core = { info() { }, warning() { } };

test('run lists files with pagination and applies the plan', async () => {
	const { github, calls } = fakeGitHub({
		current: prState({ labels: [LABELS.owner] }),
		files: [file('src/Uno.UI/a.cs', 3), file('src/Uno.UI.UnitTests/a.cs', 30)],
	});
	const context = { repo: { owner: 'o', repo: 'r' }, payload: { pull_request: prState() } };

	await run({ github, context, core, codeownersText: '/src/Other/ @dev\n' });

	assert.equal(calls.paginateArgs.per_page, 100);
	assert.equal(calls.paginateArgs.pull_number, 7);
	assert.deepEqual(calls.add, [{ owner: 'o', repo: 'r', issue_number: 7, labels: [LABELS.small, LABELS.tests] }]);
	assert.deepEqual(calls.remove, [{ owner: 'o', repo: 'r', issue_number: 7, name: LABELS.owner }]);
});

test('run skips a queued event whose head is no longer current', async () => {
	const { github, calls } = fakeGitHub({
		current: prState({ sha: 'head2' }),
		files: [file('src/Uno.UI/a.cs', 3)],
	});
	const context = { repo: { owner: 'o', repo: 'r' }, payload: { pull_request: prState({ sha: 'head1' }) } };

	await run({ github, context, core, codeownersText: '' });

	assert.equal(calls.paginateArgs, null);
	assert.deepEqual(calls.add, []);
	assert.deepEqual(calls.remove, []);
});

test('run uses current labels and file count, not the event snapshot', async () => {
	// The event predates an earlier run adding small-pr, and claims more files than the PR now has.
	const { github, calls } = fakeGitHub({
		current: prState({ changedFiles: 1, labels: [LABELS.small] }),
		files: [file('src/Uno.UI/a.cs', 500)],
	});
	const context = { repo: { owner: 'o', repo: 'r' }, payload: { pull_request: prState({ changedFiles: 5, labels: [] }) } };

	await run({ github, context, core, codeownersText: '' });

	assert.deepEqual(calls.remove, [{ owner: 'o', repo: 'r', issue_number: 7, name: LABELS.small }]);
	assert.deepEqual(calls.add, []);
});
