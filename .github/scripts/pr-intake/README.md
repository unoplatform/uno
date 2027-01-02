# PR intake

Scripts behind the PR intake process: the PR type labels from the PR template, and the PR dashboard bot. Both run from `actions/github-script` after checking out the **default branch**, so PR head code is never executed.

Run the tests with:

```bash
node --test ".github/scripts/**/*.test.js"
```

## Files

| File | Purpose |
|---|---|
| `pr-type.js` | Parses the **PR Type** checkboxes of `.github/pull_request_template.md`; maps types to labels |
| `type-labels.js` | Syncs the PR type labels (`type-labels` job in `labeler.yml`) |
| `config.js` | Status name, comment trigger, CI check names, allowed base branches, exempt bots, forbidden files |
| `checks/` | One file per dashboard check; `checks/index.js` is the registry |
| `commands.js` | Comment commands (`/intake ignore`, ...) |
| `engine.js` | Runs checks, applies waivers, decides status and drafting |
| `markdown.js` | `code()` and `text()`: put untrusted text (file names, error messages, user input) in comments |
| `state.js` | Hidden state (waivers, last handled command) stored in the dashboard comment |
| `render.js` | Dashboard and reply markdown |
| `dashboard.js` | GitHub I/O: loads the PR, runs everything, writes comment/status/draft (`pr-intake.yml` workflow) |

## PR type labels

PR types are multi-select. Each ticked box under **PR Type** adds its label from `PR_TYPES` in `pr-type.js` (for example 🐞 → `kind/bug`, 🪟 → `area/porting 🖨️`, 💥 → `kind/breaking-change 💥`); 💬 Other has none. A label is only added if it exists in the repository, so a missing one is skipped rather than created.

On an `edited` event, the job compares the previous body with the new one and removes the labels of types the author un-ticked. Labels of types that were never ticked, including ones a triager added, are left alone. Runs for the same PR are queued, and a label someone already removed in the meantime is not an error.

If every box except the chosen ones was deleted instead of ticked, the remaining boxes count as ticked. Older template wordings still parse.

## How the dashboard behaves

- Runs on PR events (`opened`, `edited`, `synchronize`, `reopened`, `ready_for_review`, `converted_to_draft`), on `/intake` comments, when a `Uno.UI - CI` / `Uno.UI - docs` check run is created (so a re-run turns an earlier success back to pending) or completes, and on manual `workflow_dispatch`.
- Posts one comment per PR (found again via `<!-- pr-intake:dashboard -->`, and only if a bot wrote it) and updates it in place.
- Sets the `pr-intake` commit status: `failure` if any non-waived check fails, `pending` if any is still pending, otherwise `success`.
- Bot authors (`type: Bot`, plus `config.exemptAuthors`) get a `success` status and no comment.
- A `check_run` event only refreshes an existing dashboard; the PR event creates it.
- The dashboard comment holds the state, so runs for the same PR must not overlap. The workflow's first job finds the PR numbers of the event, and the second runs once per PR, in a concurrency group named after the PR number.
- GitHub keeps only one queued run per group, so each run handles every `/intake` comment newer than `lastCommandId` in the state, not just the one that triggered it.

### Drafting

Only when the repository variable `PR_INTAKE_ENFORCE` is `true`. Otherwise (the default) the bot runs dry: comment and status only.

When enforcing, a **ready** PR with at least one failing, non-waived check whose `draftOnFail` is not `false` is converted to draft, and a comment says why. The bot never marks a PR ready; the author does that once the checks pass, and if they mark it ready too early, it goes back to draft.

To avoid flapping:

- `pending` never drafts (CI running, mergeability still being computed, a check that threw).
- **CI** failures don't draft (`draftOnFail: false`); CI is flaky, and a re-run would otherwise bounce the PR between draft and ready. A red CI still fails the `pr-intake` status.
- **Docs for new Uno API** is a heuristic and doesn't draft either.
- A cancelled CI run counts as pending, not failed.

`convertPullRequestToDraft` may be refused for the workflow's `GITHUB_TOKEN`. If the dashboard shows "converting it failed", add a GitHub App (or fine-grained PAT) token with *Pull requests: write* as the `PR_INTAKE_TOKEN` secret; the workflow uses it instead of `GITHUB_TOKEN`. Then also set the `PR_INTAKE_BOT_LOGIN` variable to the login it posts with (`<app>[bot]` for an App); without it the run stops.

The waivers are stored in the dashboard comment, so the bot only reads a comment of its own login: `github-actions[bot]`, or `PR_INTAKE_BOT_LOGIN` with a token of its own. Other workflows of this repository that use `GITHUB_TOKEN` post with the same login, so they must not post text that a PR controls without removing HTML comments.

