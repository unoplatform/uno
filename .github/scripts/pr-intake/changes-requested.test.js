'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const config = require('./config');
const changesRequested = require('./checks/changes-requested');

const review = (login, state, at, type = 'User') => ({ user: { login, type }, state, submitted_at: at });

function ctx({ reviews = [], timeline = [], event = { name: 'pull_request_target', action: 'synchronize' }, now = '2026-12-02T12:00:00Z' } = {}) {
	return {
		pr: { number: 7, author: 'alice' },
		event,
		now,
		config,
		repo: { owner: 'unoplatform', repo: 'uno' },
		github: {
			paginate: async (fn, params) => fn(params),
			rest: {
				pulls: { listReviews: () => reviews },
				issues: { listEventsForTimeline: () => timeline },
			},
		},
	};
}

test('changes-requested: registered, not waivable, drafts', () => {
	assert.ok(require('./checks').CHECKS.some(c => c.id === 'changes-requested'));
	assert.equal(changesRequested.waivable, false);
	assert.notEqual(changesRequested.draftOnFail, false);
});

test('changes-requested: passes without blocking reviews', async () => {
	assert.equal((await changesRequested.evaluate(ctx())).status, 'pass');
	const approvedLater = ctx({ reviews: [review('bob', 'CHANGES_REQUESTED', '2026-12-01T00:00:00Z'), review('bob', 'APPROVED', '2026-12-01T01:00:00Z')] });
	assert.equal((await changesRequested.evaluate(approvedLater)).status, 'pass');
	const dismissed = ctx({ reviews: [review('bob', 'CHANGES_REQUESTED', '2026-12-01T00:00:00Z'), review('bob', 'DISMISSED', '2026-12-01T00:00:00Z')] });
	assert.equal((await changesRequested.evaluate(dismissed)).status, 'pass');
});

test('changes-requested: a later comment does not clear it', async () => {
	const result = await changesRequested.evaluate(ctx({ reviews: [review('bob', 'CHANGES_REQUESTED', '2026-12-01T00:00:00Z'), review('bob', 'COMMENTED', '2026-12-01T01:00:00Z')] }));
	assert.equal(result.status, 'fail');
	assert.match(result.summary, /`bob`/);
});

test('changes-requested: marking the PR ready afterwards clears it', async () => {
	const reviews = [review('bob', 'CHANGES_REQUESTED', '2026-12-01T00:00:00Z')];
	const readyAfter = ctx({ reviews, timeline: [{ event: 'ready_for_review', created_at: '2026-12-01T02:00:00Z' }] });
	assert.equal((await changesRequested.evaluate(readyAfter)).status, 'pass');

	const readyBefore = ctx({ reviews, timeline: [{ event: 'ready_for_review', created_at: '2026-11-30T00:00:00Z' }] });
	assert.equal((await changesRequested.evaluate(readyBefore)).status, 'fail');
});

test('changes-requested: the ready_for_review event itself clears it, even before the timeline has it', async () => {
	const result = await changesRequested.evaluate(ctx({
		reviews: [review('bob', 'CHANGES_REQUESTED', '2026-12-01T00:00:00Z')],
		event: { name: 'pull_request_target', action: 'ready_for_review' },
	}));
	assert.equal(result.status, 'pass');
});

test('changes-requested: a new request after marking ready fails again', async () => {
	const result = await changesRequested.evaluate(ctx({
		reviews: [review('bob', 'CHANGES_REQUESTED', '2026-12-01T00:00:00Z'), review('carol', 'CHANGES_REQUESTED', '2026-12-01T05:00:00Z')],
		timeline: [{ event: 'ready_for_review', created_at: '2026-12-01T02:00:00Z' }],
	}));
	assert.equal(result.status, 'fail');
	assert.match(result.summary, /`carol`/);
	assert.doesNotMatch(result.summary, /`bob`/);
});

test('changes-requested: bot reviews are ignored', async () => {
	const result = await changesRequested.evaluate(ctx({ reviews: [review('lint[bot]', 'CHANGES_REQUESTED', '2026-12-01T00:00:00Z', 'Bot')] }));
	assert.equal(result.status, 'pass');
});
