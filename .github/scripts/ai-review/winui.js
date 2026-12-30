'use strict';

// Read-only tools that let the reviewer check a change against the WinUI C++
// sources. Every call goes to one fixed public repository; the model chooses
// only paths, refs and search terms, and those are validated here.

const OWNER = 'microsoft';
const REPO = 'microsoft-ui-xaml';

const LIMITS = {
	calls: 40,
	searches: 8, // GitHub allows 10 code searches a minute
	resultChars: 40_000,
	totalChars: 400_000,
	findResults: 150,
	grepResults: 100,
};

const REF_PROPERTY = {
	type: 'string',
	description: 'Branch or tag, e.g. `winui3/release/1.8.4` from a `// MUX Reference …, tag winui3/release/1.8.4` header. Omit for the default branch (`main`).',
};

const TOOL_DEFINITIONS = [
	{
		name: 'winui_find_files',
		description: 'List file paths in the WinUI repository (microsoft/microsoft-ui-xaml) that contain every space-separated term of `query`, case-insensitive. Layout differs by ref: release tags have `src/dxaml/xcp/…` (core, e.g. `src/dxaml/xcp/dxaml/lib/ScrollViewer_Partial.cpp`) and `src/controls/dev/<Control>/` (controls from WinUI 2); `main` drops the leading `src/`. A `// MUX Reference` header names only the file, so start here with that file name and the header\'s tag.',
		input_schema: {
			type: 'object',
			additionalProperties: false,
			required: ['query'],
			properties: {
				query: { type: 'string', description: 'Terms that must all appear in the path, e.g. `ScrollViewer_Partial` or `numberbox .cpp`.' },
				ref: REF_PROPERTY,
			},
		},
	},
	{
		name: 'winui_read_file',
		description: 'Read a file from the WinUI repository (microsoft/microsoft-ui-xaml), with line numbers. Files can be very long (over 15,000 lines): first pass `grep` to find where a function or field is, then read that range with `start_line` and `end_line`.',
		input_schema: {
			type: 'object',
			additionalProperties: false,
			required: ['path'],
			properties: {
				path: { type: 'string', description: 'Path from the repository root, e.g. `dxaml/xcp/dxaml/lib/ScrollViewer_Partial.cpp`.' },
				ref: REF_PROPERTY,
				start_line: { type: 'integer', description: 'First line to return, from 1.' },
				end_line: { type: 'integer', description: 'Last line to return.' },
				grep: { type: 'string', description: 'Return only the lines containing this text (case-sensitive), with their numbers, instead of the file.' },
			},
		},
	},
	{
		name: 'winui_search_code',
		description: 'Search the code of the WinUI repository (microsoft/microsoft-ui-xaml) on its default branch with GitHub code search, e.g. a method or field name. Returns matching file paths. Best effort: rate limited, and it can fail; fall back to `winui_find_files`.',
		input_schema: {
			type: 'object',
			additionalProperties: false,
			required: ['query'],
			properties: {
				query: { type: 'string', description: 'Search terms, e.g. `ChangeViewInternal` or `"m_isPointerOver" language:C++`.' },
			},
		},
	},
];

const PATH_RE = /^[A-Za-z0-9_\-. ()+@]+(\/[A-Za-z0-9_\-. ()+@]+)*$/;
const REF_RE = /^[A-Za-z0-9_\-.]+(\/[A-Za-z0-9_\-.]+)*$/;

class ToolInputError extends Error {}

function checkKeys(input, allowed) {
	if (!input || typeof input !== 'object' || Array.isArray(input)) {
		throw new ToolInputError('input must be an object');
	}
	for (const key of Object.keys(input)) {
		if (!allowed.includes(key)) {
			throw new ToolInputError(`unknown field \`${key}\``);
		}
	}
}

function checkPath(path) {
	if (typeof path !== 'string' || path.length === 0 || path.length > 300 || !PATH_RE.test(path) || path.split('/').some(s => s === '.' || s === '..')) {
		throw new ToolInputError('`path` must be a relative path inside the repository');
	}
	return path;
}

function checkRef(ref, defaultRef) {
	if (ref === undefined || ref === null || ref === '') {
		return defaultRef;
	}
	if (typeof ref !== 'string' || ref.length > 100 || !REF_RE.test(ref) || ref.split('/').some(s => s === '.' || s === '..')) {
		throw new ToolInputError('`ref` must be a branch or tag name');
	}
	return ref;
}

function checkLine(value, name) {
	if (value === undefined || value === null) {
		return null;
	}
	if (!Number.isSafeInteger(value) || value < 1) {
		throw new ToolInputError(`\`${name}\` must be a positive integer`);
	}
	return value;
}

function checkQuery(query) {
	if (typeof query !== 'string' || query.trim().length === 0 || query.length > 200) {
		throw new ToolInputError('`query` must be a non-empty string of at most 200 characters');
	}
	return query.trim();
}

function cut(text, max, hint) {
	return text.length <= max ? text : `${text.slice(0, max)}\n[... cut: ${hint}]`;
}

