'use strict';

module.exports = {
	// Commit status reported on the PR head; make this a required check in the ruleset.
	statusContext: 'pr-intake',

	// Comment commands start with this word, e.g. `/intake ignore "Issue linked" "reason"`.
	commandTrigger: '/intake',

	// CI check runs that must succeed. `neutral`/`skipped` count as success (e.g. CI skips docs-only PRs).
	// Azure Pipelines reports every one of them on every PR, so a missing one has not started yet.
	ciCheckNames: ['Uno.UI - CI', 'Uno.UI - docs'],

	// Only this app's check runs count as CI: a fork can add a workflow job with the same name.
	ciAppSlug: 'azure-pipelines',

	// PRs may target these branches (or another open PR's branch, for stacked PRs).
	allowedBaseBranches: [/^master$/, /^release\//],

	// Authors that are never evaluated. Any account of type `Bot` is exempt as well.
	exemptAuthors: ['dependabot[bot]', 'mergify[bot]', 'github-actions[bot]', 'renovate[bot]'],

	// Files that must not be added or modified by a PR.
	forbiddenFiles: [
		{ pattern: /(^|\/)crosstargeting_override\.props$/i, reason: 'per-developer build override' },
		{ pattern: /\.stackdump$/i, reason: 'crash dump' },
		{ pattern: /\.(deb|tsv|binlog|orig|rej)$/i, reason: 'stray local file' },
		{ pattern: /\.(user|suo)$/i, reason: 'IDE user settings' },
		{ pattern: /(^|\/)\.vs\//i, reason: 'IDE cache' },
		{ pattern: /(^|\/)\.claude\/settings\.local\.json$/i, reason: 'local agent settings' },
		{ pattern: /(^|\/)nul$/i, reason: 'stray Windows NUL redirect' },
	],
};
