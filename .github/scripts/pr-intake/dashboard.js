'use strict';

const defaultConfig = require('./config');
const { CHECKS } = require('./checks');
const { summarizeCi } = require('./checks/ci');
const { COMMANDS, parseCommands, applyCommands } = require('./commands');
const { evaluateChecks, decide } = require('./engine');
const { parsePrType } = require('./pr-type');
const { renderDashboard, renderCommandReply } = require('./render');
const { parseState, isDashboardComment } = require('./state');

const WRITE_ACCESS = new Set(['admin', 'maintain', 'write']);

function isExempt(user, config) {
	return user?.type === 'Bot' || config.exemptAuthors.includes(user?.login);
}

function parsePullNumber(value) {
	if (!/^[1-9]\d*$/.test(value ?? '')) {
		throw new Error(`Not a PR number: ${value}`);
	}
	return Number(value);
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
		case 'check_run': {
			const linked = (payload.check_run.pull_requests ?? [])
				.filter(p => p.base?.repo?.full_name === `${owner}/${repo}` || !p.base?.repo)
				.map(p => p.number);
			if (linked.length > 0) {
				return linked;
			}
			// Fork PRs are not listed on the check run; find them by head SHA.
			const { data } = await github.request('GET /search/issues', {
				q: `repo:${owner}/${repo} is:pr is:open ${payload.check_run.head_sha}`,
				per_page: 10,
			});
			// Search also finds PRs that only mention the SHA.
			const heads = await Promise.all(data.items.map(i => github.rest.pulls.get({ owner, repo, pull_number: i.number })));
			return heads.filter(({ data: pr }) => pr.head.sha === payload.check_run.head_sha).map(({ data: pr }) => pr.number);
		}
		case 'workflow_dispatch':
			return [parsePullNumber(env.PR_NUMBER)];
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
		// Per app, so a run with the same name from another app can't hide the real one.
		const key = `${run.app?.slug}/${run.name}`;
		const seen = byName.get(key);
		// Ids grow with every run; a queued re-run may not have a start time yet.
		if (!seen || run.id > seen.id) {
			byName.set(key, run);
		}
	}
	return [...byName.values()].map(r => ({ name: r.name, app: r.app?.slug, status: r.status, conclusion: r.conclusion, url: r.html_url, started_at: r.started_at }));
}

async function findStackParent({ github, owner, repo, baseRef }) {
	const { data } = await github.rest.pulls.list({ owner, repo, state: 'open', head: `${owner}:${baseRef}`, per_page: 1 });
	return data[0] ? { number: data[0].number } : null;
}

function fileContentLoader({ github, owner, repo, ref }) {
	const cache = new Map();
	return async path => {
		if (!cache.has(path)) {
			cache.set(path, (async () => {
				try {
					const { data } = await github.rest.repos.getContent({ owner, repo, path, ref });
					return data.type === 'file' ? Buffer.from(data.content, 'base64').toString('utf8') : null;
				} catch {
					return null;
				}
			})());
		}
		return cache.get(path);
	};
}

async function actorAccess({ github, owner, repo, login, pr }) {
	let isWriter = false;
	try {
		const { data } = await github.rest.repos.getCollaboratorPermissionLevel({ owner, repo, username: login });
		isWriter = WRITE_ACCESS.has(data.permission);
	} catch {
		isWriter = false;
	}
	return { isAuthor: login === pr.user.login, isWriter };
}

async function convertToDraft({ github, pr }) {
	await github.graphql(
		'mutation($id: ID!) { convertPullRequestToDraft(input: { pullRequestId: $id }) { pullRequest { isDraft } } }',
		{ id: pr.node_id },
	);
}

/**
 * Comments with commands that no run has handled yet, oldest first. Not just the triggering one: GitHub keeps
 * a single queued run per concurrency group, so the run of an earlier comment may have been replaced.
 */
