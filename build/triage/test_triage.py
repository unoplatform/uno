import contextlib
import io
import os
import unittest
from unittest import mock

import triage

CATALOG = {n: "" for n in [
    "kind/bug", "kind/enhancement", "kind/regression", "platform/all", "platform/wasm 🌐", "platform/x11 🐧",
    "platform/linux 🐧", "area/skia ✏️", "area/a11y", "project/pointers 🖱️", "difficulty/starter 🚀",
    "difficulty/medium 🤔", "difficulty/tbd", "blocked/winui", "kind/security", "priority/urgent"]}

BUG = """### Current behavior 🐛

It crashes.

### How to reproduce it (as minimally and precisely as possible) 🔬

1. Run it
2. Click

```csharp
Foo();
```

### Affected platforms 📱💻🖥️

WebAssembly, Desktop (X11)

### Uno.Sdk version (and other relevant versions) 📦

_No response_
"""


class FormTests(unittest.TestCase):
    def test_headings_are_normalised(self):
        s = triage.parse_form(BUG)
        self.assertIn("current behavior", s)
        self.assertIn("affected platforms", s)
        self.assertTrue(any(h.startswith("uno.sdk version") for h in s))

    def test_rules_map_kind_and_platforms(self):
        self.assertEqual(triage.rule_labels(triage.parse_form(BUG)),
                         ["kind/bug", "platform/wasm 🌐", "platform/x11 🐧", "platform/linux 🐧"])

    def test_enhancement_form(self):
        s = triage.parse_form("### What would you like to be added? 💡\n\nX\n")
        self.assertEqual(triage.rule_labels(s), ["kind/enhancement"])

    def test_missing_information(self):
        self.assertEqual(triage.missing_information(triage.parse_form(BUG)), ["no Uno.Sdk version"])
        thin = triage.parse_form("### Current behavior\n\nx\n\n### How to reproduce it\n\n_No response_\n")
        self.assertIn("no reproduction steps", triage.missing_information(thin))

    def test_other_forms_are_not_checked(self):
        self.assertEqual(triage.missing_information(triage.parse_form("### What would you like to be added?\n\nX")), [])


class PolicyTests(unittest.TestCase):
    def test_unknown_and_forbidden_labels_are_dropped(self):
        got = triage.fill_gaps(["kind/bug", "kind/security", "priority/urgent", "blocked/winui", "made-up", "area/a11y"],
                               [], CATALOG)
        self.assertEqual(got, ["kind/bug", "area/a11y"])

    def test_existing_category_is_not_contradicted(self):
        got = triage.fill_gaps(["kind/enhancement", "platform/all", "area/a11y", "difficulty/medium 🤔"],
                               ["kind/bug", "platform/wasm 🌐", "difficulty/starter 🚀"], CATALOG)
        self.assertEqual(got, ["area/a11y"])

    def test_regression_qualifies_an_existing_bug(self):
        self.assertEqual(triage.fill_gaps(["kind/regression"], ["kind/bug"], CATALOG), ["kind/regression"])

    def test_regression_needs_a_bug(self):
        self.assertEqual(triage.fill_gaps(["kind/regression", "kind/bug"], [], CATALOG), ["kind/regression", "kind/bug"])
        self.assertEqual(triage.fill_gaps(["kind/enhancement", "kind/bug", "kind/regression"], [], CATALOG),
                         ["kind/enhancement"])
        self.assertEqual(triage.fill_gaps(["kind/regression"], ["question"], CATALOG), [])

    def test_existing_regression_leaves_room_for_bug_only(self):
        self.assertEqual(triage.fill_gaps(["kind/bug"], ["kind/regression"], CATALOG), ["kind/bug"])
        self.assertEqual(triage.fill_gaps(["kind/enhancement"], ["kind/regression"], CATALOG), [])

    def test_single_valued_categories_keep_the_first(self):
        got = triage.fill_gaps(["kind/bug", "kind/enhancement", "difficulty/medium 🤔", "difficulty/starter 🚀"], [], CATALOG)
        self.assertEqual(got, ["kind/bug", "difficulty/medium 🤔"])

    def test_tbd_difficulty_is_never_proposed(self):
        self.assertEqual(triage.fill_gaps(["difficulty/tbd"], [], CATALOG), [])

    def test_proposal_flattens_the_answer(self):
        r = {"kind": "kind/bug", "regression": True, "platforms": ["platform/all"], "areas": ["area/skia ✏️"],
             "difficulty": "difficulty/medium 🤔"}
        self.assertEqual(triage.proposal(r), ["kind/bug", "kind/regression", "platform/all", "area/skia ✏️", "difficulty/medium 🤔"])

    def test_schema_offers_only_allowed_labels(self):
        props = triage.tool_schema(CATALOG)["properties"]
        self.assertNotIn("kind/security", props["kind"]["enum"])
        self.assertNotIn("difficulty/tbd", props["difficulty"]["enum"])
        self.assertNotIn("priority/urgent", str(props))


class RunTests(unittest.TestCase):
    def test_failed_model_call_keeps_the_rule_labels(self):
        issue = {"number": 1, "title": "Crash", "body": BUG, "labels": [], "author": {}, "state": "OPEN"}
        out = io.StringIO()
        with mock.patch.dict(os.environ, {"ANTHROPIC_API_KEY": "x"}), \
                mock.patch.object(triage, "gh_json", return_value=issue), \
                mock.patch.object(triage, "classify", side_effect=RuntimeError("HTTP Error 529\nOverloaded")), \
                contextlib.redirect_stdout(out):
            row = triage.triage_issue(1, CATALOG, "", apply=False)
        self.assertEqual(row["labels"], ["kind/bug", "platform/wasm 🌐", "platform/x11 🐧", "platform/linux 🐧"])
        self.assertEqual(out.getvalue(), "::warning::#1: model call failed, using rules only: HTTP Error 529 Overloaded\n")

    def test_summary_neutralises_the_title(self):
        row = {"number": 7, "title": "a | b\n![x](https://e.invalid/x.png) `c`", "labels": [], "existing": [],
               "confidence": "n/a", "reason": "x |\ny", "gaps": []}
        self.assertEqual(triage.summarise([row], False).splitlines()[-1],
                         "| #7 `a \\| b ![x](https://e.invalid/x.png) 'c'` | nothing | n/a | x / y |  |")


if __name__ == "__main__":
    unittest.main()
