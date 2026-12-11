'use strict';

const { DASHBOARD_MARKER, serializeState } = require('./state');

const ICONS = { pass: '✅', fail: '❌', pending: '⏳', skip: '➖', waived: '🙈' };

/** Neutralizes HTML and @-mentions in text that may come from users. */
function sanitize(text) {
	return String(text ?? '')
		.replace(/[\r\n]+/g, ' ')
		.replace(/</g, '&lt;')
		.replace(/>/g, '&gt;')
		.replace(/@(?=[\w-])/g, '@​');
}

/** Sanitizes text for a Markdown table cell, which also needs backslashes and pipes escaped. */
function cell(text) {
	return sanitize(text).replace(/\\/g, '\\\\').replace(/\|/g, '\\|');
}

function row(result) {
	if (result.waiver) {
		return `| ${ICONS.waived} | ${result.title} | Ignored by \`${cell(result.waiver.by)}\`: ${cell(result.waiver.reason)} |`;
	}
	return `| ${ICONS[result.status] ?? '❔'} | ${result.title} | ${cell(result.summary)} |`;
}

/**
 * Renders the dashboard comment.
 * @param {{ results: object[], decision: object, state: object, enforce: boolean, drafted?: boolean, draftError?: string, trigger: string }} input
 */
function renderDashboard({ results, decision, state, enforce, drafted, draftError, trigger }) {
	const lines = [DASHBOARD_MARKER, '## PR intake checklist', ''];

	if (decision.state === 'success') {
		lines.push('Everything is in order. A maintainer will review this PR. 🎉');
	} else if (decision.state === 'pending') {
		lines.push('Nothing to fix right now; waiting for the checks marked ⏳.');
	} else {
		lines.push('Some checks need your attention before this PR is reviewed.');
		if (drafted) {
			lines.push('', '**This PR was converted to draft** because of the failing checks below. Fix them, then click **Ready for review**.');
		} else if (draftError) {
			lines.push('', `This PR should be in draft, but converting it failed: ${sanitize(draftError)}`);
		} else if (!enforce && decision.failing.some(r => r.draftOnFail)) {
			lines.push('', '_Dry run: once enforcement is enabled, PRs with failing checks are converted to draft._');
		}
	}

	lines.push('', '| | Check | Details |', '|---|---|---|', ...results.map(row));

	const help = decision.failing.filter(r => r.help);
	if (help.length > 0) {
		lines.push('', '### How to fix', '');
		for (const r of help) {
			lines.push(`- **${r.title}**: ${r.help}`);
		}
	}

	lines.push(
		'',
		'<details><summary>Commands and more</summary>',
		'',
		'This comment is updated on every push and description edit. The PR author or a maintainer can comment:',
		'',
		`- \`${trigger} ignore "<check>" "<reason>"\` to waive a check that does not apply`,
		`- \`${trigger} unignore "<check>"\` to undo that`,
		`- \`${trigger} recheck\` to re-run the checks`,
		`- \`${trigger} update-branch\` (or \`update\`) to merge the base branch in, \`${trigger} mark-draft\`, \`${trigger} close\``,
		'',
		`Code owners of the changed files (\`.github/CODEOWNERS\`) and maintainers can also triage: \`${trigger} add-label "<label>"\`, \`remove-label "<label>"\`, \`rename "<title>"\`, \`close\`, \`reopen\`, \`mark-draft\`, \`update-branch\`.`,
		'',
		'See the [PR guidelines](https://platform.uno/docs/articles/contributing/guidelines/pull-requests.html) and the [AI contribution policy](https://github.com/unoplatform/uno/blob/master/AI_POLICY.md).',
		'',
		'</details>',
		'',
		serializeState(state),
	);
	return lines.join('\n');
}

function renderCommandReply(outcomes, trigger) {
	return outcomes.map(o => `${o.ok ? '✅' : '⚠️'} \`${sanitize(o.command)}\`: ${sanitize(o.message)}`).join('\n')
		+ `\n\n<sub>PR intake bot · \`${trigger} recheck\` re-runs the checks</sub>`;
}

module.exports = { renderDashboard, renderCommandReply, sanitize };