function unhandledCommands({ comments, state, context, botLogin, trigger }) {
	const own = context.eventName === 'issue_comment' ? [context.payload.comment] : [];
	const byId = new Map([...own, ...comments].map(c => [c.id, c]));
	return [...byId.values()]
		.filter(c => c.id > (state.lastCommandId ?? 0) && c.user?.type !== 'Bot' && c.user?.login !== botLogin)
		.sort((a, b) => a.id - b.id)
		.map(c => ({ comment: c, parsed: parseCommands(c.body, trigger) }))
		.filter(c => c.parsed.length > 0);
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
		ci: summarizeCi(checkRuns.filter(r => r.app === config.ciAppSlug), config.ciCheckNames),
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
	const pr = await getPull({ github, owner, repo, number, sleep });
	if (pr.state !== 'open') {
		core.info(`#${number} is ${pr.state}, skipping.`);
		return null;
	}

	const setStatus = (state, description, targetUrl) => github.rest.repos.createCommitStatus({
		owner, repo, sha: pr.head.sha, state, description, context: config.statusContext, target_url: targetUrl,
	});

	if (isExempt(pr.user, config)) {
		await setStatus('success', 'Automated PR, intake checks skipped');
		return { exempt: true };
	}

	const comments = await github.paginate(github.rest.issues.listComments, { owner, repo, issue_number: number, per_page: 100 });
	const existing = comments.find(c => isDashboardComment(c, botLogin));
	const state = parseState(existing?.body);

	// The PR event creates the dashboard; a CI run only refreshes it.
	if (!existing && context.eventName === 'check_run') {
		core.info(`#${number} has no dashboard yet, skipping.`);
		return null;
	}

	const handled = [];
	for (const { comment, parsed } of unhandledCommands({ comments, state, context, botLogin, trigger: config.commandTrigger })) {
		const actor = comment.user.login;
		const access = await actorAccess({ github, owner, repo, login: actor, pr });
		const outcomes = applyCommands(parsed, { commands, checks, state, actor, actorAccess: access, now, trigger: config.commandTrigger });
		state.lastCommandId = comment.id;
		handled.push({ comment, outcomes, known: access.isAuthor || access.isWriter });
	}

	const ctx = await buildContext({ github, owner, repo, pr, config });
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

	// Before the comments and reactions below, so that none of them can hold it back.
	await setStatus(decision.state, decision.description, dashboardUrl);
	core.info(`#${number}: ${decision.state} - ${decision.description}`);

	if (drafted) {
		await github.rest.issues.createComment({
			owner, repo, issue_number: number,
			body: `Converted to draft because these checks fail: ${decision.failing.filter(r => r.draftOnFail).map(r => `**${r.title}**`).join(', ')}. See the [checklist](${dashboardUrl}); click **Ready for review** once they pass.`,
		});
	}

	for (const { comment, outcomes, known } of handled) {
		try {
			if (outcomes.every(o => o.ok)) {
				await github.rest.reactions.createForIssueComment({ owner, repo, comment_id: comment.id, content: '+1' });
			} else if (known) {
				// Anyone can comment, so others get no reply: the bot must not amplify spam.
				await github.rest.issues.createComment({ owner, repo, issue_number: number, body: renderCommandReply(outcomes, config.commandTrigger) });
			}
		} catch (err) {
			// The command is already applied; its comment may have been deleted since.
			core.warning(`Could not answer comment ${comment.id} on #${number}: ${err.message}`);
		}
	}

	return { results, decision, drafted, draftError, state };
}

/** The login that the dashboard comment is posted with. */
function resolveBotLogin(env) {
	if (env.PR_INTAKE_CUSTOM_TOKEN !== 'true') {
		return 'github-actions[bot]';
	}
	if (!env.PR_INTAKE_BOT_LOGIN) {
		throw new Error('PR_INTAKE_TOKEN is set, so PR_INTAKE_BOT_LOGIN must be the login it posts with.');
	}
	return env.PR_INTAKE_BOT_LOGIN;
}

/**
 * Entry point for actions/github-script; handles one PR. Two runs for the same PR must not overlap, since the
 * dashboard comment holds the state: the workflow serializes them.
 * Env: PR_NUMBER, PR_INTAKE_ENFORCE ('true' to convert PRs to draft), PR_INTAKE_CUSTOM_TOKEN ('true' when the token is not
 * GITHUB_TOKEN), PR_INTAKE_BOT_LOGIN (the login of that token).
 */
async function run({ github, context, core, env = process.env, overrides = {} }) {
	const options = {
		config: defaultConfig,
		checks: CHECKS,
		commands: COMMANDS,
		enforce: env.PR_INTAKE_ENFORCE === 'true',
		botLogin: resolveBotLogin(env),
		sleep: ms => new Promise(resolve => setTimeout(resolve, ms)),
		now: new Date().toISOString(),
		...overrides,
	};
	return processPull({ github, context, core, number: parsePullNumber(env.PR_NUMBER), options });
}

module.exports = { run, resolvePullNumbers, buildContext, isExempt };
