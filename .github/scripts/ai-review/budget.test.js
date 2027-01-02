'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const budget = require('./budget');

const now = new Date('2026-12-02T23:59:00Z');
const opts = { name: 'ai-review-spend-2026-12-02', repoId: 1, defaultBranch: 'master' };

function artifact(overrides = {}, run = {}) {
	return {
		name: opts.name,
		workflow_run: { repository_id: 1, head_repository_id: 1, head_branch: 'master', ...run },
		...overrides,
	};
}

test('names are per UTC day', () => {
	assert.equal(budget.totalName(now), 'ai-review-spend-2026-12-02');
	assert.equal(budget.authorName(now, 42), 'ai-review-author-2026-12-02-42');
	assert.equal(budget.utcDay(new Date('2026-12-03T00:00:01+01:00')), '2026-12-02');
});

test('only default-branch artifacts of this repo count', () => {
	const artifacts = [
		artifact(),
		artifact(),
		artifact({}, { head_repository_id: 999 }), // fork PR run
		artifact({}, { head_branch: 'feature' }), // same-repo PR run
		artifact({}, { head_branch: 'master', head_repository_id: 999 }), // fork with a branch named master
		artifact({ name: 'ai-review-spend-2026-12-01' }),
	];
	assert.equal(budget.countTrusted(artifacts, opts), 2);
});

test('countSpend pages until a short page', async () => {
	const pages = [Array.from({ length: 100 }, () => artifact()), [artifact(), artifact({}, { head_repository_id: 5 })]];
	const seen = [];
	const count = await budget.countSpend(async p => {
		seen.push(p);
		return { artifacts: pages[p - 1] };
	}, opts);
	assert.equal(count, 101);
	assert.deepEqual(seen, [1, 2]);
});

test('countSpend fails closed when flooded', async () => {
	const full = Array.from({ length: 100 }, () => artifact({}, { head_repository_id: 7 }));
	assert.equal(await budget.countSpend(async () => ({ artifacts: full }), opts), null);
	assert.equal(budget.hasBudget(null, 40), false);
});

test('countSpend handles empty responses', async () => {
	assert.equal(await budget.countSpend(async () => ({}), opts), 0);
});

test('hasBudget: zero disables, cap is exclusive', () => {
	assert.equal(budget.hasBudget(0, 0), false);
	assert.equal(budget.hasBudget(4, 5), true);
	assert.equal(budget.hasBudget(5, 5), false);
});

test('rankOf counts entries recorded before our own', () => {
	const entry = (id, runId) => artifact({ id }, { id: runId });
	const trusted = [entry(30, 3), entry(10, 1), entry(20, 2)];
	assert.equal(budget.rankOf(trusted, 1), 0);
	assert.equal(budget.rankOf(trusted, 3), 2);
	assert.equal(budget.rankOf(trusted, 9), 3); // not listed yet: everything counts as earlier
	assert.equal(budget.rankOf(null, 1), null);
});

test('listSpend returns only trusted artifacts', async () => {
	const list = await budget.listSpend(async () => ({ artifacts: [artifact({ id: 1 }), artifact({ id: 2 }, { head_repository_id: 9 })] }), opts);
	assert.deepEqual(list.map(a => a.id), [1]);
});
