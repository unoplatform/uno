# Master health

Two scheduled GitHub workflows that watch `Uno.UI - CI` in Azure DevOps. They read only the anonymous ADO REST API, so they need no ADO credentials.

## Master Health (`.github/workflows/master-health.yml`, every 2 hours)

1. **collect** reads the newest 6 completed `master` builds, plus up to 7 nightly or manual `master` builds of the last 7 days: the costly lanes gated on `NightlyLanesEnabled` (NativeAOT, WebGPU except on Windows, WebAssembly Threads, iOS TestFlight) run on `master` only in those builds. Builds more than 7 days older than the newest one are left out, so a lane that only old builds ran (one since removed, say) is never confirmed and never bounds a suspect range. For each failed job it records either the failed runtime tests (by fully-qualified name and platform, from the build's test results) or the step that failed, with the error Azure DevOps reported. Screenshot comparisons are ignored; they never fail a build.
2. A failure is **confirmed** once it appears in the 2 newest builds in a row (3 for infrastructure: disk, network, lost agents). Each lane counts on its own, and only builds that ran it, so the push builds between two nightlies neither confirm nor clear a failure in a nightly-only lane. The issue's title, platforms and evidence come from the newest build that failed in a confirmed lane. One flaky run never files anything.
2b. **Breaks vs flickers.** A failure only counts when it repeats in the same lane: a test that fails on Linux in one build and on macOS in the next is flickering. For each confirmed break, collect also reads up to 25 PR and branch builds queued after the first failing build. PR builds test a merge with the current `master`, so if 2 or more of them ran the lane and passed, the failure is intermittent. PRs never run the nightly-only lanes, so there one nightly or manual `master` build of the window that ran the lane cleanly after its oldest failure is enough; passes from before the break started don't count. It gets no fix attempt, never opens the master issue on its own, and is left to the weekly flaky report; while the master issue is open it lists such failures in their own section.
3. **publish** keeps **one** `priority/urgent` issue, labelled `master-health`, open while `master` has confirmed breaks. Confirmed failures in the same lane that broke between the same two builds form one break, since one bad commit can fail dozens of tests. Each run rewrites the issue with every current break (failing tests or steps, suspect commits, errors and evidence), the intermittent failures, and earlier breaks still waiting to recover. The suspect commits come from the tightest range among the break's lanes, so a nightly lane joining a push-lane break doesn't widen it to nightly-to-nightly. A hidden marker holds the breaks' signatures and which of them already had a fix attempt; a break whose lanes change (a nightly twin joins, or one lane recovers first) keeps its one attempt and its one row. The issue closes once each break it lists has passed, lane by lane, in the 2 newest builds that ran that lane, and the next failure opens a new one. Intermittent failures alone never open it. Per-failure issues from before this scheme are closed on the first run.
4. **fix** runs Claude Sonnet on up to 2 new non-infra breaks per run, capped at $5 each. It works from the evidence file, the suspect commit range and the repository. It may edit `src/` only, and may run two fixed build commands. **fix-publish** opens a draft PR (`refs #N`, since the issue closes itself once master passes) when the agent reports a fix and its patch passes `Test-SyncPatchPaths`. Otherwise it comments the agent's analysis on the issue.

Run it by hand with `workflow_dispatch`; `dry_run` only writes the run summary.

## Flaky Tests Report (`.github/workflows/flaky-tests-report.yml`, Mondays)

Reads every `Uno.UI - CI` build of the last 7 days, PR builds included, and the earlier attempts of retried jobs. It writes one rolling issue labelled `flaky-tests-report`, rewritten each week, with two lists. Anything already tracked by an open `master-health` issue is left out.

- **Runtime tests**, ranked by the number of **distinct source branches** they failed on. A PR that breaks a test and is re-queued ten times is one broken branch, not a flaky test. Tests that failed on at least 3 branches are listed. Nightly-only lanes never run on other branches, so a test that failed in at least 2 of the week's nightlies, but not in all of the nightlies that ran its lane, is listed too. Nightlies that couldn't be read, or that didn't get to run the test's lane, don't count.
- **CI steps** that failed with no failed test to explain them: a test run that crashed (`SIGABRT`, exit code 134), hung or timed out, or a flaky build step. A step is listed when it failed and then passed on the **same commit**, through a retry or a re-queued build. A retry always runs the same commit, so a step that passes on retry is flaky by definition, while a PR that really breaks a step fails it on every attempt, so it never counts. The check that stops drafts isn't listed either: it passes on the same commit once the pull request is ready for review. Each entry has the job names, the step's error and a log excerpt from its last failure.

A recorded failure means the test failed all 3 in-harness attempts in that build.

## Local runs

```pwsh
./build/master-health/tests/run.ps1                              # Pester 5.5+
./build/master-health/collect.ps1 -OutDir ./out                  # read-only
./build/master-health/publish.ps1 -StateDir ./out -DryRun        # needs gh auth
./build/master-health/flaky-report.ps1 -DryRun                   # read-only, ~10 min
```
