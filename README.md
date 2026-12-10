# HeadlessEdit
A headless text box engine written in C#. It handles text storage, editing, positioning, rich text metadata, viewport geometry, and undo/redo history, but **not rendering**. It expects a custom renderer on top, and is intended for projects such as game UI, terminal-like interfaces, custom editors, or other non-standard UI systems.

> **Development stage:** In Development · **Alpha** · Beta · Stable

> **AI Involvement:** None · **Implementation** · Architecture · Vibe  
> *Core foundation, APIs, and abstractions authored manually; AI assisted later with debugging, tests, and performance tuning.*


## Features
- Text storage based on a **piece table** and **weighted AVL tree**, allowing $O(\log N)$ indexing and editing.
- **Lazy, viewport-anchored** paragraph layout with deferred edit invalidation.
- Bounded LRU paragraph cache.
- **Rich text styling** metadata with formatting-aware glyph positioning.
- **Word wrapping, line breaking, and grapheme-aware** editing based on system ICU.
- Glyph positioning with support for:
  - Common font types such as `.ttf` and `.otf`, using HarfBuzz.
  - **Non-standard font types** such as bitmap fonts, using manually provided metrics.
- Viewport-relative hit-testing, selection rectangle queries, and scrolling.
- **Undo and redo** support with edit coalescing.
- **Storage tree compaction** without destroying undo/redo history.
- **Serialization** for text and rich text formatting.
- **Low-allocation incremental & viewport paths**, including zero-allocation viewport glyph enumeration.


## Performance
Local full-precision BenchmarkDotNet runs (`DefaultJob`) show fast incremental editing and low-allocation viewport queries. See [src/Benchmarks/README.md](src/Benchmarks/README.md) for full tables with `Error`/`StdDev`, parity checks, and comparison caveats.

- **Large-buffer editing (1M chars):**
  - 200 random insert/remove ops: **~31.5 µs**.
  - 200 middle-document keystrokes: **~15.8 µs**.
- **Incremental editing & rendering (1,000 paragraphs, ~430 KB):** **~101 µs / 36.7 KB** (**1.59× faster** and **~2× fewer allocations** than a paragraph-cached Avalonia `TextLayout` baseline).
- **Live width resize (1,000 paragraphs):** **~218 µs / 188 KB** (**2.48× faster** than the paragraph-cached Avalonia baseline).
- **40-op undo/redo burst (1,000 paragraphs):** **~27 µs / 3.5 KB** (**~75 µs / 21 KB** including a viewport render).
- **Viewport queries:**
  - Stream visible glyphs: **~21 µs / 0 B**.
  - In-viewport hit-testing: **~1.1 µs / 0 B** per query.


## Quick Start
```csharp
using HeadlessEdit;

// Implement IFontFormat (HarfBuzz) or IMeasurableFormat (e.g., bitmap fonts)
var box = new TextBox(x: 0f, y: 0f, width: 600f, height: 400f);

box.Buffer.Paste("Hello, HeadlessEdit!", myFontFormat);
box.UpdateCaret(clickX, clickY); // viewport-relative hit-testing
box.Scroll(deltaY);

foreach (var glyph in box.EnumerateInScope())
{
    // Render glyph.Id at (glyph.X + glyph.XOffset, glyph.Y + glyph.YOffset)
}
```

### Trying It Locally
```bash
# Run the interactive Avalonia/Skia demo workbench
dotnet run --project src/Workbench

# Run the unit test suite
dotnet test
```


## Why?
This project started as an attempt to separate text storage and positioning from rendering, since many available solutions are coupled to rendering backends or UI frameworks, or only address one part of the problem.
HeadlessEdit is not intended to replace full text layout and rendering frameworks. It is meant to provide the editable text model underneath a custom renderer.


## Requirements
- C#
- .NET 6.0 or newer
- Native ICU 

> HeadlessEdit loads the built-in ICU on Windows 10 version 1903 or later, Windows 11, macOS, Linux, and Android 12 or later. 
> If your app ships bundled ICU, call `IcuLibrary.Configure(...)` first.


## Limitations
These features are not currently supported, and may or may not be implemented in the future:
- Font fallback
- Inline images or embedded objects
- Non-rectangular text boxes
- Right-to-left text
- Syntax highlighting
- Spell checking
- Accessibility integration


## Not Implemented
HeadlessEdit does not provide rendering or application-level UI behavior, including:
- Text rendering
- Caret rendering
- Selection rendering
- Scrollbar rendering
- Clipboard integration
- Keyboard/mouse input handling
