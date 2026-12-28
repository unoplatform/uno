# 062 — Hot reload warms the app's load context before applying a delta

Issue: #27699

## Problem

Apps that run in a custom `AssemblyLoadContext` can intermittently get a
`MethodAccessException` after a hot reload that adds a nested type. Hosts that preview
apps in collectible contexts are affected; see `specs/000-alc-secondary-app-support.md`.

```text
Method `__MainPage_<hash>#5+…_Click_Handler.Invoke(object,RoutedEventArgs)'
is inaccessible from method `….MainPage.ApplyTo_…'
```

The new XAML root class `__MainPage_<hash>#5` was created with no enclosing type, so
`MainPage` can no longer reach its nested-private Click handler. The hot-reload log shows
it: the updated type is listed as `__MainPage_<hash>#5` instead of
`….MainPage+__MainPage_<hash>#5`.

It was seen on WebAssembly, where Mono runs the app through its interpreter. It needs the
delta to arrive right after an update whose visual-tree refresh was deferred, for example
by a Hot Design property edit (`HotReloadUIPauseHandle`).

## Root cause (Mono runtime)

While applying generation N, Mono shows the applying thread generation N.

Creating a class added by the delta resolves the class's parent type first, then its
enclosing type (`mono_class_create_from_typedef`). Each delta brings new AssemblyRef rows,
so the parent lookup loads an assembly reference. In a non-default load context, that
runs the context's managed `Load` override.

Every published update discards the interpreter's compiled code. If `Load` has not run
since generation N-1 was published, the interpreter compiles it again. Compiling a method
calls `mono_metadata_update_thread_expose_published`, which moves the applying thread back
to generation N-1. The enclosing-type lookup then reads generation N-1's NestedClass
table, misses the new row, and creates the class without its enclosing type.

The correct fix belongs in the runtime: `expose_published` must not lower the generation
of a thread that is applying an update. Upstream issue:
[dotnet/runtime#139953](https://github.com/dotnet/runtime/issues/139953), with a minimal
repro. Remove the warm-up once a runtime with that fix is the minimum supported.

## Fix (defensive hardening)

`HotReloadAgent` resolves one assembly reference through the target assembly's load
context immediately before each `MetadataUpdater.ApplyUpdate`. That runs the managed
resolution path after the previous update was published: the runtime's resolve entry
point and the context's `Load` override. When the apply then resolves references, that
code is already compiled. Nothing compiles mid-apply, and the thread's generation stays
where Mono set it.

- **Which context:** the context that owns the assembly being updated. The default
  context is skipped: it resolves already-loaded assemblies natively.
- **Which reference:** the first reference of the updated assembly that is loaded in the
  default context but not in the assembly's own context (in practice `System.Runtime`).
  - The context never caches such a reference, so resolving it always reaches the managed
    `Load`.
  - It is already loaded, so usually nothing new is loaded. A host that keeps its own
    copy of a shared name may load that copy here, before the apply rather than during it.
  - An arbitrary reference could be a cache hit inside the context, which compiles nothing.
- **Logging:** one line per delta in the agent log: the reference resolved, the reason
  for skipping, or the failure with its exception type.
- **Failure:** a warm-up failure is logged and never blocks the update.
- **Cost:** one resolution through the host's `Load` per applied delta, in a hosted
  context only.
- **Not gated to Mono:** the warm-up also runs on CoreCLR hosts that use a custom
  context, where it is harmless. Running it on every runtime lets the agent-level tests
  exercise it, and removing it later means deleting one call.

### Limits

This keeps the shared-reference resolution path compiled. It does not cover managed code
that only runs when the apply itself loads a **new** assembly:

- a branch of the host's `Load` that probes for and loads a never-loaded reference, for
  example the first use of a control from a library the app has not loaded yet;
- `AppDomain.AssemblyLoad` subscribers, including this agent's own `OnAssemblyLoad`;
- other runtime callbacks a host handles during an apply.

Deltas applied by an attached debugger bypass the agent, so they are not covered either.
Only the runtime fix closes these cases.

## Requirements

```gherkin
Scenario: Delta applied to an assembly in a custom load context
  Given an assembly loaded in a non-default AssemblyLoadContext
  When the hot-reload agent applies a delta to it
  Then the context resolves a reference shared from the default context before the delta is applied

Scenario: Two deltas applied in a row
  Given an assembly loaded in a non-default AssemblyLoadContext
  When the hot-reload agent applies two deltas to it
  Then the context resolves a reference before each of them

Scenario: Delta applied to an assembly in the default load context
  Given an assembly loaded in the default AssemblyLoadContext
  When the hot-reload agent applies a delta to it
  Then no warm-up resolution is made

Scenario: Warm-up fails
  Given the load context throws while resolving the reference
  When the hot-reload agent applies a delta
  Then the failure is logged with its exception type
  And the delta is still applied
```

## Validation

- **Unit tests (CoreCLR):** `HotReloadAgentApplyWarmupTests` in
  `Uno.UI.RemoteControl.DevServer.Tests`. They cover ordering, reference selection and
  failure handling, not the Mono behaviour.
- **Runtime (Mono, WebAssembly):** the Studio Live repro from the issue, a Hot Design
  property edit followed by an edit that wraps the button. It is the only check of the
  Mono behaviour.
