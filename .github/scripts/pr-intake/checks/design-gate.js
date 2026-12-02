'use strict';

const { pass, fail, skip, stripComments } = require('./helpers');
const { findUnoApi } = require('./public-api-docs');

const ISSUE_REFERENCE = /(?:^|[^\w/#&])(?:([\w.-]+)\/([\w.-]+))?#(\d+)\b|https?:\/\/github\.com\/([\w.-]+)\/([\w.-]+)\/(?:issues|pull)\/(\d+)\b/gi;
const MAX_LOOKUPS = 5;

/** Issue references in the description, outside HTML comments, deduplicated. */
function linkedIssues(body, { owner, repo }) {
	const refs = new Map();
	for (const m of stripComments(body).matchAll(ISSUE_REFERENCE)) {
		const ref = m[6]
			? { owner: m[4], repo: m[5], number: Number(m[6]) }
			: { owner: m[1] ?? owner, repo: m[2] ?? repo, number: Number(m[3]) };
		refs.set(`${ref.owner}/${ref.repo}#${ref.number}`.toLowerCase(), ref);
	}
	return [...refs.values()].slice(0, MAX_LOOKUPS);
}

const isPortedTest = f => /Tests?[./]/.test(f.filename) && /^\+.*MUX Reference/m.test(f.patch ?? '');

/** Changed lines (added + deleted) that count toward the size limit. */
function countedLines(files, gate) {
	return files
		.filter(f => !gate.excludedFromSize.some(p => p.test(f.filename)) && !isPortedTest(f))
		.reduce((sum, f) => sum + (f.additions ?? 0) + (f.deletions ?? 0), 0);
}

/** Top-level directories under `src/` that only exist in this PR. */
async function newSubsystems(ctx) {
	const top = f => /^src\/([^/]+)\//.exec(f.filename)?.[1];
	const touched = new Set(ctx.files.filter(f => f.status !== 'added').map(top).filter(Boolean));
	const candidates = [...new Set(ctx.files.filter(f => f.status === 'added').map(top).filter(d => d && !touched.has(d)))];
	const created = [];
	for (const dir of candidates.slice(0, MAX_LOOKUPS)) {
		try {
			await ctx.github.rest.repos.getContent({ ...ctx.repo, path: `src/${dir}`, ref: ctx.pr.baseRef });
		} catch (err) {
			if (err.status !== 404) {
				throw err;
			}
			created.push(`src/${dir}`);
		}
	}
	return created;
}

module.exports = {
	id: 'design-gate',
	title: 'Design approved',
	help: 'Large changes, new subsystems and new Uno-specific public API need an agreed design before review. Open an issue (or use the existing one), get it labelled `design-approved` by the core team, and link it in the description. See [large changes](https://platform.uno/docs/articles/contributing/guidelines/pull-requests.html#large-changes-need-an-agreed-design).',
	waivable: false,
	async evaluate(ctx) {
		const gate = ctx.config.designGate;
		const reasons = [];
		const lines = countedLines(ctx.files, gate);
		if (lines > gate.maxChangedLines) {
			reasons.push(`${lines} changed lines (limit ${gate.maxChangedLines})`);
		}
		for (const dir of await newSubsystems(ctx)) {
			reasons.push(`new subsystem \`${dir}\``);
		}
		const { unoApi } = await findUnoApi(ctx);
		if (unoApi.length > 0) {
			reasons.push(`new Uno API (${unoApi.join('; ')})`);
		}
		if (reasons.length === 0) {
			return skip('Not needed: small change, no new subsystem or Uno API');
		}

		const label = gate.label.toLowerCase();
		const hasLabel = labels => labels.some(l => String(typeof l === 'string' ? l : l.name).toLowerCase() === label);
		if (hasLabel(ctx.pr.labels ?? [])) {
			return pass(`PR is labelled \`${gate.label}\``);
		}

		const unreadable = [];
		const unlabelled = [];
		for (const ref of linkedIssues(ctx.pr.body, ctx.repo)) {
			const name = `${ref.owner}/${ref.repo}#${ref.number}`;
			try {
				const { data } = await ctx.github.rest.issues.get({ owner: ref.owner, repo: ref.repo, issue_number: ref.number });
				if (hasLabel(data.labels ?? [])) {
					return pass(`${name} is labelled \`${gate.label}\``);
				}
				unlabelled.push(name);
			} catch (err) {
				if (err.status !== 403 && err.status !== 404) {
					throw err;
				}
				unreadable.push(name);
			}
		}

		const why = `Needs design approval: ${reasons.join(', ')}`;
		if (unreadable.length > 0) {
			return skip(`${why}. Can't read ${unreadable.join(', ')} (private?); a maintainer should confirm it is \`${gate.label}\` or label this PR`);
		}
		return fail(unlabelled.length > 0 ? `${why}. Not labelled \`${gate.label}\`: ${unlabelled.join(', ')}` : `${why}. No linked issue`);
	},
	countedLines,
	linkedIssues,
};
