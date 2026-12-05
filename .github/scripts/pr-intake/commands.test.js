'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { CHECKS } = require('./checks');
const { COMMANDS, parseCommands, applyCommands } = require('./commands');
const { emptyState } = require('./state');
const config = require('./config');

function fakeOps() {
	const calls = [];
	const op = name => async (...args) => { calls.push([name, ...args]); };
	return {
		calls,
		markDraft: op('markDraft'),
		addLabel: op('addLabel'),
		removeLabel: op('removeLabel'),
		close: op('close'),
		reopen: op('reopen'),
		updateBranch: op('updateBranch'),
		rename: op('rename'),
	};
}

const ROLES = {
	stranger: { isAuthor: false, isWriter: false, isCodeOwner: async () => false },
	author: { isAuthor: true, isWriter: false, isCodeOwner: async () => false },
	owner: { isAuthor: false, isWriter: false, isCodeOwner: async () => true },
	writer: { isAuthor: false, isWriter: true, isCodeOwner: async () => false },
};

async function apply(body, role, { prState = 'open', ops = fakeOps() } = {}) {
	const outcomes = await applyCommands(parseCommands(body, '/intake'), {
		commands: COMMANDS, checks: CHECKS, state: emptyState(), actor: 'bob', actorAccess: ROLES[role], now: '2026-12-02T00:00:00Z', trigger: '/intake',
		pr: { state: prState }, ops, config,
	});
	return { outcomes, calls: ops.calls };
}

test('area owners can triage: mark-draft, labels, close, update-branch, rename', async () => {
	for (const [body, call] of [
		['/intake mark-draft', ['markDraft']],
		['/intake add-label "area/text"', ['addLabel', 'area/text']],
		['/intake remove-label area/text', ['removeLabel', 'area/text']],
		['/intake close', ['close']],
		['/intake update-branch', ['updateBranch']],
		['/intake rename "fix(TextBox): Keep caret"', ['rename', 'fix(TextBox): Keep caret']],
	]) {
		const { outcomes, calls } = await apply(body, 'owner');
		assert.ok(outcomes[0].ok, `${body}: ${outcomes[0].message}`);
		assert.deepEqual(calls, [call], body);
	}
});

test('reopen works on a closed PR; other commands are refused there', async () => {
	const reopened = await apply('/intake reopen', 'owner', { prState: 'closed' });
	assert.ok(reopened.outcomes[0].ok);
	assert.deepEqual(reopened.calls, [['reopen']]);

	const closed = await apply('/intake add-label x', 'owner', { prState: 'closed' });
	assert.ok(!closed.outcomes[0].ok);
	assert.match(closed.outcomes[0].message, /closed/);
	assert.deepEqual(closed.calls, []);

	assert.match((await apply('/intake reopen', 'owner')).outcomes[0].message, /already open/);
});

test('the author can update the branch and mark draft, but not triage labels', async () => {
	assert.ok((await apply('/intake update', 'author')).outcomes[0].ok);
	assert.ok((await apply('/intake mark-draft', 'author')).outcomes[0].ok);
	const { outcomes, calls } = await apply('/intake add-label x', 'author');
	assert.ok(!outcomes[0].ok);
	assert.match(outcomes[0].message, /code owner/);
	assert.deepEqual(calls, []);
});

test('strangers are refused with the reason', async () => {
	const { outcomes, calls } = await apply('/intake close', 'stranger');
	assert.ok(!outcomes[0].ok);
	assert.match(outcomes[0].message, /code owner of the files changed in this PR/);
	assert.match(outcomes[0].message, /CODEOWNERS/);
	assert.deepEqual(calls, []);
});

test('protected labels are for maintainers only', async () => {
	const owner = await apply('/intake add-label design-approved', 'owner');
	assert.ok(!owner.outcomes[0].ok);
	assert.match(owner.outcomes[0].message, /maintainer/);
	assert.deepEqual(owner.calls, []);
	assert.ok((await apply('/intake add-label Design-Approved', 'writer')).outcomes[0].ok);
	assert.ok(!(await apply('/intake remove-label design-approved', 'owner')).outcomes[0].ok);
});

test('missing arguments and failing operations are reported', async () => {
	assert.match((await apply('/intake add-label', 'owner')).outcomes[0].message, /Usage/);
	assert.match((await apply('/intake rename', 'owner')).outcomes[0].message, /Usage/);
	const ops = fakeOps();
	ops.updateBranch = async () => { throw new Error('merge conflict'); };
	const { outcomes } = await apply('/intake update-branch', 'owner', { ops });
	assert.ok(!outcomes[0].ok);
	assert.match(outcomes[0].message, /merge conflict/);
});

test('waivers stay author-or-writer; code owners do not get them', async () => {
	assert.ok(!(await apply('/intake ignore title "x"', 'owner')).outcomes[0].ok);
});
