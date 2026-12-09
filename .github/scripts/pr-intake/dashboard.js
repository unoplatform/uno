'use strict';

const defaultConfig = require('./config');
const { CHECKS } = require('./checks');
const { summarizeCi } = require('./checks/ci');
const { parseCodeowners, ownersFor } = require('../pr-labels/codeowners');
const { COMMANDS, parseCommands, applyCommands } = require('./commands');
const { evaluateChecks, decide } = require('./engine');
const { parsePrType } = require('./pr-type');
const { renderDashboard, renderCommandReply } = require('./render');
const { parseState, isDashboardComment } = require('./state');

const WRITE_ACCESS = new Set(['admin', 'maintain', 'write']);

function isExempt(user, config) {
	return user?.type === 'Bot' || config.exemptAuthors.includes(user?.login);
}

/** Open PRs for a check or workflow run. Fork PRs are not listed on the run, so they are found by head SHA. */
async function pullsForRun({ github, owner, repo, run }) {
	const linked = (run.pull_requests ?? [])
		.filter(p => p.base?.repo?.full_name === `${owner}/${repo}` || !p.base?.repo)
		.map(p => p.number);
	if (linked.length > 0) {
		return linked;
	}
	const { data } = await github.request('GET /search/issues', {
		q: `repo:${owner}/${repo} is:pr is:open ${run.head_sha}`,
		per_page: 10,
	});
	return data.items.map(i => i.number);
}

/** PR numbers affected by the triggering event. */
async function resolvePullNumbers({ github, context, env }) {
	const { owner, repo } = context.repo;
	const payload = context.payload;
	switch (context.eventName) {
		case 'pull_request_target':
		case 'pull_request':
			return [payload.pull_request.number];
		case 'issue_comment':
			return payload.issue?.pull_request ? [payload.issue.number] : [];
		case 'check_run':
			return pullsForRun({ github, owner, repo, run: payload.check_run });
		case 'workflow_run':
			// The review relay (pr-intake-review.yml); the payload only says which commit, everything else is re-read.
			return payload.workflow_run.event === 'pull_request_review'
				? pullsForRun({ github, owner, repo, run: payload.workflow_run })
				: [];
		case 'workflow_dispatch':
			return env.PR_NUMBER ? [Number(env.PR_NUMBER)] : [];
		default:
			return [];
	}
}

async function getPull({ github, owner, repo, number, sleep }) {
	let pr;
	for (let attempt = 0; attempt < 3; attempt++) {
		({ data: pr } = await github.rest.pulls.get({ owner, repo, pull_number: number }));
		if (pr.mergeable !== null || pr.state !== 'open') {
			break;
		}
		await sleep(3000);
	}
	return pr;
}

async function latestCheckRuns({ github, owner, repo, sha }) {
	const runs = await github.paginate(github.rest.checks.listForRef, { owner, repo, ref: sha, filter: 'latest', per_page: 100 });
	const byName = new Map();
	for (const run of runs) {
		const seen = byName.get(run.name);
		if (!seen || new Date(run.started_at ?? 0) > new Date(seen.started_at ?? 0)) {
			byName.set(run.name, run);
		}
	}
	return [...byName.values()].map(r => ({ name: r.name, status: r.status, conclusion: r.conclusion, url: r.html_url, started_at: r.started_at }));
}

async function findStackParent({ github, owner, repo, baseRef }) {
	const { data } = await github.rest.pulls.list({ owner, repo, state: 'open', head: `${owner}:${baseRef}`, per_page: 1 });
	return data[0] ? { number: data[0].number } : null;
}

async function readFile({ github, owner, repo, path, ref }) {
	try {
		const { data } = await github.rest.repos.getContent({ owner, repo, path, ref });
		return data.type === 'file' ? Buffer.from(data.content, 'base64').toString('utf8') : null;
	} catch {
		return null;
	}
}

function fileContentLoader({ github, owner, repo, ref }) {
	const cache = new Map();
	return path => {
		if (!cache.has(path)) {
			cache.set(path, readFile({ github, owner, repo, path, ref }));
		}
		return cache.get(path);
	};
}

/**
 * Whether `login` owns at least one changed file per CODEOWNERS (catch-all `*` lines don't count).
 * CODEOWNERS comes from the base branch, or the default branch for stacked PRs, whose base the author controls.
 */
