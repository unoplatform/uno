'use strict';

// Marks and closes pull requests that have had no *human* activity for a while.
// actions/stale cannot be used here: it keys off `updated_at`, which CI and bot
// comments (Mergify, snapshot diffs, WASM staging links, CLA) bump on most PRs.

const DAY_MS = 24 * 60 * 60 * 1000;

const DEFAULT_OPTIONS = Object.freeze({
	daysBeforeStale: 60,
	daysBeforeClose: 10,
	staleLabel: 'stale',
	exemptLabels: ['no-stale'],
	exemptDrafts: false,
	maxOperations: 100,
	dryRun: false,
	// Machine accounts that are plain users, so `type` does not give them away.
	botLogins: [
		'nventive-devops',
		'unodevops',
		'CLAassistant',
		'mergify',
		'github-actions',
		'Copilot',
		'copilot-pull-request-reviewer',
		'copilot-swe-agent',
		'github-code-quality',
	],
});

// Timeline events that say "someone is still working on or looking after this PR".
const ACTIVITY_EVENTS = new Set([
	'commented',
	'line-commented',
	'reviewed',
	'committed',
	'head_ref_force_pushed',
	'head_ref_restored',
	'ready_for_review',
	'convert_to_draft',
	'reopened',
	'review_requested',
	'assigned',
	'labeled',
	'unlabeled',
]);

function staleMessage(o) {
	return [
		`This PR has had no activity for ${o.daysBeforeStale} days, so it is now marked as stale. It will be closed in ${o.daysBeforeClose} days unless something happens.`,
		'',
		'Still on it? Rebase onto the latest `master` and push, or leave a comment, and the label goes away on the next run.',
		'',
		`Comments from CI and bots do not count as activity. Maintainers can add the \`${o.exemptLabels[0]}\` label to keep a PR open.`,
	].join('\n');
}

function closeMessage(o) {
	return [
		`This PR was closed because it stayed stale for ${o.daysBeforeClose} days with no activity.`,
		'',
		'Want to pick it up again? Rebase onto the latest `master`, then reopen it or open a new PR. Thanks for the contribution!',
	].join('\n');
}

function isBotActor(actor, botLogins) {
	if (!actor || !actor.login) {
		return false;
	}

	if (actor.type === 'Bot' || /\[bot\]$/i.test(actor.login)) {
		return true;
	}

	const login = actor.login.toLowerCase();
	return botLogins.some(b => b.toLowerCase() === login);
}

function isBotCommit(event, botLogins) {
	const author = event.author || {};
	const name = author.name || '';
	const email = author.email || '';
	return /\[bot\]/i.test(name) || /\[bot\]/i.test(email) || botLogins.some(b => b.toLowerCase() === name.toLowerCase());
}

// Returns { at, by } for each human activity in a REST timeline, ignoring bots and the stale label itself.
function humanActivities(timeline, options) {
	const o = { ...DEFAULT_OPTIONS, ...options };
	const staleLabel = o.staleLabel.toLowerCase();
	const result = [];

	for (const e of timeline) {
		if (!ACTIVITY_EVENTS.has(e.event)) {
			continue;
		}

		if ((e.event === 'labeled' || e.event === 'unlabeled') && e.label && e.label.name.toLowerCase() === staleLabel) {
			continue;
		}

		if (e.event === 'committed') {
			const at = (e.committer && e.committer.date) || (e.author && e.author.date);
			if (at && !isBotCommit(e, o.botLogins)) {
				result.push({ at: new Date(at), by: (e.author && e.author.name) || '?' });
			}
			continue;
		}

		if (e.event === 'line-commented') {
			for (const c of e.comments || []) {
				if (!isBotActor(c.user, o.botLogins)) {
					result.push({ at: new Date(c.created_at), by: c.user.login });
				}
			}
			continue;
		}

		const actor = e.actor || e.user;
		const at = e.submitted_at || e.created_at;
		if (at && actor && !isBotActor(actor, o.botLogins)) {
			result.push({ at: new Date(at), by: actor.login });
		}
	}

	return result;
}

function lastHumanActivity(pr, timeline, options) {
	let last = new Date(pr.created_at);
	for (const a of humanActivities(timeline, options)) {
		if (a.at > last) {
			last = a.at;
		}
	}
	return last;
}

function staleLabeledAt(timeline, staleLabel) {
	let at = null;
	for (const e of timeline) {
		if (e.event === 'labeled' && e.label && e.label.name.toLowerCase() === staleLabel.toLowerCase()) {
			const d = new Date(e.created_at);
			if (!at || d > at) {
				at = d;
			}
		}
	}
	return at;
}

