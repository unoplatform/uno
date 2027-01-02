'use strict';

const { pass, fail, pending, skip } = require('./helpers');
const { code } = require('../markdown');

// Product code only: no generated stubs, tests, samples, generators or build scripts.
const PRODUCT_FILE = /^src\/.*\.cs$/;
const EXCLUDED = /(^|\/)Generated\/|(^|\/)SamplesApp|Tests?([./]|$)|(^|\/)SourceGenerators\/|\.g\.cs$/;

const PUBLIC_TYPE = /^\+\s*public\s+(?:(?:static|sealed|abstract|partial|readonly|unsafe|ref)\s+)*(?:class|struct|interface|enum|record|delegate)\s+(\w+)/;
const PUBLIC_MEMBER = /^\+\s*public\s+(?!override\b)(?:(?:static|readonly|virtual|abstract|sealed|new|extern|unsafe|async|const|event)\s+)*[\w.<>\[\],?\s]+?\s+(\w+)\s*(?:[({=;]|$)/;
const PUBLIC_CONSTRUCTOR = /^\+\s*public\s+(?:(?:unsafe|extern)\s+)*(\w+)\s*\(/;
const PUBLIC_OPERATOR = /^\+\s*public\s+static\s[^(=]*?\b(operator\s+(?:checked\s+)?[^\w\s(]+)\s*\(/;
const NAMESPACE = /^\s*namespace\s+([\w.]+)/m;

// WinUI/WinRT surface is documented by Microsoft; only Uno-specific namespaces need Uno docs.
const WINUI_NAMESPACE = /^(Microsoft|Windows)\./;

/** New public types/members per file, from the diff's added lines. */
function addedPublicApi(patch) {
	const names = [];
	for (const line of String(patch ?? '').split('\n')) {
		const match = PUBLIC_TYPE.exec(line) ?? PUBLIC_OPERATOR.exec(line) ?? PUBLIC_MEMBER.exec(line) ?? PUBLIC_CONSTRUCTOR.exec(line);
		if (match) {
			names.push(match[1]);
		}
	}
	return names;
}

module.exports = {
	id: 'public-api-docs',
	title: 'Docs for new Uno API',
	help: 'New public API outside the WinUI (`Microsoft.*` / `Windows.*`) namespaces needs documentation under `doc/`. This is a heuristic: if the API is not user-facing, waive it with a reason.',
	draftOnFail: false,
	async evaluate(ctx) {
		if (ctx.files.some(f => f.filename.startsWith('doc/') && f.status !== 'removed')) {
			return pass('Documentation changed');
		}

		const productFiles = ctx.files.filter(f => f.status !== 'removed' && PRODUCT_FILE.test(f.filename) && !EXCLUDED.test(f.filename));

		// GitHub leaves out the diff of very large changes.
		const withoutDiff = productFiles.find(f => f.additions > 0 && f.patch === undefined);
		if (withoutDiff) {
			return pending(`No diff available for ${code(withoutDiff.filename)}, so new public API can't be detected`);
		}

		const candidates = productFiles
			.map(f => ({ file: f, names: addedPublicApi(f.patch) }))
			.filter(c => c.names.length > 0);

		const unoApi = [];
		for (const { file, names } of candidates) {
			const content = await ctx.getFileContent(file.filename);
			if (!content) {
				return pending(`Could not read ${code(file.filename)} to check its namespace`);
			}
			const namespace = NAMESPACE.exec(content)?.[1];
			if (namespace && !WINUI_NAMESPACE.test(namespace)) {
				unoApi.push(`\`${namespace}\`: ${names.slice(0, 5).map(n => `\`${n}\``).join(', ')}`);
			}
		}

		if (candidates.length === 0) {
			return skip('No new public API');
		}
		return unoApi.length === 0
			? pass('New public API is WinUI surface')
			: fail(`New Uno API without docs: ${unoApi.join('; ')}`);
	},
	addedPublicApi,
};
