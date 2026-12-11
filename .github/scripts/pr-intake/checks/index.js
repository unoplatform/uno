'use strict';

/**
 * @typedef {'pass' | 'fail' | 'pending' | 'skip'} CheckStatus
 * @typedef {{ status: CheckStatus, summary: string }} CheckResult
 * @typedef {object} CheckDefinition
 * @property {string} id stable id, used by waivers and stored state
 * @property {string} title shown on the dashboard; `ignore` accepts it as well as the id
 * @property {string} [help] shown under a failing check
 * @property {boolean} [waivable=true] whether `ignore` may waive it
 * @property {boolean} [draftOnFail=true] whether a failure converts the PR to draft (when enforcing)
 * @property {(ctx: object) => CheckResult | Promise<CheckResult>} evaluate
 */

/** Dashboard order. Add new checks here. */
const CHECKS = [
	require('./pr-type'),
	require('./issue-linked'),
	require('./title'),
	require('./tests-changed'),
	require('./breaking-change'),
	require('./screenshots'),
	require('./public-api-docs'),
	require('./design-gate'),
	require('./forbidden-files'),
	require('./target-branch'),
	require('./author-cap'),
	require('./changes-requested'),
	require('./mergeable'),
	require('./ci'),
];

function findCheck(checks, nameOrId) {
	const key = String(nameOrId).trim().toLowerCase();
	return checks.find(c => c.id.toLowerCase() === key || c.title.toLowerCase() === key) ?? null;
}

module.exports = { CHECKS, findCheck };
