'use strict';

const { pass, fail } = require('./helpers');
const { getType } = require('../pr-type');

module.exports = {
	id: 'pr-type',
	title: 'One PR type ticked',
	help: 'Tick exactly one box under **PR Type** in the description. If more than one applies, split the PR.',
	evaluate(ctx) {
		const { found, types } = ctx.prType;
		if (!found) {
			return fail('The description has no **PR Type** section');
		}
		if (types.length === 0) {
			return fail('No PR type ticked');
		}
		const titles = types.map(id => getType(id)?.title ?? id);
		if (types.length > 1) {
			return fail(`${types.length} types ticked: ${titles.join(', ')}`);
		}
		return pass(titles[0]);
	},
};
