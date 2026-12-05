# HeadlessTextBox.Benchmarks

BenchmarkDotNet suite comparing `HeadlessTextBox` against established .NET text libraries across pure storage, cold layout, in-viewport hit-testing, and incremental editing workloads.

## Suites & Competitors

- **`StorageBenchmarks`** (pure text buffer, no layout): compares `HeadlessTextBox.Compositing.Storage.TextStorage` against `AvaloniaEdit.Document.TextDocument` (with `UndoStack.SizeLimit = 0`) and `System.Text.StringBuilder` across 200 random insert/remove pairs, 200 middle-document typing ops, and 500 256-char slice reads (`CopyTo` for `TextStorage`/`StringBuilder`, `GetText` for `TextDocument`).
- **`LayoutBenchmarks`** (cold full-document layout & in-viewport hit-testing): compares `HeadlessTextBox` (HarfBuzz `IFontFormat` and fixed-metric `IMeasurableFormat`) against `Topten.RichTextKit.TextBlock` and `Avalonia.Media.TextFormatting.TextLayout` using the same `LiberationSans-Regular.ttf` font at 16px across a 600px layout width, plus 100 coordinate hit-tests within a 400px viewport.
- **`IncrementalEditingBenchmarks`** (warm incremental editing & viewport ops): compares `HeadlessTextBox` incremental typing + viewport render, 10-edit undo/redo bursts (with and without viewport render), viewport glyph enumeration, and width resize + viewport render against full relayout in `RichTextKit` / `Avalonia` and storage-only undo/redo in `AvaloniaEdit.TextDocument`.

## Running Benchmarks

```bash
# Quick verification (dry run, no timing stats)
dotnet run -c Release --project HeadlessTextBox.Benchmarks -- --job dry --filter '*'

# Short baseline across all suites
dotnet run -c Release --project HeadlessTextBox.Benchmarks -- --job short --filter '*'

# Run a single suite with full BenchmarkDotNet precision
dotnet run -c Release --project HeadlessTextBox.Benchmarks -- --filter '*StorageBenchmarks*'
dotnet run -c Release --project HeadlessTextBox.Benchmarks -- --filter '*LayoutBenchmarks*'
dotnet run -c Release --project HeadlessTextBox.Benchmarks -- --filter '*IncrementalEditingBenchmarks*'
```

Results and reports are emitted to `BenchmarkDotNet.Artifacts/` (git-ignored).

## Local `--job short` Baseline (2026-12-05)

- **Environment:** Arch Linux, 12th Gen Intel Core i5-12500H (12 physical / 16 logical cores), .NET SDK 6.0.136 / .NET 6.0.36 X64 RyuJIT AVX2
- **Job:** `ShortRun` (`LaunchCount=1`, `WarmupCount=3`, `IterationCount=3`)
- **Note:** `SliceCopy`, `HitTest`, and all `HeadlessTextBox` / `AvaloniaEdit` rows in `IncrementalEditingBenchmarks` were re-measured on 2026-12-05 on the same machine; unchanged buffer-edit, cold-layout, and full-relayout competitor rows are from the 2026-12-02 baseline.

### 1. `StorageBenchmarks` (Pure Buffer)

| Method | DocumentChars | Mean | Allocated |
| --- | ---: | ---: | ---: |
| `HeadlessTextBox_RandomInsertRemove_200` | 10,000 | 32.30 µs | 35,201 B |
| `AvaloniaEdit_RandomInsertRemove_200` | 10,000 | 315.38 µs | 408,794 B |
| `StringBuilder_RandomInsertRemove_200` | 10,000 | 577.13 µs | 11,961 B |
| `HeadlessTextBox_RandomInsertRemove_200` | 1,000,000 | 31.98 µs | 35,201 B |
| `AvaloniaEdit_RandomInsertRemove_200` | 1,000,000 | 499.93 µs | 555,506 B |
| `StringBuilder_RandomInsertRemove_200` | 1,000,000 | 40,425.31 µs | 15,107 B |
| `HeadlessTextBox_MiddleTyping_200` | 1,000,000 | 15.90 µs | 552 B |
| `AvaloniaEdit_MiddleTyping_200` | 1,000,000 | 374.71 µs | 344,043 B |
| `StringBuilder_MiddleTyping_200` | 1,000,000 | 5,267.98 µs | 20,808 B |
| `HeadlessTextBox_SliceCopy_500` | 1,000,000 | 15.73 µs | 0 B |
| `AvaloniaEdit_SliceCopy_500` (`GetText`) | 1,000,000 | 106.97 µs | 536,000 B |
| `StringBuilder_SliceCopy_500` | 1,000,000 | 7.27 µs | 0 B |

### 2. `LayoutBenchmarks` (Cold Layout & In-Viewport Hit-Testing)

