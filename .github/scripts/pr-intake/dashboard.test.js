'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { run, resolvePullNumbers } = require('./dashboard');
const { DASHBOARD_MARKER, parseState } = require('./state');

const GOOD_BODY = '**GitHub Issue:** closes #1\n\n## PR Type:\n- [x] 🐞 Bugfix\n';

function makePr(overrides = {}) {
	return {
		number: 7,
		node_id: 'PR_node',
		state: 'open',
		draft: false,
		title: 'fix: Something',
		body: GOOD_BODY,
		user: { login: 'alice', type: 'User' },
		author_association: 'CONTRIBUTOR',
		base: { ref: 'master' },
		head: { sha: 'abc123', repo: { full_name: 'alice/uno' } },
		mergeable: true,
		mergeable_state: 'clean',
		labels: [],
		...overrides,
	};
}

const AZURE = { slug: 'azure-pipelines' };
const DOCS_RUN = { name: 'Uno.UI - docs', app: AZURE, status: 'completed', conclusion: 'neutral' };

/** The check runs Azure Pipelines reports: CI as given, and docs filtered out by its paths. */
function ciRuns(ci) {
	return [{ name: 'Uno.UI - CI', app: AZURE, ...ci }, DOCS_RUN];
}

/** Minimal Octokit stand-in that records writes. */
function fakeGitHub({ pr = makePr(), files = ['src/a.cs', 'src/Uno.UI.RuntimeTests/T.cs'], checkRuns = ciRuns({ status: 'completed', conclusion: 'success' }), comments = [], permission = 'read', openPulls = [], searchItems = [], graphqlError = null } = {}) {
	const calls = { statuses: [], created: [], updated: [], reactions: [], graphql: [] };
	let nextId = 100;
	const commentList = comments.map(c => ({ ...c }));
	const github = {
		calls,
		comments: commentList,
		paginate: async (fn, params) => fn(params, true),
		graphql: async (query, vars) => {
			if (graphqlError) {
				throw new Error(graphqlError);
			}
			calls.graphql.push(vars);
			return {};
		},
		request: async route => {
			assert.equal(route, 'GET /search/issues');
			return { data: { items: searchItems } };
		},
		rest: {
			pulls: {
				get: async () => ({ data: pr }),
				listFiles: () => files.map(f => typeof f === 'string' ? { filename: f, status: 'modified', patch: '' } : f),
				list: async () => ({ data: openPulls }),
			},
			checks: { listForRef: () => checkRuns.map((r, i) => ({ id: i + 1, html_url: `https://ci/${i}`, started_at: '2026-12-01T00:00:00Z', ...r })) },
			issues: {
				listComments: () => commentList,
				createComment: async ({ body }) => {
					const c = { id: nextId++, body, user: { login: 'github-actions[bot]', type: 'Bot' }, html_url: `https://gh/c/${nextId}` };
					commentList.push(c);
					calls.created.push(body);
					return { data: c };
				},
				updateComment: async ({ comment_id, body }) => {
					commentList.find(c => c.id === comment_id).body = body;
					calls.updated.push(body);
					return { data: {} };
				},
			},
			repos: {
				createCommitStatus: async s => { calls.statuses.push(s); },
				getCollaboratorPermissionLevel: async () => ({ data: { permission } }),
				getContent: async () => { throw new Error('404'); },
			},
			reactions: { createForIssueComment: async r => { calls.reactions.push(r.content); } },
		},
	};
	return github;
}

const core = { info() { }, warning() { } };
const repo = { owner: 'unoplatform', repo: 'uno' };
const prEvent = pr => ({ eventName: 'pull_request_target', repo, payload: { pull_request: pr } });
/** Same as the workflow: resolve the PRs of the event, then one run per PR. */
async function runWith(github, context, env = {}) {
	const outcomes = [];
	for (const number of await resolvePullNumbers({ github, context, env })) {
		outcomes.push(await run({ github, context, core, env: { ...env, PR_NUMBER: String(number) }, overrides: { sleep: async () => { }, now: '2026-12-02T00:00:00Z' } }));
	}
	return outcomes;
}

