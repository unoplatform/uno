'use strict';

// Entry points for the privileged `AI Review` workflow (actions/github-script).
// Loaded from the default branch checkout, never from the PR.

const fs = require('node:fs');
const path = require('node:path');
const { parseArtifact, verifyRunAndPr } = require('./validate');
const gates = require('./gates');
const budget = require('./budget');
const { parseDiff, commentableLines, annotate, deltaSince, fileKey } = require('./diff');
const prompt = require('./prompt');
const { buildReview } = require('./render');
const winui = require('./winui');

const COLLECTOR_PATH = '.github/workflows/ai-review-collect.yml';
const MAX_DIFF_CHARS = 150_000;
const MAX_TOOL_ROUNDS = 15;

async function listAll(github, route, params) {
	return github.paginate(route, { ...params, per_page: 100 });
}

// Step 1: validate the untrusted artifact against GitHub's own data, apply the
// gates, and check the budget. Outputs `review=true` plus the PR number.
async function gate({ github, context, core, env = process.env, now = new Date() }) {
	core.setOutput('review', 'false');
	core.setOutput('force', 'false');
	if (context.eventName === 'workflow_dispatch') {
		return manualGate({ github, context, core, env });
	}
	const { owner, repo } = context.repo;
	const repoFullName = `${owner}/${repo}`;
	const run = context.payload.workflow_run;
	const config = gates.readConfig(env);

	let artifact;
	try {
		const file = path.join(env.AI_REVIEW_ARTIFACT_DIR, 'pr.json');
		const stat = fs.lstatSync(file);
		if (!stat.isFile() || stat.size > 1024) {
			throw new Error('pr.json is missing or too large');
		}
		artifact = parseArtifact(fs.readFileSync(file, 'utf8'));
	} catch (e) {
		core.warning(`Ignoring the triggering run: invalid artifact (${e.message}).`);
		return;
	}

	const { data: pr } = await github.rest.pulls.get({ owner, repo, pull_number: artifact.number });
	const problems = verifyRunAndPr({ run, pr, artifact, repoFullName, collectorPath: COLLECTOR_PATH });
	if (problems.length > 0) {
		core.warning(`Not reviewing PR #${artifact.number}: ${problems.join('; ')}.`);
		return;
	}

	const maintainer = await isMaintainer(github, context, pr);
	const decision = gates.decide(pr, config, { maintainer });
	if (!decision.review) {
		core.notice(`Skipping AI review of PR #${pr.number}: ${decision.reason}.`);
		if (decision.sizeComment) {
			const comments = await listAll(github, github.rest.issues.listComments, { owner, repo, issue_number: pr.number });
			if (!gates.hasSizeSkipComment(comments)) {
				await github.rest.issues.createComment({ owner, repo, issue_number: pr.number, body: gates.sizeSkipComment(pr, config) });
			}
		}
		return;
	}

	const reviews = await listAll(github, github.rest.pulls.listReviews, { owner, repo, pull_number: pr.number });
	if (gates.hasReviewForSha(reviews, pr.head.sha)) {
		core.notice(`PR #${pr.number} already has an AI review for ${pr.head.sha}.`);
		return;
	}
	// Checked before any budget is spent: a review that can't happen costs nothing.
	let files;
	try {
		files = parseDiff(await fetchDiff(github, context, pr.base.sha, pr.head.sha));
	} catch (e) {
		core.notice(`Skipping AI review of PR #${pr.number}: diff unavailable (${e.message}).`);
		const comments = await listAll(github, github.rest.issues.listComments, { owner, repo, issue_number: pr.number });
		if (!gates.hasSizeSkipComment(comments)) {
			await github.rest.issues.createComment({ owner, repo, issue_number: pr.number, body: gates.diffSkipComment() });
		}
		return;
	}
	// A rebase or base-branch merge that leaves the PR's changes alone: no review, no budget.
	if (await unchangedSinceLastReview({ github, context, pr, files })) {
		core.notice(`Skipping AI review of PR #${pr.number}: its changes are the same as at the last AI review.`);
		return;
	}

	if (maintainer) {
		core.info(`Reviewing PR #${pr.number} at ${pr.head.sha} (maintainer: no budget or size limit).`);
		setReviewOutputs(core, pr, '', '');
		return;
	}

	const spend = async name => budget.countSpend(spendPager(github, context, name), spendOpts(context, name));
	const day = budget.utcDay(now);
	const spent = await spend(budget.totalName(now));
	if (!budget.hasBudget(spent, config.dailyBudget)) {
		core.notice(`Skipping AI review of PR #${pr.number}: daily budget used (${spent ?? 'unknown'}/${config.dailyBudget} on ${day} UTC).`);
		await commentBudgetSkip(github, context, pr, config);
		return;
	}
	const authorSpent = await spend(budget.authorName(now, pr.user.id));
	if (!budget.hasBudget(authorSpent, config.dailyPerAuthor)) {
		core.notice(`Skipping AI review of PR #${pr.number}: daily per-author budget used (${authorSpent ?? 'unknown'}/${config.dailyPerAuthor} on ${day} UTC).`);
		await commentBudgetSkip(github, context, pr, config);
		return;
	}

	core.info(`Reviewing PR #${pr.number} at ${pr.head.sha} (budget ${spent + 1}/${config.dailyBudget}, author ${authorSpent + 1}/${config.dailyPerAuthor}).`);
	setReviewOutputs(core, pr, budget.totalName(now), budget.authorName(now, pr.user.id));
}

