'use strict';

const { pass, fail } = require('./helpers');
const { getType } = require('../pr-type');

const titleOf = id => getType(id)?.title ?? id;

module.exports = {
	id: 'pr-type',
	title: 'PR type selected',
	help: 'Under **PR Type** in the description, tick every type that applies, or delete the boxes that do not apply.',
	evaluate(ctx) {
		const { found, types } = ctx.prType;
		if (!found) {
			return fail('The description has no **PR Type** section');
		}
		if (types.length === 0) {
			return fail('No PR type ticked');
		}
		return pass(types.map(titleOf).join(' + '));
	},
};
