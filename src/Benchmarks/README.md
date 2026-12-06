# HeadlessEdit.Benchmarks

BenchmarkDotNet suite comparing `HeadlessEdit` against established .NET text libraries across pure storage, cold layout, in-viewport hit-testing, and incremental editing workloads.

## Suites & Competitors

- **`StorageBenchmarks`** (pure text buffer, no layout): compares `HeadlessEdit.Compositing.Storage.TextStorage` against `AvaloniaEdit.Document.TextDocument` (with `UndoStack.SizeLimit = 0`) and `System.Text.StringBuilder` across 200 random insert/remove pairs, 200 middle-document typing ops, and 500 256-char slice reads on both clean single-piece and pre-fragmented buffers (`CopyTo` for `TextStorage`/`StringBuilder`, allocating `GetText` for `TextDocument`).
  - *Scope note:* `TextStorage` is a bare piece table (no line tracker, anchors, or change events). `AvaloniaEdit.TextDocument` maintains those structures even with undo disabled, so part of the edit gap reflects different responsibilities.
- **`LayoutBenchmarks`** (cold full-document layout & in-viewport hit-testing): compares `HeadlessEdit` (HarfBuzz `IFontFormat` and fixed-metric `IMeasurableFormat`) against `Topten.RichTextKit.TextBlock` and `Avalonia.Media.TextFormatting.TextLayout` using the same `LiberationSans-Regular.ttf` font at 16px across a 600px layout width, plus 100 coordinate hit-tests within a 400px viewport.
  - *Scope note:* `RichTextKit` and Avalonia `TextLayout` also run BiDi, script itemization, and font fallback, which `HeadlessEdit` does not support. Setup verifies wrapped line-count parity across all three engines (exact match on the benchmark corpus: **14**, **139**, and **687** lines at 1k, 10k, and 50k chars, with heights within 0.05%).
- **`IncrementalEditingBenchmarks`** (warm incremental editing & viewport ops): measures `HeadlessEdit` across 20 to 1,000 paragraphs for typing + viewport render, paragraph split/merge, formatting toggles, 10-edit undo/redo bursts (with and without viewport render, alongside storage-only undo/redo in `AvaloniaEdit.TextDocument`), viewport glyph enumeration, and width resize + viewport render.
  - *Scope note:* Layout-related incremental operations are compared against `AvaloniaParagraphCache`, a minimal paragraph-cached Avalonia `TextLayout` baseline that rebuilds only the dirty paragraph on edits and lazily re-lays out only visible viewport paragraphs on width resizes.

## Running Benchmarks

```bash
# Quick verification (dry run, no timing stats)
dotnet run -c Release --project src/Benchmarks -- --job dry --filter '*'

# Short baseline across all suites
dotnet run -c Release --project src/Benchmarks -- --job short --filter '*'

# Run a single suite with full BenchmarkDotNet precision
dotnet run -c Release --project src/Benchmarks -- --filter '*StorageBenchmarks*'
dotnet run -c Release --project src/Benchmarks -- --filter '*LayoutBenchmarks*'
dotnet run -c Release --project src/Benchmarks -- --filter '*IncrementalEditingBenchmarks*'
```

Results and reports are emitted to `BenchmarkDotNet.Artifacts/` (git-ignored).

## Local Full-Precision Baseline (2026-12-05)

