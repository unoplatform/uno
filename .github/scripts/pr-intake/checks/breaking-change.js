'use strict';

const { pass, fail, skip, stripComments } = require('./helpers');
const { fencedLines } = require('../markdown');

/** Text under the "What changed?" heading and its subheadings, without the headings and comments. */
function whatChanged(body) {
	const lines = stripComments(body).replace(/\r\n?/g, '\n').split('\n');
	const fenced = fencedLines(lines);
	const start = lines.findIndex((l, i) => !fenced[i] && /^#{1,6}\s*What changed\b/i.test(l));
	if (start < 0) {
		return '';
	}
	const level = i => fenced[i] ? Infinity : /^(#{1,6})(\s|$)/.exec(lines[i])?.[1].length ?? Infinity;
	const sectionLevel = /^#+/.exec(lines[start])[0].length;
	const end = lines.findIndex((l, i) => i > start && level(i) <= sectionLevel);
	return lines.filter((l, i) => i > start && (end < 0 || i < end) && level(i) === Infinity).join('\n').trim();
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
