'use strict';

const { pass, fail, skip, stripComments, isDocsOnly } = require('./helpers');

const REFERENCES = [
	/(?:^|[^\w/#&])#(\d+)\b/, // #123
	/\b[\w.-]+\/[\w.-]+#(\d+)\b/, // owner/repo#123
	/https?:\/\/github\.com\/[\w.-]+\/[\w.-]+\/(?:issues|pull)\/(\d+)\b/i,
];

function findIssueReference(body) {
	const text = stripComments(body);
	for (const pattern of REFERENCES) {
		const match = pattern.exec(text);
		if (match) {
			return match[0].trim();
		}
	}
	return null;
}

module.exports = {
	id: 'issue-linked',
	title: 'Issue linked',
	help: 'Put the issue on the first line: `**GitHub Issue:** closes #123` (or `closes owner/repo#123` for another repository). Documentation-only PRs are exempt.',
	evaluate(ctx) {
		if (ctx.prType.types.length === 1 && ctx.prType.types[0] === 'docs') {
			return skip('Documentation PR');
		}
		if (isDocsOnly(ctx.files)) {
			return skip('Only documentation changed');
		}
		const ref = findIssueReference(ctx.pr.body);
		return ref ? pass(`References ${ref}`) : fail('No issue reference found in the description');
	},
	findIssueReference,
};
