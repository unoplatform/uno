'use strict';

const { pass, fail } = require('./helpers');

const VERDICTS = new Set(['APPROVED', 'CHANGES_REQUESTED', 'DISMISSED']);

/** Reviewers whose latest verdict (comments don't count) is "changes requested". */
function blockingReviews(reviews) {
	const latest = new Map();
	for (const review of reviews) {
		if (review.user?.type === 'Bot' || !VERDICTS.has(review.state)) {
			continue;
		}
		const seen = latest.get(review.user.login);
		if (!seen || new Date(review.submitted_at) >= new Date(seen.submitted_at)) {
			latest.set(review.user.login, review);
		}
	}
	return [...latest.values()].filter(r => r.state === 'CHANGES_REQUESTED');
}

async function lastReadyForReview(ctx) {
	if (ctx.event?.action === 'ready_for_review') {
		return new Date(ctx.now);
	}
	const { owner, repo } = ctx.repo;
	const timeline = await ctx.github.paginate(ctx.github.rest.issues.listEventsForTimeline, { owner, repo, issue_number: ctx.pr.number, per_page: 100 });
	const times = timeline.filter(e => e.event === 'ready_for_review').map(e => new Date(e.created_at).getTime());
	return times.length > 0 ? new Date(Math.max(...times)) : null;
}

module.exports = {
	id: 'changes-requested',
	title: 'Changes requested',
	help: 'A reviewer requested changes, so the PR is back with you and out of the review queue. Push the changes (or reply to the review), then click **Ready for review**: that clears this check. A maintainer can also dismiss the review.',
	waivable: false,
	async evaluate(ctx) {
		const { owner, repo } = ctx.repo;
		const reviews = await ctx.github.paginate(ctx.github.rest.pulls.listReviews, { owner, repo, pull_number: ctx.pr.number, per_page: 100 });
		const blocking = blockingReviews(reviews);
		if (blocking.length === 0) {
			return pass('No open change requests');
		}
		// Marking the PR ready again hands it back to the reviewers.
		const readyAt = await lastReadyForReview(ctx);
		const open = blocking.filter(r => !readyAt || new Date(r.submitted_at) > readyAt);
		if (open.length === 0) {
			return pass('Marked ready again after the requested changes');
		}
		return fail(`Changes requested by ${open.map(r => `\`${r.user.login}\``).join(', ')}`);
	},
	blockingReviews,
};
