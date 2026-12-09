'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { syncTypeLabels } = require('./type-labels');

function fakeGitHub(repoLabels, { alreadyRemoved = [] } = {}) {
	const added = [];
	const removed = [];
	return {
		added,
		removed,
		rest: {
			issues: {
				getLabel: async ({ name }) => {
					if (!repoLabels.includes(name)) {
						throw Object.assign(new Error('Not Found'), { status: 404 });
					}
				},
				addLabels: async ({ labels }) => { added.push(...labels); },
				removeLabel: async ({ name }) => {
					if (alreadyRemoved.includes(name)) {
						throw Object.assign(new Error('Label does not exist'), { status: 404 });
					}
					removed.push(name);
				},
			},
		},
	};
}

const core = { info() { } };

function run(github, pr, extra = {}) {
	return syncTypeLabels({ github, core, context: { repo: { owner: 'o', repo: 'r' }, payload: { pull_request: pr, ...extra } } });
}

const labels = (...names) => names.map(name => ({ name }));

test('adds the label for the ticked type', async () => {
	const github = fakeGitHub(['kind/bug']);
	await run(github, { number: 1, body: '## PR Type:\n- [x] 🐞 Bugfix', labels: [] });
	assert.deepEqual(github.added, ['kind/bug']);
});

test('adds a label for every ticked type', async () => {
	const github = fakeGitHub(['kind/enhancement', 'area/porting 🖨️', 'kind/documentation']);
	await run(github, { number: 1, body: '## PR Type:\n- [x] ✨ Feature\n- [x] 🪟 WinUI port or alignment\n- [x] 📚 Documentation', labels: [] });
	assert.deepEqual(github.added, ['kind/enhancement', 'area/porting 🖨️', 'kind/documentation']);
});

test('does not add a label the PR already has', async () => {
	const github = fakeGitHub(['kind/bug']);
	await run(github, { number: 1, body: '## PR Type:\n- [x] 🐞 Bugfix', labels: labels('kind/bug') });
	assert.deepEqual(github.added, []);
});

test('skips labels missing from the repository', async () => {
	const github = fakeGitHub(['kind/bug']);
	await run(github, { number: 1, body: '## PR Type:\n- [x] 🔄 Refactoring', labels: [] });
	assert.deepEqual(github.added, []);
});

test('an edit removes the label of a type the author un-ticked', async () => {
	const github = fakeGitHub(['kind/bug', 'area/performance 📈']);
	await run(github,
		{ number: 1, body: '## PR Type:\n- [x] 🐞 Bugfix\n- [ ] ⚡ Performance improvement', labels: labels('kind/bug', 'area/performance 📈') },
		{ action: 'edited', changes: { body: { from: '## PR Type:\n- [x] 🐞 Bugfix\n- [x] ⚡ Performance improvement' } } });
	assert.deepEqual(github.removed, ['area/performance 📈']);
	assert.deepEqual(github.added, []);
});

test('an edit tolerates a label someone removed in the meantime', async () => {
	const github = fakeGitHub(['kind/bug', 'area/performance 📈'], { alreadyRemoved: ['area/performance 📈'] });
	const result = await run(github,
		{ number: 1, body: '## PR Type:\n- [x] 🐞 Bugfix', labels: labels('kind/bug', 'area/performance 📈') },
		{ action: 'edited', changes: { body: { from: '## PR Type:\n- [x] 🐞 Bugfix\n- [x] ⚡ Performance improvement' } } });
	assert.deepEqual(result.removed, []);
});

test('labels the author never ticked are left alone', async () => {
	const github = fakeGitHub(['kind/bug', 'area/performance 📈']);
	await run(github,
		{ number: 1, body: '## PR Type:\n- [x] 🐞 Bugfix', labels: labels('kind/bug', 'area/performance 📈') },
		{ action: 'edited', changes: { body: { from: '## PR Type:\n- [x] 🐞 Bugfix' } } });
	assert.deepEqual(github.removed, []);
});

test('nothing is removed outside of an edit', async () => {
	const github = fakeGitHub(['kind/bug']);
	await run(github,
		{ number: 1, body: '## PR Type:\n- [x] ✨ Feature', labels: labels('kind/bug') },
		{ action: 'synchronize', changes: { body: { from: '## PR Type:\n- [x] 🐞 Bugfix' } } });
	assert.deepEqual(github.removed, []);
});

test('does nothing when no type is ticked', async () => {
	const github = fakeGitHub(['kind/bug']);
	await run(github, { number: 1, body: '## PR Type:\n\n## PR Checklist', labels: [] });
	assert.deepEqual(github.added, []);
});

test('does nothing without a pull request payload', async () => {
	const github = fakeGitHub(['kind/bug']);
	assert.deepEqual(await run(github, undefined), { added: [], removed: [] });
});
