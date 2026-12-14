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

async function run({ github, context, core, codeownersText }) {
	const eventPr = context.payload.pull_request;
	if (!eventPr) {
		core.info('No pull_request payload, skipping.');
		return;
	}

	const { owner, repo } = context.repo;
	const issue = { owner, repo, issue_number: eventPr.number };

	// The payload is a snapshot from when the event fired; a queued run can be stale.
	const { data: pr } = await github.rest.pulls.get({ owner, repo, pull_number: eventPr.number });
	if (pr.head.sha !== eventPr.head.sha) {
		core.info(`Head moved from ${eventPr.head.sha} to ${pr.head.sha}; the run for the newer push will label it.`);
		return;
	}

	const text = codeownersText ?? readCodeowners(process.env.GITHUB_WORKSPACE || process.cwd());
	if (text == null) {
		core.warning('No CODEOWNERS file found; by-area-owner will never apply.');
	}

	const files = await github.paginate(github.rest.pulls.listFiles, { owner, repo, pull_number: pr.number, per_page: 100 });
	if (pr.changed_files > files.length) {
		core.warning(`Files API returned ${files.length} of ${pr.changed_files} files; only adding labels that the partial list proves.`);
	}

	const desired = computeLabels({
		files,
		changedFiles: pr.changed_files,
		author: pr.user.login,
		rules: parseCodeowners(text ?? ''),
	});

	const { add, remove } = planLabelChanges(desired, pr.labels.map(l => l.name));
	core.info(`Desired: ${JSON.stringify(desired)}; adding [${add}], removing [${remove}]`);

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

module.exports = {
	LABELS,
	SMALL_PR_MAX_LINES,
	isTestPath,
	isExcludedFromSize,
	computeLabels,
	planLabelChanges,
	run,
};