async function isCodeOwner({ github, owner, repo, login, pr, config, defaultBranch }) {
	const ref = config.allowedBaseBranches.some(p => p.test(pr.base.ref)) ? pr.base.ref : defaultBranch;
	const text = await readFile({ github, owner, repo, path: '.github/CODEOWNERS', ref });
	if (!text) {
		return false;
	}
	const rules = parseCodeowners(text);
	const files = await github.paginate(github.rest.pulls.listFiles, { owner, repo, pull_number: pr.number, per_page: 100 });
	const owners = new Set(files.flatMap(f => ownersFor(rules, f.filename, { ignoreCatchAll: true })).map(o => o.toLowerCase()));
	if (owners.has(`@${login.toLowerCase()}`)) {
		return true;
	}
	for (const team of owners) {
		const match = /^@([^/]+)\/(.+)$/.exec(team);
		if (!match || match[1] !== owner.toLowerCase()) {
			continue;
		}
		try {
			// Needs a token that can read org teams (`members: read`); GITHUB_TOKEN can't, so team owners are then not recognized.
			const { data } = await github.rest.teams.getMembershipForUserInOrg({ org: owner, team_slug: match[2], username: login });
			if (data.state === 'active') {
				return true;
			}
		} catch {
			// Not a member, or the token can't tell.
		}
	}
	return false;
}

async function actorAccess({ github, owner, repo, login, pr, config, defaultBranch }) {
	let isWriter = false;
	try {
		const { data } = await github.rest.repos.getCollaboratorPermissionLevel({ owner, repo, username: login });
		isWriter = WRITE_ACCESS.has(data.permission);
	} catch {
		isWriter = false;
	}
	let owns;
	return {
		isAuthor: login === pr.user.login,
		isWriter,
		isCodeOwner: () => (owns ??= isCodeOwner({ github, owner, repo, login, pr, config, defaultBranch })),
	};
}

/** GitHub writes available to commands. */
function commandOps({ github, owner, repo, pr }) {
	const pull = { owner, repo, pull_number: pr.number };
	return {
		markDraft: () => convertToDraft({ github, pr }),
		addLabel: async name => {
			await github.rest.issues.getLabel({ owner, repo, name }).catch(() => {
				throw new Error(`there is no \`${name}\` label`);
			});
			await github.rest.issues.addLabels({ owner, repo, issue_number: pr.number, labels: [name] });
		},
		removeLabel: name => github.rest.issues.removeLabel({ owner, repo, issue_number: pr.number, name }).catch(() => {
			throw new Error(`\`${name}\` is not on this PR`);
		}),
		close: () => github.rest.pulls.update({ ...pull, state: 'closed' }),
		reopen: () => github.rest.pulls.update({ ...pull, state: 'open' }),
		updateBranch: () => github.rest.pulls.updateBranch({ ...pull, expected_head_sha: pr.head.sha }),
		rename: title => github.rest.pulls.update({ ...pull, title }),
	};
}

async function convertToDraft({ github, pr }) {
	await github.graphql(
		'mutation($id: ID!) { convertPullRequestToDraft(input: { pullRequestId: $id }) { pullRequest { isDraft } } }',
		{ id: pr.node_id },
	);
}

/** Builds the context object passed to every check's `evaluate`. */
async function buildContext({ github, owner, repo, pr, config }) {
	const files = await github.paginate(github.rest.pulls.listFiles, { owner, repo, pull_number: pr.number, per_page: 100 });
	const checkRuns = await latestCheckRuns({ github, owner, repo, sha: pr.head.sha });
	const baseAllowed = config.allowedBaseBranches.some(p => p.test(pr.base.ref));
	return {
		pr: {
			number: pr.number,
			title: pr.title ?? '',
			body: pr.body ?? '',
			draft: pr.draft,
			author: pr.user.login,
			authorAssociation: pr.author_association,
			baseRef: pr.base.ref,
			headSha: pr.head.sha,
			headRepo: pr.head.repo?.full_name ?? null,
			mergeable: pr.mergeable,
			mergeableState: pr.mergeable_state,
			labels: (pr.labels ?? []).map(l => l.name),
		},
		files: files.map(f => ({ filename: f.filename, status: f.status, additions: f.additions, deletions: f.deletions, patch: f.patch })),
		prType: parsePrType(pr.body),
		ci: summarizeCi(checkRuns, config.ciCheckNames),
		checkRuns,
		stackParent: baseAllowed ? null : await findStackParent({ github, owner, repo, baseRef: pr.base.ref }),
		getFileContent: fileContentLoader({ github, owner, repo, ref: pr.head.sha }),
		config,
		github,
		repo: { owner, repo },
	};
}

