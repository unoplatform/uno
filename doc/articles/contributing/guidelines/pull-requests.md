---
uid: Uno.Contributing.PullRequests
---

# Guidelines for pull-requests

If you don't know what a pull request is, read the [About pull requests documentation from GitHub](https://docs.github.com/pull-requests/collaborating-with-pull-requests/proposing-changes-to-your-work-with-pull-requests/about-pull-requests).

## Creating a PR

If you are an outside contributor, please fork the Uno Platform repository you would like to contribute to your account. See the GitHub documentation for [forking a repo](https://help.github.com/articles/fork-a-repo/) if you have any questions about this.

Make sure the repository can build and all tests pass, as well as follow the current [coding guidelines](code-style.md).

Pull requests should all be made to the **master** branch.

### Updating your branch on top of the latest of the default branch

Make sure to rebase your work on the latest default branch of the Uno repository, when working on a fork:

- Add the official uno repository to your remotes:

    ```bash
    git remote add uno-origin https://github.com/unoplatform/uno
    ```

- Fetch the official repository

   ```bash
    git fetch uno-origin
   ```

- Rebase your work on the default branch

    ```bash
    git rebase uno-origin/master
    ```

- Then push your branch to your fork:

    ```bash
    git push -f
    ```

**Commit/Pull Request Format**

All commits **must** be in the [Conventional Commits format](../../uno-development/git-conventional-commits.md), otherwise the build will fail.

We use this convention to automatically generate release notes for new releases, and means that your commit messages will appear untouched in the release notes.

Make sure that:

- You create only the least possible commits, where each commit details a specific added feature or bug fix.
- Try using the category feature as frequently as possible. (e.g. `feat(NavigationView): Updated the main panel`, or `fix(ProgressRing): Fix visibility`)
- Squash your commits, using interactive rebase:

   ```bash
   git fetch uno-origin
   git rebase uno-origin/master -i # Rebase your branch on top of the latest master, squash using fixups
   git push -f
   ```

- If you're fixing a regression introduced by a PR that has not been released in a stable version yet, use the `reg` category. Example: `fix(reg): Fixing issue of previous PR`.

When opening a PR, you'll see the description is filled by a template. Make sure to read through the template and fill the missing parts in it:

- Describe the change in your own words under **What changed?**, at the top, so reviewers see it first.
- Tick **every** PR type that applies, for example *Feature*, *Bugfix* and *WinUI port* for a control ported from WinUI, then delete the boxes you didn't tick. The PR is labeled from the types. If you tick *Breaking change*, describe the impact and the migration path (see [breaking changes](breaking-changes.md)).
- Link the issue the PR fixes on the first line (`closes #123`, or `closes owner/repo#123` for an issue in another repository). Documentation-only PRs don't need one.
- When you port code from WinUI, or fix a bug in ported code, follow [Porting from WinUI](porting-from-winui.md).
- Small, focused PRs with tests get reviewed first. Put independent changes in separate PRs. When changes build on each other, stack the PRs: open each one against the branch of the PR it depends on, so every PR shows only its own changes.
- Help keep the queue moving: review two [open PRs that are waiting for a review](https://github.com/unoplatform/uno/pulls?q=is%3Aopen+is%3Apr+-author%3A%40me+-draft%3Atrue+review%3Anone+-status%3Afailure+sort%3Acreated-desc).

### How many PRs you can have open

Each author can have at most **10** pull requests ready for review at a time. We plan to lower this to 5 once the review queue is back under control.

Reviewers can only work through so many PRs, and when a few authors hold most of the open ones, everyone else's PRs wait longer. The cap keeps the queue fair and pushes each of us to get PRs finished before starting new ones.

- **Drafts don't count.** Open as many drafts as you like, and mark one ready when another merges.
- **Stacked PRs don't count.** A PR whose base is another open PR's branch (for example, created with [`gh stack`](https://gh.io/stacks)) is not counted or capped; the stack counts once, through its bottom PR.
- **Bots are exempt** (Dependabot, backport bots).

The PR intake bot (the checklist comment on every PR) enforces the cap: a PR marked ready past it goes back to draft, with a comment listing your ready PRs. When you are over the cap, your oldest 10 ready PRs stay ready and newer ones go to draft.

### Large changes need an agreed design

Agree on the design in an issue before you write a large change. Rewriting a big PR after review costs everyone more than a design discussion up front. A PR needs a linked issue labelled `design-approved` (or the label on the PR itself) when it:

- changes more than about **1,000 lines** (added plus deleted), not counting generated code (`Generated/`, `*.g.cs`), source generator golden files, screenshot baselines, ported WinUI tests (files with a `MUX Reference` header) and documentation;
- adds a new subsystem, i.e. a new top-level project or directory under `src/`;
- adds public API that isn't WinUI API, i.e. anything outside the `Microsoft.*` and `Windows.*` namespaces.

The process:

1. Open an issue (or use the existing one) describing the problem, the proposed design, and the public API it adds.
2. The core team discusses it and, once agreed, labels it `design-approved`.
3. Link the issue in the PR description. If the label is added after the PR is open, comment `/intake recheck`.

Without approval, the PR intake bot converts the PR to draft. Porting WinUI code 1:1 is usually approved quickly, since the design is WinUI's; still open the issue first if the port is large.

### What belongs in Uno Platform core

The core repository (`unoplatform/uno`) holds the WinUI API surface and what it needs to run on every platform: the XAML runtime, controls that exist in WinUI, the platform hosts and renderers, and the build and tooling around them. Other things usually belong elsewhere:

- **Controls and helpers that WinUI doesn't have** (extra panels, card views, navigation bars, behaviors, converters): [Uno Toolkit](https://github.com/unoplatform/uno.toolkit.ui).
- **App architecture** (navigation, dependency injection, configuration, HTTP, authentication, MVUX): [Uno Extensions](https://github.com/unoplatform/uno.extensions).
- **Themes and design systems** (Material, Cupertino, Simple): [Uno Themes](https://github.com/unoplatform/uno.themes).
- **Integrations with third-party libraries or services**: a community package, published from your own repository. We're happy to link to it from the docs.

If you're not sure where something belongs, ask in an issue before writing code.

### Bulk and sweep PRs

Changes that touch many areas mechanically (WinUI sync updates, parity sweeps, platform gap fixes, renames, analyzer cleanups) should be batched into a few larger, scheduled PRs, each covering one theme, rather than a steady stream of small ones. Agree on the batch in an issue first. A single PR with one review is easier on the queue than twenty PRs that each need a reviewer to load the same context.

### Using AI tools

AI tools are welcome, but you must understand and be able to explain every change you submit, and pull requests or issues opened by autonomous agents are closed. See the [AI contribution policy](https://github.com/unoplatform/uno/blob/master/AI_POLICY.md) for details.

If you haven't [added tests](creating-tests.md) appropriate to your changes, the reviewers will probably ask you to add some.

## Reviewing

Maintainers, contributors, and the community can participate in reviewing pull-requests. We require `two approvals` before the pull-request can be merged. Please apply the appropriate labels to the pull-request when reviewing. If the pull-request requires minor touch ups, consider doing them in the GitHub editor rather than asking the initiator of the pull-request to do them for you.
The history should be squashed to meaningful commits, and the branch should be rebased to a recent commit.

The automation that labels pull-requests and keeps their intake checklist is described in [PR intake for maintainers](xref:Uno.Contributing.PrIntake).

### Finding pull-requests to review

A workflow labels every pull-request by how much it costs to review, and updates the labels on each push:

| Label | Meaning |
| ----- | ------- |
| `small-pr` | At most 100 changed lines, not counting tests, samples, generated code (`Generated/` folders, `*.g.cs`) and golden/snapshot files |
| `has-tests` | Touches a test project (such as `Uno.UI.RuntimeTests` or `Uno.UI.UnitTests`) or the `SamplesApp` |
| `by-area-owner` | The author is listed by name in `.github/CODEOWNERS` for a touched path (the catch-all `*` rule doesn't count) |

These labels are reviewer hints only. They are computed from paths, which a PR can pad, so no automation (Mergify, auto-approval) may depend on them. The workflow owns them: it re-computes them on every push and removes any that no longer apply, including ones added by hand.

These saved searches are good starting points:

- [Small, with tests, awaiting review](https://github.com/unoplatform/uno/pulls?q=is%3Aopen+is%3Apr+-draft%3Atrue+label%3Asmall-pr+label%3Ahas-tests+review%3Anone): `is:open is:pr -draft:true label:small-pr label:has-tests review:none`
- [Small, awaiting review](https://github.com/unoplatform/uno/pulls?q=is%3Aopen+is%3Apr+-draft%3Atrue+label%3Asmall-pr+review%3Anone): `is:open is:pr -draft:true label:small-pr review:none`
- [By an area owner, awaiting review](https://github.com/unoplatform/uno/pulls?q=is%3Aopen+is%3Apr+-draft%3Atrue+label%3Aby-area-owner+review%3Anone): `is:open is:pr -draft:true label:by-area-owner review:none`
- [With tests, still needs approvals](https://github.com/unoplatform/uno/pulls?q=is%3Aopen+is%3Apr+-draft%3Atrue+label%3Ahas-tests+review%3Arequired): `is:open is:pr -draft:true label:has-tests review:required`

### Triage commands for area owners

Code owners of an area (people listed in [`.github/CODEOWNERS`](https://github.com/unoplatform/uno/blob/master/.github/CODEOWNERS) for the files a PR changes) can triage it without write access, by commenting one command per line:

- `/intake mark-draft`, `/intake close`, `/intake reopen`
- `/intake add-label "<label>"`, `/intake remove-label "<label>"`
- `/intake update-branch` to merge `master` into the PR branch
- `/intake rename "<new title>"`

PR authors can use `/intake update-branch` (or `/intake update`), `/intake mark-draft` and `/intake close` on their own PRs. The bot replies when it refuses a command and says why.

### When changes are requested

When a reviewer requests changes, the PR goes back to draft, so the review queue only holds PRs that are waiting on a reviewer. Push the changes (or reply to the review), then click **Ready for review** to hand it back.

## Merging

Once a PR is reviewed and approved. One of the team members will merge it when it passes CI and is ready to merge.

If the branch is within the `unoplatform/uno` repository then the branch will be automatically deleted after merging by the [delete-merged-branch](https://github.com/apps/delete-merged-branch) robot.
