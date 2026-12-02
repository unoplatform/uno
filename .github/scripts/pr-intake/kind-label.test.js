'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { applyKindLabel } = require('./kind-label');

function fakeGitHub(repoLabels) {
	const added = [];
	return {
		added,
		paginate: async () => repoLabels.map(name => ({ name })),
		rest: {
			issues: {
				listLabelsForRepo: () => {},
				addLabels: async ({ labels }) => { added.push(...labels); },
			},
		},
	};
}

const core = { info() { } };

function run(github, pr) {
	return applyKindLabel({ github, core, context: { repo: { owner: 'o', repo: 'r' }, payload: { pull_request: pr } } });
}

test('adds the kind label for the ticked type', async () => {
	const github = fakeGitHub(['kind/bug']);
	await run(github, { number: 1, body: '## PR Type:\n- [x] 🐞 Bugfix', labels: [] });
	assert.deepEqual(github.added, ['kind/bug']);
});

test('does not add a label the PR already has', async () => {
	const github = fakeGitHub(['kind/bug']);
	await run(github, { number: 1, body: '## PR Type:\n- [x] 🐞 Bugfix', labels: [{ name: 'kind/bug' }] });
	assert.deepEqual(github.added, []);
});

test('skips labels missing from the repository', async () => {
	const github = fakeGitHub(['kind/bug']);
	await run(github, { number: 1, body: '## PR Type:\n- [x] 🔄 Refactoring', labels: [] });
	assert.deepEqual(github.added, []);
});

test('adds the docs label next to the primary type', async () => {
	const github = fakeGitHub(['kind/enhancement', 'kind/documentation']);
	await run(github, { number: 1, body: '## PR Type:\n- [x] ✨ Feature\n- [x] 📚 Documentation content changes', labels: [] });
	assert.deepEqual(github.added, ['kind/enhancement', 'kind/documentation']);
});

test('does nothing when several primary types are ticked', async () => {
	const github = fakeGitHub(['kind/bug', 'kind/enhancement']);
	await run(github, { number: 1, body: '## PR Type:\n- [x] 🐞 Bugfix\n- [x] ✨ Feature', labels: [] });
	assert.deepEqual(github.added, []);
});

test('does nothing without a pull request payload', async () => {
	const github = fakeGitHub(['kind/bug']);
	assert.deepEqual(await run(github, undefined), []);
});
