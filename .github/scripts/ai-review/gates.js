'use strict';

const MUTE_LABEL = 'pr-reviewer-muted';
const REVIEW_MARKER_PREFIX = '<!-- uno-ai-review:sha=';
const SIZE_SKIP_MARKER = '<!-- uno-ai-review:size-skip -->';
const BUDGET_SKIP_MARKER = '<!-- uno-ai-review:budget-skip -->';
const BOT_LOGIN = 'github-actions[bot]';
const MAINTAINER_ASSOCIATIONS = ['OWNER', 'MEMBER', 'COLLABORATOR'];
const MAINTAINER_PERMISSIONS = ['admin', 'maintain', 'write'];

const DEFAULTS = Object.freeze({
	maxChangedLines: 1500,
	maxChangedFiles: 100,
	dailyBudget: 40,
	dailyPerAuthor: 5,
});

function parseIntOr(value, fallback, { min = 0, max = 1_000_000 } = {}) {
	if (value === undefined || value === null || String(value).trim() === '') {
		return fallback;
	}
	const text = String(value).trim();
	if (!/^\d+$/.test(text)) {
		return fallback;
	}
	const n = Number(text);
	return n < min || n > max ? fallback : n;
}

function readConfig(env) {
	return {
		maxChangedLines: parseIntOr(env.AI_REVIEW_MAX_CHANGED_LINES, DEFAULTS.maxChangedLines, { min: 1 }),
		maxChangedFiles: parseIntOr(env.AI_REVIEW_MAX_CHANGED_FILES, DEFAULTS.maxChangedFiles, { min: 1 }),
		dailyBudget: parseIntOr(env.AI_REVIEW_DAILY_BUDGET, DEFAULTS.dailyBudget, { min: 0, max: 10_000 }),
		dailyPerAuthor: parseIntOr(env.AI_REVIEW_DAILY_PER_AUTHOR, DEFAULTS.dailyPerAuthor, { min: 0, max: 10_000 }),
	};
}

const REVIEW_MARKER_RE = /<!-- uno-ai-review:sha=([0-9a-f]{40})(?: base=([0-9a-f]{40}))? -->/;

// The base lets the next review rebuild this commit's PR diff and review only what changed.
function reviewMarker(sha, baseSha = null) {
	return baseSha ? `${REVIEW_MARKER_PREFIX}${sha} base=${baseSha} -->` : `${REVIEW_MARKER_PREFIX}${sha} -->`;
}

// Our reviews only: the sanitizer stops model output from forging the marker,
// and anyone else's review is ignored.
function parseOwnReview(r) {
	if (r?.user?.login !== BOT_LOGIN || typeof r.body !== 'string') {
		return null;
	}
	const m = REVIEW_MARKER_RE.exec(r.body);
	return m ? { id: r.id, sha: m[1], base: m[2] ?? null, body: r.body } : null;
}

function latestOwnReview(reviews) {
	const own = (reviews || []).map(parseOwnReview).filter(Boolean);
	return own.length > 0 ? own.reduce((a, b) => (b.id > a.id ? b : a)) : null;
}

function hasReviewForSha(reviews, sha) {
	return (reviews || []).some(r => parseOwnReview(r)?.sha === sha);
}

function hasBotComment(comments, marker) {
	return (comments || []).some(c => c?.user?.login === BOT_LOGIN && typeof c.body === 'string' && c.body.includes(marker));
}

function hasSizeSkipComment(comments) {
	return hasBotComment(comments, SIZE_SKIP_MARKER);
}

function hasBudgetSkipComment(comments) {
	return hasBotComment(comments, BUDGET_SKIP_MARKER);
}

// `author_association` can show private org members as CONTRIBUTOR, so the
// caller falls back to the author's repository permission.
function isMaintainerAssociation(pr) {
	return MAINTAINER_ASSOCIATIONS.includes(pr?.author_association);
}

function isMaintainerPermission(permission) {
	return MAINTAINER_PERMISSIONS.includes(permission);
}

