'use strict';

module.exports = {
	// Commit status reported on the PR head; make this a required check in the ruleset.
	statusContext: 'pr-intake',

	// Comment commands start with this word, e.g. `/intake ignore "Issue linked" "reason"`.
	commandTrigger: '/intake',

	// CI check runs that must succeed. `neutral`/`skipped` count as success (e.g. CI skips docs-only PRs).
	ciCheckNames: ['Uno.UI - CI', 'Uno.UI - docs'],

	// PRs may target these branches (or another open PR's branch, for stacked PRs).
	allowedBaseBranches: [/^master$/, /^release\//],

	// Ready (non-draft) PRs per author targeting an allowed base branch. Drafts and stacked PRs don't count.
	readyPrCap: 10,

	// PRs that are large, add a top-level `src/` directory or add non-WinUI public API need a linked issue with this label.
	designGate: {
		label: 'design-approved',
		maxChangedLines: 1000,
		// Not counted toward maxChangedLines. Ported tests (test files whose diff adds a `MUX Reference` header) aren't either.
		excludedFromSize: [
			/(^|\/)Generated\//,
			/\.g\.cs$/,
			/^src\/SourceGenerators\/.*\/Out\//,
			/ExpectedResults\//,
			/^src\/Uno\.UI\.RuntimeTests\/MUX\//,
			/^doc\/|\.md$/i,
		],
	},

	// Labels only maintainers may add or remove with `/intake add-label` / `remove-label`; code owners may not.
	protectedLabels: ['design-approved'],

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
