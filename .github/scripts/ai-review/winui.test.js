'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const winui = require('./winui');

const FILE = Array.from({ length: 10 }, (_, i) => `line ${i + 1}`).join('\n');
const TREE = [
	{ type: 'blob', path: 'dxaml/xcp/dxaml/lib/ScrollViewer_Partial.cpp' },
	{ type: 'blob', path: 'dxaml/xcp/dxaml/lib/ScrollViewer_Partial.h' },
	{ type: 'tree', path: 'dxaml/xcp/dxaml/lib' },
	{ type: 'blob', path: 'src/controls/dev/NumberBox/NumberBox.cpp' },
];

function makeGithub({ files = {}, tree = TREE, truncated = false, search = null } = {}) {
	const calls = { getContent: [], getTree: [], search: [] };
	return {
		calls,
		rest: {
			repos: {
				get: async () => ({ data: { default_branch: 'main' } }),
				getContent: async args => {
					calls.getContent.push(args);
					if (!(args.path in files)) {
						const e = new Error('Not Found');
						e.status = 404;
						throw e;
					}
					return { data: files[args.path] };
				},
			},
			git: {
				getTree: async args => {
					calls.getTree.push(args);
					return { data: { tree, truncated } };
				},
			},
			search: {
				code: async args => {
					calls.search.push(args);
					if (!search) {
						const e = new Error('Forbidden');
						e.status = 403;
						throw e;
					}
					return { data: search };
				},
			},
		},
	};
}

function use(name, input, id = `t-${name}`) {
	return { type: 'tool_use', id, name, input };
}

test('tool definitions forbid extra properties and are WinUI-only', () => {
	assert.deepEqual(winui.TOOL_DEFINITIONS.map(t => t.name).sort(), ['winui_find_files', 'winui_read_file', 'winui_search_code']);
	for (const t of winui.TOOL_DEFINITIONS) {
		assert.equal(t.input_schema.additionalProperties, false);
	}
});

test('read_file: fixed repo, numbered lines, requested range', async () => {
	const github = makeGithub({ files: { 'dxaml/a.cpp': FILE } });
	const tools = winui.createTools({ github });
	const [r] = await tools.run([use('winui_read_file', { path: 'dxaml/a.cpp', ref: 'winui3/release/1.8.4', start_line: 3, end_line: 4 })]);
	assert.equal(r.type, 'tool_result');
	assert.equal(r.tool_use_id, 't-winui_read_file');
	assert.equal(r.is_error, undefined);
	assert.match(r.content, /^3\tline 3\n4\tline 4/m);
	assert.doesNotMatch(r.content, /line 5/);
	const call = github.calls.getContent[0];
	assert.equal(call.owner, 'microsoft');
	assert.equal(call.repo, 'microsoft-ui-xaml');
	assert.equal(call.ref, 'winui3/release/1.8.4');
});

test('read_file: no ref means the default branch', async () => {
	const github = makeGithub({ files: { 'dxaml/a.cpp': FILE } });
	await winui.createTools({ github }).run([use('winui_read_file', { path: 'dxaml/a.cpp' })]);
	assert.equal(github.calls.getContent[0].ref, 'main');
});

test('read_file: rejects path traversal, absolute paths and odd refs without calling GitHub', async () => {
	const github = makeGithub();
	const tools = winui.createTools({ github });
	const results = await tools.run([
		use('winui_read_file', { path: '../secrets' }, 'a'),
		use('winui_read_file', { path: '/etc/passwd' }, 'b'),
		use('winui_read_file', { path: 'dxaml/a.cpp', ref: 'main;rm' }, 'c'),
		use('winui_read_file', { path: 'dxaml/a.cpp', ref: '../../x' }, 'd'),
		use('winui_read_file', { path: 42 }, 'e'),
		use('winui_read_file', { path: 'dxaml/a.cpp', owner: 'evil' }, 'f'),
	]);
	assert.deepEqual(results.map(r => r.tool_use_id), ['a', 'b', 'c', 'd', 'e', 'f']);
	assert.ok(results.every(r => r.is_error === true));
	assert.equal(github.calls.getContent.length, 0);
});