function hasLabel(pr, name) {
	return (pr.labels || []).some(l => (typeof l === 'string' ? l : l.name).toLowerCase() === name.toLowerCase());
}

// Decides what to do with one open PR: 'none' | 'mark' | 'unmark' | 'close'.
function decide(pr, timeline, now, options) {
	const o = { ...DEFAULT_OPTIONS, ...options };
	const isStale = hasLabel(pr, o.staleLabel);
	const exempt = o.exemptLabels.some(l => hasLabel(pr, l)) || (o.exemptDrafts && pr.draft);

	if (exempt) {
		return { action: isStale ? 'unmark' : 'none', reason: 'exempt' };
	}

	const last = lastHumanActivity(pr, timeline, o);

	if (isStale) {
		const labeledAt = staleLabeledAt(timeline, o.staleLabel) || new Date(pr.updated_at);
		if (last > labeledAt) {
			return { action: 'unmark', reason: `human activity on ${last.toISOString()}` };
		}

		const staleDays = (now - labeledAt) / DAY_MS;
		return staleDays >= o.daysBeforeClose
			? { action: 'close', reason: `stale since ${labeledAt.toISOString()}` }
			: { action: 'none', reason: `stale for ${Math.floor(staleDays)} days` };
	}

	const idleDays = (now - last) / DAY_MS;
	return idleDays >= o.daysBeforeStale
		? { action: 'mark', reason: `no human activity since ${last.toISOString()}` }
		: { action: 'none', reason: `idle for ${Math.floor(idleDays)} days` };
}

// Whether a PR is worth a timeline fetch at all: it must be old enough to go stale, or already stale.
function isCandidate(pr, now, options) {
	const o = { ...DEFAULT_OPTIONS, ...options };
	return hasLabel(pr, o.staleLabel) || (now - new Date(pr.created_at)) / DAY_MS >= o.daysBeforeStale;
}

async function run({ github, context, core, options = {}, now = new Date() }) {
	const o = { ...DEFAULT_OPTIONS, ...options };
	const { owner, repo } = context.repo;
	const summary = { mark: [], unmark: [], close: [], skipped: [] };
	let operations = 0;

	const prs = await github.paginate(github.rest.pulls.list, {
		owner,
		repo,
		state: 'open',
		sort: 'created',
		direction: 'asc',
		per_page: 100,
	});

	const candidates = prs.filter(pr => isCandidate(pr, now, o));
	core.info(`${prs.length} open PRs, ${candidates.length} old enough to check.`);

	for (const pr of candidates) {
		const timeline = await github.paginate(github.rest.issues.listEventsForTimeline, {
			owner,
			repo,
			issue_number: pr.number,
			per_page: 100,
		});

		const { action, reason } = decide(pr, timeline, now, o);
		if (action === 'none') {
			continue;
		}

		if (operations >= o.maxOperations) {
			summary.skipped.push(pr.number);
			continue;
		}

		core.info(`#${pr.number}: ${action} (${reason})${o.dryRun ? ' [dry run]' : ''}`);
		summary[action].push(pr.number);
		operations++;

		if (o.dryRun) {
			continue;
		}

		const issue = { owner, repo, issue_number: pr.number };
		if (action === 'mark') {
			await github.rest.issues.addLabels({ ...issue, labels: [o.staleLabel] });
			await github.rest.issues.createComment({ ...issue, body: staleMessage(o) });
		} else if (action === 'unmark') {
			await github.rest.issues.removeLabel({ ...issue, name: o.staleLabel });
		} else if (action === 'close') {
			await github.rest.issues.createComment({ ...issue, body: closeMessage(o) });
			await github.rest.pulls.update({ owner, repo, pull_number: pr.number, state: 'closed' });
		}
	}

	if (summary.skipped.length > 0) {
		core.warning(`Hit maxOperations (${o.maxOperations}); ${summary.skipped.length} PRs left for the next run: ${summary.skipped.join(', ')}`);
	}

	core.info(`Marked ${summary.mark.length}, unmarked ${summary.unmark.length}, closed ${summary.close.length}.`);
	return summary;
}

module.exports = {
	DEFAULT_OPTIONS,
	isBotActor,
	humanActivities,
	lastHumanActivity,
	staleLabeledAt,
	decide,
	isCandidate,
	staleMessage,
	closeMessage,
	run,
};
