# 062 — Hot reload warms the app's load context before applying a delta

Issue: #27699

## Problem

An app running in a custom `AssemblyLoadContext` (a host that previews apps in
collectible contexts, see spec 000) intermittently gets a `MethodAccessException`
after a hot reload that adds a nested type:

```text
Method `__MainPage_<hash>#5+…_Click_Handler.Invoke(object,RoutedEventArgs)'
is inaccessible from method `….MainPage.ApplyTo_…'
```

The new XAML root class `__MainPage_<hash>#5` was created with no enclosing type,
so `MainPage` can no longer reach its nested-private Click handler. It shows in the
hot-reload log, where the updated type is listed as `__MainPage_<hash>#5` instead of
`….MainPage+__MainPage_<hash>#5`.

It was seen on WebAssembly (Mono interpreter). It needs the delta to arrive right
after an update whose visual-tree refresh was deferred, for example by a Hot Design
property edit (`HotReloadUIPauseHandle`).

## Root cause (Mono runtime)

While applying generation N, Mono shows the applying thread generation N. Creating a
class added by the delta resolves its parent type first, then its enclosing type
(`mono_class_create_from_typedef`). Each delta brings new AssemblyRef rows, so the parent
lookup loads an assembly reference. In a non-default load context, that runs the
context's managed `Load` override.

Every published update discards the interpreter's compiled code. If `Load` has not run
since generation N-1 was published, the interpreter compiles it again. Compiling a method
calls `mono_metadata_update_thread_expose_published`, which moves the applying thread
back to generation N-1. The enclosing-type lookup then reads generation N-1's NestedClass
table, misses the new row, and the class is created without its enclosing type.

The correct fix belongs in the runtime: `expose_published` must not lower the
generation of a thread that is applying an update.

## Fix (defensive hardening)

`HotReloadAgent` resolves one assembly reference through the target assembly's load
context immediately before each `MetadataUpdater.ApplyUpdate`. That runs the managed
resolution path (the runtime's resolve entry point and the context's `Load` override)
after the previous update was published. When the apply then resolves references, that
code is already compiled, so no compilation happens mid-apply and the thread's
generation stays where Mono set it.

- **Which context:** the context that owns the assembly being updated. The default
  context is skipped: it resolves already-loaded assemblies natively.
- **Which reference:** the updated assembly's first referenced assembly. For a compiled
  app this is a reference the app already loaded, so nothing new is loaded.
- **Failure:** a warm-up failure is logged and never blocks the update.
- **Cost:** one resolution per applied delta, in a hosted context only.

### Limits

- This keeps the resolution path compiled. Managed code reached by other branches of a
  host's `Load` (a reference that has never been loaded before) can still be compiled
  mid-apply.
- It does not cover managed code a host runs from other runtime callbacks during an apply.

## Requirements

```gherkin
Scenario: Delta applied to an assembly in a custom load context
  Given an assembly loaded in a non-default AssemblyLoadContext
  When the hot-reload agent applies a delta to it
  Then the context resolves one of the assembly's references before the delta is applied

Scenario: Delta applied to an assembly in the default load context
  Given an assembly loaded in the default AssemblyLoadContext
  When the hot-reload agent applies a delta to it
  Then no warm-up resolution is made

Scenario: Warm-up fails
  Given the load context throws while resolving the reference
  When the hot-reload agent applies a delta
  Then the failure is logged
  And the delta is still applied
```

## Validation

- Unit tests: `HotReloadAgentApplyWarmupTests` in `Uno.UI.RemoteControl.DevServer.Tests`.
- Runtime: the Studio Live repro from the issue (Hot Design property edit followed by an
  edit that wraps the button) applies without the `MethodAccessException`.
