'use strict';

const { pass, fail } = require('./helpers');
const { getType } = require('../pr-type');

const titleOf = id => getType(id)?.title ?? id;

module.exports = {
	id: 'pr-type',
	title: 'One primary PR type',
	help: 'Under **PR Type** in the description, tick one type (plus **Documentation content changes** if the PR also changes docs) or delete the boxes that do not apply. If more than one other type applies, split the PR.',
	evaluate(ctx) {
		const { found, types, primary, companions, error } = ctx.prType;
		if (!found) {
			return fail('The description has no **PR Type** section');
		}
		if (error === 'none') {
			return fail('No PR type ticked');
		}
		if (error === 'multiple') {
			return fail(`More than one primary type selected: ${types.map(titleOf).join(', ')}`);
		}
		return pass([primary, ...companions].map(titleOf).join(' + '));
	},
};
