# PR intake

Scripts behind the PR intake process: the PR type labels from the PR template, and the PR dashboard bot. Both run from `actions/github-script` after checking out the **default branch**, so PR head code is never executed.

For how maintainers use it (waiving checks, design approval, turning enforcement on), see [PR intake for maintainers](../../../doc/articles/contributing/guidelines/pr-intake.md).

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
| `commands.js` | Comment commands (`/intake ignore`, `/intake close`, ...) |
| `../pr-labels/codeowners.js` | CODEOWNERS matching, shared with the cost labels |
| `engine.js` | Runs checks, applies waivers, decides status and drafting |
| `state.js` | Hidden state (waivers) stored in the dashboard comment |
| `render.js` | Dashboard and reply markdown |
| `dashboard.js` | GitHub I/O: loads the PR, runs everything, writes comment/status/draft (`pr-intake.yml` workflow) |

## PR type labels

PR types are multi-select. Each ticked box under **PR Type** adds its label from `PR_TYPES` in `pr-type.js` (for example 🐞 → `kind/bug`, 🪟 → `area/porting 🖨️`, 💥 → `kind/breaking-change 💥`); 💬 Other has none. A label is only added if it exists in the repository, so a missing one is skipped rather than created.

On an `edited` event, the job compares the previous body with the new one and removes the labels of types the author un-ticked. Labels of types that were never ticked, including ones a triager added, are left alone. Runs for the same PR are queued, and a label someone already removed in the meantime is not an error.

If every box except the chosen ones was deleted instead of ticked, the remaining boxes count as ticked. Older template wordings still parse.

## How the dashboard behaves

- Runs on PR events (`opened`, `edited`, `synchronize`, `reopened`, `ready_for_review`, `converted_to_draft`, `labeled`, `unlabeled`), on `/intake` comments, when a `Uno.UI - CI` / `Uno.UI - docs` check run completes, when a review is submitted (through `pr-intake-review.yml`, see below), and on manual `workflow_dispatch`.
- Posts one comment per PR (found again via `<!-- pr-intake:dashboard -->`, and only if a bot wrote it) and updates it in place.
- Sets the `pr-intake` commit status: `failure` if any non-waived check fails, `pending` if any is still pending, otherwise `success`.
- Bot authors (`type: Bot`, plus `config.exemptAuthors`) get a `success` status and no comment.
- `check_run` and `workflow_run` events only refresh an existing dashboard; the PR event creates it. This avoids two concurrent runs creating two comments.

### Drafting

Only when the repository variable `PR_INTAKE_ENFORCE` is `true`. Otherwise (the default) the bot runs dry: comment and status only.

When enforcing, a **ready** PR with at least one failing, non-waived check whose `draftOnFail` is not `false` is converted to draft, and a comment says why. The bot never marks a PR ready; the author does that once the checks pass, and if they mark it ready too early, it goes back to draft.

To avoid flapping:

- `pending` never drafts (CI running, mergeability still being computed, a check that threw).
- **CI** failures don't draft (`draftOnFail: false`); CI is flaky, and a re-run would otherwise bounce the PR between draft and ready. A red CI still fails the `pr-intake` status.
- **Docs for new Uno API** is a heuristic and doesn't draft either.
- A cancelled CI run counts as pending, not failed.

`convertPullRequestToDraft` may be refused for the workflow's `GITHUB_TOKEN`. If the dashboard shows "converting it failed", add a GitHub App (or fine-grained PAT) token with *Pull requests: write* as the `PR_INTAKE_TOKEN` secret; the workflow uses it instead of `GITHUB_TOKEN`. If that token belongs to a user rather than a bot, also set the `PR_INTAKE_BOT_LOGIN` variable to its login so the bot finds its own comment.

### Checks

| Id | Title | Waivable | Drafts |
|---|---|---|---|
| `pr-type` | At least one PR type ticked (or the other boxes deleted) | yes | yes |
| `issue-linked` | Issue linked (`#N`, `owner/repo#N` or an issue URL; skipped when only docs files change) | yes | yes |
| `title` | Conventional Commit title | yes | yes |
| `tests-changed` | Test or sample included (when bug fix, feature or WinUI port is ticked) | yes | yes |
| `breaking-change` | Breaking change described under What changed? (when ticked) | yes | no |
| `screenshots` | Screenshots or a recording in the description (when XAML, theme or composition files change, unless only refactoring, tests, build, dependency or docs types are ticked) | yes | no |
| `public-api-docs` | Docs for new Uno API | yes | no |
| `design-gate` | Large changes have a `design-approved` issue | no | yes |
| `forbidden-files` | No forbidden files | yes | yes |
| `target-branch` | Targets `master`, `release/*`, or another open PR's branch | yes | yes |
| `author-cap` | Author has at most `readyPrCap` (10) ready PRs | no | yes |
| `changes-requested` | No change request newer than the last **Ready for review** | no | yes |
| `mergeable` | No merge conflicts | no | yes |
| `ci` | CI green | no | no |

`screenshots` uses the same detector as the `has-screenshots` label (`.github/scripts/pr-labels/media-labels.js`): an image or a video in the description, outside comments and code.

`author-cap`: counts the author's open, non-draft PRs that target `master` or `release/*` (one GraphQL search). Drafts and stacked PRs (based on another PR's branch) don't count and aren't capped, so a stack counts once, through its bottom PR. When over the cap, the oldest `readyPrCap` PRs (by number) pass and newer ones fail, so turning enforcement on drafts an author's newest PRs rather than all of them. It can't be waived; stacking or drafting is the way past it. Bots never reach it (they are exempt from the whole dashboard). Other PRs aren't re-evaluated when one merges; the author marks the draft ready again, which re-runs the checks.