// Started by someone with write access: no gates beyond an open PR to this repo,
// no budget, and a review even if this commit already has one.
async function manualGate({ github, context, core, env }) {
	const { owner, repo } = context.repo;
	const text = String(env.AI_REVIEW_MANUAL_PR ?? '').trim();
	const number = /^\d{1,7}$/.test(text) ? Number(text) : 0;
	if (number <= 0) {
		core.warning(`Not a pull request number: '${text}'.`);
		return;
	}
	const { data: pr } = await github.rest.pulls.get({ owner, repo, pull_number: number });
	if (pr.state !== 'open' || pr.base?.repo?.full_name !== `${owner}/${repo}`) {
		core.notice(`Not reviewing PR #${number}: it is ${pr.state} or targets another repository.`);
		return;
	}
	core.info(`Reviewing PR #${number} at ${pr.head.sha} on request.`);
	setReviewOutputs(core, pr, '', '');
	core.setOutput('force', 'true');
}

// Once per PR, and not when the budget is switched off on purpose.
async function commentBudgetSkip(github, context, pr, config) {
	if (config.dailyBudget === 0) {
		return;
	}
	const { owner, repo } = context.repo;
	const comments = await listAll(github, github.rest.issues.listComments, { owner, repo, issue_number: pr.number });
	if (!gates.hasBudgetSkipComment(comments)) {
		await github.rest.issues.createComment({ owner, repo, issue_number: pr.number, body: gates.budgetSkipComment() });
	}
}

async function unchangedSinceLastReview({ github, context, pr, files }) {
	const prev = await previousReview({ github, context, number: pr.number, files, withText: false });
	return prev?.delta ? prev.delta.changed.size === 0 : false;
}

// Empty spend names mean nothing is recorded or re-checked (maintainers).
function setReviewOutputs(core, pr, spendTotalName, spendAuthorName) {
	core.setOutput('review', 'true');
	core.setOutput('pr_number', String(pr.number));
	core.setOutput('head_sha', pr.head.sha);
	core.setOutput('spend_total_name', spendTotalName);
	core.setOutput('spend_author_name', spendAuthorName);
}

async function isMaintainer(github, context, pr) {
	if (gates.isMaintainerAssociation(pr)) {
		return true;
	}
	if (!pr.user?.login) {
		return false;
	}
	try {
		const { owner, repo } = context.repo;
		const { data } = await github.rest.repos.getCollaboratorPermissionLevel({ owner, repo, username: pr.user.login });
		return gates.isMaintainerPermission(data?.permission);
	} catch {
		// 404 for non-collaborators.
		return false;
	}
}

function spendPager(github, context, name) {
	const { owner, repo } = context.repo;
	return async page => (await github.request('GET /repos/{owner}/{repo}/actions/artifacts', { owner, repo, name, per_page: 100, page })).data;
}

function spendOpts(context, name) {
	return { name, repoId: context.payload.repository.id, defaultBranch: context.payload.repository.default_branch };
}

// The gate's count can be stale when several runs pass it at once. Our ledger
// entries are recorded by now, so only go ahead if they rank within the caps.
async function confirmSpend({ github, context, core, env }) {
	const config = gates.readConfig(env);
	const checks = [
		[env.AI_REVIEW_SPEND_TOTAL_NAME, config.dailyBudget],
		[env.AI_REVIEW_SPEND_AUTHOR_NAME, config.dailyPerAuthor],
	];
	for (const [name, cap] of checks) {
		if (!name) {
			continue;
		}
		const trusted = await budget.listSpend(spendPager(github, context, name), spendOpts(context, name));
		const rank = budget.rankOf(trusted, context.runId);
		if (!budget.hasBudget(rank, cap)) {
			core.notice(`Skipping AI review: '${name}' is over its cap of ${cap} after concurrent runs (rank ${rank ?? 'unknown'}).`);
			return false;
		}
	}
	return true;
}

