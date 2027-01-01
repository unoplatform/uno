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
- For any visual or UX change, add before/after screenshots under **Screenshots or recordings**, or a short recording when motion or interaction is the point. See [Screenshots and recordings](#screenshots-and-recordings).
- Small, focused PRs with tests get reviewed first. Put independent changes in separate PRs. When changes build on each other, stack the PRs: open each one against the branch of the PR it depends on, so every PR shows only its own changes.
- Help keep the queue moving: review two [open PRs that are waiting for a review](https://github.com/unoplatform/uno/pulls?q=is%3Aopen+is%3Apr+-author%3A%40me+-draft%3Atrue+review%3Anone+-status%3Afailure+sort%3Acreated-desc).

### Draft pull-requests

Open the PR as a draft while you're still working on it. CI doesn't run on drafts, so the `Uno.UI - CI` check of a draft is red and says why. Once you click **Ready for review**, CI runs on every push.

If you need a CI run on a draft, for example to test a change on all platforms, a maintainer can add the `ci/run-on-draft` label. The label applies from the next push, or right away after an `/azp run` comment.

### Screenshots and recordings

Reviewers can't run every PR, so show them what changed: a before/after pair of screenshots for a visual change, or a short video when the change is about motion or interaction. Say which platform each capture comes from. A table keeps the pair side by side:

```md
| Before | After |
| ------ | ----- |
| ![Before](./before.png) | ![After](./after.png) |
```

In the browser, drag the files into the description. From the command line, [attach them with the GitHub CLI](https://docs.github.com/en/github-cli/github-cli/attaching-files-with-github-cli):

```bash
gh pr create --body-file pr.md --attach ./before.png --attach ./after.png
gh pr edit 123 --attach './demo.mp4'
```

`gh` uploads each file and replaces a local path you referenced in the body, like `![Before](./before.png)`, with the uploaded file. A file the body doesn't reference is appended to the end. For a video to render as a player, put `![](./demo.mp4)` alone in its own paragraph. `--attach` needs a recent GitHub CLI; run `gh pr create --help` to check that yours has it.

Everything you upload is public. Capture only the app: no other windows, notifications, taskbar, browser tabs or personal data in the frame.

A workflow labels the PR `has-screenshots` while its description shows an image or a video.

### Using AI tools

AI tools are welcome, but you must understand and be able to explain every change you submit, and pull requests or issues opened by autonomous agents are closed. See the [AI contribution policy](https://github.com/unoplatform/uno/blob/master/AI_POLICY.md) for details.

If you haven't [added tests](creating-tests.md) appropriate to your changes, the reviewers will probably ask you to add some.

## Reviewing

Maintainers, contributors, and the community can participate in reviewing pull-requests. We require `two approvals` before the pull-request can be merged. Please apply the appropriate labels to the pull-request when reviewing. If the pull-request requires minor touch ups, consider doing them in the GitHub editor rather than asking the initiator of the pull-request to do them for you.
The history should be squashed to meaningful commits, and the branch should be rebased to a recent commit.

### Finding pull-requests to review

A workflow labels every pull-request by how much it costs to review, and updates the labels on each push:

| Label | Meaning |
| ----- | ------- |
| `small-pr` | At most 100 changed lines, not counting tests, samples, generated code (`Generated/` folders, `*.g.cs`) and golden/snapshot files |
| `has-tests` | Touches a test project (such as `Uno.UI.RuntimeTests` or `Uno.UI.UnitTests`) or the `SamplesApp` |
| `by-area-owner` | The author is listed by name in `.github/CODEOWNERS` for a touched path (the catch-all `*` rule doesn't count) |
| `has-screenshots` | The description shows an image or a video, such as before/after screenshots. Updated when the description is edited |

These labels are reviewer hints only. They are computed from paths, which a PR can pad, so no automation (Mergify, auto-approval) may depend on them. The workflow owns them: it re-computes them on every push and removes any that no longer apply, including ones added by hand.

These saved searches are good starting points:

- [Small, with tests, awaiting review](https://github.com/unoplatform/uno/pulls?q=is%3Aopen+is%3Apr+-draft%3Atrue+label%3Asmall-pr+label%3Ahas-tests+review%3Anone): `is:open is:pr -draft:true label:small-pr label:has-tests review:none`
- [Small, awaiting review](https://github.com/unoplatform/uno/pulls?q=is%3Aopen+is%3Apr+-draft%3Atrue+label%3Asmall-pr+review%3Anone): `is:open is:pr -draft:true label:small-pr review:none`
- [By an area owner, awaiting review](https://github.com/unoplatform/uno/pulls?q=is%3Aopen+is%3Apr+-draft%3Atrue+label%3Aby-area-owner+review%3Anone): `is:open is:pr -draft:true label:by-area-owner review:none`
- [With tests, still needs approvals](https://github.com/unoplatform/uno/pulls?q=is%3Aopen+is%3Apr+-draft%3Atrue+label%3Ahas-tests+review%3Arequired): `is:open is:pr -draft:true label:has-tests review:required`

## Merging

Once a PR is reviewed and approved. One of the team members will merge it when it passes CI and is ready to merge.

If the branch is within the `unoplatform/uno` repository then the branch will be automatically deleted after merging by the [delete-merged-branch](https://github.com/apps/delete-merged-branch) robot.
