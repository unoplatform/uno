'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { evaluateChecks, decide } = require('./engine');
const { emptyState, parseState, serializeState, isDashboardComment, DASHBOARD_MARKER } = require('./state');
const { CHECKS } = require('./checks');
const { COMMANDS, parseCommands, applyCommands, tokenize } = require('./commands');
const { renderDashboard, renderCommandReply, sanitize } = require('./render');
const { code, text } = require('./markdown');

const check = (id, status, extra = {}) => ({ id, title: id.toUpperCase(), evaluate: () => ({ status, summary: `${id} ${status}` }), ...extra });

test('evaluateChecks applies waivers only to waivable checks', async () => {
	const state = { version: 1, waivers: { a: { reason: 'r', by: 'u', at: 't' }, b: { reason: 'r', by: 'u', at: 't' } } };
	const results = await evaluateChecks([check('a', 'fail'), check('b', 'fail', { waivable: false })], {}, state);
	assert.ok(results[0].waiver);
	assert.equal(results[1].waiver, null);
});

test('evaluateChecks turns a throwing check into pending', async () => {
	const boom = { id: 'boom', title: 'Boom', evaluate: () => { throw new Error('nope'); } };
	const [result] = await evaluateChecks([boom], {}, emptyState());
	assert.equal(result.status, 'pending');
	assert.match(result.summary, /nope/);
});

test('decide: failure, pending and success', async () => {
	const run = async (checks, opts = { enforce: true, isDraft: false }) => decide(await evaluateChecks(checks, {}, emptyState()), opts);
	assert.equal((await run([check('a', 'pass'), check('b', 'skip')])).state, 'success');
	assert.equal((await run([check('a', 'pass'), check('b', 'pending')])).state, 'pending');
	const failed = await run([check('a', 'fail'), check('b', 'pending')]);
	assert.equal(failed.state, 'failure');
	assert.match(failed.description, /1 check\(s\) failing: A/);
	assert.equal(failed.shouldDraft, true);
});

test('decide: drafting needs enforce, a non-draft PR and a draftOnFail failure', async () => {
	const results = await evaluateChecks([check('a', 'fail')], {}, emptyState());
	assert.equal(decide(results, { enforce: false, isDraft: false }).shouldDraft, false);
	assert.equal(decide(results, { enforce: true, isDraft: true }).shouldDraft, false);
	const advisory = await evaluateChecks([check('a', 'fail', { draftOnFail: false })], {}, emptyState());
	assert.equal(decide(advisory, { enforce: true, isDraft: false }).shouldDraft, false);
	assert.equal(decide(advisory, { enforce: true, isDraft: false }).state, 'failure');
	const pendingOnly = await evaluateChecks([check('a', 'pending')], {}, emptyState());
	assert.equal(decide(pendingOnly, { enforce: true, isDraft: false }).shouldDraft, false);
});

test('decide: a waived failure passes', async () => {
	const state = { version: 1, waivers: { a: { reason: 'n/a', by: 'u', at: 't' } } };
	const results = await evaluateChecks([check('a', 'fail')], {}, state);
	assert.equal(decide(results, { enforce: true, isDraft: false }).state, 'success');
});

test('decide: description fits a commit status', async () => {
	const many = Array.from({ length: 20 }, (_, i) => check(`check-number-${i}`, 'fail'));
	const decision = decide(await evaluateChecks(many, {}, emptyState()), { enforce: false, isDraft: false });
	assert.ok(decision.description.length <= 140);
});

test('state round-trips, including text that would close an HTML comment', () => {
	const state = { version: 1, waivers: { title: { reason: 'evil --> <script>x</script> “quotes” é', by: 'someone', at: '2026-12-02T00:00:00Z' } } };
	const serialized = serializeState(state);
	assert.doesNotMatch(serialized.slice(4, -4), /--!?>/);
	assert.deepEqual(parseState(`foo\n${serialized}\nbar`), state);
});

test('state: missing or corrupt state starts empty', () => {
	assert.deepEqual(parseState(undefined), emptyState());
	assert.deepEqual(parseState('<!-- pr-intake:state !!! -->'), emptyState());
	assert.deepEqual(parseState(`<!-- pr-intake:state ${Buffer.from('[1]').toString('base64')} -->`), emptyState());
	assert.deepEqual(parseState(`<!-- pr-intake:state ${Buffer.from('{"waivers":[]}').toString('base64')} -->`), emptyState());
});