async function processPull({ github, context, core, number, options }) {
	const { config, checks, commands, enforce, botLogin, sleep, now } = options;
	const { owner, repo } = context.repo;
	let pr = await getPull({ github, owner, repo, number, sleep });

	const comments = await github.paginate(github.rest.issues.listComments, { owner, repo, issue_number: number, per_page: 100 });
	const existing = comments.find(c => isDashboardComment(c) || (botLogin && c.user?.login === botLogin && c.body?.includes('pr-intake:dashboard')));
	const state = parseState(existing?.body);

	let commandOutcomes = [];
	const comment = context.eventName === 'issue_comment' ? context.payload.comment : null;
	if (comment && comment.user?.type !== 'Bot') {
		const parsed = parseCommands(comment.body, config.commandTrigger);
		if (parsed.length > 0) {
			const defaultBranch = context.payload.repository?.default_branch ?? 'master';
			const access = await actorAccess({ github, owner, repo, login: comment.user.login, pr, config, defaultBranch });
			commandOutcomes = await applyCommands(parsed, {
				commands, checks, state, actor: comment.user.login, actorAccess: access, now, trigger: config.commandTrigger,
				pr: { state: pr.state }, ops: commandOps({ github, owner, repo, pr }), config,
			});
			if (commandOutcomes.some(o => o.ok && o.name !== 'recheck')) {
				pr = await getPull({ github, owner, repo, number, sleep });
			}
		}
	}

	const respondToCommands = async () => {
		if (!comment || commandOutcomes.length === 0) {
			return;
		}
		if (commandOutcomes.every(o => o.ok)) {
			await github.rest.reactions.createForIssueComment({ owner, repo, comment_id: comment.id, content: '+1' });
		} else {
			await github.rest.issues.createComment({ owner, repo, issue_number: number, body: renderCommandReply(commandOutcomes, config.commandTrigger) });
		}
	};

	if (pr.state !== 'open') {
		await respondToCommands();
		core.info(`#${number} is ${pr.state}, skipping.`);
		return null;
	}

	const setStatus = (state, description, targetUrl) => github.rest.repos.createCommitStatus({
		owner, repo, sha: pr.head.sha, state, description, context: config.statusContext, target_url: targetUrl,
	});

	if (isExempt(pr.user, config)) {
		await respondToCommands();
		await setStatus('success', 'Automated PR, intake checks skipped');
		return { exempt: true };
	}

	// Run events only refresh an existing dashboard, so they never race the PR event creating one.
	if (!existing && (context.eventName === 'check_run' || context.eventName === 'workflow_run')) {
		core.info(`#${number} has no dashboard yet, skipping.`);
		return null;
	}

	const ctx = await buildContext({ github, owner, repo, pr, config });
	ctx.event = { name: context.eventName, action: context.payload?.action ?? null };
	ctx.now = now;
	const results = await evaluateChecks(checks, ctx, state);
	const decision = decide(results, { enforce, isDraft: pr.draft });

	let drafted = false;
	let draftError;
	if (decision.shouldDraft) {
		try {
			await convertToDraft({ github, pr });
			drafted = true;
		} catch (err) {
			draftError = err.message;
			core.warning(`Could not convert #${number} to draft: ${err.message}`);
		}
	}

	const body = renderDashboard({ results, decision, state, enforce, drafted, draftError, trigger: config.commandTrigger });
	let dashboardUrl = existing?.html_url;
	if (!existing) {
		const { data } = await github.rest.issues.createComment({ owner, repo, issue_number: number, body });
		dashboardUrl = data.html_url;
	} else if (existing.body !== body) {
		await github.rest.issues.updateComment({ owner, repo, comment_id: existing.id, body });
	}

	if (drafted) {
		await github.rest.issues.createComment({
			owner, repo, issue_number: number,
			body: `Converted to draft because these checks fail: ${decision.failing.filter(r => r.draftOnFail).map(r => `**${r.title}**`).join(', ')}. The [checklist](${dashboardUrl}) says how to fix them; then click **Ready for review**.`,
		});
	}

	await respondToCommands();

	await setStatus(decision.state, decision.description, dashboardUrl);
	core.info(`#${number}: ${decision.state} - ${decision.description}`);
	return { results, decision, drafted, draftError, state };
}

/**
 * Entry point for actions/github-script.
 * Env: PR_INTAKE_ENFORCE ('true' to convert PRs to draft), PR_INTAKE_BOT_LOGIN (optional, when the token is not a bot), PR_NUMBER (workflow_dispatch).
 */
async function run({ github, context, core, env = process.env, overrides = {} }) {
	const options = {
		config: defaultConfig,
		checks: CHECKS,
		commands: COMMANDS,
		enforce: env.PR_INTAKE_ENFORCE === 'true',
		botLogin: env.PR_INTAKE_BOT_LOGIN || null,
		sleep: ms => new Promise(resolve => setTimeout(resolve, ms)),
		now: new Date().toISOString(),
		...overrides,
	};
	const numbers = await resolvePullNumbers({ github, context, env });
	const outcomes = [];
	for (const number of numbers) {
		outcomes.push(await processPull({ github, context, core, number, options }));
	}
	return outcomes;
}

module.exports = { run, resolvePullNumbers, buildContext, isExempt };