### Checks

| Id | Title | Waivable | Drafts |
|---|---|---|---|
| `pr-type` | At least one PR type ticked (or the other boxes deleted) | yes | yes |
| `issue-linked` | Issue linked (`#N`, `owner/repo#N` or an issue URL, not a pull request URL; skipped when only docs files change) | yes | yes |
| `title` | Conventional Commit title | yes | yes |
| `tests-changed` | Test or sample included (when bug fix, feature or WinUI port is ticked) | yes | yes |
| `breaking-change` | Breaking change described under What changed? (when ticked) | yes | no |
| `screenshots` | Screenshots or a recording in the description (when XAML, theme or composition files change, unless only refactoring, tests, build, dependency or docs types are ticked) | yes | no |
| `public-api-docs` | Docs for new Uno API | yes | no |
| `forbidden-files` | No forbidden files | yes | yes |
| `target-branch` | Targets `master`, `release/*`, or another open PR's branch | yes | yes |
| `mergeable` | No merge conflicts | no | yes |
| `ci` | CI green | no | no |

`screenshots` uses the same detector as the `has-screenshots` label (`.github/scripts/pr-labels/media-labels.js`): an image or a video in the description, outside comments and code.

`public-api-docs` heuristic: looks at added lines in `src/**/*.cs` (not `Generated/`, tests, samples or source generators) for `public` types, constructors, operators or other members (not `override`). It reads the file's `namespace`; `Microsoft.*` and `Windows.*` are WinUI surface documented by Microsoft and are ignored. Anything else needs a change under `doc/`, or a waiver.

### Commands

Comment on the PR, one command per line (lines in code fences or quotes are ignored):

- `/intake ignore "<check>" "<reason>"`: waive a check (id or title). Stored in the dashboard comment and shown with the reason.
- `/intake unignore "<check>"`
- `/intake recheck`

The PR author and anyone with write access may run them. Success adds a 👍 reaction; errors get a short reply. Commands from anyone else are ignored without a reply.

## Extending

### Adding a check

Create `checks/<id>.js` and add it to the `CHECKS` array in `checks/index.js` (array order is dashboard order):

```js
const { pass, fail, pending, skip } = require('./helpers');

module.exports = {
	id: 'my-check',          // stable: used in waivers and stored state
	title: 'My check',       // shown on the dashboard, accepted by `ignore`
	help: 'How to fix it.',  // shown when failing
	waivable: true,          // default true
	draftOnFail: true,       // default true; false = fails the status but never drafts
	async evaluate(ctx) {
		return pass('summary');  // or fail(...), pending(...), skip(...)
	},
};
```

`ctx` contains:

| Field | Content |
|---|---|
| `ctx.pr` | `{ number, title, body, draft, author, authorAssociation, baseRef, headSha, headRepo, mergeable, mergeableState, labels }` |
| `ctx.files` | `[{ filename, status, additions, deletions, patch }]` |
| `ctx.prType` | `parsePrType(body)`: `{ found, types, format, error }`. `types` holds every ticked type; `needsTests` and `isDocsOnly` in `pr-type.js` answer the common questions |
| `ctx.ci` | `{ state: 'success' \| 'failure' \| 'pending' \| 'missing', failed, missing }`. Only check runs of `config.ciAppSlug` count |
| `ctx.checkRuns` | latest run per check name on the head SHA |
| `ctx.stackParent` | `{ number }` when the base branch is another open PR's head |
| `ctx.getFileContent(path)` | head-revision file content (cached), or `null` if it can't be read: report that as `pending`, not as a pass |
| `ctx.github`, `ctx.repo` | Octokit and `{ owner, repo }` for checks that need more data |
| `ctx.config` | `config.js` |

A check that throws is reported as pending, so it can't draft PRs by mistake.

Summaries are Markdown. Wrap anything that comes from the PR in `code()` or `text()` from `markdown.js`.

### Adding a command

Add an entry to `COMMANDS` in `commands.js`:

```js
{
	name: 'mycommand',                 // `/intake mycommand ...`
	usage: 'mycommand "<arg>"',
	allowed: 'author-or-writer',       // or 'writer'
	run({ args, actor, state, checks, now }) {
		state.something = args[0];      // state is saved in the dashboard comment
		return { ok: true, message: 'Done.' };
	},
}
```

The workflow only starts for comments containing `/intake` (`pr-intake.yml`); keep that in sync with `config.commandTrigger`.