test('isDashboardComment only trusts comments of the given login with the marker', () => {
	const body = `${DASHBOARD_MARKER}\nhi`;
	assert.ok(isDashboardComment({ user: { login: 'github-actions[bot]' }, body }, 'github-actions[bot]'));
	assert.ok(!isDashboardComment({ user: { login: 'other-app[bot]', type: 'Bot' }, body }, 'github-actions[bot]'));
	assert.ok(!isDashboardComment({ user: { login: 'github-actions[bot]' }, body: 'hi' }, 'github-actions[bot]'));
	assert.ok(!isDashboardComment({ body }, undefined));
});

test('tokenize handles straight, smart and single quotes', () => {
	assert.deepEqual(tokenize('ignore "Issue linked" “a reason”'), ['ignore', 'Issue linked', 'a reason']);
	assert.deepEqual(tokenize("ignore 'title' because"), ['ignore', 'title', 'because']);
});

test('parseCommands finds trigger lines outside code fences', () => {
	const body = [
		'Some text',
		'/intake ignore "Issue linked" "Internal tooling change"',
		'```',
		'/intake ignore "title" "in a fence"',
		'```',
		'> /intake recheck',
		'/INTAKE recheck',
		'/intakes recheck',
	].join('\n');
	assert.deepEqual(parseCommands(body, '/intake').map(c => [c.name, c.args]), [
		['ignore', ['Issue linked', 'Internal tooling change']],
		['recheck', []],
	]);
});

test('parseCommands only ends a code fence at a matching closing fence', () => {
	const names = (...lines) => parseCommands(lines.join('\n'), '/intake').map(c => c.name);
	const command = '/intake ignore "title" "example"';
	assert.deepEqual(names('````', '```', command, '```', command, '````', '/intake recheck'), ['recheck'], 'shorter fence');
	assert.deepEqual(names('```', '~~~', command, '```', '/intake recheck'), ['recheck'], 'other character');
	assert.deepEqual(names('```', '```js', command, '```', '/intake recheck'), ['recheck'], 'a closing fence has no info string');
	assert.deepEqual(names('```', command), [], 'never closed');
	assert.deepEqual(names('```code```', '/intake recheck'), ['recheck'], 'a code span is not a fence');
});

function apply(body, access, state = emptyState()) {
	const outcomes = applyCommands(parseCommands(body, '/intake'), {
		commands: COMMANDS, checks: CHECKS, state, actor: 'alice', actorAccess: access, now: '2026-12-02T00:00:00Z', trigger: '/intake',
	});
	return { outcomes, state };
}

test('ignore/unignore by the author', () => {
	const author = { isAuthor: true, isWriter: false };
	const { outcomes, state } = apply('/intake ignore "Issue linked" "Docs tooling, no issue"', author);
	assert.ok(outcomes[0].ok);
	assert.deepEqual(state.waivers['issue-linked'], { reason: 'Docs tooling, no issue', by: 'alice', at: '2026-12-02T00:00:00Z' });
	const undo = apply('/intake unignore issue-linked', author, state);
	assert.ok(undo.outcomes[0].ok);
	assert.deepEqual(undo.state.waivers, {});
});

test('ignore: maintainers may, others may not', () => {
	assert.ok(apply('/intake ignore title "ok"', { isAuthor: false, isWriter: true }).outcomes[0].ok);
	const denied = apply('/intake ignore title "ok"', { isAuthor: false, isWriter: false });
	assert.ok(!denied.outcomes[0].ok);
	assert.deepEqual(denied.state.waivers, {});
});

