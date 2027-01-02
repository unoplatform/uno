'use strict';

const { pass, fail } = require('./helpers');
const { code } = require('../markdown');

module.exports = {
	id: 'target-branch',
	title: 'Targets master or a release branch',
	help: 'Change the base branch to `master` (or a `release/*` branch for a backport).',
	evaluate(ctx) {
		const base = ctx.pr.baseRef;
		if (ctx.config.allowedBaseBranches.some(p => p.test(base))) {
			return pass(`Targets ${code(base)}`);
		}
		if (ctx.stackParent) {
			return pass(`Stacked on #${ctx.stackParent.number}`);
		}
		return fail(`Targets ${code(base)}`);
	},
};
