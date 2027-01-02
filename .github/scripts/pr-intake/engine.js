'use strict';

const { text } = require('./markdown');

/**
 * Runs every check. A check that throws is reported as pending, so a bug in one
 * check never drafts a PR.
 */
async function evaluateChecks(checks, ctx, state) {
	const results = [];
	for (const check of checks) {
		let result;
		try {
			result = await check.evaluate(ctx);
		} catch (err) {
			result = { status: 'pending', summary: `Could not be evaluated: ${text(err.message)}` };
		}
		const waiver = state.waivers[check.id];
		results.push({
			id: check.id,
			title: check.title,
			help: check.help ?? '',
			waivable: check.waivable !== false,
			draftOnFail: check.draftOnFail !== false,
			status: result.status,
			summary: result.summary ?? '',
			waiver: waiver && check.waivable !== false ? waiver : null,
		});
	}
	return results;
}

function isFailing(result) {
	return result.status === 'fail' && !result.waiver;
}

/**
 * Turns check results into the overall outcome.
 * @returns {{ state: 'success' | 'failure' | 'pending', description: string, failing: object[], pending: object[], shouldDraft: boolean }}
 */
function decide(results, { enforce, isDraft }) {
	const failing = results.filter(isFailing);
	const pending = results.filter(r => r.status === 'pending' && !r.waiver);
	const shouldDraft = Boolean(enforce) && !isDraft && failing.some(r => r.draftOnFail);

	let state;
	let description;
	if (failing.length > 0) {
		state = 'failure';
		description = `${failing.length} check(s) failing: ${failing.map(r => r.title).join(', ')}`;
	} else if (pending.length > 0) {
		state = 'pending';
		description = `Waiting for: ${pending.map(r => r.title).join(', ')}`;
	} else {
		state = 'success';
		description = 'All intake checks passed';
	}
	if (description.length > 140) {
		description = `${description.slice(0, 137)}...`;
	}
	return { state, description, failing, pending, shouldDraft };
}

module.exports = { evaluateChecks, decide, isFailing };
