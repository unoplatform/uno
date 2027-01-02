'use strict';

const LABEL = 'has-screenshots';

const URL = String.raw`https?:\/\/[^\s)"'<>\]]+`;
const MARKDOWN_IMAGE = new RegExp(String.raw`!\[[^\]]*\]\(\s*<?${URL}`, 'i');
const HTML_MEDIA = new RegExp(String.raw`<(img|video|source)\b[^>]*\bsrc\s*=\s*["']?${URL}`, 'i');
const ANY_URL = new RegExp(URL, 'gi');
// GitHub uploads (drag and drop, `gh --attach`) have no file extension; a video is a bare URL.
const UPLOAD_URL = /^https?:\/\/(github\.com\/user-attachments\/assets\/|(private-)?user-images\.githubusercontent\.com\/)/i;
// A code span ends at a run of as many backticks as it started with.
const CODE_SPAN = /(?<!`)(`+)(?!`).*?(?<!`)\1(?!`)/g;
const MEDIA_EXTENSION = /\.(png|jpe?g|gif|webp|svg|bmp|apng|avif|mp4|mov|webm|m4v)([?#]|$)/i;

function stripCode(text) {
	const kept = [];
	let fence = null;
	for (const line of text.split('\n')) {
		const marker = /^\s*(`{3,}|~{3,})/.exec(line);
		if (fence) {
			if (marker && marker[1][0] === fence[0] && marker[1].length >= fence.length) {
				fence = null;
			}
		} else if (marker) {
			fence = marker[1];
		} else {
			kept.push(line.replace(CODE_SPAN, ''));
		}
	}
	return kept.join('\n');
}

/** True when the PR body shows an image or a video: template comments and code don't count. */
function hasMedia(body) {
	const text = stripCode(String(body ?? '').replace(/\r\n?/g, '\n').replace(/<!--[\s\S]*?(-->|$)/g, ''));
	if (MARKDOWN_IMAGE.test(text) || HTML_MEDIA.test(text)) {
		return true;
	}
	return (text.match(ANY_URL) ?? []).some(url => UPLOAD_URL.test(url) || MEDIA_EXTENSION.test(url));
}

/** Adds `has-screenshots` when the description has media, removes it when it no longer does. */
async function run({ github, context, core }) {
	const eventPr = context.payload.pull_request;
	if (!eventPr) {
		core.info('No pull_request payload, skipping.');
		return;
	}

	const { owner, repo } = context.repo;
	const issue = { owner, repo, issue_number: eventPr.number };

	// A queued run can carry a stale body; read the current one.
	const { data: pr } = await github.rest.pulls.get({ owner, repo, pull_number: eventPr.number });
	const want = hasMedia(pr.body);
	const has = (pr.labels ?? []).some(l => l.name === LABEL);
	core.info(`PR #${pr.number}: media in description: ${want}, labeled: ${has}.`);

	if (want && !has) {
		await github.rest.issues.addLabels({ ...issue, labels: [LABEL] });
	} else if (!want && has) {
		try {
			await github.rest.issues.removeLabel({ ...issue, name: LABEL });
		} catch (err) {
			if (err.status !== 404) {
				throw err;
			}
		}
	}
}

module.exports = { LABEL, hasMedia, run };
