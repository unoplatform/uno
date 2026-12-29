# WebAssembly Software Renderer: Showing a Frame After the Heap Grows

Status: **implemented**.
Issue: [uno#27698](https://github.com/unoplatform/uno/issues/27698).

## Overview

On WebAssembly the software renderer draws each frame into a pixel buffer that lives in the WebAssembly heap, then
copies it to the 2D canvas. The copy reads the buffer through a JavaScript typed-array view.

A WebAssembly heap that grows gets a new `ArrayBuffer`. Every view created over the previous one is detached and
reports zero elements. The renderer cached its view when it allocated the buffer, and only checked it when a frame
started. A heap growth while the frame was being drawn left a detached view for the copy, which failed with:

```text
fail: Uno.UI.Runtime.BrowserRenderer[0]
      Rendering a frame failed.
InvalidStateError: Failed to construct 'ImageData': The input data has zero elements.
```

The same error then surfaced as an uncaught page error, and the frame was not shown.

Drawing allocates: the interpreter compiles draw code the first time it runs, and the renderer allocates layers and
caches. So the failure showed up where content is drawn for the first time, such as the first frames of a page and the
opening of a dialog, and more often on large or high-density windows.

Both reports are the same window of time. Acquiring the frame's target always leaves a valid view, so a detached
view at the copy can only come from a growth between the two.

A guard for this symptom already existed: when a frame started with a detached view, the buffer was reallocated and
the whole frame repainted. It covered a growth between two frames, not one during a frame, and it threw away pixels
that were still valid.

## Requirements

### R1 — A frame is shown when the heap grows while it is drawn

```gherkin
Scenario: The heap grows while a frame is drawn
  Given a WebAssembly app that uses the software renderer
  When the WebAssembly heap grows after a frame starts and before it is copied to the canvas
  Then the frame is shown on the canvas
  And no "Rendering a frame failed" error is logged
  And no uncaught page error is raised
```

### R2 — The previous frame is kept when the heap grows between frames

```gherkin
Scenario: The heap grows between two frames
  Given a WebAssembly app that uses the software renderer
  And a frame was shown
  When the WebAssembly heap grows before the next frame starts
  Then the next frame is shown correctly
  And the window is not redrawn as a whole because of the growth
```

## Implementation

### The pixel buffer and its view

- **Owns:** the buffer the software renderer draws into, and how JavaScript reads it.
  `src/Uno.UI.Runtime.WebAssembly.Browser/ts/Runtime/SoftwareBrowserRenderer.ts`,
  `Rendering/SoftwareBrowserRenderer.cs` and `WasmSoftwareGraphicsContext` in `Rendering/WasmGraphicsContext.cs`.
- **How it works:**
  - `resizePixelBuffer` allocates the buffer with `Module._malloc` and keeps only its address. It runs when the
    target is first acquired and when its size changes. It throws when the allocation fails, so a frame is never
    drawn into address 0.
  - `blitSoftware` creates the `Uint8ClampedArray` view over `Module.HEAPU8.buffer` at that address, each frame, and
    hands it to `putImageData`. Creating a view copies nothing.
  - `WasmSoftwareGraphicsContext.PreservesContents` is false only on the frame that allocated the buffer.
- **Invariants:**
  - No view over the WebAssembly heap is kept across a call that can allocate. Any allocation can grow the heap, and
    growing it detaches every existing view.
  - A heap growth does not move or clear the buffer: `memory.grow` keeps the content and `malloc` blocks keep their
    address. The buffer is therefore not reallocated after a growth, and the previous frame's pixels stay valid.
  - `Module.HEAPU8` is the current heap. The runtime replaces it on every growth, and the WebGL interop in
    `WasmGLFunctions.ts` relies on the same thing by reading it again in every call.
  - The script ships inside the assembly that calls it, so the two always change together.
- **Unchanged, out of scope:** a copy that fails for any other reason is still logged once by
  `BrowserRenderer.RenderFrame` and rethrown. The frame is dropped, not retried, and the next invalidation renders
  normally. The software renderer is not used when WebAssembly threading is on.
- **Rejected:**
  - *Skipping the copy when the view is detached.* The error goes away but the frame is still dropped, and the next
    frame still reallocates the buffer and repaints everything.
  - *Checking the view again before the copy and recreating it there, while keeping the cache.* It works, but leaves
    two places that must agree on when the view is valid. That is the arrangement that failed.
  - *Passing the buffer address from C# on every copy.* The script still needs the address to free the buffer, so
    nothing is removed.
  - *Catching the error in `BrowserRenderer.RenderFrame` without rethrowing.* It hides every other rendering failure
    too.

## Test plan

- R1: runtime test `Given_SoftwareBrowserRenderer.When_Heap_Grows_Before_Blit` (WebAssembly): allocates a buffer
  through `resizePixelBuffer`, writes pixels, grows the heap, calls `blitSoftware`, and reads a pixel back from the
  canvas. It also proves the pixels written before the growth are the ones shown after it.
- R2: manual. No test reaches `WasmSoftwareGraphicsContext` from the runtime-test project. In the app below, count
  the calls to `resizePixelBuffer`: after the first frame there must be none while the window size stays the same,
  whatever the heap does, and the content must stay correct.
- Manual: a blank app with `ForceSoftwareRendering()`, opened in a 1920x1080 window with a device pixel ratio of 2.
  Before the fix the error is logged on the first frames, every time.
