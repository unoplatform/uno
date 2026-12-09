'use strict';

const { parsePrType, labelsForPrType } = require('./pr-type');

/**
 * Adds the labels matching the ticked PR types. Labels are only added,
 * never removed, so manual labels and the path-based labeler are left alone.
 * Entry point for actions/github-script.
 */
async function applyKindLabel({ github, context, core }) {
	const pr = context.payload.pull_request;
	if (!pr) {
		core.info('No pull_request payload, skipping.');
		return [];
	}

	const prType = parsePrType(pr.body);
	if (prType.types.length === 0) {
		core.info(`PR #${pr.number} has no PR type ticked, not labeling.`);
		return [];
	}

	const { owner, repo } = context.repo;
	const existing = await github.paginate(github.rest.issues.listLabelsForRepo, { owner, repo, per_page: 100 });
	const wanted = labelsForPrType(prType, existing.map(l => l.name));
	const current = (pr.labels ?? []).map(l => l.name);
	const toAdd = wanted.filter(l => !current.includes(l));

	if (toAdd.length === 0) {
		core.info(`PR #${pr.number}: no label to add for ${prType.types.join(', ')}.`);
		return [];
	}

	await github.rest.issues.addLabels({ owner, repo, issue_number: pr.number, labels: toAdd });
	core.info(`PR #${pr.number}: added ${toAdd.join(', ')}.`);
	return toAdd;
}

module.exports = { applyKindLabel };
