'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const stale = require('./stale-prs.js');

const NOW = new Date('2026-12-02T00:00:00Z');
const daysAgo = d => new Date(NOW.getTime() - d * 24 * 60 * 60 * 1000).toISOString();

const human = login => ({ login, type: 'User' });
const appBot = login => ({ login, type: 'Bot' });

const pr = (overrides = {}) => ({
	number: 1,
	created_at: daysAgo(100),
	updated_at: daysAgo(1),
	draft: false,
	labels: [],
	...overrides,
});

const comment = (actor, days) => ({ event: 'commented', actor, user: actor, created_at: daysAgo(days) });
const labeled = (name, actor, days) => ({ event: 'labeled', label: { name }, actor, created_at: daysAgo(days) });

test('isBotActor recognizes app bots, [bot] logins and machine users', () => {
	const bots = stale.DEFAULT_OPTIONS.botLogins;
	assert.equal(stale.isBotActor(appBot('mergify[bot]'), bots), true);
	assert.equal(stale.isBotActor(human('github-actions[bot]'), bots), true);
	assert.equal(stale.isBotActor(human('nventive-devops'), bots), true);
	assert.equal(stale.isBotActor(human('UnoDevOps'), bots), true);
	assert.equal(stale.isBotActor(human('MartinZikmund'), bots), false);
	assert.equal(stale.isBotActor(null, bots), false);
});

test('bot comments do not keep a PR fresh', () => {
	const timeline = [
		comment(human('contributor'), 90),
		comment(appBot('mergify[bot]'), 20),
		comment(human('nventive-devops'), 5),
		comment(human('unodevops'), 2),
	];

	const result = stale.decide(pr(), timeline, NOW);

	assert.equal(result.action, 'mark');
});

test('a human comment keeps a PR fresh', () => {
	const timeline = [comment(human('contributor'), 30)];

	assert.equal(stale.decide(pr(), timeline, NOW).action, 'none');
});

test('a PR with no timeline falls back to its creation date', () => {
	assert.equal(stale.decide(pr({ created_at: daysAgo(59) }), [], NOW).action, 'none');
	assert.equal(stale.decide(pr({ created_at: daysAgo(61) }), [], NOW).action, 'mark');
});

test('human commits and force pushes count, bot ones do not', () => {
	const botCommit = {
		event: 'committed',
		author: { name: 'github-actions[bot]', email: '41898282+github-actions[bot]@users.noreply.github.com', date: daysAgo(3) },
		committer: { date: daysAgo(3) },
	};
	const botPush = { event: 'head_ref_force_pushed', actor: appBot('mergify[bot]'), created_at: daysAgo(3) };
	assert.equal(stale.decide(pr(), [botCommit, botPush], NOW).action, 'mark');

	const humanCommit = {
		event: 'committed',
		author: { name: 'Jane', email: 'jane@example.com', date: daysAgo(80) },
		committer: { date: daysAgo(10) },
	};
	assert.equal(stale.decide(pr(), [humanCommit], NOW).action, 'none');

	const humanPush = { event: 'head_ref_force_pushed', actor: human('jane'), created_at: daysAgo(10) };
	assert.equal(stale.decide(pr(), [humanPush], NOW).action, 'none');
});

test('reviews and review threads by humans count', () => {
	const review = { event: 'reviewed', user: human('reviewer'), submitted_at: daysAgo(5) };
	assert.equal(stale.decide(pr(), [review], NOW).action, 'none');

	const copilotReview = { event: 'reviewed', user: appBot('Copilot'), submitted_at: daysAgo(5) };
	assert.equal(stale.decide(pr(), [copilotReview], NOW).action, 'mark');

	const thread = { event: 'line-commented', comments: [{ user: human('reviewer'), created_at: daysAgo(5) }] };
	assert.equal(stale.decide(pr(), [thread], NOW).action, 'none');
});

test('mentions, subscriptions and cross-references are not activity', () => {
	const timeline = [
		{ event: 'mentioned', actor: human('someone'), created_at: daysAgo(1) },
		{ event: 'subscribed', actor: human('someone'), created_at: daysAgo(1) },
		{ event: 'cross-referenced', actor: human('someone'), created_at: daysAgo(1) },
	];

	assert.equal(stale.decide(pr(), timeline, NOW).action, 'mark');
});

test('human label changes count, but not the stale label itself', () => {
	assert.equal(stale.decide(pr(), [labeled('7.1', human('maintainer'), 5)], NOW).action, 'none');
	assert.equal(stale.decide(pr(), [labeled('stale', human('maintainer'), 5)], NOW).action, 'mark');
});

test('a stale PR closes after the close window with only bot activity', () => {
	const timeline = [
		labeled('stale', appBot('github-actions[bot]'), 11),
		comment(appBot('github-actions[bot]'), 11),
		comment(human('nventive-devops'), 3),
	];

	const result = stale.decide(pr({ labels: [{ name: 'Stale' }] }), timeline, NOW);

	assert.equal(result.action, 'close');
});

