'use strict';

const DASHBOARD_MARKER = '<!-- pr-intake:dashboard -->';
const STATE_PATTERN = /<!-- pr-intake:state ([A-Za-z0-9+/=]*) -->/;

function emptyState() {
	return { version: 1, waivers: {} };
}

/** Reads the state stored in a dashboard comment body; unknown or corrupt state starts fresh. */
function parseState(commentBody) {
	const match = STATE_PATTERN.exec(String(commentBody ?? ''));
	if (!match) {
		return emptyState();
	}
	try {
		const parsed = JSON.parse(Buffer.from(match[1], 'base64').toString('utf8'));
		if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
			return emptyState();
		}
		const waivers = parsed.waivers && typeof parsed.waivers === 'object' && !Array.isArray(parsed.waivers) ? parsed.waivers : {};
		return { ...parsed, version: 1, waivers };
	} catch {
		return emptyState();
	}
}

/** Base64 keeps user-supplied text (waiver reasons) from closing the HTML comment. */
function serializeState(state) {
	return `<!-- pr-intake:state ${Buffer.from(JSON.stringify(state), 'utf8').toString('base64')} -->`;
}

/** Only the login that this workflow posts as is trusted: any other bot could forge the waivers. */
function isDashboardComment(comment, botLogin) {
	return Boolean(botLogin) && comment?.user?.login === botLogin && String(comment.body ?? '').includes(DASHBOARD_MARKER);
}

module.exports = { DASHBOARD_MARKER, emptyState, parseState, serializeState, isDashboardComment };
