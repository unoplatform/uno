'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { LABEL, hasMedia, run } = require('./media-labels');

const asset = 'https://github.com/user-attachments/assets/0f6b1c1e-4a7d-4a52-9d55-1a2b3c4d5e6f';

test('detects images and videos', () => {
	for (const body of [
		`![Before](${asset})`,
		`| Before | After |\n| - | - |\n| ![a](${asset}) | ![b](${asset}) |`,
		`<img width="400" alt="after" src="${asset}" />`,
		`<img src='https://user-images.githubusercontent.com/1/2.png'>`,
		`<video src="${asset}" controls></video>`,
		// A video uploaded by `gh --attach` or drag and drop is a bare URL in its own paragraph.
		`Recording:\n\n${asset}\n`,
		'https://private-user-images.githubusercontent.com/1/2-3.png?jwt=abc',
		'See https://i.imgur.com/abc.gif for the animation.',
		'![](https://example.com/demo.MP4)',
	]) {
		assert.ok(hasMedia(body), body);
	}
});

test('ignores what does not render as media', () => {
	for (const body of [
		null,
		'',
		'Fixes the button color.',
		`<!-- ![Before](${asset}) -->`,
		'<!--\n| Before | After |\n| ![Before](./before.png) | ![After](./after.png) |\n-->',
		// A local path that was never uploaded with --attach is a broken image.
		'![Before](./before.png)',
		'<img src="after.png">',
		`\`![x](${asset})\``,
		`\`\`\`md\n![x](${asset})\n\`\`\``,
		'~~~\nhttps://i.imgur.com/abc.png\n~~~',
		'https://github.com/unoplatform/uno/pull/123',
		'https://github.com/user-attachments/files/123/repro.zip',
		'[the screenshot](https://example.com/page)',
		'An unterminated comment <!-- ![x](https://i.imgur.com/a.png)',
	]) {
		assert.ok(!hasMedia(body), String(body));
	}
});

test('the PR template, filled with nothing, has no media', () => {
	const template = fs.readFileSync(path.join(__dirname, '..', '..', 'pull_request_template.md'), 'utf8');
	assert.ok(!hasMedia(template));
	assert.match(template, /^## Screenshots or recordings\b/m);
});

function fakeGithub({ body, labels = [], removeStatus } = {}) {
	const calls = { added: [], removed: [] };
	const github = {
		rest: {
			pulls: {
				get: async () => ({ data: { number: 7, body, labels: labels.map(name => ({ name })) } }),
			},
			issues: {
				addLabels: async ({ labels: added }) => { calls.added.push(...added); },
				removeLabel: async ({ name }) => {
					if (removeStatus) {
						const err = new Error('removeLabel failed');
						err.status = removeStatus;
						throw err;
					}
					calls.removed.push(name);
				},
			},
		},
	};
	return { github, calls };
}

const context = { repo: { owner: 'o', repo: 'r' }, payload: { pull_request: { number: 7 } } };
const core = { info() {} };

test('run adds the label when the body has media', async () => {
	const { github, calls } = fakeGithub({ body: `![a](${asset})` });
	await run({ github, context, core });
	assert.deepEqual(calls, { added: [LABEL], removed: [] });
});

test('run removes the label when the media is gone', async () => {
	const { github, calls } = fakeGithub({ body: 'no media', labels: [LABEL, 'kind/bug'] });
	await run({ github, context, core });
	assert.deepEqual(calls, { added: [], removed: [LABEL] });
});

test('run leaves a correct label alone', async () => {
	for (const [body, labels] of [[`![a](${asset})`, [LABEL]], ['no media', []]]) {
		const { github, calls } = fakeGithub({ body, labels });
		await run({ github, context, core });
		assert.deepEqual(calls, { added: [], removed: [] });
	}
});

test('run tolerates a label that is already gone, and rethrows other errors', async () => {
	await run({ ...fakeGithub({ body: '', labels: [LABEL], removeStatus: 404 }), context, core });
	await assert.rejects(run({ ...fakeGithub({ body: '', labels: [LABEL], removeStatus: 500 }), context, core }));
});

test('run skips events without a pull request', async () => {
	const { github, calls } = fakeGithub({ body: `![a](${asset})` });
	await run({ github, context: { ...context, payload: {} }, core });
	assert.deepEqual(calls, { added: [], removed: [] });
});
