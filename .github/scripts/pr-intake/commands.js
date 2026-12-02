'use strict';

const { findCheck } = require('./checks');

/**
 * @typedef {'writer' | 'author-or-writer' | 'owner-or-writer' | 'author-owner-or-writer'} Allowed
 *   writer = write, maintain or admin access; owner = listed in CODEOWNERS for a file the PR changes
 * @typedef {object} CommandDefinition
 * @property {string} name word after the trigger, e.g. `ignore`
 * @property {string[]} [aliases]
 * @property {string} usage shown when the command is misused
 * @property {Allowed} allowed who may run it
 * @property {boolean} [onClosed] runs on closed PRs (others are refused there)
 * @property {(input: { args: string[], actor: string, access: object, state: object, checks: object[], now: string, pr: object, ops: object, config: object }) => { ok: boolean, message: string } | Promise<{ ok: boolean, message: string }>} run
 *   May mutate `state` (saved in the dashboard comment) or call `ops` (GitHub writes, see dashboard.js).
 */

const MAX_REASON = 300;
const MAX_TITLE = 256;

const REFUSALS = {
	'writer': 'Only maintainers (write access) can run this command.',
	'author-or-writer': 'Only the PR author or a maintainer can run this command.',
	'owner-or-writer': 'Only a maintainer or a code owner of the files changed in this PR (per `.github/CODEOWNERS`, not counting the catch-all `*` line) can run this command.',
	'author-owner-or-writer': 'Only the PR author, a maintainer or a code owner of the files changed in this PR (per `.github/CODEOWNERS`, not counting the catch-all `*` line) can run this command.',
};

const isProtected = (label, config) => (config?.protectedLabels ?? []).some(p => p.toLowerCase() === label.toLowerCase());

function labelCommand(name, verb, opName) {
	return {
		name,
		usage: `${name} "<label>"`,
		allowed: 'owner-or-writer',
		async run({ args, access, ops, config }) {
			const label = args.join(' ').trim();
			if (!label) {
				return { ok: false, message: 'Give the label.' };
			}
			if (isProtected(label, config) && !access.isWriter) {
				return { ok: false, message: `Only a maintainer can ${verb} \`${label}\`.` };
			}
			await ops[opName](label);
			return { ok: true, message: `${verb === 'add' ? 'Added' : 'Removed'} \`${label}\`.` };
		},
	};
}

function prCommand(name, allowed, opName, message, extra = {}) {
	return {
		name,
		usage: name,
		allowed,
		...extra,
		async run({ ops }) {
			await ops[opName]();
			return { ok: true, message };
		},
	};
}

/** @type {CommandDefinition[]} */
const COMMANDS = [
	{
		name: 'ignore',
		usage: 'ignore "<check>" "<reason>"',
		allowed: 'author-or-writer',
		run({ args, actor, state, checks, now }) {
			const [name, ...rest] = args;
			const reason = rest.join(' ').trim().slice(0, MAX_REASON);
			if (!name || !reason) {
				return { ok: false, message: 'Give the check and a reason.' };
			}
			const check = findCheck(checks, name);
			if (!check) {
				return { ok: false, message: `Unknown check \`${name}\`. Known checks: ${checks.map(c => `\`${c.title}\``).join(', ')}.` };
			}
			if (check.waivable === false) {
				return { ok: false, message: `\`${check.title}\` can't be ignored.` };
			}
			state.waivers[check.id] = { reason, by: actor, at: now };
			return { ok: true, message: `Ignoring \`${check.title}\`.` };
		},
	},
	{
		name: 'unignore',
		usage: 'unignore "<check>"',
		allowed: 'author-or-writer',
		run({ args, state, checks }) {
			const check = args[0] && findCheck(checks, args[0]);
			if (!check) {
				return { ok: false, message: 'Give the name of an ignored check.' };
			}
			if (!state.waivers[check.id]) {
				return { ok: false, message: `\`${check.title}\` is not ignored.` };
			}
			delete state.waivers[check.id];
			return { ok: true, message: `No longer ignoring \`${check.title}\`.` };
		},
	},
	{
		name: 'recheck',
		usage: 'recheck',
		allowed: 'author-or-writer',
		run() {
			return { ok: true, message: 'Re-evaluated.' };
		},
	},
	prCommand('mark-draft', 'author-owner-or-writer', 'markDraft', 'Converted to draft.'),
	labelCommand('add-label', 'add', 'addLabel'),
	labelCommand('remove-label', 'remove', 'removeLabel'),
	prCommand('close', 'author-owner-or-writer', 'close', 'Closed.'),
	{
		...prCommand('reopen', 'owner-or-writer', 'reopen', 'Reopened.', { onClosed: true }),
		async run({ pr, ops }) {
			if (pr.state === 'open') {
				return { ok: false, message: 'The PR is already open.' };
			}
			await ops.reopen();
			return { ok: true, message: 'Reopened.' };
		},
	},
	prCommand('update-branch', 'author-owner-or-writer', 'updateBranch', 'Merged the base branch into this branch.', { aliases: ['update'] }),
	{
		name: 'rename',
		usage: 'rename "<new title>"',
		allowed: 'owner-or-writer',
		async run({ args, ops }) {
			const title = args.join(' ').trim();
			if (!title) {
				return { ok: false, message: 'Give the new title.' };
			}
			await ops.rename(title.slice(0, MAX_TITLE));
			return { ok: true, message: 'Renamed.' };
		},
	},
];

