'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { parseArtifact, verifyRunAndPr } = require('./validate');

const SHA = 'a'.repeat(40);
const OTHER_SHA = 'b'.repeat(40);

test('parseArtifact accepts a well-formed reference', () => {
	assert.deepEqual(parseArtifact(JSON.stringify({ number: 123, head_sha: SHA })), { number: 123, headSha: SHA });
});

test('parseArtifact rejects malformed or hostile content', () => {
	const bad = [
		'',
		'not json',
		'[]',
		'null',
		JSON.stringify({ number: '123', head_sha: SHA }),
		JSON.stringify({ number: 1.5, head_sha: SHA }),
		JSON.stringify({ number: -1, head_sha: SHA }),
		JSON.stringify({ number: 0, head_sha: SHA }),
		JSON.stringify({ number: 1e12, head_sha: SHA }),
		JSON.stringify({ number: 1, head_sha: 'abc' }),
		JSON.stringify({ number: 1, head_sha: SHA.toUpperCase() }),
		JSON.stringify({ number: 1, head_sha: `${SHA}; rm -rf /` }),
		JSON.stringify({ number: 1, head_sha: SHA, pad: 'x'.repeat(2000) }),
	];
	for (const text of bad) {
		assert.throws(() => parseArtifact(text), undefined, text.slice(0, 60));
	}
});

function fixture() {
	return {
		run: {
			event: 'pull_request',
			path: '.github/workflows/ai-review-collect.yml',
			conclusion: 'success',
			head_sha: SHA,
			head_repository: { full_name: 'someone/uno' },
		},
		pr: {
			number: 7,
			head: { sha: SHA, repo: { full_name: 'someone/uno' } },
			base: { repo: { full_name: 'unoplatform/uno' } },
		},
		artifact: { number: 7, headSha: SHA },
		repoFullName: 'unoplatform/uno',
		collectorPath: '.github/workflows/ai-review-collect.yml',
	};
}

test('verifyRunAndPr accepts a matching fork PR', () => {
	assert.deepEqual(verifyRunAndPr(fixture()), []);
});

test('verifyRunAndPr rejects a forged PR number (other PR, other head)', () => {
	const f = fixture();
	f.artifact.number = 8;
	f.pr.number = 8;
	f.pr.head.sha = OTHER_SHA;
	f.pr.head.repo.full_name = 'victim/uno';
	const problems = verifyRunAndPr(f);
	assert.ok(problems.some(p => p.includes('PR head SHA')));
	assert.ok(problems.some(p => p.includes('head repository')));
});

test('verifyRunAndPr rejects a stale run after a new push', () => {
	const f = fixture();
	f.pr.head.sha = OTHER_SHA;
	assert.ok(verifyRunAndPr(f).length > 0);
});

test('verifyRunAndPr rejects non-PR events, other workflows and failed runs', () => {
	for (const mutate of [
		f => (f.run.event = 'push'),
		f => (f.run.path = '.github/workflows/evil.yml'),
		f => (f.run.conclusion = 'failure'),
		f => (f.artifact.headSha = OTHER_SHA),
		f => (f.pr.base.repo.full_name = 'other/repo'),
		f => (f.pr.head.repo = null),
	]) {
		const f = fixture();
		mutate(f);
		assert.ok(verifyRunAndPr(f).length > 0);
	}
});
