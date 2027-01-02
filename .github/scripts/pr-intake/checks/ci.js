'use strict';

const { pass, fail, pending } = require('./helpers');

const SUCCESS = new Set(['success', 'neutral', 'skipped']);
const FAILURE = new Set(['failure', 'timed_out', 'startup_failure', 'action_required']);

/**
 * Folds the configured CI check runs into one state. Only a completed run with a
 * failing conclusion is a failure; anything queued, running, cancelled or missing is not a success.
 * @param {{ name: string, status: string, conclusion: string | null, url?: string }[]} checkRuns latest run per name
 */
function summarizeCi(checkRuns, names) {
	const relevant = checkRuns.filter(r => names.includes(r.name));
	const failed = relevant.filter(r => r.status === 'completed' && FAILURE.has(r.conclusion));
	const missing = names.filter(n => !relevant.some(r => r.name === n));
	if (failed.length > 0) {
		return { state: 'failure', failed, missing };
	}
	if (missing.length > 0) {
		return { state: 'missing', failed, missing };
	}
	const done = relevant.every(r => r.status === 'completed' && SUCCESS.has(r.conclusion));
	return { state: done ? 'success' : 'pending', failed, missing };
}

module.exports = {
	id: 'ci',
	title: 'CI green',
	help: 'Look at the failing CI run, fix the failure or re-run it if it is a known flaky test.',
	waivable: false,
	// CI is flaky enough that drafting on red would flap; it still fails the status.
	draftOnFail: false,
	evaluate(ctx) {
		const { state, failed, missing } = ctx.ci;
		switch (state) {
			case 'success':
				return pass('All CI runs passed');
			case 'failure':
				return fail(`Failed: ${failed.map(r => r.url ? `[${r.name}](${r.url})` : r.name).join(', ')}`);
			case 'missing':
				return pending(`Not started yet: ${missing.join(', ')} (outside contributors need a maintainer to start it)`);
			default:
				return pending('CI is running');
		}
	},
	summarizeCi,
};
