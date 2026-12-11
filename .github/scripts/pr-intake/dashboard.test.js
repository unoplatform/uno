'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { run } = require('./dashboard');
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

/** Minimal Octokit stand-in that records writes. */
function fakeGitHub({ pr = makePr(), files = ['src/a.cs', 'src/Uno.UI.RuntimeTests/T.cs'], checkRuns = [{ name: 'Uno.UI - CI', status: 'completed', conclusion: 'success' }], comments = [], permission = 'read', openPulls = [], searchItems = [], graphqlError = null, readyPulls = [], reviews = [], timeline = [] } = {}) {
	const calls = { statuses: [], created: [], updated: [], reactions: [], graphql: [] };
	let nextId = 100;
	const commentList = comments.map(c => ({ ...c }));
	const github = {
		calls,
		comments: commentList,
		paginate: async (fn, params) => fn(params, true),
		graphql: async (query, vars) => {
			if (query.includes('search(')) {
				return { search: { issueCount: readyPulls.length, nodes: readyPulls.map(n => ({ number: n, url: `https://github.com/unoplatform/uno/pull/${n}`, isDraft: false, baseRefName: 'master' })) } };
			}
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
				listReviews: () => reviews,
			},
			checks: { listForRef: () => checkRuns.map((r, i) => ({ html_url: `https://ci/${i}`, started_at: '2026-12-01T00:00:00Z', ...r })) },
			issues: {
				listComments: () => commentList,
				listEventsForTimeline: () => timeline,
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
const runWith = (github, context, env = {}) => run({ github, context, core, env, overrides: { sleep: async () => { }, now: '2026-12-02T00:00:00Z' } });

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
	const red = fakeGitHub({ checkRuns: [{ name: 'Uno.UI - CI', status: 'completed', conclusion: 'failure' }] });
	await runWith(red, prEvent(makePr()), { PR_INTAKE_ENFORCE: 'true' });
	assert.equal(red.calls.graphql.length, 0);
	assert.equal(red.calls.statuses.at(-1).state, 'failure');

	const running = fakeGitHub({ checkRuns: [{ name: 'Uno.UI - CI', status: 'in_progress', conclusion: null }] });
	await runWith(running, prEvent(makePr()), { PR_INTAKE_ENFORCE: 'true' });
	assert.equal(running.calls.graphql.length, 0);
	assert.equal(running.calls.statuses.at(-1).state, 'pending');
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

test('a stranger cannot waive; they get a reply', async () => {
	const pr = makePr({ body: '## PR Type:\n- [x] 🐞 Bugfix\n' });
	const github = fakeGitHub({ pr });
	await runWith(github, commentEvent('/intake ignore "Issue linked" "nah"', 'mallory'));
	const dashboard = github.comments.find(c => c.body.includes(DASHBOARD_MARKER));
	assert.deepEqual(parseState(dashboard.body).waivers, {});
	assert.ok(github.calls.created.some(b => /Only the PR author or a maintainer/.test(b)));
	assert.equal(github.calls.statuses.at(-1).state, 'failure');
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

test('check_run: refreshes an existing dashboard, never creates one', async () => {
	const pr = makePr();
	const event = { eventName: 'check_run', repo, payload: { check_run: { name: 'Uno.UI - CI', head_sha: 'abc123', pull_requests: [{ number: 7, base: { repo: { full_name: 'unoplatform/uno' } } }] } } };
	const fresh = fakeGitHub({ pr });
	await runWith(fresh, event);
	assert.equal(fresh.calls.created.length, 0);
	assert.equal(fresh.calls.statuses.length, 0);

	const github = fakeGitHub({ pr, checkRuns: [{ name: 'Uno.UI - CI', status: 'in_progress', conclusion: null }] });
	await runWith(github, prEvent(pr));
	assert.equal(github.calls.statuses.at(-1).state, 'pending');
	github.rest.checks.listForRef = () => [{ name: 'Uno.UI - CI', status: 'completed', conclusion: 'success' }];
	await runWith(github, event);
	assert.equal(github.calls.statuses.at(-1).state, 'success');
});

test('check_run on a fork PR finds the PR by head SHA', async () => {
	const pr = makePr();
	const github = fakeGitHub({ pr, searchItems: [{ number: 7 }] });
	await runWith(github, prEvent(pr));
	const event = { eventName: 'check_run', repo, payload: { check_run: { name: 'Uno.UI - CI', head_sha: 'abc123', pull_requests: [] } } };
	const outcomes = await runWith(github, event);
	assert.equal(outcomes.length, 1);
});

test('stacked PRs pass the target-branch check', async () => {
	const pr = makePr({ base: { ref: 'dev/mazi/base' } });
	const github = fakeGitHub({ pr, openPulls: [{ number: 6 }] });
	const [outcome] = await runWith(github, prEvent(pr));
	assert.equal(outcome.results.find(r => r.id === 'target-branch').status, 'pass');
});

test('enforced: a PR past the author cap is drafted, bots are not counted', async () => {
	const pr = makePr({ number: 99 });
	const github = fakeGitHub({ pr, readyPulls: [1, 2, 3, 4, 5, 6, 7, 8, 9, 10] });
	const [outcome] = await runWith(github, prEvent(pr), { PR_INTAKE_ENFORCE: 'true' });
	assert.equal(outcome.results.find(r => r.id === 'author-cap').status, 'fail');
	assert.deepEqual(github.calls.graphql, [{ id: 'PR_node' }]);
	assert.match(github.calls.created[1], /\*\*Ready PRs per author\*\*/);

	const bot = makePr({ user: { login: 'dependabot[bot]', type: 'Bot' } });
	const botGitHub = fakeGitHub({ pr: bot, readyPulls: [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11] });
	await runWith(botGitHub, prEvent(bot), { PR_INTAKE_ENFORCE: 'true' });
	assert.equal(botGitHub.calls.graphql.length, 0);
});

const CHANGES_REQUESTED = [{ user: { login: 'bob', type: 'User' }, state: 'CHANGES_REQUESTED', submitted_at: '2026-12-01T00:00:00Z' }];

test('workflow_run from the review relay refreshes the PR found by head SHA and drafts it', async () => {
	const pr = makePr();
	const github = fakeGitHub({ pr, searchItems: [{ number: 7 }] });
	await runWith(github, prEvent(pr), { PR_INTAKE_ENFORCE: 'true' });
	assert.equal(github.calls.graphql.length, 0);

	github.rest.pulls.listReviews = () => CHANGES_REQUESTED;
	const relay = { eventName: 'workflow_run', repo, payload: { workflow_run: { event: 'pull_request_review', head_sha: 'abc123', pull_requests: [] } } };
	const [outcome] = await runWith(github, relay, { PR_INTAKE_ENFORCE: 'true' });
	assert.equal(outcome.results.find(r => r.id === 'changes-requested').status, 'fail');
	assert.deepEqual(github.calls.graphql, [{ id: 'PR_node' }]);
	assert.match(github.calls.created.at(-1), /\*\*Changes requested\*\*/);
	assert.match(github.calls.created.at(-1), /Ready for review/);
});

test('workflow_run with a listed PR uses it; without a dashboard it does nothing', async () => {
	const pr = makePr();
	const github = fakeGitHub({ pr, reviews: CHANGES_REQUESTED });
	const relay = { eventName: 'workflow_run', repo, payload: { workflow_run: { event: 'pull_request_review', head_sha: 'abc123', pull_requests: [{ number: 7, base: { repo: { full_name: 'unoplatform/uno' } } }] } } };
	const outcomes = await runWith(github, relay, { PR_INTAKE_ENFORCE: 'true' });
	assert.deepEqual(outcomes, [null]);
	assert.equal(github.calls.created.length, 0);
});

test('marking the PR ready again after a changes-requested review does not re-draft it', async () => {
	const pr = makePr({ draft: false });
	const github = fakeGitHub({ pr, reviews: CHANGES_REQUESTED });
	const ready = { eventName: 'pull_request_target', repo, payload: { action: 'ready_for_review', pull_request: pr } };
	const [outcome] = await runWith(github, ready, { PR_INTAKE_ENFORCE: 'true' });
	assert.equal(outcome.results.find(r => r.id === 'changes-requested').status, 'pass');
	assert.equal(github.calls.graphql.length, 0);
});

test('enforced: a large PR without design approval is drafted; the PR label lets it through', async () => {
	const files = [{ filename: 'src/Uno.UI/Big.cs', status: 'modified', additions: 1500, deletions: 0, patch: '' }, 'src/Uno.UI.RuntimeTests/T.cs'];
	const pr = makePr();
	const github = fakeGitHub({ pr, files });
	github.rest.issues.get = async () => ({ data: { labels: [{ name: 'kind/bug' }] } });
	const [outcome] = await runWith(github, prEvent(pr), { PR_INTAKE_ENFORCE: 'true' });
	assert.equal(outcome.results.find(r => r.id === 'design-gate').status, 'fail');
	assert.deepEqual(github.calls.graphql, [{ id: 'PR_node' }]);

	const labelled = makePr({ labels: [{ name: 'design-approved' }] });
	const ok = fakeGitHub({ pr: labelled, files });
	const [passed] = await runWith(ok, prEvent(labelled), { PR_INTAKE_ENFORCE: 'true' });
	assert.equal(passed.results.find(r => r.id === 'design-gate').status, 'pass');
	assert.equal(ok.calls.graphql.length, 0);
});

const CODEOWNERS = [
	'*                     @unoplatform/uno-core-team',
	'/src/Uno.UI/Text/     @textowner',
	'/src/Uno.UI.Runtime*/ @unoplatform/runtime-owners',
].join('\n');

/** Adds CODEOWNERS, team membership and PR write operations to the fake. */
function withTriage(github, { pr, teamMembers = [], codeownersRefs = [] }) {
	const ops = [];
	github.ops = ops;
	github.rest.repos.getContent = async ({ path, ref }) => {
		if (path !== '.github/CODEOWNERS') {
			throw Object.assign(new Error('Not Found'), { status: 404 });
		}
		codeownersRefs.push(ref);
		return { data: { type: 'file', content: Buffer.from(CODEOWNERS).toString('base64') } };
	};
	github.rest.teams = {
		getMembershipForUserInOrg: async ({ team_slug, username }) => {
			if (!teamMembers.includes(`${team_slug}:${username}`)) {
				throw Object.assign(new Error('Not Found'), { status: 404 });
			}
			return { data: { state: 'active' } };
		},
	};
	github.rest.pulls.update = async params => {
		ops.push(['update', params]);
		Object.assign(pr, params.state ? { state: params.state } : {}, params.title ? { title: params.title } : {});
		return { data: {} };
	};
	github.rest.pulls.updateBranch = async params => { ops.push(['updateBranch', params]); return { data: {} }; };
	github.rest.issues.getLabel = async ({ name }) => ({ data: { name } });
	github.rest.issues.addLabels = async params => { ops.push(['addLabels', params]); return { data: [] }; };
	return github;
}

const textFiles = ['src/Uno.UI/Text/TextBlock.cs', 'src/Uno.UI.RuntimeTests/T.cs'];

test('a code owner of a changed file can close the PR; the catch-all line does not count', async () => {
	const pr = makePr();
	const refs = [];
	const github = withTriage(fakeGitHub({ pr, files: textFiles }), { pr, codeownersRefs: refs });
	await runWith(github, commentEvent('/intake close', 'textowner'));
	assert.deepEqual(github.ops, [['update', { owner: 'unoplatform', repo: 'uno', pull_number: 7, state: 'closed' }]]);
	assert.deepEqual(github.calls.reactions, ['+1']);
	assert.deepEqual(refs, ['master']);

	const other = makePr();
	const core = withTriage(fakeGitHub({ pr: other, files: ['src/Uno.UI/Other.cs'] }), { pr: other, teamMembers: ['uno-core-team:corey'] });
	await runWith(core, commentEvent('/intake close', 'corey'));
	assert.deepEqual(core.ops, []);
	assert.ok(core.calls.created.some(b => /code owner of the files changed in this PR/.test(b)));
});

test('team owners are resolved through team membership', async () => {
	const pr = makePr();
	const github = withTriage(fakeGitHub({ pr, files: ['src/Uno.UI.Runtime.X11/Host.cs'] }), { pr, teamMembers: ['runtime-owners:rita'] });
	await runWith(github, commentEvent('/intake add-label "platform/linux"', 'rita'));
	assert.deepEqual(github.ops.map(o => o[0]), ['addLabels']);
	assert.deepEqual(github.ops[0][1].labels, ['platform/linux']);
});

test('CODEOWNERS is read from the default branch when the PR is stacked', async () => {
	const pr = makePr({ base: { ref: 'dev/alice/part-1' } });
	const refs = [];
	const github = withTriage(fakeGitHub({ pr, files: textFiles, openPulls: [{ number: 6 }] }), { pr, codeownersRefs: refs });
	const event = commentEvent('/intake mark-draft', 'textowner');
	event.payload.repository = { default_branch: 'master' };
	await runWith(github, event);
	assert.deepEqual(refs, ['master']);
	assert.deepEqual(github.calls.graphql, [{ id: 'PR_node' }]);
});

test('reopen on a closed PR reopens it and refreshes the dashboard', async () => {
	const pr = makePr({ state: 'closed' });
	const github = withTriage(fakeGitHub({ pr, files: textFiles }), { pr });
	const [outcome] = await runWith(github, commentEvent('/intake reopen', 'textowner'));
	assert.deepEqual(github.ops.map(o => o[1].state), ['open']);
	assert.ok(outcome.results);
	assert.deepEqual(github.calls.reactions, ['+1']);

	const closed = makePr({ state: 'closed' });
	const refused = withTriage(fakeGitHub({ pr: closed, files: textFiles }), { pr: closed });
	const outcomes = await runWith(refused, commentEvent('/intake update-branch', 'textowner'));
	assert.deepEqual(outcomes, [null]);
	assert.ok(refused.calls.created.some(b => /closed/.test(b)));
	assert.deepEqual(refused.ops, []);
});

test('update-branch passes the expected head SHA', async () => {
	const pr = makePr();
	const github = withTriage(fakeGitHub({ pr, files: textFiles }), { pr });
	await runWith(github, commentEvent('/intake update'));
	assert.deepEqual(github.ops, [['updateBranch', { owner: 'unoplatform', repo: 'uno', pull_number: 7, expected_head_sha: 'abc123' }]]);
});