| Method | DocumentChars | Mean | Allocated |
| --- | ---: | ---: | ---: |
| `HeadlessTextBox_HarfBuzz_ColdLayout` | 1,000 | 57.28 µs | 81,112 B |
| `HeadlessTextBox_Measurable_ColdLayout` | 1,000 | 48.19 µs | 83,512 B |
| `Avalonia_ColdLayout` | 1,000 | 162.70 µs | 83,441 B |
| `RichTextKit_ColdLayout` | 1,000 | 996.80 µs | 84,439 B |
| `HeadlessTextBox_HarfBuzz_ColdLayout` | 50,000 | 2,963.43 µs | 3,986,317 B |
| `HeadlessTextBox_Measurable_ColdLayout` | 50,000 | 2,569.03 µs | 4,163,764 B |
| `Avalonia_ColdLayout` | 50,000 | 8,501.22 µs | 3,942,231 B |
| `RichTextKit_ColdLayout` | 50,000 | 104,667.83 µs | 4,129,239 B |
| `HeadlessTextBox_HitTest_100` | 1,000 | 72.80 µs | 0 B |
| `RichTextKit_HitTest_100` | 1,000 | 35.30 µs | 3,480 B |
| `Avalonia_HitTest_100` | 1,000 | 27.59 µs | 0 B |
| `HeadlessTextBox_HitTest_100` | 50,000 | 111.03 µs | 0 B |
| `RichTextKit_HitTest_100` | 50,000 | 145.96 µs | 3,801 B |
| `Avalonia_HitTest_100` | 50,000 | 29.40 µs | 0 B |

### 3. `IncrementalEditingBenchmarks` (Multi-Paragraph Warm Operations)

| Method | ParagraphCount | Mean | Allocated |
| --- | ---: | ---: | ---: |
| `HeadlessTextBox_IncrementalTypeAndBackspace` (2 edits + 2 viewport renders) | 20 | 95.84 µs | 35,745 B |
| `Avalonia_EditAndFullRelayout` | 20 | 1,422.06 µs | 705,909 B |
| `RichTextKit_EditAndFullRelayout` | 20 | 10,763.74 µs | 749,856 B |
| `HeadlessTextBox_IncrementalTypeAndBackspace` (2 edits + 2 viewport renders) | 1,000 | 100.56 µs | 36,649 B |
| `Avalonia_EditAndFullRelayout` | 1,000 | 83,918.88 µs | 35,288,480 B |
| `RichTextKit_EditAndFullRelayout` | 1,000 | 4,450,867.96 µs | 36,637,424 B |
| `HeadlessTextBox_UndoRedo_10Edits` (burst only) | 1,000 | 27.17 µs | 3,544 B |
| `HeadlessTextBox_UndoRedo_10Edits_AndEnumerateViewport` (burst + 1 render) | 1,000 | 77.27 µs | 21,065 B |
| `AvaloniaEdit_UndoRedo_10Edits` (storage only) | 1,000 | 38.21 µs | 34,297 B |
| `HeadlessTextBox_ViewportEnumerateGlyphs` | 1,000 | 20.23 µs | 0 B |
| `HeadlessTextBox_ResizeWidth_AndEnumerateViewport` (2 resizes + 2 renders) | 1,000 | 229.02 µs | 188,090 B |

## Key Findings (Strengths & Tradeoffs)

- **Flat $O(\log N)$ buffer editing & incremental layout:** Pure buffer edits stay ~32 µs (random) and ~16 µs (middle typing) from 10k to 1M characters—over 15× faster than `AvaloniaEdit.TextDocument` with ~16×–620× fewer allocations. Full-pipeline typing + viewport rendering in a 1,000-paragraph (~430 KB) document stays flat at **100.6 µs** and **36.6 KB**, compared to **83.9 ms / 35.3 MB** for Avalonia `TextLayout` and **4.45 s / 36.6 MB** for `RichTextKit`.
- **Fast deferred undo/redo & live width resizing:** A 40-op undo/redo burst at 1,000 paragraphs takes **27.2 µs / 3.5 KB** (faster than storage-only `AvaloniaEdit` at **38.2 µs / 34.3 KB**), or **77.3 µs / 21.1 KB** including a viewport render. Two width resizes + viewport renders stay flat at **229 µs / 188 KB** across 20 to 1,000 paragraphs.
- **Zero-allocation viewport streaming & competitive cold layout:** `EnumerateInScope()` streams visible glyphs in **20.2 µs** with **0 B** managed allocation regardless of document size. Cold full-document layout at 50k chars runs in **2.96 ms**, roughly **2.87× faster** than Avalonia `TextLayout` (8.50 ms) and **35× faster** than `RichTextKit` (104.7 ms).
- **Tradeoff — Viewport-scoped hit-testing:** In-viewport `GetIndexAt` stays flat at **~1.1 µs/click** (**111 µs** for 100 clicks at 50k chars, **0 B** allocated), beating `RichTextKit` (146 µs / 3.8 KB) while trailing Avalonia's flat-line lookup (29.4 µs). Because `GetIndexAt` walks from the viewport anchor without maintaining document-wide Y summaries, it is designed for visible-viewport pointer coordinates rather than arbitrary off-screen Y queries.
- **Tradeoff — Contiguous slice reads vs. flat arrays:** Piece-table `CopyTo` takes **15.7 µs** for 500×256-char reads (**0 B** allocated)—**6.8× faster** than `AvaloniaEdit` (107 µs / 536 KB), and ~2.2× behind `StringBuilder` (7.27 µs).
