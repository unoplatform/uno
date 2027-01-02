'use strict';

const { findCheck } = require('./checks');
const { code } = require('./markdown');

/**
 * @typedef {object} CommandDefinition
 * @property {string} name word after the trigger, e.g. `ignore`
 * @property {string} usage shown when the command is misused
 * @property {'author-or-writer' | 'writer'} allowed who may run it (writer = write, maintain or admin access)
 * @property {(input: { args: string[], actor: string, state: object, checks: object[], now: string }) => { ok: boolean, message: string }} run
 *   May mutate `state`; it is saved in the dashboard comment.
 */

const MAX_REASON = 300;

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
				return { ok: false, message: `Unknown check ${code(name)}. Known checks: ${checks.map(c => `\`${c.title}\``).join(', ')}.` };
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
	let fence = null;
	for (const raw of String(body ?? '').replace(/\r\n?/g, '\n').split('\n')) {
		const line = raw.trim();
		if (fence) {
			// Only a run of the same character, at least as long and with nothing after it, closes the fence.
			if (/^(`+|~+)$/.test(line) && line.startsWith(fence)) {
				fence = null;
			}
			continue;
		}
		fence = /^(`{3,}(?=[^`]*$)|~{3,})/.exec(line)?.[1] ?? null;
		if (fence || !line.toLowerCase().startsWith(`${trigger.toLowerCase()} `)) {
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
	return commands.find(c => c.name === name) ?? null;
}

/**
 * Runs parsed commands against the state.
 * @param {{ isAuthor: boolean, isWriter: boolean }} actorAccess
 * @returns {{ ok: boolean, message: string, command: string }[]}
 */
function applyCommands(parsed, { commands, checks, state, actor, actorAccess, now, trigger }) {
	const results = [];
	for (const { name, args, line } of parsed) {
		const command = findCommand(commands, name);
		if (!command) {
			results.push({ ok: false, command: line, message: `Unknown command. Available: ${commands.map(c => `\`${trigger} ${c.usage}\``).join(', ')}.` });
			continue;
		}
		const permitted = actorAccess.isWriter || (command.allowed === 'author-or-writer' && actorAccess.isAuthor);
		if (!permitted) {
			results.push({ ok: false, command: line, message: 'Only the PR author or a maintainer can run this command.' });
			continue;
		}
		const outcome = command.run({ args, actor, state, checks, now });
		results.push({ ...outcome, command: line, message: outcome.ok ? outcome.message : `${outcome.message} Usage: \`${trigger} ${command.usage}\`` });
	}
	return results;
}

module.exports = { COMMANDS, parseCommands, applyCommands, tokenize };