// Three-dot compare by SHA, like the PR view, so the diff is pinned to the commits.
async function fetchDiff(github, context, base, head) {
	const { owner, repo } = context.repo;
	let text;
	try {
		const res = await github.request('GET /repos/{owner}/{repo}/compare/{basehead}', {
			owner,
			repo,
			basehead: `${base}...${head}`,
			headers: { accept: 'application/vnd.github.v3.diff' },
		});
		text = String(res.data);
	} catch (e) {
		throw new Error(`HTTP ${e.status ?? '?'}, likely too large`);
	}
	if (text.length > MAX_DIFF_CHARS) {
		throw new Error(`${text.length} characters`);
	}
	return text;
}

// Our latest review of an earlier commit. `delta` is what the PR's changes gained
// since then (null when that review's diff can't be rebuilt: older marker, or
// commits gone after a force-push), `text` its findings for the model.
async function previousReview({ github, context, number, files, withText }) {
	const { owner, repo } = context.repo;
	const reviews = await listAll(github, github.rest.pulls.listReviews, { owner, repo, pull_number: number });
	const prev = gates.latestOwnReview(reviews);
	if (!prev) {
		return null;
	}
	let delta = null;
	if (prev.base) {
		try {
			delta = deltaSince(parseDiff(await fetchDiff(github, context, prev.base, prev.sha)), files);
		} catch {
			delta = null;
		}
	}
	let text = '';
	if (withText) {
		const comments = await listAll(github, github.rest.pulls.listCommentsForReview, { owner, repo, pull_number: number, review_id: prev.id });
		text = [prev.body, ...comments.map(c => `- ${c.path}:${c.line ?? c.original_line ?? '?'}: ${c.body}`)].join('\n');
	}
	return { sha: prev.sha, delta, text };
}

function onlyChangedLines(commentable, delta) {
	const map = new Map();
	for (const [path, lines] of commentable) {
		const added = delta.changed.get(path)?.added;
		map.set(path, new Set([...lines].filter(l => added?.has(l))));
	}
	return map;
}

async function postMessages({ request, apiKey, fetchImpl, core }) {
	for (let attempt = 1; ; attempt++) {
		const res = await fetchImpl(prompt.API_URL, {
			method: 'POST',
			headers: prompt.requestHeaders(apiKey, request),
			body: JSON.stringify(request),
			signal: AbortSignal.timeout(10 * 60 * 1000),
		});
		if (res.ok) {
			return res.json();
		}
		const retryable = res.status === 429 || res.status >= 500;
		// Never log the response body verbatim: it can echo request content.
		core.warning(`Claude API returned HTTP ${res.status} (attempt ${attempt}).`);
		if (!retryable || attempt >= 3) {
			throw new Error(`Claude API request failed with HTTP ${res.status}`);
		}
		await new Promise(r => setTimeout(r, 15_000 * attempt));
	}
}

// With `tools`, loops while the model asks for WinUI sources. The tools refuse
// calls past their own budget; this cap stops a model that keeps asking anyway.
async function callModel({ request, apiKey, fetchImpl, core, tools = null }) {
	const messages = [...request.messages];
	for (let round = 0; ; round++) {
		const body = await postMessages({ request: { ...request, messages }, apiKey, fetchImpl, core });
		if (body?.stop_reason !== 'tool_use' || !tools) {
			if (tools) {
				const s = tools.stats();
				core.info(`WinUI tools: ${s.calls} calls, ${s.chars} characters, ${round} rounds.`);
			}
			return prompt.parseResponse(body);
		}
		if (round >= MAX_TOOL_ROUNDS) {
			throw new Error(`model still wanted tools after ${MAX_TOOL_ROUNDS} tool rounds`);
		}
		const uses = (body.content || []).filter(b => b?.type === 'tool_use');
		messages.push({ role: 'assistant', content: body.content });
		messages.push({ role: 'user', content: await tools.run(uses) });
	}
}