test('a stale PR waits inside the close window', () => {
	const timeline = [labeled('stale', appBot('github-actions[bot]'), 4)];

	assert.equal(stale.decide(pr({ labels: [{ name: 'stale' }] }), timeline, NOW).action, 'none');
});

test('a stale PR is unmarked after human activity', () => {
	const timeline = [labeled('stale', appBot('github-actions[bot]'), 12), comment(human('contributor'), 2)];

	assert.equal(stale.decide(pr({ labels: [{ name: 'stale' }] }), timeline, NOW).action, 'unmark');
});

test('the latest stale label event wins', () => {
	const timeline = [
		labeled('stale', appBot('github-actions[bot]'), 200),
		comment(human('contributor'), 150),
		labeled('stale', appBot('github-actions[bot]'), 5),
	];

	assert.equal(stale.decide(pr({ labels: [{ name: 'stale' }] }), timeline, NOW).action, 'none');
});

test('exempt labels skip a PR and clear an existing stale label', () => {
	assert.equal(stale.decide(pr({ labels: [{ name: 'no-stale' }] }), [], NOW).action, 'none');
	assert.equal(stale.decide(pr({ labels: [{ name: 'no-stale' }, { name: 'stale' }] }), [], NOW).action, 'unmark');
});

test('drafts go stale unless exemptDrafts is set', () => {
	assert.equal(stale.decide(pr({ draft: true }), [], NOW).action, 'mark');
	assert.equal(stale.decide(pr({ draft: true }), [], NOW, { exemptDrafts: true }).action, 'none');
});

test('isCandidate skips young PRs without the stale label', () => {
	assert.equal(stale.isCandidate(pr({ created_at: daysAgo(10) }), NOW), false);
	assert.equal(stale.isCandidate(pr({ created_at: daysAgo(10), labels: [{ name: 'stale' }] }), NOW), true);
	assert.equal(stale.isCandidate(pr({ created_at: daysAgo(70) }), NOW), true);
});

test('the stale message nudges a rebase and names the exempt label', () => {
	const message = stale.staleMessage(stale.DEFAULT_OPTIONS);

	assert.match(message, /Rebase onto the latest `master`/);
	assert.match(message, /`no-stale`/);
});

function fakeGitHub(prs, timelines) {
	const calls = [];
	const record = name => async params => {
		calls.push({ name, params });
		return {};
	};
	const github = {
		rest: {
			pulls: { list: 'pulls.list', update: record('pulls.update') },
			issues: {
				listEventsForTimeline: 'timeline',
				addLabels: record('addLabels'),
				removeLabel: record('removeLabel'),
				createComment: record('createComment'),
			},
		},
		paginate: async (endpoint, params) => (endpoint === 'pulls.list' ? prs : timelines[params.issue_number] || []),
	};
	return { github, calls };
}

const context = { repo: { owner: 'o', repo: 'r' } };
const core = { info() {}, warning() {} };

test('run marks, unmarks and closes through the API', async () => {
	const prs = [
		pr({ number: 1 }),
		pr({ number: 2, labels: [{ name: 'stale' }] }),
		pr({ number: 3, labels: [{ name: 'stale' }] }),
		pr({ number: 4, created_at: daysAgo(5) }),
	];
	const timelines = {
		2: [labeled('stale', appBot('github-actions[bot]'), 15)],
		3: [labeled('stale', appBot('github-actions[bot]'), 15), comment(human('contributor'), 1)],
	};
	const { github, calls } = fakeGitHub(prs, timelines);

	const summary = await stale.run({ github, context, core, now: NOW });

	assert.deepEqual(summary.mark, [1]);
	assert.deepEqual(summary.close, [2]);
	assert.deepEqual(summary.unmark, [3]);
	assert.deepEqual(
		calls.map(c => `${c.name}#${c.params.issue_number ?? c.params.pull_number}`),
		['addLabels#1', 'createComment#1', 'createComment#2', 'pulls.update#2', 'removeLabel#3'],
	);
});

test('run respects dryRun and maxOperations', async () => {
	const prs = [pr({ number: 1 }), pr({ number: 2 }), pr({ number: 3 })];

	const dry = fakeGitHub(prs, {});
	const drySummary = await stale.run({ github: dry.github, context, core, now: NOW, options: { dryRun: true } });
	assert.deepEqual(drySummary.mark, [1, 2, 3]);
	assert.equal(dry.calls.length, 0);

	const capped = fakeGitHub(prs, {});
	const cappedSummary = await stale.run({ github: capped.github, context, core, now: NOW, options: { maxOperations: 2 } });
	assert.deepEqual(cappedSummary.mark, [1, 2]);
	assert.deepEqual(cappedSummary.skipped, [3]);
});
