'use strict';

// Daily budget ledger: before calling the model, a review uploads two tiny
// artifacts, `ai-review-spend-<UTC day>` and `ai-review-author-<UTC day>-<user id>`.
// Spend = number of artifacts with that exact name whose run belongs to this
// repo's default branch (the workflow_run job always runs there).
//
// Fork PR runs can upload artifacts with any name, but they carry the fork as
// head repository and the PR branch as head branch, so they are filtered out;
// fork tokens are read-only, so they cannot delete ours either. Artifacts are
// not evicted under storage pressure the way Actions caches are.
//
// Concurrent runs can all read N-1 and pass the gate. So after recording its own
// entry, a run counts the trusted entries created before it (`rankOf`) and only
// calls the model when that rank is still within the cap.

const TOTAL_PREFIX = 'ai-review-spend-';
const AUTHOR_PREFIX = 'ai-review-author-';
const MAX_PAGES = 10;

function utcDay(date) {
	return date.toISOString().slice(0, 10);
}

function totalName(date) {
	return `${TOTAL_PREFIX}${utcDay(date)}`;
}

function authorName(date, userId) {
	return `${AUTHOR_PREFIX}${utcDay(date)}-${userId}`;
}

function isTrusted(artifact, { name, repoId, defaultBranch }) {
	const run = artifact?.workflow_run;
	return artifact?.name === name
		&& run?.repository_id === repoId
		&& run?.head_repository_id === repoId
		&& run?.head_branch === defaultBranch;
}

function countTrusted(artifacts, opts) {
	return (artifacts || []).filter(a => isTrusted(a, opts)).length;
}

// Lists trusted artifacts named `name`, page by page. Returns null when there
// are too many to page through (someone flooding the name): callers fail closed.
async function listSpend(listPage, opts) {
	const trusted = [];
	for (let page = 1; page <= MAX_PAGES; page++) {
		const data = await listPage(page);
		const artifacts = Array.isArray(data?.artifacts) ? data.artifacts : [];
		trusted.push(...artifacts.filter(a => isTrusted(a, opts)));
		if (artifacts.length < 100) {
			return trusted;
		}
	}
	return null;
}

async function countSpend(listPage, opts) {
	const trusted = await listSpend(listPage, opts);
	return trusted === null ? null : trusted.length;
}

// How many trusted entries were recorded before the one of run `runId`. If that
// entry is not listed yet, all of them are counted as earlier (fails closed).
function rankOf(trusted, runId) {
	if (trusted === null) {
		return null;
	}
	const own = trusted.filter(a => a.workflow_run?.id === runId).map(a => a.id);
	if (own.length === 0) {
		return trusted.length;
	}
	const ownId = Math.min(...own);
	return trusted.filter(a => a.id < ownId).length;
}

function hasBudget(spent, budget) {
	return spent !== null && budget > 0 && spent < budget;
}

module.exports = { utcDay, totalName, authorName, isTrusted, countTrusted, listSpend, countSpend, rankOf, hasBudget, MAX_PAGES };
