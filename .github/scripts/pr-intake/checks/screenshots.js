'use strict';

const { pass, fail, skip } = require('./helpers');
const { isTestOrSample } = require('./tests-changed');
// Shared with the `has-screenshots` labeler, so the label and this check always agree.
const { hasMedia } = require('../../pr-labels/media-labels');

const VISUAL_FILES = [
	p => p.endsWith('.xaml'),
	p => /(^|\/)Themes\//.test(p),
	p => /^src\/Uno\.UI\.Composition(\.[^/]+)?\//.test(p),
];

const NON_VISUAL_TYPES = new Set(['refactoring', 'tests', 'build', 'dependency', 'docs']);

function isVisualFile(filename) {
	return !isTestOrSample(filename) && VISUAL_FILES.some(rule => rule(filename));
}

module.exports = {
	id: 'screenshots',
	title: 'Screenshots for visual changes',
	help: 'Add before/after screenshots, or a short recording, under **Screenshots or recordings**. From the command line: `gh pr edit --attach <file>`. See [screenshots and recordings](https://platform.uno/docs/articles/contributing/guidelines/pull-requests.html#screenshots-and-recordings). If nothing visible changed, waive it: `/intake ignore "screenshots" "No visible change"`.',
	draftOnFail: false,
	evaluate(ctx) {
		const types = ctx.prType.types;
		if (types.length > 0 && types.every(t => NON_VISUAL_TYPES.has(t))) {
			return skip('Not expected for the ticked PR types');
		}
		const visual = ctx.files.filter(f => f.status !== 'removed' && isVisualFile(f.filename));
		if (visual.length === 0) {
			return skip('No XAML, theme or composition files changed');
		}
		return hasMedia(ctx.pr.body)
			? pass('Description shows screenshots or a recording')
			: fail(`${visual.length} XAML/theme/composition file(s) changed, but the description has no screenshots`);
	},
	isVisualFile,
};