test('read_file: missing file is an error result, not a throw', async () => {
	const [r] = await winui.createTools({ github: makeGithub() }).run([use('winui_read_file', { path: 'nope.cpp' })]);
	assert.equal(r.is_error, true);
	assert.match(r.content, /not found/i);
});

test('read_file: long output is cut with a hint to read a range', async () => {
	const big = Array.from({ length: 5000 }, (_, i) => `some fairly long line of C++ code number ${i}`).join('\n');
	const [r] = await winui.createTools({ github: makeGithub({ files: { 'big.cpp': big } }) }).run([use('winui_read_file', { path: 'big.cpp' })]);
	assert.ok(r.content.length <= winui.LIMITS.resultChars + 300);
	assert.match(r.content, /5000 lines/);
	assert.match(r.content, /start_line/);
});

test('find_files: matches every term case-insensitively, blobs only, one tree fetch per ref', async () => {
	const github = makeGithub();
	const tools = winui.createTools({ github });
	const [a, b] = await tools.run([
		use('winui_find_files', { query: 'scrollviewer_partial' }, 'a'),
		use('winui_find_files', { query: 'numberbox .cpp', ref: 'main' }, 'b'),
	]);
	assert.equal(a.content.split('\n').filter(l => l.startsWith('dxaml/')).length, 2);
	assert.match(b.content, /src\/controls\/dev\/NumberBox\/NumberBox\.cpp/);
	assert.doesNotMatch(b.content, /ScrollViewer/);
	assert.equal(github.calls.getTree.length, 1);
	assert.equal(github.calls.getTree[0].repo, 'microsoft-ui-xaml');
});

test('search_code: always scoped to the WinUI repo, user qualifiers stripped', async () => {
	const github = makeGithub({ search: { total_count: 1, items: [{ path: 'dxaml/a.cpp' }] } });
	const [r] = await winui.createTools({ github }).run([use('winui_search_code', { query: 'ChangeView repo:unoplatform/private org:evil user:x' })]);
	assert.equal(r.is_error, undefined);
	assert.match(r.content, /dxaml\/a\.cpp/);
	const q = github.calls.search[0].q;
	assert.match(q, /repo:microsoft\/microsoft-ui-xaml$/);
	assert.doesNotMatch(q, /unoplatform|evil|user:x/);
});

test('search_code: GitHub refusal becomes an error result', async () => {
	const [r] = await winui.createTools({ github: makeGithub() }).run([use('winui_search_code', { query: 'ChangeView' })]);
	assert.equal(r.is_error, true);
	assert.match(r.content, /winui_find_files/);
});

test('unknown tool is an error result', async () => {
	const [r] = await winui.createTools({ github: makeGithub() }).run([use('bash', { command: 'env' })]);
	assert.equal(r.is_error, true);
});

test('call budget: calls past the limit are refused', async () => {
	const github = makeGithub({ files: { 'a.cpp': FILE } });
	const tools = winui.createTools({ github, limits: { calls: 2 } });
	const results = await tools.run([0, 1, 2].map(i => use('winui_read_file', { path: 'a.cpp' }, `c${i}`)));
	assert.equal(results[2].is_error, true);
	assert.match(results[2].content, /budget/i);
	assert.equal(github.calls.getContent.length, 2);
	assert.equal(tools.stats().calls, 2);
});

test('character budget: results past the limit are refused', async () => {
	const github = makeGithub({ files: { 'a.cpp': FILE } });
	const tools = winui.createTools({ github, limits: { totalChars: 50 } });
	const [first, second] = await tools.run([use('winui_read_file', { path: 'a.cpp' }, 'x'), use('winui_read_file', { path: 'a.cpp' }, 'y')]);
	assert.equal(first.is_error, undefined);
	assert.equal(second.is_error, true);
});

test('read_file: grep returns only matching lines with their numbers', async () => {
	const github = makeGithub({ files: { 'a.cpp': FILE } });
	const [r] = await winui.createTools({ github }).run([use('winui_read_file', { path: 'a.cpp', grep: 'line 1' })]);
	assert.match(r.content, /2 line\(s\) contain "line 1"/);
	assert.match(r.content, /^1\tline 1$/m);
	assert.match(r.content, /^10\tline 10$/m);
	assert.doesNotMatch(r.content, /line 2/);
});
