'use strict';

const fs = require('node:fs');
const path = require('node:path');
const { parseCodeowners, ownersFor } = require('./codeowners');

const LABELS = {
	small: 'small-pr',
	tests: 'has-tests',
	owner: 'by-area-owner',
};

const SMALL_PR_MAX_LINES = 100;

// A directory segment like `Uno.UI.RuntimeTests`, `System.Xaml.Tests.MS` or `XamlGenerationTests`.
const TEST_PROJECT_SEGMENT = /(^|\.)[A-Za-z0-9]*Tests?(\.|$)/;

const TEST_PATHS = [
	p => p.startsWith('src/SamplesApp/'),
	p => p.split('/').slice(0, -1).some(segment => TEST_PROJECT_SEGMENT.test(segment)),
];

// Paths whose lines don't count towards `small-pr`. Ported MUX tests live under Uno.UI.RuntimeTests, so isTestPath covers them.
const SIZE_EXCLUSIONS = [
	isTestPath,
	p => /(^|\/)Generated\//.test(p),
	p => /\.g(\.i)?\.cs$/.test(p),
	p => /(^|\/)[^/]*Goldens?\//i.test(p),
	p => /\.(verified|received|expected)\.[^/]+$/i.test(p),
];

const CODEOWNERS_LOCATIONS = ['.github/CODEOWNERS', 'CODEOWNERS', 'docs/CODEOWNERS'];

function isTestPath(p) {
	return TEST_PATHS.some(rule => rule(p));
}

function isExcludedFromSize(p) {
	return SIZE_EXCLUSIONS.some(rule => rule(p));
}

function pathsOf(file) {
	return file.previous_filename ? [file.filename, file.previous_filename] : [file.filename];
}

function changedLines(file) {
	return file.changes ?? ((file.additions ?? 0) + (file.deletions ?? 0));
}

// Returns label -> true (apply), false (remove) or null (unknown, leave as is).
// The files API stops at 3000 files, so when the list is truncated a missing match proves nothing.
function computeLabels({ files, changedFiles, author, rules }) {
	const truncated = changedFiles > files.length;

	const lines = files
		.filter(f => !isExcludedFromSize(f.filename))
		.reduce((sum, f) => sum + changedLines(f), 0);

	const hasTests = files.some(f => pathsOf(f).some(isTestPath));

	const ownerHandle = `@${author}`.toLowerCase();
	const byOwner = files.some(f => pathsOf(f).some(p =>
		ownersFor(rules, p, { ignoreCatchAll: true }).some(o => o.toLowerCase() === ownerHandle)));

	return {
		[LABELS.small]: !truncated && lines <= SMALL_PR_MAX_LINES,
		[LABELS.tests]: hasTests || (truncated ? null : false),
		[LABELS.owner]: byOwner || (truncated ? null : false),
	};
}

function planLabelChanges(desired, currentNames) {
	const current = new Set(currentNames);
	const add = [];
	const remove = [];
	for (const [label, want] of Object.entries(desired)) {
		if (want === true && !current.has(label)) {
			add.push(label);
		} else if (want === false && current.has(label)) {
			remove.push(label);
		}
	}
	return { add, remove };
}

function readCodeowners(root) {
	for (const location of CODEOWNERS_LOCATIONS) {
		const full = path.join(root, location);
		if (fs.existsSync(full)) {
			return fs.readFileSync(full, 'utf8');
		}
	}
	return null;
}

const RATE_LIMIT_RESERVE = 50;

const delay = ms => new Promise(resolve => setTimeout(resolve, ms));

async function run({ github, context, core, codeownersText, sleep = delay }) {
	const text = codeownersText ?? readCodeowners(process.env.GITHUB_WORKSPACE || process.cwd());
	if (text == null) {
		core.warning('No CODEOWNERS file found; by-area-owner will never apply.');
	}
	const rules = parseCodeowners(text ?? '');
	const { owner, repo } = context.repo;

	const pr = context.payload.pull_request;
	if (pr) {
		await labelPullRequest({ github, core, owner, repo, pr, rules });
		return;
	}

	if (context.eventName !== 'workflow_dispatch') {
		core.info('No pull_request payload, skipping.');
		return;
	}

	// Backfill: label every open PR. The list endpoint lacks changed_files, so each PR is fetched.
	const open = await github.paginate(github.rest.pulls.list, { owner, repo, state: 'open', per_page: 100 });
	core.info(`Backfilling cost labels on ${open.length} open PRs.`);
	let failed = 0;
	for (const { number } of open) {
		try {
			const { data, headers } = await github.rest.pulls.get({ owner, repo, pull_number: number });
			await labelPullRequest({ github, core, owner, repo, pr: data, rules });
			await waitForRateLimit({ headers, core, sleep });
		} catch (err) {
			failed++;
			core.warning(`PR #${number}: ${err.message}`);
		}
	}
	if (failed > 0) {
		core.setFailed(`${failed} of ${open.length} PRs could not be labelled.`);
	}
}

async function labelPullRequest({ github, core, owner, repo, pr, rules }) {
	const issue = { owner, repo, issue_number: pr.number };

	const files = await github.paginate(github.rest.pulls.listFiles, { owner, repo, pull_number: pr.number, per_page: 100 });
	if (pr.changed_files > files.length) {
		core.warning(`Files API returned ${files.length} of ${pr.changed_files} files; only adding labels that the partial list proves.`);
	}

	const desired = computeLabels({
		files,
		changedFiles: pr.changed_files,
		author: pr.user.login,
		rules,
	});

	const current = pr.labels ?? await github.paginate(github.rest.issues.listLabelsOnIssue, { ...issue, per_page: 100 });
	const { add, remove } = planLabelChanges(desired, current.map(l => l.name));
	core.info(`#${pr.number} desired: ${JSON.stringify(desired)}; adding [${add}], removing [${remove}]`);

	if (add.length > 0) {
		await github.rest.issues.addLabels({ ...issue, labels: add });
	}

	for (const name of remove) {
		try {
			await github.rest.issues.removeLabel({ ...issue, name });
		} catch (err) {
			if (err.status !== 404) {
				throw err;
			}
		}
	}
}

// GITHUB_TOKEN gets 1,000 requests an hour per repository, fewer than a full backfill needs.
async function waitForRateLimit({ headers, core, sleep }) {
	const remaining = Number(headers?.['x-ratelimit-remaining']);
	const reset = Number(headers?.['x-ratelimit-reset']);
	if (!Number.isFinite(remaining) || !Number.isFinite(reset) || remaining >= RATE_LIMIT_RESERVE) {
		return;
	}
	const waitMs = Math.max(0, reset * 1000 - Date.now()) + 1000;
	core.info(`${remaining} API requests left; waiting ${Math.ceil(waitMs / 1000)} s for the rate limit to reset.`);
	await sleep(waitMs);
}

module.exports = {
	LABELS,
	SMALL_PR_MAX_LINES,
	isTestPath,
	isExcludedFromSize,
	computeLabels,
	planLabelChanges,
	run,
};