test('a passing PR gets a dashboard comment and a success status', async () => {
	const pr = makePr();
	const github = fakeGitHub({ pr });
	await runWith(github, prEvent(pr));
	assert.equal(github.calls.created.length, 1);
	assert.ok(github.calls.created[0].startsWith(DASHBOARD_MARKER));
	assert.equal(github.calls.statuses.at(-1).state, 'success');
	assert.equal(github.calls.statuses.at(-1).context, 'pr-intake');
	assert.equal(github.calls.statuses.at(-1).sha, 'abc123');
	assert.equal(github.calls.graphql.length, 0);
});

test('re-running updates the existing comment instead of adding one', async () => {
	const pr = makePr();
	const github = fakeGitHub({ pr });
	await runWith(github, prEvent(pr));
	pr.title = 'not conventional';
	await runWith(github, prEvent(pr));
	assert.equal(github.calls.created.length, 1);
	assert.equal(github.calls.updated.length, 1);
	assert.match(github.calls.updated[0], /❌ \| Conventional Commit title/);
});

test('an unchanged dashboard is not rewritten', async () => {
	const pr = makePr();
	const github = fakeGitHub({ pr });
	await runWith(github, prEvent(pr));
	await runWith(github, prEvent(pr));
	assert.equal(github.calls.updated.length, 0);
});

test('dry run: failing PR is not drafted', async () => {
	const pr = makePr({ title: 'bad title' });
	const github = fakeGitHub({ pr });
	await runWith(github, prEvent(pr));
	assert.equal(github.calls.graphql.length, 0);
	assert.equal(github.calls.statuses.at(-1).state, 'failure');
	assert.match(github.calls.created[0], /Dry run/);
});

test('enforced: failing PR is converted to draft with an explanation', async () => {
	const pr = makePr({ title: 'bad title' });
	const github = fakeGitHub({ pr });
	await runWith(github, prEvent(pr), { PR_INTAKE_ENFORCE: 'true' });
	assert.deepEqual(github.calls.graphql, [{ id: 'PR_node' }]);
	assert.equal(github.calls.created.length, 2);
	assert.match(github.calls.created[1], /Converted to draft because these checks fail: \*\*Conventional Commit title\*\*/);
});

test('enforced: CI failure alone does not draft, pending CI does not fail', async () => {
	const red = fakeGitHub({ checkRuns: ciRuns({ status: 'completed', conclusion: 'failure' }) });
	await runWith(red, prEvent(makePr()), { PR_INTAKE_ENFORCE: 'true' });
	assert.equal(red.calls.graphql.length, 0);
	assert.equal(red.calls.statuses.at(-1).state, 'failure');

	const running = fakeGitHub({ checkRuns: ciRuns({ status: 'in_progress', conclusion: null }) });
	await runWith(running, prEvent(makePr()), { PR_INTAKE_ENFORCE: 'true' });
	assert.equal(running.calls.graphql.length, 0);
	assert.equal(running.calls.statuses.at(-1).state, 'pending');
});

test('a check run with the CI name from another app does not count as CI', async () => {
	const forged = { name: 'Uno.UI - CI', app: { slug: 'github-actions' }, status: 'completed', conclusion: 'success', started_at: '2026-12-02T00:00:00Z' };
	const notStarted = fakeGitHub({ checkRuns: [forged, DOCS_RUN] });
	await runWith(notStarted, prEvent(makePr()));
	assert.equal(notStarted.calls.statuses.at(-1).state, 'pending');

	const red = fakeGitHub({ checkRuns: [forged, ...ciRuns({ status: 'completed', conclusion: 'failure' })] });
	await runWith(red, prEvent(makePr()));
	assert.equal(red.calls.statuses.at(-1).state, 'failure');
});

test('public API in a file that cannot be read keeps the docs check pending', async () => {
	const files = [{ filename: 'src/Uno.UI/Api.cs', status: 'modified', patch: '+	public static bool NewFlag { get; set; }' }, 'src/Uno.UI.RuntimeTests/T.cs'];
	const github = fakeGitHub({ files });
	const [outcome] = await runWith(github, prEvent(makePr()));
	assert.equal(outcome.results.find(r => r.id === 'public-api-docs').status, 'pending');
});

test('a file whose diff GitHub leaves out keeps the docs check pending', async () => {
	const files = [{ filename: 'src/Uno.UI/Api.cs', status: 'modified', additions: 9000 }, 'src/Uno.UI.RuntimeTests/T.cs'];
	const github = fakeGitHub({ files });
	const [outcome] = await runWith(github, prEvent(makePr()));
	assert.equal(outcome.results.find(r => r.id === 'public-api-docs').status, 'pending');
});

