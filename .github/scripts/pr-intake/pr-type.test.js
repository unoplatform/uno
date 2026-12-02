'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { PR_TYPES, parsePrType, labelsForPrType } = require('./pr-type');

const templatePath = path.join(__dirname, '..', '..', 'pull_request_template.md');
const template = fs.readFileSync(templatePath, 'utf8');

function tick(body, text) {
	return body.replace(`- [ ] ${text}`, `- [x] ${text}`);
}

test('the unedited template has a PR Type section with nothing ticked', () => {
	assert.deepEqual(parsePrType(template), { found: true, types: [], format: 'checkbox', primary: null, companions: [], error: 'none' });
});

test('every box in the template maps to a distinct type', () => {
	const section = template.split('## PR Type:')[1].split('## What changed')[0];
	const lines = section.split('\n').filter(l => l.startsWith('- [ ] '));
	assert.equal(lines.length, PR_TYPES.length);
	const ids = lines.map(l => parsePrType(`## PR Type:\n${l.replace('[ ]', '[x]')}`).types[0]);
	assert.deepEqual(ids, PR_TYPES.map(t => t.id));
});

test('a single ticked box is reported', () => {
	assert.deepEqual(parsePrType(tick(template, '🐞 Bugfix')).types, ['bugfix']);
	assert.deepEqual(parsePrType(tick(template, '📚 Documentation content changes')).types, ['docs']);
});

test('an upper-case X counts as ticked', () => {
	assert.deepEqual(parsePrType('## PR Type:\n- [X] ✨ Feature\n- [ ] 🐞 Bugfix').types, ['feature']);
});

test('several ticked boxes are all reported', () => {
	const body = tick(tick(template, '🐞 Bugfix'), '🔄 Refactoring (no functional changes, no API changes)');
	assert.deepEqual(parsePrType(body).types, ['bugfix', 'refactoring']);
});

test('boxes in the checklist section do not count as a type', () => {
	const body = tick(template, 'I understand the code I am submitting and can explain how it works.');
	assert.deepEqual(parsePrType(body).types, []);
});

test('boxes inside HTML comments are ignored', () => {
	assert.deepEqual(parsePrType('## PR Type:\n<!--\n- [x] 🐞 Bugfix\n-->\n- [ ] ✨ Feature').types, []);
});

test('an unrecognized ticked box counts as other', () => {
	assert.deepEqual(parsePrType('## PR Type:\n- [x] 🦄 Something new').types, ['other']);
});

test('CRLF line endings are handled', () => {
	assert.deepEqual(parsePrType('## PR Type:\r\n- [x] 🐞 Bugfix\r\n## What changed?\r\n- [x] ✨ Feature').types, ['bugfix']);
});

test('the legacy pasted-label format is read', () => {
	const body = '**GitHub Issue:** closes #1\n\n## PR Type:\n\n🐞 Bugfix\n\n## What changed? 🚀\n\nStuff';
	assert.deepEqual(parsePrType(body), { found: true, types: ['bugfix'], format: 'legacy', primary: 'bugfix', companions: [], error: null });
});

test('the legacy format ignores the old commented-out label list', () => {
	const body = '## PR Type:\n\n<!--\nCopy the label\n\n🐞 Bugfix\n✨ Feature\n-->\n\n## What changed?';
	assert.deepEqual(parsePrType(body), { found: true, types: [], format: 'legacy', primary: null, companions: [], error: 'none' });
});

test('the WinUI sync bot body parses as other', () => {
	const body = '**GitHub Issue:** closes #7\n\n## PR Type:\n\n💬 Other: automated sync of ported WinUI code\n\n## What changed? 🚀';
	assert.deepEqual(parsePrType(body).types, ['other']);
});

test('a body without the section is reported as not found', () => {
	const none = { found: false, types: [], format: 'none', primary: null, companions: [], error: 'none' };
	assert.deepEqual(parsePrType('Just a description'), none);
	assert.deepEqual(parsePrType(null), none);
});

const DOCS = '📚 Documentation content changes';

test('documentation is a companion: feature + docs has feature as primary', () => {
	const parsed = parsePrType(tick(tick(template, '✨ Feature'), DOCS));
	assert.equal(parsed.primary, 'feature');
	assert.deepEqual(parsed.companions, ['docs']);
	assert.equal(parsed.error, null);
});

test('documentation alone is the primary type', () => {
	const parsed = parsePrType(tick(template, DOCS));
	assert.equal(parsed.primary, 'docs');
	assert.deepEqual(parsed.companions, []);
	assert.equal(parsed.error, null);
});

test('two primary types are an error, with or without docs', () => {
	for (const body of [
		tick(tick(template, '✨ Feature'), '🐞 Bugfix'),
		tick(tick(tick(template, '✨ Feature'), '🐞 Bugfix'), DOCS),
	]) {
		const parsed = parsePrType(body);
		assert.equal(parsed.error, 'multiple');
		assert.equal(parsed.primary, null);
		assert.deepEqual(parsed.companions, []);
	}
});

test('tests only is not a companion', () => {
	assert.equal(parsePrType(tick(tick(template, '✨ Feature'), '🧪 Tests only')).error, 'multiple');
});

test('labels: primary type plus companions, only when they exist', () => {
	const existing = ['kind/bug', 'kind/enhancement', 'kind/documentation'];
	const labels = body => labelsForPrType(parsePrType(body), existing);
	assert.deepEqual(labels(tick(template, '🐞 Bugfix')), ['kind/bug']);
	assert.deepEqual(labels(tick(tick(template, '✨ Feature'), DOCS)), ['kind/enhancement', 'kind/documentation']);
	assert.deepEqual(labels(tick(template, DOCS)), ['kind/documentation']);
	assert.deepEqual(labels(tick(tick(template, '🔄 Refactoring (no functional changes, no API changes)'), DOCS)), ['kind/documentation']);
	assert.deepEqual(labels(tick(template, '💬 Other (please describe below)')), []);
	assert.deepEqual(labels(tick(tick(template, '✨ Feature'), '🐞 Bugfix')), []);
	assert.deepEqual(labels(tick(tick(tick(template, '✨ Feature'), '🐞 Bugfix'), DOCS)), []);
	assert.deepEqual(labels(template), []);
});
