# RichTextBlock UnicodeText performance handoff

Continue optimizing the Uno Platform port of RichTextBlock and RichTextBlockOverflow to UnicodeText. Retain the WinUI 3 layout, selection, hit-testing, overflow, and trimming behavior. Keep the port close to the Microsoft layout architecture and put engine-specific performance work beneath it. The user asked for one agent and serial local work to limit resource usage. Follow the repository's `AGENTS.md`, the WinUI porting and runtime test skills, and the native WinUI test workflow where a Windows host is available.

The [continuation](#continuation-on-the-current-migration-head) at the end records the work on the current migration head, with its results and the remaining gap. The sections before it describe the earlier experiments.

## Get the work

From an existing clone of Uno:

```bash
git fetch https://github.com/morning4coffe-dev/uno.git refs/heads/tmp/richtextblock-unicodetext-handoff
git switch -c tmp/richtextblock-unicodetext-handoff FETCH_HEAD
```

| Revision | Purpose |
| --- | --- |
| `5c979ec924f` | Parent of the original migration commit. Use as the historical pre-migration baseline. |
| `ce5cc79f9e4` | First upstream migration revision measured against that parent. |
| `ab03bc71d81` | Unmodified upstream baseline for the cache and glyph-buffer experiments. |
| `76239af6f28` | Tested optimization. Stores glyphs in a contiguous buffer and records each cluster's glyph range and original advance. |
| `01d7fded8ae` | Benchmark fixture with repeated and distinct mixed-direction runs. It is a separate commit so the implementation can be cherry-picked on its own. |
| `fe910337dc4` | Latest upstream migration head inspected when preparing this handoff. Fetch again before working on it. |

The branch preserves the tested optimization on its original base. The current migration belongs to the upstream PR. The benchmark PR is a separate tests-only change. The latest benchmark PR CI passed, including native WinUI and Linux WebGPU. [Migration PR #26741](https://github.com/unoplatform/uno/pull/26741), [benchmark PR #26837](https://github.com/unoplatform/uno/pull/26837), [latest benchmark CI](https://dev.azure.com/uno-platform/1dd81cbd-cb35-41de-a570-b0df3571a196/_build/results?buildId=250946)

## Measured results

All local performance figures are from the same Arm64 macOS Skia host, .NET 10 Release. For each comparison, each binary ran in three fresh processes in the order before, after, after, before, before, after. Tables use the median of the three per-process medians. A warm case uses 12 warmups and 31 timed samples. A first-layout case uses a fresh control for each sample after four warmups and takes 15 timed samples. The timer includes synchronous Measure and Arrange. Allocation counts cover managed UI-thread bytes. See [measurements.csv](measurements.csv) for all 204 per-process observations, including the reported trimming state when available.

### Original migration versus its historical parent

| Workload | Parent | Migration |
| --- | ---: | ---: |
| 512 mixed-direction runs, alternating widths | 2.673 ms | 11.353 ms |
| 512 mixed-direction runs, progressively changing widths | 1.969 ms | 8.396 ms |
| 512 Latin runs, progressively changing widths | 2.770 ms | 8.947 ms |
| First layout, 64 hard-break lines with character ellipsis | 5.146 ms | 3.665 ms |
| First layout, 64 hard-break lines with word ellipsis | 4.840 ms | 3.259 ms |

In the mixed-direction changing-width case, allocations increased from 1,795,296 to 4,330,344 bytes. Latency and allocation remain separate acceptance criteria.

### Glyph buffer versus its matching migration baseline

| Workload | Migration baseline | Glyph buffer | Managed UI-thread bytes before → after |
| --- | ---: | ---: | ---: |
| 512 repeated mixed-direction runs, changing widths | 8.793 ms | 6.659 ms | 4,330,344 → 3,642,232 |
| 512 distinct mixed-direction runs, changing widths | 5.426 ms | 4.342 ms | 4,793,288 → 4,031,448 |
| 512 repeated mixed-direction runs, alternating widths | 11.639 ms | 10.050 ms | 4,297,752 → 3,609,592 |
| First layout, 64 hard-break lines with character ellipsis | 3.593 ms | 3.453 ms | 1,592,096 → 1,401,240 |
| First layout, 64 hard-break lines with word ellipsis | 3.336 ms | 3.263 ms | 1,595,168 → 1,404,312 |

The glyph buffer improves these workloads. The historical 1.969 ms result shows the size of the remaining gap. The distinct-run process medians were noisier than the allocation result. Compare against freshly built baselines after updating the upstream base.

### Rejected experiment

We passed the bounded `UnicodeText.ShapingCache` already used by RichEditBox through the RichTextBlock paragraph cache and reused it across widths and trimmed layouts. A focused test showed width-only layout incurred zero additional shaping operations. In matched runs, repeated mixed-direction resize moved from 7.906 to 8.631 ms, distinct mixed-direction resize from 6.623 to 6.679 ms, and managed allocation stayed effectively flat. The implementation and test are preserved in [shaping-cache-experiment.patch](shaping-cache-experiment.patch), which applies to `ab03bc71d81`.

A .NET EventPipe trace of the unmodified migration identified per-glyph and per-cluster linked-list insertion among prominent active layout samples. Whole-process samples included substantial idle time, so avoid treating those percentages as UI layout percentages. The glyph-buffer experiment addresses glyph storage. Cluster creation, per-layout copies and reordering, and line construction remain candidates for profiling.

## Validation

- The glyph-buffer implementation passed 2,035 targeted macOS Skia runtime cases with 81 platform skips and zero failures. The filter covered RichTextBlock, TextFormatter, RichEditBox, UnicodeText, TextBlock, and TextBox.
- The .NET 11 unit suite built and had identical before/after results on macOS, with 4,543 passed, 107 failed, and 23 skipped. The failed test identities matched. The solution build needed `-p:WarningsNotAsErrors=NU1608` for the Roslyn dependency warning. The macOS unit host needed the existing Uno ICU dylibs beside the test assembly because its output only included Windows ICU binaries.
- The benchmark PR's CI validates the fixture against native WinUI and Uno across platforms. The glyph-buffer implementation itself was validated locally on macOS. Obtain cross-target runtime coverage for the updated optimization before shipping it.
- Track synchronous `IsTextTrimmed` as a diagnostic in these benchmarks. Native WinUI CI reported 0/15 immediately trimmed samples for the ellipsis cases, while Skia locally reported 15/15. The dedicated trimming and geometry tests provide behavioral coverage. Compare the diagnostic when interpreting elapsed times.

## Reproduce

Use two isolated worktrees on the same host. Put the identical benchmark source from `01d7fded8ae` into each worktree:

```bash
bench=src/Uno.UI.RuntimeTests/Microsoft/UI/Xaml/Controls/Given_RichTextBlock_LayoutPerformance.cs
git show 01d7fded8ae:"$bench" > "$bench"
dotnet build src/SamplesApp/SamplesApp/SamplesApp.csproj -c Release -f net10.0-desktop -m:1 \
  -p:UnoTargetFrameworkOverride=net10.0 -p:UnoFastDevBuild=true
```

Run the benchmark from the SamplesApp output directory. Set a distinct absolute XML path for each run and capture stdout for the timing and allocation medians. Validate each XML result before aggregating. Run processes in alternating order and keep other local builds stopped.

```bash
cd src/SamplesApp/SamplesApp/bin/Release/net10.0-desktop
export UITEST_RUNTIME_TESTS_FILTER=$(printf '%s' 'Given_RichTextBlock_LayoutPerformance' | base64)
dotnet SamplesApp.dll --runtime-tests=/absolute/path/benchmark-results.xml > /absolute/path/benchmark.log 2>&1
```

For targeted runtime QA, replace the filter text with:

```text
Given_RichTextBlock|Given_TextFormatter|Given_RichEditBox|Given_UnicodeText|Given_TextBlock|Given_TextBox
```

For the unit suite, use the .NET 11 SDK and run these commands from the repo root. On macOS, if the unit host cannot load ICU, copy `libicudata.dylib` and `libicuuc.dylib` from the SamplesApp output at `runtimes/osx/native` beside the unit test DLL. Keep that workaround local to the build output.

```bash
dotnet build src/Uno.UI-UnitTests-only.slnf -c Release -m:1 \
  -p:UnoTargetFrameworkOverride=net11.0 -p:UnoFastDevBuild=true -p:WarningsNotAsErrors=NU1608
dotnet test --project src/Uno.UI.UnitTests/Uno.UI.UnitTests.csproj --no-build -c Release -f net11.0 \
  -p:UnoTargetFrameworkOverride=net11.0 -p:UnoFastDevBuild=true
```

## Continue from the current upstream migration

1. Fetch the latest `refs/pull/26741/head` from `unoplatform/uno`. Measure its unmodified behavior first with the extended benchmark. The old tables describe pinned snapshots.
2. Inspect `UnicodeText.ShapedText.cs`, `UnicodeText.cs`, `UnicodeParagraphLayout.cs`, `UnicodeTextFormatter.cs`, and `UnicodeTextRunCache.cs`. The current stack has an opt-in reusable `ShapedText` path and size-equivalent layout reuse. At `fe910337dc4`, `UnicodeParagraphLayout.Build` did not pass `previousLayout` to `UnicodeText`, so RichTextBlock took the one-shot shaping path. Confirm this on the latest head. Investigate sharing width-independent shaping between layouts of the same paragraph while preserving cache invalidation for text, fonts, foreground, bidi and flow direction, culture, continuation indices, and hosted inline objects. Existing tests require the full-layout cache to keep only the current width per page.
3. Re-evaluate the glyph buffer on that base. The latest upstream code shares glyph storage through `ShapedText`, so the tested append-only buffer patch needs adaptation. Keep per-layout ellipsis glyphs out of shared glyph storage. Preserve glyph order within clusters, glyph advance and character spacing, and indices when clusters reorder for RTL or are discarded during trimming. Measure each change independently and together.
4. Confirm continuous and alternating-width reflow with both repeated and distinct mixed-direction runs. Profile the remaining cost if the reflow gap persists. Keep the first-layout ellipsis gains and run targeted QA for caret movement, selection, glyph bounds, RTL, overflow, inline elements, tab stops, trimming, font fallback and mutation at the same width. Capture results on additional Uno targets and align production changes with the upstream migration PR.

[Earlier local migration patch](earlier-local-migration.patch) preserves the separate prototype from the initial working tree, including its matching benchmark source. It applies to `41a724406606b6e6cae056b9cca4df3ddf2a03c2` from the upstream `dev/doti/temp-webview2-improve` branch. Use it as historical reference. Review found that it rebuilt and retained a paragraph layout for each collapsed line, a quadratic risk on multiline trimming. The independent upstream port is the continuation base.

## Continuation on the current migration head

This branch continues the work on [migration PR #26741](https://github.com/unoplatform/uno/pull/26741) at `fe910337dc4`, still its head when this section was written. On top of it are the benchmark fixture from `01d7fded8ae` (`830406453`, identical source) and the commits below, each a self-contained change that was measured and validated on its own. The `handoff/` folder is for the next person only: drop the commit that adds it before upstreaming.

### Results

| Workload | Pre-migration `2904b5583` | PR head `fe910337dc4` | This branch `53e118106` |
| --- | ---: | ---: | ---: |
| First layout, 16 hard-break lines | 0.774 ms, 80,640 B | 1.187 ms, 230,656 B | 0.814 ms, 80,672 B |
| First layout, 16 lines, character ellipsis | 1.218 ms, 104,032 B | 2.104 ms, 406,536 B | 1.070 ms, 99,144 B |
| First layout, 64 hard-break lines | 4.755 ms, 461,088 B | 3.335 ms, 911,056 B | 2.030 ms, 311,360 B |
| First layout, 64 lines, character ellipsis | 12.343 ms, 702,208 B | 5.496 ms, 1,609,416 B | 2.397 ms, 382,392 B |
| First layout, 64 lines, word ellipsis | 11.636 ms, 702,208 B | 4.926 ms, 1,612,488 B | 2.381 ms, 383,928 B |
| 16 Latin runs, alternating widths | 0.195 ms, 20,496 B | 0.376 ms, 156,256 B | 0.078 ms, 17,320 B |
| 512 Latin runs, alternating widths | 7.391 ms, 3,623,944 B | 7.571 ms, 4,941,344 B | 1.394 ms, 518,488 B |
| 512 mixed-direction runs, alternating widths | 4.505 ms, 3,589,128 B | 14.662 ms, 4,295,848 B | 1.823 ms, 419,040 B |
| 512 Latin runs, changing widths | 4.345 ms, 2,446,784 B | 6.792 ms, 4,870,752 B | 1.403 ms, 460,392 B |
| 512 mixed-direction runs, changing widths | 3.266 ms, 1,795,288 B | 12.233 ms, 4,332,536 B | 1.652 ms, 385,720 B |
| 512 distinct mixed-direction runs, alternating widths | 6.671 ms, 4,103,952 B | 10.713 ms, 4,788,960 B | 2.014 ms, 482,952 B |
| 512 distinct mixed-direction runs, changing widths | 4.601 ms, 2,418,192 B | 11.061 ms, 4,814,672 B | 2.212 ms, 425,640 B |
| 512 right-to-left runs, alternating widths | – | – | 1.442 ms, 344,760 B |
| 512 right-to-left runs, changing widths | – | – | 1.368 ms, 313,544 B |

`2904b5583` is the parent of `b93f60919`, the first of the migration PR's commits. Linux x64 VM, .NET 11 Release, desktop head under Xvfb with the Skia renderer, the benchmark from `01d7fded8ae` plus the right-to-left rows of `4b365a7f0`. Each binary ran in 8 fresh processes, in alternating order per round (A B C, C B A, ...), and the table gives the median of the per-process medians. Identical binaries vary by up to about 15% between processes on this host, so read single differences in time below that as noise and compare the rounds pairwise. Allocations are deterministic per process. Pre-migration and the PR head have no right-to-left rows, because their fixture predates them. See [measurements-continuation.csv](measurements-continuation.csv) for every per-process observation of this run and of the A/B runs the commit messages cite, each row labelled with the revision it measured. Its `experiment` column names the run: `final13` is this table, `final` the same comparison on `82cc59aea`, before the last three commits, the `step…` runs are the A/B comparisons, the `wasm` runs are the WebAssembly comparisons below, and the `-tiering-off` and `-osr-off` runs set `DOTNET_TieredCompilation=0` and `DOTNET_TC_OnStackReplacement=0`. `cb600364d-draft` is an earlier version of `cb600364d`, not on the branch, whose placement loops made a call per cluster; its slower first layouts led to the version on the branch.

Against pre-migration, every warm workload is faster and allocates less, in every round. The 64-line first layouts are faster and allocate less in every round, and the 16-line ellipsis case allocates less at about the same time (a median ratio of 0.96, slower in 4 of 8 rounds). The first layout of 16 untrimmed lines takes 0.814 rather than 0.774 ms and allocates 80,672 rather than 80,640 bytes. It was slower in 7 of 8 paired rounds, with a median ratio of 1.10, so it is a real gap rather than noise. On `82cc59aea`, before the last three commits, the ratio was 1.14 and the allocation 81,688 bytes. With tiered compilation off (`DOTNET_TieredCompilation=0`), measured on `231f2da1c`, the gap is 0.261 against 0.238 ms (+10%). With on-stack replacement off, so that the layout runs as Tier-0 code throughout, it is 0.728 against 0.564 ms (+29%). With tiered compilation off, phase timers put shaping at about 65% of this layout's `UnicodeText` constructor (146 of 225 µs, on `82cc59aea`); see the remaining work below.

### TextBlock

`d689deefe` adds a TextBlock benchmark, so TextBlock's first layouts can be compared before and after the shaping fix and the cache change (`2c3d45802` and `53e118106`). Pre-migration and the PR head were not built with it. Each binary ran in 14 fresh processes running only this benchmark (experiment `step13b-textblock`), so the times are lower than those of a process that runs both benchmarks.

| First layout of 64 TextBlocks | Before `d689deefe` | After `53e118106` | Paired ratio, rounds slower |
| --- | ---: | ---: | ---: |
| The same short label | 4.492 ms, 381,968 B | 4.835 ms, 377,360 B | 1.05, 8 of 14 |
| The same sentence-length label | 5.899 ms, 593,424 B | 5.498 ms, 579,600 B | 0.93, 6 of 14 |
| Distinct seven-word labels | 4.700 ms, 586,512 B | 4.812 ms, 638,336 B | 1.06, 9 of 14 |
| Distinct 60-word paragraphs | 20.521 ms, 2,546,680 B | 18.435 ms, 2,919,800 B | 0.92, 5 of 14 |

Distinct paragraphs, each shaped in one run rather than word by word, took less time in each of the three comparisons that ran them (median ratios of 0.80, 0.96 and 0.92, in `step13-ab`, `step13b-ab` and this run); the other time differences are within this host's noise. Repeated text allocates less. Distinct text allocates more, as the remaining work below explains. With the shaping fix alone (`2c3d45802`, experiment `step13-ab` and `step13b-ab`), runs between 33 and 64 characters were no longer cached, so the sentence-length label and the 16- and 64-line RichTextBlock layouts allocated more (16 lines: 92,064 rather than 81,688 bytes), and the 16-line one was slower in 6 of 8 rounds (a median ratio of 1.11). `53e118106` brought their allocations below what they were before the fix.

### What changed

| Commit | Change |
| --- | --- |
| `ac2d08348` | RichTextBlock reuses the width-independent `ShapedText`. A paragraph layout passes a previous layout to `UnicodeText`: the run cache's most recent layout, the previous page's, or a trimmed twin's base. `ShapedText` still checks the inlines, their formatting, the flow direction and the culture, and a paragraph holding an object still shapes for each layout. |
| `f59850c8a` | A layout reorders its lines with one ICU line bidi object and one buffer rather than one per line, sorts by precomputed visual indices, and sizes its tables. |
| `908031484` | The glyph-buffer change, adapted to the shared `ShapedText`. A shaping keeps its glyphs in one list, and each cluster keeps its glyph range and summed advance. Ellipsis glyphs stay with the layout, so the shaping its layouts share never changes. |
| `13a0db5f3` | Mixed-direction lines reorder in place, and the logical-order tables fill during the reorder. |
| `35efa4e53` | A layout made from the run cache's most recent one skips the per-inline formatting comparison. The cache only ever holds layouts of the current content: every content or formatting change, local or inherited, empties it. A brush change keeps the layouts, so the source reads the current brushes first. |
| `f1da31cf7` | Fix, found while testing. A line's visual order came from ICU's logical map before the line's levels were read. `ubidi_getLevels` applies UAX #9 rule L1, so trailing whitespace drew in reverse order when a right-to-left run started inside it. Covered by a new `Given_TextBlock_Bidi` test. |
| `4b365a7f0` | Adds right-to-left rows to the benchmark. |
| `f46430339` | A line whose bidi levels share one parity reads in logical order or in reverse, so it skips the logical map and the sort. Most lines of a right-to-left document are like this. |
| `09068d756` | A layout's clusters move from a `LinkedList` (one node per cluster) to arrays: a pooled working copy to break lines in, then the kept clusters in visual order, with the logical order and the prefix-summed widths beside them. |
| `86fdbfafa` | A fresh shaping builds its clusters in a pooled buffer and hands it to the layout that caused it. Only the reusable copy is allocated. |
| `a01bbc8e1` | Fallback-font lookup per character no longer allocates. The `FontDetails` live with the provider's font, and the listener closure is created only while a font loads. TextBlock benefits too. Covered by `Given_FontDetailsCache.When_Fallback_Requested_Again_Then_Same_Details`, added in `fc4c6a2d1`. |
| `fff97f6b8` | The shaping's break lists are sized by inline count. |
| `5d39ba061` | `Cluster` shrinks from 48 to 40 bytes. A cluster's line and its place in the line follow from its index. |
| `cb600364d` | A layout of a reusable shaping no longer copies its clusters. It shares the shaping's clusters and keeps, for each place in its lines, the cluster's index, width and direction (12 bytes rather than 40). Its ellipses stay its own. A shaping used once still hands its clusters to the layout. |
| `231f2da1c` | `Cluster` and `Glyph` keep their values in fields rather than record properties, which unoptimized code reads through calls (see the note on first layouts below). |
| `82cc59aea` | A Skia font face keeps its glyph coverage of the Basic Multilingual Plane by block of 256 codepoints, each probed in one SkiaSharp call the first time it is needed. Shaping asks for each character to pick fallback fonts, and only ASCII answers were kept before. TextBlock benefits too. Covered by the new `Given_SkiaFontFace`. |
| `d689deefe` | Adds `Given_TextBlock_LayoutPerformance`, the first layout of 64 wrapped TextBlocks: the same short label in each, the same sentence-length label, distinct seven-word labels, or distinct 60-word paragraphs. |
| `2c3d45802` | Fix, found by comparing the shaping with DirectWrite's, Blink's and SkShaper's. A shaping run ended wherever a character's script changed, and spaces, punctuation and digits (Script=Common) and combining marks and joiners (Script=Inherited) have scripts of their own. So the font's kerning between a letter and punctuation or a space was lost, a combining mark was shaped apart from its letter, Arabic letters lost their joining forms around vowel marks, and a zero width joiner joined nothing. A Common or Inherited character now joins the run it's in, and a run of only those takes the next script, as in those engines. A hard line break keeps a run of its own. Covered by `Given_TextBlock.When_Letter_Meets_Punctuation_Then_The_Pair_Is_Kerned` and `When_Arabic_Letters_Carry_Vowel_Marks_Then_They_Stay_Joined`, which also run on native WinUI, and `Given_UnicodeText.When_Inherited_Character_Follows_Letter_Then_It_Shapes_With_It`. |
| `53e118106` | A sentence-length label is now one shaping run, longer than the 32 characters `GlyphRunCache` kept. The cache keeps runs of up to 64 characters, and bounds each map by the text it holds as well as by its count, to what 4,096 runs of 32 characters held. Covered by the new `Given_GlyphRunCache` unit tests. |

The bounded per-run `ShapingCache` experiment stays rejected. The shaping is now reused through the layouts themselves, which needs no lookup and no extra memory.

### Validation

- **Layout dumps.** A local dump harness was kept out of the branch. It covers TextBlock and RichTextBlock in both flow directions, wrapped and trimmed: lines, clusters, glyphs, carets, hit tests, range bounds, inline objects, tabs, marks, and recorded RichTextBlock draws. Each of `13a0db5f3`, `f46430339`, `09068d756`, `86fdbfafa`, `5d39ba061`, `cb600364d`, `231f2da1c` and `82cc59aea` left its output byte-identical to the commit before it. `2c3d45802` changed only the text with combining marks and a joiner, as intended: e and U+0301 compose into one glyph, the diaeresis and the zero width joiner join their letter's cluster, and the caret stops follow. Every other text stayed byte-identical, in TextBlock and RichTextBlock. `53e118106` was not dumped: a cached run is the run shaping returned.
- **Desktop runtime QA**, on `82cc59aea` (Linux, Skia, Xvfb). The filter was `Given_RichTextBlock|Given_TextFormatter|Given_RichEditBox|Given_UnicodeText|Given_TextBlock|Given_TextBox|Given_FontDetailsCache|Given_SkiaFontFace`. Of 2,149 cases, not counting the 2 of the local dump harness, 2,135 passed, 1 was inconclusive (`Given_TextBox.When_Scrolling_Updates_With_Movement`) and 13 failed, with 86 more skipped by platform conditions. The 13 are the ones the unmodified head also fails on this host: 12 information-separator cases in `Given_TextBlock_Bidi` and `Given_RichEditBox.When_Fraction_Radical_Uses_Smallest_Math_Variant`. No test changed outcome from the head. On `2c3d45802` and again on `53e118106`, with the same filter: 2,156 cases, 2,142 passed, the same inconclusive case and the same 13 failures, 86 skipped. No test changed outcome, apart from the 5 `When_Breaks_Merge` cases `2c3d45802` removes with the method they tested, and the 8 cases it adds pass. Those 8 fail without the fix: the Arabic text is 143 rather than 82 pixels wide, each kerned pair as wide as its two characters apart (`T.`: 87 pixels against 60 + 27), and the first cluster ends after the letter, before its marks.
- **Strict build.** `Uno.UI.RuntimeTests.Generic.csproj` in Release without `UnoFastDevBuild`, so with the code-style and .NET analyzers CI runs: 0 warnings, 0 errors, with Uno.UI, Uno.UI.Composition.Skia and the runtime tests compiled. On `53e118106`, the same, with Uno.UI.Composition.Drawing compiled too, and `Uno.UI.UnitTests.csproj` likewise: 0 warnings, 0 errors.
- **New tests.** `Given_RichTextBlock_ShapingCache` counts shaping operations per layout. It shows width changes, trimmed twins and overflow pages reuse the shaping. It also shows that each content, formatting, flow-direction and run-list change, and a paragraph holding an object, shapes again. `Given_TextBlock_Bidi`, `Given_FontDetailsCache` and `Given_SkiaFontFace` are listed in the table above. The font-cache test fails when its cache is reverted, and the coverage test fails when a block's bits are misplaced. The tests of `2c3d45802` and `53e118106` are listed in the table above; `Given_GlyphRunCache` fails 2 of its 6 cases against the cache before `53e118106`.
- **Unit tests.** `Uno.UI-UnitTests-only.slnf` in Release, built and run with the commands of the earlier reproduction section. Of 4,747 tests, 4,617 passed, 107 failed and 23 were skipped, on `82cc59aea` and on the unmodified head alike, and on `53e118106`, with the 6 new `Given_GlyphRunCache` cases, 4,623 of 4,753 passed. The failing tests are the same ones throughout: Windows path handling (resource candidates, path comparison, file-system path encoding) and one `Given_TimePicker` string comparison. The Linux unit host needs `libHarfBuzzSharp.so` and `libSkiaSharp.so` beside it, copied from the SamplesApp output's `runtimes/linux-x64/native`; without them, the first test that shapes text aborts the run. Keep that copy local to the build output.
- **WebAssembly.** SamplesApp published for `net11.0-browserwasm` and run in Chrome under Xvfb, with the filter `Given_RichTextBlock|Given_TextBlock_Bidi|Given_FontDetailsCache|Given_SkiaFontFace|Given_UnicodeText`. This branch: 515 cases, 506 passed, 9 inconclusive, none failed, 40 skipped. The unmodified head: 468 cases, 459 passed, the same 9 inconclusive, none failed. Every case of the head kept its outcome, and the 47 cases the branch adds all passed. The 9 inconclusive cases are `Given_UnicodeText`'s default-ignorable fallback cases, which end inconclusive when the text's font has the character or the font manager finds no font that has it. The information-separator cases that fail on the desktop host pass here. For the last three commits, `53e118106` and `d689deefe` (with the 8 new cases added) ran with `Given_TextBlock|Given_GlyphRunCache` added to the filter: 740 cases on `53e118106`, 731 passed, the same 9 inconclusive, none failed, 50 skipped. Only the 8 new cases changed outcome, from failed to passed, and the 5 `When_Breaks_Merge` cases are gone.
- **WebAssembly performance.** The benchmark ran in 4 fresh Chrome processes per build, in alternating order, against the unmodified head built with the same benchmark fixture. No pre-migration build was published for WebAssembly, and the browser's timer has a resolution of 0.1 ms. Every row is faster on this branch and allocates less. First layouts take 0.46 to 0.80 times the head's time at the median of the paired rounds (16 lines: 5.55 rather than 7.65 ms; 64 lines with word ellipsis: 14.05 rather than 29.80 ms), warm layouts 0.06 to 0.31 times (512 mixed-direction runs, changing widths: 7.85 rather than 58.35 ms, and 372,912 rather than 2,936,104 bytes). Only the 16-line ellipsis first layout was slower in a round, one of four. `53e118106` against `d689deefe`, in 10 Chrome processes each (experiment `wasm-step13`): the RichTextBlock rows take 0.94 to 1.03 times the time, besides the 16-run row whose 0.4 ms is at the timer's resolution, and the first layouts allocate less (64 lines with character ellipsis: a median of 452,632 rather than 584,884 bytes). TextBlock's distinct paragraphs take 0.90 of the time, its distinct labels 1.10 (slower in 7 of 10 rounds, and 513,800 rather than 462,472 bytes), and its repeated labels 0.98 and 1.03. The `wasm` rows of the CSV hold every observation.

### Remaining work

- First layouts run mostly unoptimized code. In one benchmark process, the runtime compiled about 28,500 methods but only 23 at Tier 1, because new Tier-0 compilations keep postponing call counting, and an app's start-up behaves the same way. The `UnicodeText` constructor (about 7,800 bytes of IL) ran as instrumented Tier-0 code with a single on-stack replacement compile late in the run. With tiered compilation off, the same binary's first layouts take 29 to 49% of the time (64 lines: 0.94 rather than 2.33 ms, on `231f2da1c`). Splitting the constructor's phases into methods of their own would let each be promoted on its own, and ReadyToRun would avoid the issue in published apps. Both need measuring.
- Text that doesn't repeat allocates more since `2c3d45802`, and distinct labels take longer on WebAssembly. Before it, each word was a run short enough for `GlyphRunCache`, and words recur even in distinct text (more in the benchmark, which draws them from 48). Now a distinct label or paragraph is one run that no cache holds, so HarfBuzz shapes it, and its `GlyphRun` arrays (18 bytes a glyph) are allocated, copied into the shaping and dropped. On desktop, the first layout of 64 distinct paragraphs allocates 2,919,800 rather than 2,546,680 bytes (+14.7%) at 0.92 of the time, and of 64 distinct labels 638,336 rather than 586,512 (+8.8%) at 1.06, within noise. On WebAssembly, where shaping costs more, the distinct labels take 1.10 of the time. Two ways to remove it, each to be measured: an `IFont` shaping call that writes into the caller's buffers, a public API addition since the Skia and managed backends implement `IFont` across assemblies; or shaping word by word with a word cache, as Blink does, only for fonts whose space glyph takes part in no GSUB or GPOS lookup, so that no kerning or substitution across a space is lost.
- The shaping builds its text in a `StringBuilder`. A pooled buffer would save about 2% of a first layout.
- Profiling: `dotnet-trace` thread-time sampling attributes GC pauses to whatever managed frame was on the stack, so a large `BulkMoveWithWriteBarrier` under `Dictionary.TryGetValue` is collection time, not copying. Attribute bytes instead: collect `Microsoft-Windows-DotNETRuntime:0x1:5`, then aggregate `GCAllocationTick` by type and stack with TraceEvent. The benchmark processes run only two gen-2 collections each, so collections do not explain first-layout times.
- Not run here: native WinUI parity (the `/winui-runtime-tests` skill needs Windows), and the Android and iOS heads. On native WinUI, run `Given_TextBlock`'s kerning and Arabic tests from `2c3d45802`: they assert what DirectWrite does, and have not run on it yet.

### Reproduce on Linux

Build each revision in its own worktree, with the benchmark source of the branch, then copy the SamplesApp output to a folder of its own so that later builds cannot change it:

```bash
dotnet build src/SamplesApp/SamplesApp/SamplesApp.csproj -c Release -f net11.0-desktop \
  -p:UnoTargetFrameworkOverride=net11.0-desktop -p:UnoFastDevBuild=true
```

Run each copy from its folder under Xvfb, one process at a time with nothing else running, and alternate the order of the binaries in each round:

```bash
export UITEST_RUNTIME_TESTS_FILTER=$(printf '%s' 'Given_RichTextBlock_LayoutPerformance' | base64 -w0)
xvfb-run -a -s '-screen 0 1280x1024x24' dotnet SamplesApp.dll --runtime-tests=/absolute/path/results.xml > /absolute/path/run.log 2>&1
```

For the TextBlock benchmark, use the filter `Given_TextBlock_LayoutPerformance`, or both names separated by `|`. For first layouts with tiered compilation off, set `DOTNET_TieredCompilation=0` for the process. For Tier-0 code throughout, set `DOTNET_TC_OnStackReplacement=0` instead, and keep tiered compilation on.
