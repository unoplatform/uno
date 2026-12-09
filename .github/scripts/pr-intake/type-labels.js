'use strict';

const { parsePrType, labelsForPrType } = require('./pr-type');

async function labelExists(github, owner, repo, name) {
	try {
		await github.rest.issues.getLabel({ owner, repo, name });
		return true;
	} catch (err) {
		if (err.status === 404) {
			return false;
		}
		throw err;
	}
}

/**
 * Adds a label for every ticked PR type. On an edit, removes the labels of types the author
 * un-ticked; labels that were never ticked, such as ones added by triagers, are left alone.
 * Entry point for actions/github-script.
 */
async function syncTypeLabels({ github, context, core }) {
	const pr = context.payload.pull_request;
	if (!pr) {
		core.info('No pull_request payload, skipping.');
		return { added: [], removed: [] };
	}

	const { owner, repo } = context.repo;
	const wanted = labelsForPrType(parsePrType(pr.body));
	const previousBody = context.payload.action === 'edited' ? context.payload.changes?.body?.from : undefined;
	const previous = previousBody === undefined ? [] : labelsForPrType(parsePrType(previousBody));
	const current = (pr.labels ?? []).map(l => l.name);

	const added = [];
	for (const name of wanted.filter(l => !current.includes(l))) {
		// Adding a label that doesn't exist would create it.
		if (await labelExists(github, owner, repo, name)) {
			added.push(name);
		}
	}
	if (added.length > 0) {
		await github.rest.issues.addLabels({ owner, repo, issue_number: pr.number, labels: added });
	}

	const removed = [];
	for (const name of previous.filter(l => !wanted.includes(l) && current.includes(l))) {
		try {
			await github.rest.issues.removeLabel({ owner, repo, issue_number: pr.number, name });
			removed.push(name);
		} catch (err) {
			// The payload can be stale: a triager or an earlier queued run may have removed it already.
			if (err.status !== 404) {
				throw err;
			}
		}
	}

	core.info(`PR #${pr.number}: added [${added.join(', ')}], removed [${removed.join(', ')}].`);
	return { added, removed };
}

module.exports = { syncTypeLabels };
