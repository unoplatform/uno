'use strict';

const { pass, fail, pending } = require('./helpers');

module.exports = {
	id: 'mergeable',
	title: 'No merge conflicts',
	help: 'Rebase on the target branch and resolve the conflicts.',
	waivable: false,
	evaluate(ctx) {
		const { mergeable, mergeableState } = ctx.pr;
		if (mergeable === false || mergeableState === 'dirty') {
			return fail('The branch has conflicts with the target branch');
		}
		if (mergeable == null) {
			return pending('GitHub is still computing mergeability');
		}
		return pass('No conflicts');
	},
};