test('enforced: drafts are not converted again', async () => {
	const pr = makePr({ title: 'bad title', draft: true });
	const github = fakeGitHub({ pr });
	await runWith(github, prEvent(pr), { PR_INTAKE_ENFORCE: 'true' });
	assert.equal(github.calls.graphql.length, 0);
});

test('a failing draft conversion is reported on the dashboard', async () => {
	const pr = makePr({ title: 'bad title' });
	const github = fakeGitHub({ pr, graphqlError: 'Resource not accessible by integration' });
	await runWith(github, prEvent(pr), { PR_INTAKE_ENFORCE: 'true' });
	assert.match(github.calls.created[0], /converting it failed: Resource not accessible/);
	assert.equal(github.calls.created.length, 1);
});

test('bot PRs are exempt but still get a success status', async () => {
	const pr = makePr({ title: 'Bump x', body: '', user: { login: 'dependabot[bot]', type: 'Bot' } });
	const github = fakeGitHub({ pr });
	await runWith(github, prEvent(pr));
	assert.equal(github.calls.created.length, 0);
	assert.equal(github.calls.statuses.at(-1).state, 'success');
});

test('closed PRs are skipped', async () => {
	const pr = makePr({ state: 'closed' });
	const github = fakeGitHub({ pr });
	await runWith(github, prEvent(pr));
	assert.equal(github.calls.statuses.length, 0);
});

function commentEvent(body, login = 'alice') {
	return { eventName: 'issue_comment', repo, payload: { issue: { number: 7, pull_request: {} }, comment: { id: 55, body, user: { login, type: 'User' } } } };
}

test('the author can waive a check; the waiver is stored and shown', async () => {
	const pr = makePr({ body: '## PR Type:\n- [x] 🐞 Bugfix\n' });
	const github = fakeGitHub({ pr });
	await runWith(github, prEvent(pr));
	assert.equal(github.calls.statuses.at(-1).state, 'failure');

	await runWith(github, commentEvent('/intake ignore "Issue linked" "Tracked internally"'));
	const dashboard = github.comments.find(c => c.body.includes(DASHBOARD_MARKER));
	assert.equal(parseState(dashboard.body).waivers['issue-linked'].reason, 'Tracked internally');
	assert.match(dashboard.body, /🙈 \| Issue linked \| Ignored by `alice`: Tracked internally/);
	assert.deepEqual(github.calls.reactions, ['+1']);
	assert.equal(github.calls.statuses.at(-1).state, 'success');

	await runWith(github, prEvent(pr));
	assert.equal(github.calls.statuses.at(-1).state, 'success', 'waiver survives later events');
});

test('a stranger cannot waive, and gets no reply to spam the PR with', async () => {
	const pr = makePr({ body: '## PR Type:\n- [x] 🐞 Bugfix\n' });
	const github = fakeGitHub({ pr });
	await runWith(github, commentEvent('/intake ignore "Issue linked" "nah"', 'mallory'));
	const dashboard = github.comments.find(c => c.body.includes(DASHBOARD_MARKER));
	assert.deepEqual(parseState(dashboard.body).waivers, {});
	assert.equal(github.calls.created.length, 1, 'only the dashboard');
	assert.deepEqual(github.calls.reactions, []);
	assert.equal(github.calls.statuses.at(-1).state, 'failure');
});

test('the author gets a reply to a wrong command', async () => {
	const github = fakeGitHub();
	await runWith(github, commentEvent('/intake ignore "nope" "x"'));
	assert.ok(github.calls.created.some(b => /Unknown check/.test(b)));
});

test('a command whose own run was replaced in the queue is handled by the next run, once', async () => {
	const pr = makePr({ body: '## PR Type:\n- [x] 🐞 Bugfix\n' });
	const github = fakeGitHub({ pr });
	await runWith(github, prEvent(pr));
	github.comments.push({ id: 500, body: '/intake ignore "Issue linked" "Tracked internally"', user: { login: 'alice', type: 'User' } });
	const ciDone = { eventName: 'check_run', repo, payload: { check_run: { name: 'Uno.UI - CI', head_sha: 'abc123', pull_requests: [{ number: 7 }] } } };
	await runWith(github, ciDone);
	assert.equal(github.calls.statuses.at(-1).state, 'success');

	github.comments.push({ id: 501, body: '/intake unignore "Issue linked"', user: { login: 'alice', type: 'User' } });
	await runWith(github, ciDone);
	await runWith(github, prEvent(pr));
	assert.equal(github.calls.statuses.at(-1).state, 'failure', 'the old ignore is not applied again');
	assert.deepEqual(github.calls.reactions, ['+1', '+1']);
});

