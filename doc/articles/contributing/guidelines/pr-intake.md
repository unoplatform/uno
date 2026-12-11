---
uid: Uno.Contributing.PrIntake
---

# PR intake for maintainers

This page is for maintainers and area owners. It explains the automation that runs on every pull request, how to read what it reports, and what to do when it gets in someone's way. Contributors see the same rules from their side in the [guidelines for pull-requests](xref:Uno.Contributing.PullRequests).

The goal is a review queue that only holds PRs a reviewer can act on: typed, linked to an issue, tested, not conflicting, and not waiting on the author.

## What runs on a pull request

| Automation | Workflow | What it does |
| ---------- | -------- | ------------ |
| PR type labels | `type-labels` job in `labeler.yml` | Adds a label for each type ticked under **PR Type**, and removes it when the author un-ticks it |
| Path labels | `triage` job in `labeler.yml` | Adds area labels from changed paths (`.github/labeler.yml`) and assigns the PR to its author |
| Cost labels | `cost-labels` job in `labeler.yml` | Keeps `small-pr`, `has-tests` and `by-area-owner` up to date on every push |
| Screenshots label | `media-labels` job in `labeler.yml` | Keeps `has-screenshots` up to date when the description changes: set while it shows an image or a video |
| Intake dashboard | `pr-intake.yml` | Posts one checklist comment per PR, sets the `pr-intake` commit status and, when enforcing, converts PRs with failing checks to draft |
| Review relay | `pr-intake-review.yml` | Re-runs the dashboard when a review is submitted, including on fork PRs |
| Commands | `pr-intake.yml` | Runs `/intake` comment commands |

All of them run scripts from the **default branch** through `actions/github-script`. Code from the PR is never checked out or executed, so a fork can't change what the automation does to its own PR. Bots (Dependabot, Renovate, Mergify, GitHub Actions) are exempt from the dashboard.

## Labels set automatically

| PR type | Label |
| ------- | ----- |
| 🐞 Bugfix | `kind/bug` |
| ✨ Feature | `kind/enhancement` |
| 🪟 WinUI port or alignment | `area/porting 🖨️` |
| ⚡ Performance improvement | `area/performance 📈` |
| 🔄 Refactoring or code style | `kind/refactoring` |
| 🧪 Tests | `area/tests 🧪` |
| 🏗️ Build, CI or project automation | `area/build` |
| 📦 Dependency update | `kind/dependency` |
| 📚 Documentation | `kind/documentation` |
| 💥 Breaking change | `kind/breaking-change 💥` |
| 💬 Other | none |

PR types are multi-select, so a WinUI port that also fixes a bug gets both labels. You can add type labels by hand; the automation only removes a label when the author un-ticks the matching box, never one that was added by someone else.

The cost labels (`small-pr`, `has-tests`, `by-area-owner`) are hints for picking what to review. They are computed from paths, which a PR can pad, so nothing may depend on them for merging. The workflow re-computes them on every push and removes any that no longer apply, including ones added by hand.

## Reading the dashboard

The bot keeps a single **PR intake checklist** comment up to date on each PR, and reports the result as the `pr-intake` commit status:

- **success**: every check passes or was waived;
- **pending**: CI is still running, mergeability is still being computed, or a check couldn't finish;
- **failure**: at least one check fails and wasn't waived.

| Check | Fails when | Can be waived | Drafts the PR |
| ----- | ---------- | ------------- | ------------- |
| PR type selected | No type ticked | yes | yes |
| Issue linked | No issue referenced (docs-only PRs are exempt) | yes | yes |
| Conventional Commit title | The title doesn't follow Conventional Commits | yes | yes |
| Test or sample included | A bug fix, feature or WinUI port without test or sample changes | yes | yes |
| Breaking change described | 💥 ticked, but **What changed?** is empty | yes | no |
| Screenshots for visual changes | XAML, theme or composition files changed, but the description shows no image or video (skipped when only refactoring, tests, build, dependency or docs types are ticked) | yes | no |
| Docs for new Uno API | New non-WinUI public API without a change under `doc/` | yes | no |
| Design approved | Large or new-subsystem PR without `design-approved` | no | yes |
| No forbidden files | Stray local files (`crosstargeting_override.props`, `.binlog`, `.stackdump`, IDE settings, ...) | yes | yes |
| Targets master or a release branch | Not `master`, `release/*` or another open PR's branch | yes | yes |
| Ready PRs per author | The author has more than 10 ready PRs | no | yes |
| Changes requested | A change request is newer than the last **Ready for review** | no | yes |
| No merge conflicts | Merge conflicts | no | yes |
| CI green | `Uno.UI - CI` or `Uno.UI - docs` is red | no | no |

