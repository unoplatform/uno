'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const gates = require('./gates');

const config = { maxChangedLines: 100, maxChangedFiles: 10, dailyBudget: 5 };

function pr(overrides = {}) {
	return { state: 'open', draft: false, labels: [], additions: 10, deletions: 5, changed_files: 2, ...overrides };
}

test('decide reviews an ordinary open PR', () => {
	assert.deepEqual(gates.decide(pr(), config), { review: true });
});

test('decide skips drafts, closed PRs and muted PRs without a comment', () => {
	for (const p of [pr({ draft: true }), pr({ state: 'closed' }), pr({ labels: [{ name: 'pr-reviewer-muted' }] })]) {
		const d = gates.decide(p, config);
		assert.equal(d.review, false);
		assert.ok(!d.sizeComment);
	}
});

test('decide skips bot PRs without a comment', () => {
	const d = gates.decide(pr({ user: { login: 'mergify[bot]', type: 'Bot' } }), config);
	assert.equal(d.review, false);
	assert.ok(!d.sizeComment);
	assert.equal(gates.decide(pr({ user: { login: 'someone', type: 'User' } }), config).review, true);
});

test('decide skips oversized PRs and asks for the size comment', () => {
	assert.equal(gates.decide(pr({ additions: 60, deletions: 40 }), config).review, true);
	const lines = gates.decide(pr({ additions: 60, deletions: 41 }), config);
	assert.equal(lines.review, false);
	assert.equal(lines.sizeComment, true);
	assert.equal(gates.decide(pr({ changed_files: 11 }), config).sizeComment, true);
});

test('decide lets maintainers past the size limit, not the other gates', () => {
	const big = { additions: 5000, changed_files: 500 };
	assert.equal(gates.decide(pr(big), config, { maintainer: true }).review, true);
	assert.equal(gates.decide(pr({ ...big, draft: true }), config, { maintainer: true }).review, false);
	assert.equal(gates.decide(pr({ labels: ['pr-reviewer-muted'] }), config, { maintainer: true }).review, false);
});

test('maintainer checks', () => {
	assert.ok(gates.isMaintainerAssociation({ author_association: 'MEMBER' }));
	assert.ok(!gates.isMaintainerAssociation({ author_association: 'CONTRIBUTOR' }));
	assert.ok(gates.isMaintainerPermission('maintain'));
	assert.ok(!gates.isMaintainerPermission('triage'));
});

test('readConfig uses defaults for missing or invalid values', () => {
	assert.deepEqual(gates.readConfig({}), {
		maxChangedLines: gates.DEFAULTS.maxChangedLines,
		maxChangedFiles: gates.DEFAULTS.maxChangedFiles,
		dailyBudget: gates.DEFAULTS.dailyBudget,
		dailyPerAuthor: gates.DEFAULTS.dailyPerAuthor,
	});
	const c = gates.readConfig({ AI_REVIEW_MAX_CHANGED_LINES: '500', AI_REVIEW_DAILY_BUDGET: '0', AI_REVIEW_MAX_CHANGED_FILES: '-3' });
	assert.equal(c.maxChangedLines, 500);
	assert.equal(c.dailyBudget, 0);
	assert.equal(c.maxChangedFiles, gates.DEFAULTS.maxChangedFiles);
	assert.equal(gates.readConfig({ AI_REVIEW_MAX_CHANGED_LINES: '1e9' }).maxChangedLines, gates.DEFAULTS.maxChangedLines);
});

test('hasReviewForSha only trusts reviews by the workflow bot', () => {
	const sha = 'c'.repeat(40);
	const marker = gates.reviewMarker(sha);
	assert.equal(gates.hasReviewForSha([{ user: { login: 'github-actions[bot]' }, body: `x\n${marker}` }], sha), true);
	assert.equal(gates.hasReviewForSha([{ user: { login: 'attacker' }, body: marker }], sha), false);
	assert.equal(gates.hasReviewForSha([{ user: { login: 'github-actions[bot]' }, body: gates.reviewMarker('d'.repeat(40)) }], sha), false);
	assert.equal(gates.hasReviewForSha([], sha), false);
});

test('size-skip comment is posted once per PR', () => {
	const body = gates.sizeSkipComment(pr({ additions: 5000, deletions: 1, changed_files: 40 }), config);
	assert.match(body, /5001 lines in 40 files/);
	assert.equal(gates.hasSizeSkipComment([{ user: { login: 'github-actions[bot]' }, body }]), true);
	assert.equal(gates.hasSizeSkipComment([{ user: { login: 'someone' }, body }]), false);
});

test('latestOwnReview picks our newest review and reads the base', () => {
	const a = 'a'.repeat(40);
	const b = 'b'.repeat(40);
	const base = 'c'.repeat(40);
	const reviews = [
		{ id: 1, user: { login: gates.BOT_LOGIN }, body: `x ${gates.reviewMarker(a)}` },
		{ id: 3, user: { login: 'mallory' }, body: gates.reviewMarker('d'.repeat(40), base) },
		{ id: 2, user: { login: gates.BOT_LOGIN }, body: `y ${gates.reviewMarker(b, base)}` },
	];
	const latest = gates.latestOwnReview(reviews);
	assert.equal(latest.id, 2);
	assert.equal(latest.sha, b);
	assert.equal(latest.base, base);
	assert.equal(gates.latestOwnReview(reviews.slice(0, 1)).base, null);
	assert.equal(gates.latestOwnReview([]), null);
	assert.ok(gates.hasReviewForSha(reviews, b) && gates.hasReviewForSha(reviews, a));
});

test('stopReason: closed, draft and muted PRs stop; a forced review only needs open', () => {
	assert.equal(gates.stopReason(pr()), null);
	assert.match(gates.stopReason(pr({ state: 'closed' })), /closed/);
	assert.match(gates.stopReason(pr({ draft: true })), /draft/);
	assert.match(gates.stopReason(pr({ labels: [{ name: gates.MUTE_LABEL }] })), /label/);
	assert.equal(gates.stopReason(pr({ draft: true, labels: [{ name: gates.MUTE_LABEL }] }), { force: true }), null);
	assert.match(gates.stopReason(pr({ state: 'closed' }), { force: true }), /closed/);
});

test('diff-skip comment shares the size-skip marker', () => {
	assert.ok(gates.diffSkipComment().startsWith(gates.SIZE_SKIP_MARKER));
});