`changes-requested`: fails when a reviewer's latest verdict (approve, request changes or dismissed; comments don't count, bots are ignored) is "changes requested" and it was submitted after the PR was last marked ready for review. So a change request drafts the PR (when enforcing), and clicking **Ready for review** clears it until someone requests changes again. Not waivable: a maintainer can dismiss the review instead.

Reviews reach the dashboard through a relay, because a `pull_request_review` event from a fork gets a read-only token and no secrets. `pr-intake-review.yml` runs on `pull_request_review` with no permissions and does nothing but finish; its completion triggers `workflow_run` in `pr-intake.yml`, which runs in the base repository, finds the PR by the run's head SHA (fork PRs aren't listed on the run) and re-reads the reviews and timeline through the API. Nothing produced by the relay run is trusted: a fork can change the relay in its own PR, and the worst it can do is make the dashboard re-evaluate a PR. The `ready_for_review` event itself counts as "marked ready now", so a PR can't be re-drafted from the old review before the timeline catches up.

`design-gate`: a PR needs design approval when it has more than `designGate.maxChangedLines` (1000) changed lines (added + deleted), adds a top-level directory under `src/` (checked against the base branch), or adds public API outside the WinUI namespaces (the `public-api-docs` heuristic). Not counted toward the size: `Generated/`, `*.g.cs`, source generator golden files (`Out/`), screenshot `ExpectedResults/`, `src/Uno.UI.RuntimeTests/MUX/`, test files whose diff adds a `MUX Reference` header (ported tests), and docs. Approval is the `design-approved` label on a linked issue (`#N`, `owner/repo#N` or an issue URL, first 5 references) or on the PR itself. If a linked issue can't be read with the workflow token (a private repository), the check is skipped with a note instead of failing, so a maintainer confirms it by hand or labels the PR. Not waivable: the PR label is the override, and only people who can label PRs can add it. Adding the label re-runs the dashboard (`labeled`); a label added to the *issue* doesn't, so run `/intake recheck` afterwards.

`public-api-docs` heuristic: looks at added lines in `src/**/*.cs` (not `Generated/`, tests, samples or source generators) for `public` types or members (not `override`). It reads the file's `namespace`; `Microsoft.*` and `Windows.*` are WinUI surface documented by Microsoft and are ignored. Anything else needs a change under `doc/`, or a waiver.

### Commands

Comment on the PR, one command per line (lines in code fences or quotes are ignored):

- `/intake ignore "<check>" "<reason>"`: waive a check (id or title). Stored in the dashboard comment and shown with the reason.
- `/intake unignore "<check>"`
- `/intake recheck`

The PR author and anyone with write access may run them.

Triage commands, for code owners of the changed files and maintainers, so area owners can triage without write access:

| Command | Who |
|---|---|
| `/intake mark-draft` | author, code owner, maintainer |
| `/intake update-branch` (alias `update`): merges the base branch in | author, code owner, maintainer |
| `/intake close` | author, code owner, maintainer |
| `/intake reopen` (works on closed PRs) | code owner, maintainer |
| `/intake add-label "<label>"`, `/intake remove-label "<label>"`: existing labels only; `config.protectedLabels` (`design-approved`) are maintainer-only | code owner, maintainer |
| `/intake rename "<title>"` | code owner, maintainer |

"Code owner" means the commenter is listed in `.github/CODEOWNERS` for at least one file the PR changes: gitignore-style patterns, last match wins, and the catch-all `*` line doesn't count (otherwise the whole core team would own everything). CODEOWNERS is read from the PR's base branch, or from the default branch when the PR is stacked (the author controls a stack parent's branch). Team owners (`@unoplatform/<team>`) are recognized only if the token can read team membership (an App token with *Members: read*); `GITHUB_TOKEN` can't, so list people directly or use `PR_INTAKE_TOKEN`. Other commands on a closed PR are refused.

Success adds a 👍 reaction; refusals and errors get a short reply saying why.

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
| `ctx.ci` | `{ state: 'success' \| 'failure' \| 'pending' \| 'missing', failed }` |
| `ctx.checkRuns` | latest run per check name on the head SHA |
| `ctx.stackParent` | `{ number }` when the base branch is another open PR's head |
| `ctx.getFileContent(path)` | head-revision file content (cached), or `null` |
| `ctx.github`, `ctx.repo` | Octokit and `{ owner, repo }` for checks that need more data |
| `ctx.event` | `{ name, action }` of the triggering event |
| `ctx.now` | ISO time of the run |
| `ctx.config` | `config.js` |

A check that throws is reported as pending, so it can't draft PRs by mistake.

### Adding a command

Add an entry to `COMMANDS` in `commands.js`:

```js
{
	name: 'mycommand',                 // `/intake mycommand ...`
	usage: 'mycommand "<arg>"',
	allowed: 'author-or-writer',       // 'writer', 'owner-or-writer' or 'author-owner-or-writer'
	async run({ args, actor, access, state, checks, now, pr, ops, config }) {
		state.something = args[0];      // state is saved in the dashboard comment
		await ops.addLabel('x');        // GitHub writes, see commandOps in dashboard.js
		return { ok: true, message: 'Done.' };
	},
}
```

The workflow only starts for comments containing `/intake` (`pr-intake.yml`); keep that in sync with `config.commandTrigger`.