The checks that can't be waived each have their own way out, described below. CI failures and the docs heuristic never draft a PR, so a flaky run can't bounce it between draft and ready.

## Common situations

### A check is wrong for this PR

Waive it with a reason, which is shown on the dashboard:

```text
/intake ignore "Test or sample included" "Behavior is covered by the existing ListView runtime tests"
```

Use the check's title, as shown on the dashboard, or its id (`tests-changed`). `/intake unignore "<check>"` takes the waiver back. The PR author and anyone with write access can waive. If a check is wrong for a whole class of PRs, fix the check instead of waiving it on every PR.

### A large PR, a new subsystem or new non-WinUI API

The **Design approved** check wants a linked issue labelled `design-approved`. Once the core team agrees on the design, add the label to the issue. Adding a label to an issue doesn't trigger the bot, so comment `/intake recheck` on the PR afterwards.

You can also add `design-approved` to the PR itself, for example when the design was agreed elsewhere or the issue lives in a private repository the bot can't read. In that last case the check is skipped with a note rather than failed, so confirm the approval yourself. Code owners can't add this label with `/intake add-label`; it takes a maintainer.

### An author is over the PR cap

Each author can have at most 10 ready PRs targeting `master` or `release/*`. The oldest 10 pass, and newer ones are drafted. Drafts don't count, and a stack of PRs counts once, through its bottom PR. The cap can't be waived: the author either drafts some PRs or stacks related ones. When one of their PRs merges, the author marks a draft ready again, which re-runs the checks.

### Changes were requested

A change request drafts the PR, so it leaves the review queue until the author responds. The author clicks **Ready for review** when they are done, which clears the check until someone requests changes again. If the requested change was handled some other way, dismiss the review instead.

### The dashboard looks stale

Comment `/intake recheck`. If the bot didn't react at all, run the **PR intake** workflow manually (`workflow_dispatch`) with the PR number.

### Triaging without write access

Area owners listed by name in [`.github/CODEOWNERS`](https://github.com/unoplatform/uno/blob/master/.github/CODEOWNERS) for a file the PR changes can triage it with comment commands: `/intake mark-draft`, `/intake close`, `/intake reopen`, `/intake add-label "<label>"`, `/intake remove-label "<label>"`, `/intake update-branch` and `/intake rename "<title>"`. The catch-all `*` rule doesn't count. The bot adds 👍 when a command succeeds and replies with the reason when it refuses one.

## Turning enforcement on and off

By default the bot runs **dry**: it posts the dashboard and sets the status, but never drafts a PR. To enforce, set the repository variable `PR_INTAKE_ENFORCE` to `true` (**Settings** > **Secrets and variables** > **Actions** > **Variables**). To stop drafting again, remove the variable or set it to anything else; the dashboard keeps running.

Once the checks are trusted, `pr-intake` can be made a required status check in the branch ruleset.

If the dashboard reports that converting a PR to draft failed, the workflow's `GITHUB_TOKEN` was refused. Add a GitHub App (or fine-grained) token with *Pull requests: write* as the `PR_INTAKE_TOKEN` secret. If the token belongs to a user rather than an app, also set the `PR_INTAKE_BOT_LOGIN` variable to that user's login, so the bot can find its own comment. A token with *Members: read* also lets the bot recognize team owners (`@unoplatform/<team>`) in CODEOWNERS.

## Changing the rules

The limits live in [`.github/scripts/pr-intake/config.js`](https://github.com/unoplatform/uno/blob/master/.github/scripts/pr-intake/config.js): the PR cap, the design gate size and its exclusions, protected labels, exempt bots, forbidden files and the CI checks that must pass. PR types and their labels are in `pr-type.js`, next to it.

How each check and command works in detail, and how to add new ones, is in the [PR intake README](https://github.com/unoplatform/uno/blob/master/.github/scripts/pr-intake/README.md). Run the tests with `node --test ".github/scripts/**/*.test.js"`.