// Cheap gates first, then the ones that cost API calls (handled by the caller).
// Maintainers skip the size limit; the budget is the caller's (they skip it too).
// Returns { review: true } or { review: false, reason, sizeComment? }.
function decide(pr, config, { maintainer = false } = {}) {
	if (pr.state !== 'open') {
		return { review: false, reason: `PR is ${pr.state}` };
	}
	if (pr.draft) {
		return { review: false, reason: 'PR is a draft' };
	}
	// Backports (mergify), dependency bumps and sync PRs: already reviewed or not worth the budget.
	// Dependabot-triggered workflow_run jobs also get no secrets, so the call would fail anyway.
	if (pr.user?.type === 'Bot') {
		return { review: false, reason: `PR is by the bot ${pr.user.login}` };
	}
	const labels = (pr.labels || []).map(l => (typeof l === 'string' ? l : l?.name));
	if (labels.includes(MUTE_LABEL)) {
		return { review: false, reason: `PR has the '${MUTE_LABEL}' label` };
	}
	const changedLines = (pr.additions || 0) + (pr.deletions || 0);
	if (!maintainer && (changedLines > config.maxChangedLines || (pr.changed_files || 0) > config.maxChangedFiles)) {
		return {
			review: false,
			reason: `PR changes ${changedLines} lines in ${pr.changed_files} files (limit ${config.maxChangedLines} lines / ${config.maxChangedFiles} files)`,
			sizeComment: true,
		};
	}
	return { review: true };
}

function sizeSkipComment(pr, config) {
	const changedLines = (pr.additions || 0) + (pr.deletions || 0);
	return [
		SIZE_SKIP_MARKER,
		`The automated AI first-pass review was skipped: this PR changes ${changedLines} lines in ${pr.changed_files} files, over the limit of ${config.maxChangedLines} lines / ${config.maxChangedFiles} files.`,
		'',
		'Splitting it into smaller PRs makes it easier to review, for humans too. A maintainer can still start the review by hand.',
	].join('\n');
}

// The diff is too big for one review even within the line/file limits
// (e.g. long generated lines). Shares the size-skip marker: one comment per PR.
function diffSkipComment() {
	return [
		SIZE_SKIP_MARKER,
		'The automated AI first-pass review was skipped: this PR\'s diff is too large to review in one pass.',
		'',
		'Splitting it into smaller PRs makes it easier to review, for humans too. A maintainer can still start the review by hand.',
	].join('\n');
}

// Re-checked after the gate, before the model call and again before posting:
// a PR closed, turned back into a draft or muted meanwhile gets no review.
// A review started by hand (`force`) only needs the PR to be open.
function stopReason(pr, { force = false } = {}) {
	if (pr.state !== 'open') {
		return `PR is ${pr.state}`;
	}
	if (force) {
		return null;
	}
	if (pr.draft) {
		return 'PR is a draft';
	}
	const labels = (pr.labels || []).map(l => (typeof l === 'string' ? l : l?.name));
	return labels.includes(MUTE_LABEL) ? `PR has the '${MUTE_LABEL}' label` : null;
}

function budgetSkipComment() {
	return [
		BUDGET_SKIP_MARKER,
		'The automated AI first-pass review was skipped: today\'s budget for reviews of outside contributions is used up.',
		'',
		'Pushes on a later day are reviewed as usual, and a maintainer can start the review by hand. This comment is posted once per PR.',
	].join('\n');
}

module.exports = {
	MUTE_LABEL,
	SIZE_SKIP_MARKER,
	BUDGET_SKIP_MARKER,
	BOT_LOGIN,
	DEFAULTS,
	readConfig,
	isMaintainerAssociation,
	isMaintainerPermission,
	parseIntOr,
	reviewMarker,
	latestOwnReview,
	hasReviewForSha,
	hasSizeSkipComment,
	hasBudgetSkipComment,
	decide,
	sizeSkipComment,
	diffSkipComment,
	budgetSkipComment,
	stopReason,
};
