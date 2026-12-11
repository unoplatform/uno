'use strict';

const { pass, fail, skip, stripComments } = require('./helpers');

/** Text under the "What changed?" heading, without comments. */
function whatChanged(body) {
	const lines = stripComments(body).replace(/\r\n?/g, '\n').split('\n');
	const start = lines.findIndex(l => /^#{1,6}\s*What changed\b/i.test(l));
	if (start < 0) {
		return '';
	}
	const end = lines.findIndex((l, i) => i > start && /^#{1,6}\s/.test(l));
	return lines.slice(start + 1, end < 0 ? lines.length : end).join('\n').trim();
}

module.exports = {
	id: 'breaking-change',
	title: 'Breaking change described',
	help: 'Describe the impact and the migration path under **What changed?**. See [breaking changes](https://platform.uno/docs/articles/contributing/guidelines/breaking-changes.html).',
	draftOnFail: false,
	evaluate(ctx) {
		if (!ctx.prType.types.includes('breaking')) {
			return skip('Not a breaking change');
		}
		return whatChanged(ctx.pr.body)
			? pass('Described under What changed?')
			: fail('Breaking change ticked, but **What changed?** is empty');
	},
};