const TOKEN = /"([^"]*)"|“([^”]*)”|'([^']*)'|(\S+)/g;

function tokenize(text) {
	const tokens = [];
	for (const m of text.matchAll(TOKEN)) {
		tokens.push(m[1] ?? m[2] ?? m[3] ?? m[4]);
	}
	return tokens;
}

/**
 * Finds command lines (`<trigger> <name> args...`) in a comment. Lines inside
 * code fences or quotes are ignored.
 * @returns {{ name: string, args: string[], line: string }[]}
 */
function parseCommands(body, trigger) {
	const commands = [];
	let inFence = false;
	for (const raw of String(body ?? '').replace(/\r\n?/g, '\n').split('\n')) {
		const line = raw.trim();
		if (/^(```|~~~)/.test(line)) {
			inFence = !inFence;
			continue;
		}
		if (inFence || !line.toLowerCase().startsWith(`${trigger.toLowerCase()} `)) {
			continue;
		}
		const [name, ...args] = tokenize(line.slice(trigger.length));
		if (name) {
			commands.push({ name: name.toLowerCase(), args, line });
		}
	}
	return commands;
}

function findCommand(commands, name) {
	return commands.find(c => c.name === name || c.aliases?.includes(name)) ?? null;
}

async function isPermitted(allowed, access) {
	if (access.isWriter) {
		return true;
	}
	if (allowed.includes('author') && access.isAuthor) {
		return true;
	}
	return allowed.includes('owner') && Boolean(await access.isCodeOwner?.());
}

/**
 * Runs parsed commands.
 * @param {{ isAuthor: boolean, isWriter: boolean, isCodeOwner?: () => Promise<boolean> }} actorAccess
 * @param {{ state: 'open' | 'closed' }} [pr]
 * @returns {Promise<{ ok: boolean, message: string, command: string, name?: string }[]>}
 */
async function applyCommands(parsed, { commands, checks, state, actor, actorAccess, now, trigger, pr = { state: 'open' }, ops = {}, config = {} }) {
	const results = [];
	for (const { name, args, line } of parsed) {
		const command = findCommand(commands, name);
		if (!command) {
			results.push({ ok: false, command: line, message: `Unknown command. Available: ${commands.map(c => `\`${trigger} ${c.usage}\``).join(', ')}.` });
			continue;
		}
		if (!await isPermitted(command.allowed, actorAccess)) {
			results.push({ ok: false, command: line, message: REFUSALS[command.allowed] });
			continue;
		}
		if (pr.state !== 'open' && !command.onClosed) {
			results.push({ ok: false, command: line, message: 'The PR is closed.' });
			continue;
		}
		let outcome;
		try {
			outcome = await command.run({ args, actor, access: actorAccess, state, checks, now, pr, ops, config });
		} catch (err) {
			outcome = { ok: false, message: `Failed: ${err.message}`, failed: true };
		}
		results.push({ ...outcome, name: command.name, command: line, message: outcome.ok || outcome.failed ? outcome.message : `${outcome.message} Usage: \`${trigger} ${command.usage}\`` });
	}
	return results;
}

module.exports = { COMMANDS, parseCommands, applyCommands, tokenize };
