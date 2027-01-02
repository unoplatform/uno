'use strict';

const { pass, fail } = require('./helpers');
const { code } = require('../markdown');

module.exports = {
	id: 'forbidden-files',
	title: 'No forbidden files',
	help: 'Remove local-only files (build overrides, crash dumps, logs, IDE settings) from the PR.',
	evaluate(ctx) {
		const found = [];
		for (const file of ctx.files) {
			if (file.status === 'removed') {
				continue;
			}
			const rule = ctx.config.forbiddenFiles.find(r => r.pattern.test(file.filename));
			if (rule) {
				found.push(`${code(file.filename)} (${rule.reason})`);
			}
		}
		return found.length === 0 ? pass('None') : fail(found.join(', '));
	},
};