function createTools({ github, limits = {} }) {
	const lim = { ...LIMITS, ...limits };
	const used = { calls: 0, searches: 0, chars: 0 };
	const trees = new Map();
	let defaultBranch = null;

	async function getDefaultBranch() {
		if (!defaultBranch) {
			const { data } = await github.rest.repos.get({ owner: OWNER, repo: REPO });
			defaultBranch = data.default_branch;
		}
		return defaultBranch;
	}

	async function readFile(input) {
		checkKeys(input, ['path', 'ref', 'start_line', 'end_line', 'grep']);
		const path = checkPath(input.path);
		const ref = checkRef(input.ref, await getDefaultBranch());
		const start = checkLine(input.start_line, 'start_line') ?? 1;
		const end = checkLine(input.end_line, 'end_line');
		const { data } = await github.rest.repos.getContent({ owner: OWNER, repo: REPO, path, ref, mediaType: { format: 'raw' } });
		if (typeof data !== 'string') {
			throw new ToolInputError(`\`${path}\` is a directory; use winui_find_files to list it`);
		}
		const lines = data.split('\n');
		if (input.grep !== undefined && input.grep !== null) {
			const needle = checkQuery(input.grep);
			const hits = lines.map((l, i) => [i + 1, l]).filter(([, l]) => l.includes(needle));
			const shown = hits.slice(0, lim.grepResults).map(([n, l]) => `${n}\t${l.length > 300 ? `${l.slice(0, 300)}…` : l}`);
			const more = hits.length > lim.grepResults ? [`[${hits.length - lim.grepResults} more matches not shown; use a more specific grep]`] : [];
			return cut([`${path} @ ${ref} (${lines.length} lines): ${hits.length} line(s) contain "${needle}"`, ...shown, ...more].join('\n'), lim.resultChars, 'use a more specific grep');
		}
		const last = Math.min(end ?? lines.length, lines.length);
		const body = lines.slice(start - 1, last).map((l, i) => `${start + i}\t${l}`).join('\n');
		const header = `${path} @ ${ref} (${lines.length} lines; showing ${start}-${last})`;
		return cut(`${header}\n${body}`, lim.resultChars, `the file has ${lines.length} lines; read the rest with start_line/end_line`);
	}

	async function findFiles(input) {
		checkKeys(input, ['query', 'ref']);
		const terms = checkQuery(input.query).toLowerCase().split(/\s+/);
		const ref = checkRef(input.ref, await getDefaultBranch());
		if (!trees.has(ref)) {
			trees.set(ref, github.rest.git.getTree({ owner: OWNER, repo: REPO, tree_sha: ref, recursive: 'true' }).then(r => r.data));
		}
		const tree = await trees.get(ref);
		const matches = tree.tree.filter(e => e.type === 'blob' && terms.every(t => e.path.toLowerCase().includes(t))).map(e => e.path);
		const notes = [];
		if (matches.length > lim.findResults) {
			notes.push(`${matches.length - lim.findResults} more not shown; narrow the query`);
		}
		if (tree.truncated) {
			notes.push('the repository listing was truncated by GitHub, so some files may be missing');
		}
		const head = `${matches.length} file(s) @ ${ref} matching "${terms.join(' ')}"`;
		return [head, ...matches.slice(0, lim.findResults), ...notes.map(n => `[${n}]`)].join('\n');
	}

	async function searchCode(input) {
		checkKeys(input, ['query']);
		if (used.searches >= lim.searches) {
			throw new ToolInputError('code search budget used up; use winui_find_files');
		}
		used.searches++;
		const terms = checkQuery(input.query).replace(/\b(repo|org|user|owner):\S*/gi, '').trim();
		if (!terms) {
			throw new ToolInputError('`query` has no search terms');
		}
		try {
			const { data } = await github.rest.search.code({ q: `${terms} repo:${OWNER}/${REPO}`, per_page: 30 });
			const paths = [...new Set(data.items.map(i => i.path))];
			return [`${data.total_count} match(es) on the default branch for "${terms}"`, ...paths].join('\n');
		} catch (e) {
			throw new ToolInputError(`code search failed (HTTP ${e.status ?? '?'}); use winui_find_files and winui_read_file instead`);
		}
	}

	const handlers = { winui_read_file: readFile, winui_find_files: findFiles, winui_search_code: searchCode };

	async function runOne(block) {
		const handler = Object.hasOwn(handlers, block.name) ? handlers[block.name] : null;
		if (!handler) {
			return `unknown tool \`${String(block.name).slice(0, 50)}\``;
		}
		if (used.calls >= lim.calls || used.chars >= lim.totalChars) {
			return 'tool budget used up: finish the review with what you have';
		}
		used.calls++;
		try {
			const text = await handler(block.input);
			used.chars += text.length;
			return { text };
		} catch (e) {
			if (e instanceof ToolInputError) {
				return e.message;
			}
			if (e.status === 404) {
				return 'not found: check the path and ref with winui_find_files';
			}
			return `GitHub request failed (HTTP ${e.status ?? '?'})`;
		}
	}

	// One result per tool_use block, in order, so they all go back in one user message.
	async function run(blocks) {
		const results = [];
		for (const block of blocks) {
			const out = await runOne(block);
			results.push(typeof out === 'string'
				? { type: 'tool_result', tool_use_id: block.id, is_error: true, content: out }
				: { type: 'tool_result', tool_use_id: block.id, content: out.text });
		}
		return results;
	}

	return { definitions: TOOL_DEFINITIONS, run, stats: () => ({ ...used }) };
}

module.exports = { OWNER, REPO, LIMITS, TOOL_DEFINITIONS, createTools };
