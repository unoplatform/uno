# Issue triage

`.github/workflows/issue-triage.yml` runs `triage.py` when an issue is opened, or on demand
(`workflow_dispatch`: one issue, or the newest N issues labelled `triage/untriaged`; dry run by default).

## What it does

1. **Rules, no model.** The issue form says what the reporter chose: the form type gives `kind/*`, and the
   *Affected platforms* answers give `platform/*` (X11 also gives `platform/linux`).
2. **One model call, no tools.** `claude-sonnet-5-5` gets the title and body (as untrusted data), the repository's
   labels with their descriptions, and 24 recently labelled issues as examples of our conventions. It answers
   through a forced `submit_triage` tool whose schema only lists allowed labels: kind, regression, platforms,
   areas (at most 3), difficulty, a confidence and a one-line reason. A `low` confidence answer is discarded.
3. **The script decides what is applied.** It keeps a label only if it exists in the repository, is not an action
   or decision label (`blocked/*`, `priority/*`, `triage/*`, `kind/security`, `backport*`, `good first issue`, ...),
   and fills a category (kind, platform, area, difficulty) the issue doesn't have yet. It never removes a label and
   never contradicts one a person set.
4. When it adds labels it also adds `triage/auto-labeled`, and it always writes a table to the run summary, including what a bug report is missing
   (reproduction, Uno.Sdk version). It does not comment, close, or ask for information.

`triage/untriaged` is kept on purpose. A maintainer removes it after checking the labels, which is what makes
`triage/auto-labeled` + no `triage/untriaged` mean "confirmed".

## Security

The model has no tools and no token. Prompt injection in an issue can at worst pick a wrong label from the
allowed list. Nothing from the issue is placed in a shell command or the workflow file. Skipped: closed issues,
bot authors, `epic`, `kind/security`, tooling issues (`flaky-tests-report`, `master-health`, sync issues), and
in a backlog run issues that already have `triage/auto-labeled`. Naming one issue runs it again.

## Secret

Set `ANTHROPIC_API_KEY_ISSUE_TRIAGE`, a key used only by this workflow. `ANTHROPIC_TRIAGE_KEY` is the fallback until it
exists. Without either only step 1 runs, and if the model
call fails the rule labels are still added.

## Try it

```bash
GH_REPO=unoplatform/uno python3 build/triage/triage.py --issue 27241          # rules only, prints a table
ANTHROPIC_API_KEY=... python3 build/triage/triage.py --backlog 20             # adds the model, still a dry run
ANTHROPIC_API_KEY=... python3 build/triage/triage.py --backlog 20 --apply     # adds the labels
python3 -m unittest discover -s build/triage -p 'test_*.py'
```
