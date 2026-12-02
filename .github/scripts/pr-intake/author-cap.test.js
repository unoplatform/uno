'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const config = require('./config');
const authorCap = require('./checks/author-cap');

/** `ready` lists the author's other PRs as returned by the search: numbers, or `{ number, isDraft, baseRefName }`. */
function ctx({ number = 50, draft = false, baseRef = 'master', stackParent = null, ready = [], cap = 3 } = {}) {
	const searches = [];
	return {
		searches,
		pr: { number, draft, baseRef, author: 'alice' },
		stackParent,
		config: { ...config, readyPrCap: cap },
		repo: { owner: 'unoplatform', repo: 'uno' },
		github: {
			graphql: async (query, vars) => {
				searches.push(vars.q);
				const nodes = ready.map(r => typeof r === 'number' ? { number: r, isDraft: false, baseRefName: 'master' } : { isDraft: false, baseRefName: 'master', ...r });
				return { search: { issueCount: nodes.length, nodes: nodes.map(n => ({ url: `https://github.com/unoplatform/uno/pull/${n.number}`, ...n })) } };
			},
		},
	};
}

test('author-cap: is registered and defaults to 10', () => {
	assert.equal(config.readyPrCap, 10);
	assert.ok(require('./checks').CHECKS.some(c => c.id === 'author-cap'));
	assert.equal(authorCap.waivable, false);
});

test('author-cap: passes at or under the cap', async () => {
	const c = ctx({ ready: [10, 20] });
	const result = await authorCap.evaluate(c);
	assert.equal(result.status, 'pass');
	assert.match(result.summary, /3 of 3/);
	assert.deepEqual(c.searches, ['repo:unoplatform/uno is:pr is:open draft:false author:alice']);
});

test('author-cap: fails past the cap and lists the ready PRs', async () => {
	const result = await authorCap.evaluate(ctx({ ready: [10, 20, 30] }));
	assert.equal(result.status, 'fail');
	assert.match(result.summary, /4 ready PRs, the cap is 3/);
	for (const n of [10, 20, 30, 50]) {
		assert.match(result.summary, new RegExp(`#${n}\\b`));
	}
});

test('author-cap: the oldest PRs keep their place, newer ones fail', async () => {
	const result = await authorCap.evaluate(ctx({ number: 5, ready: [10, 20, 30] }));
	assert.equal(result.status, 'pass');
	assert.match(result.summary, /over the cap/);
});

test('author-cap: the PR itself counts even before search catches up', async () => {
	const result = await authorCap.evaluate(ctx({ ready: [10, 20, 30, 50] }));
	assert.equal(result.status, 'fail');
	assert.match(result.summary, /4 ready PRs/);
});

test('author-cap: drafts and stacked PRs do not count', async () => {
	const result = await authorCap.evaluate(ctx({ ready: [10, 20, { number: 30, isDraft: true }, { number: 40, baseRefName: 'dev/alice/part-1' }] }));
	assert.equal(result.status, 'pass');
});

test('author-cap: drafts and stacked PRs are not capped themselves', async () => {
	const draft = ctx({ draft: true, ready: [10, 20, 30, 40] });
	assert.equal((await authorCap.evaluate(draft)).status, 'skip');
	assert.equal(draft.searches.length, 0);

	const stacked = await authorCap.evaluate(ctx({ baseRef: 'dev/alice/part-1', stackParent: { number: 40 }, ready: [10, 20, 30, 40] }));
	assert.equal(stacked.status, 'skip');
	assert.match(stacked.summary, /#40/);
});