test('ignore: rejects unknown, non-waivable and reason-less requests', () => {
	const author = { isAuthor: true, isWriter: false };
	assert.match(apply('/intake ignore "nope" "x"', author).outcomes[0].message, /Unknown check/);
	assert.match(apply('/intake ignore "CI green" "flaky"', author).outcomes[0].message, /can't be ignored/);
	assert.match(apply('/intake ignore title', author).outcomes[0].message, /reason/);
	assert.match(apply('/intake unignore title', author).outcomes[0].message, /not ignored/);
	assert.match(apply('/intake frobnicate', author).outcomes[0].message, /Unknown command/);
});

test('ignore: long reasons are truncated', () => {
	const { state } = apply(`/intake ignore title "${'x'.repeat(1000)}"`, { isAuthor: true, isWriter: false });
	assert.equal(state.waivers.title.reason.length, 300);
});

const sampleResults = [
	{ id: 'pr-type', title: 'One PR type ticked', help: 'Tick one.', status: 'fail', summary: 'No PR type ticked', draftOnFail: true, waiver: null },
	{ id: 'title', title: 'Conventional Commit title', help: '', status: 'pass', summary: 'ok | fine', draftOnFail: true, waiver: null },
	{ id: 'issue-linked', title: 'Issue linked', help: '', status: 'fail', summary: '', draftOnFail: true, waiver: { reason: 'ping @someone <b>', by: 'bob', at: 't' } },
];

test('renderDashboard shows checks, waivers, help and embeds the state', () => {
	const state = { version: 1, waivers: { 'issue-linked': { reason: 'ping @someone <b>', by: 'bob', at: 't' } } };
	const decision = decide(sampleResults, { enforce: true, isDraft: false });
	const body = renderDashboard({ results: sampleResults, decision, state, enforce: true, drafted: true, trigger: '/intake' });
	assert.ok(body.startsWith(DASHBOARD_MARKER));
	assert.match(body, /\| ❌ \| One PR type ticked \| No PR type ticked \|/);
	assert.match(body, /ok \\\| fine/);
	assert.match(body, /🙈 \| Issue linked \| Ignored by `bob`: ping @​someone &lt;b&gt;/);
	assert.match(body, /converted to draft/);
	assert.match(body, /\*\*One PR type ticked\*\*: Tick one\./);
	assert.deepEqual(parseState(body), state);
});

test('renderDashboard: dry run note and success message', () => {
	const decision = decide(sampleResults, { enforce: false, isDraft: false });
	assert.match(renderDashboard({ results: sampleResults, decision, state: emptyState(), enforce: false, trigger: '/intake' }), /Dry run/);
	const ok = [{ ...sampleResults[1] }];
	assert.match(renderDashboard({ results: ok, decision: decide(ok, { enforce: true }), state: emptyState(), enforce: true, trigger: '/intake' }), /Everything is in order/);
});

test('renderCommandReply and sanitize neutralize mentions and HTML', () => {
	assert.equal(sanitize('hi @team <img>\nnext'), 'hi @​team &lt;img&gt; next');
	const reply = renderCommandReply([{ ok: false, command: '/intake ignore @x', message: 'Nope' }], '/intake');
	assert.match(reply, /⚠️ `\/intake ignore @​x`: Nope/);
});

test('code: untrusted text cannot leave the code span', () => {
	assert.equal(code('a.cs'), '`a.cs`');
	assert.equal(code('x`](https://evil.example) .user'), '`` x`](https://evil.example) .user ``');
	assert.equal(code('a``b`c'), '``` a``b`c ```');
	assert.equal(code('a\nb'), '`a b`');
});

test('text: untrusted text cannot start Markdown', () => {
	assert.equal(text('[a](b) ![c](d) `e` *f* _g_ h|i \\'), '&#91;a&#93;(b) !&#91;c&#93;(d) &#96;e&#96; &#42;f&#42; &#95;g&#95; h&#124;i &#92;');
});

test('user text in the dashboard and replies stays text', () => {
	const evil = '[click](https://evil.example)';
	const results = [{ id: 'title', title: 'T', help: '', status: 'fail', summary: '', draftOnFail: true, waiver: { reason: evil, by: 'bob', at: 't' } }];
	const decision = decide([{ ...results[0], waiver: null }], { enforce: true, isDraft: false });
	assert.ok(!renderDashboard({ results, decision, state: emptyState(), enforce: true, draftError: evil, trigger: '/intake' }).includes(evil));

	const { outcomes } = apply(`/intake ignore "\`${evil}" "x"`, { isAuthor: true, isWriter: false });
	const reply = renderCommandReply(outcomes, '/intake');
	assert.ok(reply.includes('`` /intake ignore "`[click]'), reply);
	assert.ok(reply.includes('Unknown check `` `[click]'), reply);
});

test('renderDashboard escapes pipes and backslashes so rows stay single cells', () => {
	const tricky = 'a | b \\| c';
	const results = [
		{ id: 'title', title: 'T', help: '', status: 'fail', summary: tricky, draftOnFail: true, waiver: null },
		{ id: 'issue-linked', title: 'I', help: '', status: 'fail', summary: '', draftOnFail: true, waiver: { reason: tricky, by: 'bo|b', at: 't' } },
	];
	const decision = decide(results, { enforce: true, isDraft: false });
	const body = renderDashboard({ results, decision, state: emptyState(), enforce: true, trigger: '/intake' });
	const rows = body.split('\n').filter(l => /^\| (❌|🙈) /.test(l));
	assert.equal(rows.length, 2);
	for (const r of rows) {
		assert.equal(r.match(/(?<!\\)(?:\\\\)*\|/g).length, 4, r);
	}
	assert.ok(rows[0].includes('a \\| b \\\\\\| c'));
});
