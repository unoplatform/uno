'use strict';

// Everything in the artifact comes from a `pull_request` run, whose workflow
// file a fork PR can rewrite. Nothing in it is trusted: it only names a PR
// number, which is then checked against the workflow_run payload (set by
// GitHub) and the PR fetched from the API.

const MAX_ARTIFACT_BYTES = 1024;
const SHA_RE = /^[0-9a-f]{40}$/;

function parseArtifact(text) {
	if (typeof text !== 'string' || text.length === 0) {
		throw new Error('artifact is empty');
	}
	if (Buffer.byteLength(text, 'utf8') > MAX_ARTIFACT_BYTES) {
		throw new Error('artifact is too large');
	}
	let data;
	try {
		data = JSON.parse(text);
	} catch {
		throw new Error('artifact is not valid JSON');
	}
	if (data === null || typeof data !== 'object' || Array.isArray(data)) {
		throw new Error('artifact is not an object');
	}
	const number = data.number;
	if (!Number.isSafeInteger(number) || number <= 0 || number > 9_999_999) {
		throw new Error('artifact PR number is not a positive integer');
	}
	const headSha = data.head_sha;
	if (typeof headSha !== 'string' || !SHA_RE.test(headSha)) {
		throw new Error('artifact head_sha is not a commit SHA');
	}
	return { number, headSha };
}

// Returns a list of reasons the run/PR pair is not trustworthy; empty = OK.
function verifyRunAndPr({ run, pr, artifact, repoFullName, collectorPath }) {
	const problems = [];
	if (!run || !pr || !artifact) {
		return ['missing run, PR or artifact'];
	}
	if (run.event !== 'pull_request') {
		problems.push(`triggering run event is '${run.event}', expected 'pull_request'`);
	}
	if (collectorPath && run.path !== collectorPath) {
		problems.push(`triggering run comes from '${run.path}', expected '${collectorPath}'`);
	}
	if (run.conclusion !== 'success') {
		problems.push(`triggering run concluded '${run.conclusion}'`);
	}
	if (!SHA_RE.test(String(run.head_sha))) {
		problems.push('triggering run has no valid head SHA');
	}
	if (artifact.headSha !== run.head_sha) {
		problems.push('artifact head SHA does not match the triggering run');
	}
	if (pr.number !== artifact.number) {
		problems.push('fetched PR number does not match the artifact');
	}
	if (pr.head?.sha !== run.head_sha) {
		problems.push('PR head SHA does not match the triggering run (stale run or forged PR number)');
	}
	if (pr.base?.repo?.full_name !== repoFullName) {
		problems.push('PR does not target this repository');
	}
	const runHeadRepo = run.head_repository?.full_name;
	if (!pr.head?.repo?.full_name || pr.head.repo.full_name !== runHeadRepo) {
		problems.push('PR head repository does not match the triggering run');
	}
	return problems;
}

module.exports = { parseArtifact, verifyRunAndPr, MAX_ARTIFACT_BYTES };