test('a maintainer can waive on someone else\'s PR', async () => {
	const pr = makePr({ body: '## PR Type:\n- [x] 🐞 Bugfix\n' });
	const github = fakeGitHub({ pr, permission: 'maintain' });
	await runWith(github, commentEvent('/intake ignore issue-linked "ok"', 'maintainer'));
	assert.equal(github.calls.statuses.at(-1).state, 'success');
});

test('a forged dashboard comment from a user is ignored', async () => {
	const { serializeState } = require('./state');
	const forged = { id: 1, user: { login: 'mallory', type: 'User' }, body: `${DASHBOARD_MARKER}\n${serializeState({ version: 1, waivers: { 'issue-linked': { reason: 'x', by: 'y', at: 'z' } } })}` };
	const pr = makePr({ body: '## PR Type:\n- [x] 🐞 Bugfix\n' });
	const github = fakeGitHub({ pr, comments: [forged] });
	await runWith(github, prEvent(pr));
	assert.equal(github.calls.statuses.at(-1).state, 'failure');
	assert.equal(github.calls.created.length, 1);
});

/** A comment with the dashboard marker and a waiver for the failing check. */
function dashboardBy(login, type) {
	const { serializeState } = require('./state');
	return { id: 1, user: { login, type }, body: `${DASHBOARD_MARKER}\n${serializeState({ version: 1, waivers: { 'issue-linked': { reason: 'x', by: 'y', at: 'z' } } })}` };
}

test('a forged dashboard comment from another bot is ignored', async () => {
	const pr = makePr({ body: '## PR Type:\n- [x] 🐞 Bugfix\n' });
	const github = fakeGitHub({ pr, comments: [dashboardBy('other-app[bot]', 'Bot')] });
	await runWith(github, prEvent(pr));
	assert.equal(github.calls.statuses.at(-1).state, 'failure');
	assert.equal(github.calls.created.length, 1);
	assert.equal(github.calls.updated.length, 0);
});

test('with its own token, only comments of PR_INTAKE_BOT_LOGIN are trusted', async () => {
	const env = { PR_INTAKE_CUSTOM_TOKEN: 'true', PR_INTAKE_BOT_LOGIN: 'intake-app[bot]' };
	const pr = makePr({ body: '## PR Type:\n- [x] 🐞 Bugfix\n' });
	const own = fakeGitHub({ pr, comments: [dashboardBy('intake-app[bot]', 'Bot')] });
	await runWith(own, prEvent(pr), env);
	assert.equal(own.calls.statuses.at(-1).state, 'success');

	const other = fakeGitHub({ pr, comments: [dashboardBy('github-actions[bot]', 'Bot')] });
	await runWith(other, prEvent(pr), env);
	assert.equal(other.calls.statuses.at(-1).state, 'failure');
});

test('its own token without PR_INTAKE_BOT_LOGIN stops the run before it writes', async () => {
	const pr = makePr();
	const github = fakeGitHub({ pr });
	await assert.rejects(runWith(github, prEvent(pr), { PR_INTAKE_CUSTOM_TOKEN: 'true' }), /PR_INTAKE_BOT_LOGIN/);
	assert.equal(github.calls.created.length, 0);
	assert.equal(github.calls.statuses.length, 0);
});

test('check_run: refreshes an existing dashboard, never creates one', async () => {
	const pr = makePr();
	const event = { eventName: 'check_run', repo, payload: { check_run: { name: 'Uno.UI - CI', head_sha: 'abc123', pull_requests: [{ number: 7, base: { repo: { full_name: 'unoplatform/uno' } } }] } } };
	const fresh = fakeGitHub({ pr });
	await runWith(fresh, event);
	assert.equal(fresh.calls.created.length, 0);
	assert.equal(fresh.calls.statuses.length, 0);

	const github = fakeGitHub({ pr, checkRuns: ciRuns({ status: 'in_progress', conclusion: null }) });
	await runWith(github, prEvent(pr));
	assert.equal(github.calls.statuses.at(-1).state, 'pending');
	github.rest.checks.listForRef = () => ciRuns({ status: 'completed', conclusion: 'success' });
	await runWith(github, event);
	assert.equal(github.calls.statuses.at(-1).state, 'success');
});