- **Environment:** Arch Linux, 12th Gen Intel Core i5-12500H (12 physical / 16 logical cores), .NET SDK 6.0.136 / .NET 6.0.36 X64 RyuJIT AVX2
- **Job:** BenchmarkDotNet `DefaultJob` (`Error` = half of 99.9% confidence interval)
- **Notes:**
  - All three suites were executed back-to-back on 2026-12-05 on the same machine.
  - `StorageBenchmarks` caps auto-iterations at `MaxIterationCount=25` (still ≥ `DefaultJob`'s 15-iteration minimum) because `RandomInsertRemove_200` appends 2,400 chars/op to `TextStorage`'s append-only add buffer and exceeds `Int32.MaxValue` appended characters if BenchmarkDotNet extends past ~45 iterations. The 10,000-char `HeadlessEdit_RandomInsertRemove_200` row was measured immediately afterward with that cap in place.
  - `FragmentedSliceCopy_500` pre-applies deterministic equal-length 8-char replacements to all three buffers in `GlobalSetup` (`500` edits at 10k/100k chars, `4,000` edits at 1M chars) so 256-char reads cross piece boundaries.

### 1. `StorageBenchmarks` (Pure Buffer)

| Method | DocumentChars | Mean | Error | StdDev | Allocated |
| --- | ---: | ---: | ---: | ---: | ---: |
| `HeadlessEdit_RandomInsertRemove_200` | 10,000 | 37.05 µs | 3.05 µs | 3.96 µs | 35,201 B |
| `AvaloniaEdit_RandomInsertRemove_200` | 10,000 | 314.11 µs | 6.15 µs | 7.08 µs | 408,793 B |
| `StringBuilder_RandomInsertRemove_200` | 10,000 | 601.51 µs | 12.00 µs | 23.69 µs | 11,961 B |
| `HeadlessEdit_RandomInsertRemove_200` | 100,000 | 31.76 µs | 0.19 µs | 0.18 µs | 35,201 B |
| `AvaloniaEdit_RandomInsertRemove_200` | 100,000 | 417.97 µs | 5.49 µs | 5.14 µs | 435,499 B |
| `StringBuilder_RandomInsertRemove_200` | 100,000 | 4,416.80 µs | 130.15 µs | 362.79 µs | 14,570 B |
| `HeadlessEdit_RandomInsertRemove_200` | 1,000,000 | 31.51 µs | 0.20 µs | 0.16 µs | 35,201 B |
| `AvaloniaEdit_RandomInsertRemove_200` | 1,000,000 | 487.99 µs | 8.87 µs | 8.30 µs | 555,506 B |
| `StringBuilder_RandomInsertRemove_200` | 1,000,000 | 73,724.87 µs | 1,465.04 µs | 2,604.11 µs | 13,748 B |
| `HeadlessEdit_MiddleTyping_200` | 1,000,000 | 15.84 µs | 0.04 µs | 0.04 µs | 552 B |
| `AvaloniaEdit_MiddleTyping_200` | 1,000,000 | 316.99 µs | 2.26 µs | 1.89 µs | 344,041 B |
| `StringBuilder_MiddleTyping_200` | 1,000,000 | 40.82 µs | 0.65 µs | 0.98 µs | 20,810 B |
| `HeadlessEdit_SliceCopy_500` (clean 1-piece) | 1,000,000 | 14.27 µs | 0.08 µs | 0.06 µs | 0 B |
| `AvaloniaEdit_SliceCopy_500` (`GetText`) | 1,000,000 | 90.02 µs | 1.13 µs | 1.06 µs | 536,000 B |
| `StringBuilder_SliceCopy_500` | 1,000,000 | 7.14 µs | 0.02 µs | 0.02 µs | 0 B |
| `HeadlessEdit_FragmentedSliceCopy_500` (500 edits) | 10,000 | 441.40 µs | 2.41 µs | 2.01 µs | 1 B |
| `AvaloniaEdit_FragmentedSliceCopy_500` (`GetText`) | 10,000 | 69.18 µs | 1.34 µs | 1.88 µs | 536,000 B |
| `StringBuilder_FragmentedSliceCopy_500` | 10,000 | 71.06 µs | 1.42 µs | 2.29 µs | 0 B |
| `HeadlessEdit_FragmentedSliceCopy_500` (4,000 edits) | 1,000,000 | 150.96 µs | 0.43 µs | 0.38 µs | 0 B |
| `AvaloniaEdit_FragmentedSliceCopy_500` (`GetText`) | 1,000,000 | 95.25 µs | 0.97 µs | 0.81 µs | 536,000 B |
| `StringBuilder_FragmentedSliceCopy_500` | 1,000,000 | 129.68 µs | 3.59 µs | 10.41 µs | 0 B |

### 2. `LayoutBenchmarks` (Cold Layout & In-Viewport Hit-Testing)

Verified line-count parity across all three engines: **14 lines** at 1k chars (257.7 / 257.6 / 257.6 px), **139 lines** at 10k chars (2,558.5 / 2,557.4 / 2,557.4 px), and **687 lines** at 50k chars (12,645.1 / 12,639.7 / 12,639.7 px).

| Method | DocumentChars | Mean | Error | StdDev | Allocated |
| --- | ---: | ---: | ---: | ---: | ---: |
| `HeadlessEdit_HarfBuzz_ColdLayout` | 1,000 | 59.08 µs | 0.97 µs | 0.86 µs | 62,888 B |
| `HeadlessEdit_Measurable_ColdLayout` | 1,000 | 49.16 µs | 0.61 µs | 0.54 µs | 62,672 B |
| `Avalonia_ColdLayout` | 1,000 | 177.17 µs | 3.19 µs | 4.87 µs | 83,441 B |
| `RichTextKit_ColdLayout` | 1,000 | 1,045.02 µs | 20.07 µs | 31.83 µs | 84,439 B |
| `HeadlessEdit_HarfBuzz_ColdLayout` | 50,000 | 2,938.20 µs | 23.37 µs | 21.86 µs | 3,102,820 B |
| `HeadlessEdit_Measurable_ColdLayout` | 50,000 | 2,483.66 µs | 9.27 µs | 7.74 µs | 3,094,540 B |
| `Avalonia_ColdLayout` | 50,000 | 8,321.15 µs | 21.16 µs | 17.67 µs | 3,942,232 B |
| `RichTextKit_ColdLayout` | 50,000 | 99,428.74 µs | 642.12 µs | 569.23 µs | 4,126,557 B |
| `HeadlessEdit_HitTest_100` | 1,000 | 70.92 µs | 1.23 µs | 2.83 µs | 0 B |
| `RichTextKit_HitTest_100` | 1,000 | 32.26 µs | 0.23 µs | 0.21 µs | 3,480 B |
| `Avalonia_HitTest_100` | 1,000 | 26.02 µs | 0.26 µs | 0.22 µs | 0 B |
| `HeadlessEdit_HitTest_100` | 10,000 | 107.00 µs | 0.30 µs | 0.28 µs | 0 B |
| `RichTextKit_HitTest_100` | 10,000 | 53.35 µs | 0.18 µs | 0.15 µs | 3,800 B |
| `Avalonia_HitTest_100` | 10,000 | 28.37 µs | 0.36 µs | 0.33 µs | 0 B |
| `HeadlessEdit_HitTest_100` | 50,000 | 106.32 µs | 0.16 µs | 0.13 µs | 0 B |
| `RichTextKit_HitTest_100` | 50,000 | 136.79 µs | 0.31 µs | 0.28 µs | 3,801 B |
| `Avalonia_HitTest_100` | 50,000 | 28.88 µs | 0.28 µs | 0.26 µs | 0 B |

### 3. `IncrementalEditingBenchmarks` (Multi-Paragraph Warm Operations)

| Method | ParagraphCount | Mean | Error | StdDev | Allocated |
| --- | ---: | ---: | ---: | ---: | ---: |
| `HeadlessEdit_IncrementalTypeAndBackspace` (2 edits + 2 viewport renders) | 20 | 89.77 µs | 0.29 µs | 0.27 µs | 35,744 B |
| `AvaloniaParagraphCache_IncrementalTypeAndBackspace` (2 edits + 2 renders) | 20 | 143.61 µs | 1.06 µs | 0.99 µs | 71,441 B |
| `HeadlessEdit_IncrementalTypeAndBackspace` (2 edits + 2 viewport renders) | 1,000 | 100.70 µs | 1.99 µs | 2.79 µs | 36,664 B |
| `AvaloniaParagraphCache_IncrementalTypeAndBackspace` (2 edits + 2 renders) | 1,000 | 160.28 µs | 3.08 µs | 3.30 µs | 71,713 B |
| `HeadlessEdit_SplitAndMergeParagraph` | 1,000 | 104.93 µs | 1.55 µs | 1.45 µs | 56,576 B |
| `HeadlessEdit_ToggleFormat_SingleParagraph` | 1,000 | 100.47 µs | 2.00 µs | 2.74 µs | 35,888 B |
| `HeadlessEdit_UndoRedo_10Edits` (burst only) | 1,000 | 26.97 µs | 0.54 µs | 0.53 µs | 3,544 B |
| `HeadlessEdit_UndoRedo_10Edits_AndEnumerateViewport` (burst + 1 render) | 1,000 | 74.76 µs | 1.44 µs | 1.34 µs | 21,064 B |
| `AvaloniaEdit_UndoRedo_10Edits` (storage only) | 1,000 | 43.63 µs | 0.73 µs | 0.68 µs | 34,296 B |
| `HeadlessEdit_ViewportEnumerateGlyphs` | 20 | 19.09 µs | 0.18 µs | 0.14 µs | 0 B |
| `AvaloniaParagraphCache_ViewportEnumerateGlyphs` | 20 | 3.36 µs | 0.05 µs | 0.04 µs | 0 B |
| `HeadlessEdit_ViewportEnumerateGlyphs` | 1,000 | 21.06 µs | 0.32 µs | 0.27 µs | 0 B |
| `AvaloniaParagraphCache_ViewportEnumerateGlyphs` | 1,000 | 10.06 µs | 0.04 µs | 0.03 µs | 0 B |
| `HeadlessEdit_ResizeWidth_AndEnumerateViewport` (2 resizes + 2 renders) | 1,000 | 217.75 µs | 4.30 µs | 8.59 µs | 188,089 B |
| `AvaloniaParagraphCache_ResizeWidth_AndEnumerateViewport` (2 resizes + 2 renders) | 1,000 | 539.90 µs | 10.73 µs | 13.96 µs | 263,843 B |

## Key Findings (Strengths & Tradeoffs)

- **Incremental editing & live resizing vs. a paragraph-cached baseline:** Typing + viewport rendering stays flat from 20 paragraphs (**89.8 µs / 35.7 KB**) to 1,000 paragraphs / ~430 KB (**100.7 µs / 36.7 KB**)—**1.59× faster** with **~2× fewer allocations** than a paragraph-cached Avalonia `TextLayout` baseline (**160.3 µs / 71.7 KB**). Two width resizes + lazy viewport renders run in **217.8 µs / 188 KB** vs. **539.9 µs / 264 KB** (**2.48× faster**, **29% less memory**).
- **Fast deferred undo/redo:** A 40-op undo/redo burst at 1,000 paragraphs takes **27.0 µs / 3.5 KB** (**1.62× faster** and **9.7× fewer allocations** than storage-only `AvaloniaEdit.TextDocument` at **43.6 µs / 34.3 KB**), or **74.8 µs / 21.1 KB** including a viewport render.
- **Piece-table buffer editing (with scope caveats):** Random insert/remove stays around **31.5–37.1 µs / 35.2 KB** from 10k to 1M chars (**8.5×–15.5× faster** than `AvaloniaEdit.TextDocument`, with **11.6×–15.8× fewer allocations**). Middle typing at 1M chars takes **15.8 µs / 552 B** (**20× faster** than `AvaloniaEdit` and **2.6× faster** than warmed `StringBuilder` chunks). Note that `TextStorage` starts from a single piece (making middle typing a best-case single-piece append) and does not maintain line tracking, anchors, or change events like `TextDocument`.
- **Cold layout speed, allocations, and feature scope:** At 50k chars (verified at 687 wrapped lines across all three engines), cold layout takes **2.94 ms / 3.10 MB**—**2.83× faster** and **21% less memory** than Avalonia `TextLayout` (**8.32 ms / 3.94 MB**), and **33.8× faster** than `RichTextKit` (**99.4 ms / 4.13 MB**). Cold layout still allocates ~3.1 MB, and both competitors also perform BiDi, script itemization, and font fallback.
- **Tradeoff — Pure cached glyph streaming:** `EnumerateInScope()` streams visible glyphs in **19–21 µs / 0 B** regardless of document size, but trails pre-cached `AvaloniaParagraphCache` glyph iteration (**3.4–10.1 µs / 0 B**) by **2.1×–5.7×**.
- **Tradeoff — Fragmented slice reads:** On an unfragmented 1-piece buffer, `CopyTo` takes **14.3 µs / 0 B** (6.3× faster than `AvaloniaEdit.GetText`, 2× slower than `StringBuilder`). Once heavily fragmented (500–4,000 uncompacted edits), `CopyTo` slows to **151 µs** at 1M chars and **441 µs** at 10k chars (where edits occur every ~20 chars), trailing both `AvaloniaEdit` (**69–95 µs**, though allocating 536 KB) and `StringBuilder` (**71–130 µs**, 0 B). Compacting the storage tree restores single-piece read speed.
- **Tradeoff — Viewport-scoped hit-testing:** In-viewport `GetIndexAt` stays flat at **~1.1 µs/click** for 10k–50k chars (**106–107 µs / 0 B** for 100 clicks). It trails Avalonia (`26.0–28.9 µs / 0 B`) at all sizes and trails `RichTextKit` at 1k–10k chars (`32.3–53.4 µs`), while beating `RichTextKit` at 50k chars (**106.3 µs** vs. **136.8 µs**). Because `GetIndexAt` walks from the viewport anchor without document-wide Y summaries, it targets visible-viewport pointer coordinates rather than arbitrary off-screen Y queries.
