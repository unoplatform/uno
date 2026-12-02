'use strict';

const { pass, fail } = require('./helpers');

const TYPES = ['feat', 'fix', 'docs', 'test', 'perf', 'chore', 'ci', 'build', 'refactor', 'style', 'revert'];
const CONVENTIONAL = new RegExp(`^(${TYPES.join('|')})(\\([^()\\s][^()]*\\))?!?: \\S`);

module.exports = {
	id: 'title',
	title: 'Conventional Commit title',
	help: `Use the [Conventional Commits](https://platform.uno/docs/articles/uno-development/git-conventional-commits.html) format, e.g. \`fix(listview): Keep selection on reset\`. Allowed types: ${TYPES.map(t => `\`${t}\``).join(', ')}.`,
	evaluate(ctx) {
		return CONVENTIONAL.test(ctx.pr.title.trim())
			? pass('Title follows Conventional Commits')
			: fail('Title is not in `type(scope): description` format');
	},
	TYPES,
};