test('a queued CI re-run replaces the earlier success', async () => {
	const pr = makePr();
	const github = fakeGitHub({ pr });
	await runWith(github, prEvent(pr));
	assert.equal(github.calls.statuses.at(-1).state, 'success');

	const runs = [
		{ id: 1, name: 'Uno.UI - CI', app: AZURE, status: 'completed', conclusion: 'success', started_at: '2026-12-01T00:00:00Z' },
		{ id: 2, name: 'Uno.UI - CI', app: AZURE, status: 'queued', conclusion: null, started_at: null },
		DOCS_RUN,
	];
	const event = { eventName: 'check_run', repo, payload: { action: 'created', check_run: { name: 'Uno.UI - CI', head_sha: 'abc123', pull_requests: [{ number: 7 }] } } };
	for (const order of [runs, [...runs].reverse()]) {
		github.rest.checks.listForRef = () => order;
		await runWith(github, event);
		assert.equal(github.calls.statuses.at(-1).state, 'pending');
	}
});

test('a reaction or reply that fails does not hold back the status', async () => {
	const pr = makePr({ body: '## PR Type:\n- [x] 🐞 Bugfix\n' });
	const github = fakeGitHub({ pr });
	await runWith(github, prEvent(pr));
	await runWith(github, commentEvent('/intake ignore "Issue linked" "Tracked internally"'));
	assert.equal(github.calls.statuses.at(-1).state, 'success');

	github.rest.reactions.createForIssueComment = async () => { throw new Error('Not Found'); };
	const createComment = github.rest.issues.createComment;
	github.rest.issues.createComment = async () => { throw new Error('Locked'); };
	github.comments.push(
		{ id: 500, body: '/intake unignore "Issue linked"', user: { login: 'alice', type: 'User' } },
		{ id: 501, body: '/intake ignore "nope" "x"', user: { login: 'alice', type: 'User' } },
	);
	await runWith(github, prEvent(pr));
	github.rest.issues.createComment = createComment;
	assert.equal(github.calls.statuses.at(-1).state, 'failure');
});

test('a draft explanation that fails does not hold back the status', async () => {
	const pr = makePr();
	const github = fakeGitHub({ pr });
	await runWith(github, prEvent(pr));
	pr.title = 'bad title';
	github.rest.issues.createComment = async () => { throw new Error('Locked'); };
	await runWith(github, prEvent(pr), { PR_INTAKE_ENFORCE: 'true' }).catch(() => { });
	assert.equal(github.calls.statuses.at(-1).state, 'failure');
});

test('check_run on a fork PR finds the PR by head SHA', async () => {
	const pr = makePr();
	const github = fakeGitHub({ pr, searchItems: [{ number: 7 }] });
	await runWith(github, prEvent(pr));
	assert.deepEqual(await resolvePullNumbers({ github, env: {}, context: { eventName: 'check_run', repo, payload: { check_run: { head_sha: 'other', pull_requests: [] } } } }), [], 'a PR that only mentions the SHA');
	const event = { eventName: 'check_run', repo, payload: { check_run: { name: 'Uno.UI - CI', head_sha: 'abc123', pull_requests: [] } } };
	const outcomes = await runWith(github, event);
	assert.equal(outcomes.length, 1);
});

test('a PR number that is not a number is rejected', async () => {
	await assert.rejects(runWith(fakeGitHub(), { eventName: 'workflow_dispatch', repo, payload: {} }, { PR_NUMBER: '7; x' }), /PR number/);
});

test('stacked PRs pass the target-branch check', async () => {
	const pr = makePr({ base: { ref: 'dev/mazi/base' } });
	const github = fakeGitHub({ pr, openPulls: [{ number: 6 }] });
	const [outcome] = await runWith(github, prEvent(pr));
	assert.equal(outcome.results.find(r => r.id === 'target-branch').status, 'pass');
});
