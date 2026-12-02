'use strict';

const { pass, fail, skip } = require('./helpers');
const { getType } = require('../pr-type');

// "RuntimeTests", "Uno.UI.Tests", "tests/", "foo.test.js" but not "latest" or "Contest".
const TEST_SEGMENT = /(?:^|[^A-Za-z]|(?<=[a-z]))Tests?(?![a-z])|(?:^|[^A-Za-z])tests?(?![a-z])/;
const SAMPLE_PATH = /(^|\/)SamplesApp\b|(^|\/)samples?\//i;

function isTestOrSample(filename) {
	return SAMPLE_PATH.test(filename) || filename.split('/').some(s => TEST_SEGMENT.test(s));
}

module.exports = {
	id: 'tests-changed',
	title: 'Test or sample included',
	help: 'Bug fixes and features need a runtime test, unit test, UI test or SamplesApp sample. See [creating tests](https://platform.uno/docs/articles/contributing/guidelines/creating-tests.html).',
	evaluate(ctx) {
		const { types } = ctx.prType;
		if (types.length !== 1 || !getType(types[0])?.needsTests) {
			return skip('Only required for bug fixes and features');
		}
		const tests = ctx.files.filter(f => f.status !== 'removed' && isTestOrSample(f.filename));
		return tests.length > 0
			? pass(`${tests.length} test/sample file(s) changed`)
			: fail('No test or sample file changed');
	},
	isTestOrSample,
};