// Step 2: fetch the diff, ask the model, post exactly one review.
async function review({ github, context, core, env = process.env, fetchImpl = fetch }) {
	const { owner, repo } = context.repo;
	const number = Number(env.AI_REVIEW_PR_NUMBER);
	const headSha = env.AI_REVIEW_HEAD_SHA;
	if (!Number.isSafeInteger(number) || !/^[0-9a-f]{40}$/.test(headSha || '')) {
		throw new Error('gate outputs are missing');
	}

	if (!(await confirmSpend({ github, context, core, env }))) {
		return;
	}

	const { data: pr } = await github.rest.pulls.get({ owner, repo, pull_number: number });
	if (pr.head.sha !== headSha) {
		core.notice(`PR #${number} moved to ${pr.head.sha}; the newer run will review it.`);
		return;
	}
	const force = env.AI_REVIEW_FORCE === 'true';
	const stop = gates.stopReason(pr, { force });
	if (stop) {
		core.notice(`Not reviewing PR #${number}: ${stop}.`);
		return;
	}

	let diffText;
	try {
		diffText = await fetchDiff(github, context, pr.base.sha, headSha);
	} catch (e) {
		core.notice(`Skipping AI review of PR #${number}: diff unavailable (${e.message}).`);
		return;
	}

	const files = parseDiff(diffText);
	const prev = env.AI_REVIEW_FORCE === 'true' ? null : await previousReview({ github, context, number, files, withText: true });
	const delta = prev?.delta ?? null;
	if (delta && delta.changed.size === 0) {
		core.notice(`PR #${number}: its changes are the same as at the last AI review (${prev.sha}); nothing new to review.`);
		return;
	}
	const shown = delta ? files.filter(f => delta.changed.has(fileKey(f))) : files;
	const previous = prev && { sha: prev.sha, text: prev.text, ...(delta && { unchanged: delta.unchanged, dropped: delta.dropped }) };
	if (delta) {
		core.info(`Re-reviewing ${shown.length} of ${files.length} files changed since ${prev.sha}.`);
	}

	const root = env.GITHUB_WORKSPACE;
	const tools = winui.createTools({ github });
	const request = prompt.buildRequest({
		tools: tools.definitions,
		model: env.AI_REVIEW_MODEL || prompt.DEFAULT_MODEL,
		reviewMd: fs.readFileSync(path.join(root, 'REVIEW.md'), 'utf8'),
		agentsMd: fs.readFileSync(path.join(root, 'AGENTS.md'), 'utf8'),
		meta: {
			number,
			title: pr.title,
			body: (pr.body || '').slice(0, 20_000),
			author: pr.user?.login,
			author_association: pr.author_association,
			base: pr.base.ref,
			from_fork: pr.head.repo?.full_name !== `${owner}/${repo}`,
			additions: pr.additions,
			deletions: pr.deletions,
			changed_files: pr.changed_files,
		},
		annotatedDiff: annotate(shown, delta),
		previous,
	});

	const output = await callModel({ request, apiKey: env.ANTHROPIC_API_KEY, fetchImpl, core, tools });

	// The model call can take minutes: check the PR again before posting.
	const { data: latest } = await github.rest.pulls.get({ owner, repo, pull_number: number });
	const late = latest.head.sha !== headSha ? `it moved to ${latest.head.sha}` : gates.stopReason(latest, { force });
	if (late) {
		core.notice(`Not posting the AI review of PR #${number}: ${late}.`);
		return;
	}
	if (!force) {
		const reviews = await listAll(github, github.rest.pulls.listReviews, { owner, repo, pull_number: number });
		if (gates.hasReviewForSha(reviews, headSha)) {
			core.notice(`PR #${number} got an AI review for ${headSha} in the meantime; not posting another.`);
			return;
		}
	}

	const post = async commentable => {
		const { body, comments } = buildReview({ output, commentable, headSha, baseSha: pr.base.sha, sinceSha: delta ? prev.sha : null, model: request.model });
		await github.rest.pulls.createReview({ owner, repo, pull_number: number, commit_id: headSha, event: 'COMMENT', body, comments });
		return comments.length;
	};
	let inlineCount;
	try {
		inlineCount = await post(delta ? onlyChangedLines(commentableLines(shown), delta) : commentableLines(files));
	} catch (e) {
		if (e.status !== 422) {
			throw e;
		}
		core.warning('GitHub rejected an inline comment position; posting all findings in the review body instead.');
		inlineCount = await post(new Map());
	}
	core.info(`Posted AI review on PR #${number} with ${inlineCount} inline comments.`);
}

module.exports = { gate, review, callModel, COLLECTOR_PATH };
