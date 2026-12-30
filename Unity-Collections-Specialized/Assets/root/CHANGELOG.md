# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.5.0] - Unreleased

### Added

- Building blocks for recording changes from any thread and applying them later, at one point (see "Recording changes from any thread" in the readme):
  - `CommandQueue<T>`: a growing queue between one writing and one reading thread, without locks. Items never move. `Write`, or `BeginWrite` / `EndWrite` for many at once; `Snapshot`, `TryRead` (also at most n items) and `Recycle` on the reading side. Memory is used again, and freed after 600 idle `Recycle` calls. No allocation before the first item.
  - `CommandLanes<TLane>` and `CommandLaneIndex`: a set of queues per thread, made when the thread first uses it.
  - `ConcurrentHandleTable`: issues `StableIndexHandle`s and answers whether they are alive, from any thread, without locks. IDs are given back separately, once nothing uses their place any more. 256 bytes, and 8 per ID.
  - `IdCache`: 32 IDs that a thread takes from the table at once, so that threads don't get in each other's way.
  - `WriterGates`: lets writers on other threads record safely while the owner may free its memory; also hands out lanes for single writers.
  - `ChangeConflicts`: counts changes of one item by two threads, in the Editor and development builds.
- A manual in `Documentation~`: a page each on the stable-index lists, `UnsafeSegmentAllocator<T>`, the slot allocators,
  recording changes from any thread, and the Benchmarks sample. `Documentation.pdf` has the same pages for reading offline.
  The README is now a short introduction that links to them.

### Fixed

- The `.unitypackage` installer adds the OpenUPM registry, as the readme says. Until now it only added the dependency, which Unity couldn't find in a project without that registry. A project that lists OpenUPM under another name keeps its entry.
- The installer no longer contains its own tests. They don't compile without the Unity Test Framework, and then the installer didn't run.

## [0.4.1] - 2026-12-16

### Added

- `RemoveRange` on every stable-index list and on `UnsafeSlotAllocator`: removes a batch of handles in one call, with the same result as calling `Remove` for each handle in order, and returns how many elements it removed. The batch keeps the list's bookkeeping in registers and writes the length back once, so it beats a loop of `Remove` (measured on an i5-11400F: up to about 20% in Burst while the list fits the CPU caches; 1.3 to 1.7 times for `StableIndexList<T>` in an IL2CPP player).
  - `UnsafeStableIndexList<T>`, `UnsafeGenerationalStableIndexList<T>` and `UnsafeSlotAllocator`: `RemoveRange(StableIndexHandle* handles, int count)` and `RemoveRange(ReadOnlySpan<StableIndexHandle>)`. Invalid, stale and repeated handles are skipped.
  - `NativeStableIndexList<T>` and `NativeGenerationalStableIndexList<T>`: `RemoveRange(NativeArray<StableIndexHandle>)` and `RemoveRange(ReadOnlySpan<StableIndexHandle>)`.
  - `StableIndexList<T>` and `GenerationalStableIndexList<T>`: `RemoveRange(ReadOnlySpan<StableIndexHandle>)`.
  - Native and managed `RemoveRange` throw before removing anything when a handle is invalid, stale or repeated and `ENABLE_UNITY_COLLECTIONS_CHECKS` is defined, like `Remove`; without checks such handles are skipped.
  - Generational lists bump `Generation` once per batch that removed anything.
- **Benchmarks** sample (Package Manager > Unity Collections Specialized > Samples). It measures the stable-index lists against `NativeHashMap` / `UnsafeHashMap` / `Dictionary`, a list with a free list and generations, and a swap-back list without stable handles, and `UnsafeSegmentAllocator<T>` against one `UnsafeList` per list, `NativeParallelMultiHashMap` and a flat array; 1,000 to 1,000,000 elements of 4 and 64 bytes, in Burst jobs and in plain C#: add, remove, `RemoveRange`, lookup, `IsValid` on a mix of live and stale handles, iteration, a churn workload, and memory per element with the number of allocations. It runs in the Editor (Burst safety checks on or off) from **Tools > Saesentsessis > Collections Benchmarks**, or builds a release IL2CPP player (C++ Master, faster-runtime code generation by default), and writes a CSV report.

### Changed

- `IsValid` on every stable-index list and slot allocator no longer branches on whether a handle is stale, so checks over handles that mix live and stale ones in no particular order no longer mispredict: about 4 times faster in Burst (4.1 to 0.9 ns per check at 1,000 elements) and 2.4 times in plain C#.
- Faster `Add` and `Remove` in Burst-compiled code: the unsafe lists, the slot allocator and the segment allocator are marked `[NoAlias]`, `Add` writes through the dense index the slot allocator returns, and `Release` no longer stores a value it then overwrites.
- `UnsafeSegmentAllocator<T>` finds a free block with one bit scan over a mask of non-empty free lists instead of checking the free lists order by order.

## [0.4.0] - 2026-12-08

### Changed

- **Breaking:** the namespace `Unity.Collections.Specialized` is now `Saesentsessis.Collections`, and the assembly
  `Unity.Collections.Specialized` is now `Saesentsessis.Collections` (tests: `Saesentsessis.Collections.Tests`). Code may
  no longer sit in namespaces that include Unity's trademark (Asset Store submission guideline 2.5.a). The assembly
  definition keeps its GUID, so references by GUID still resolve.
  - **Migration:** replace `using Unity.Collections.Specialized;` with `using Saesentsessis.Collections;`, and in
    assembly definitions that reference the package by name, `Unity.Collections.Specialized` with
    `Saesentsessis.Collections`.
- The installer's namespace and assemblies follow: `Saesentsessis.Collections.Installer`.
- `package.json` declares `unityRelease` `20f1` (minimum Unity 2022.3.20f1).

## [0.3.1] - 2026-12-02

### Added

- `UnsafeSegmentAllocator<T>` — one native buffer that rents power-of-two blocks (`Segment`s) to many small, growing arrays, so they share one allocation instead of one each. A buddy allocator: `Rent(length)`, `Return(segment)`, `Resize(ref segment, length)` (in place when the upper buddy is free, else moved with its content), `ElementAt` / `GetUnsafePtr` / `AsSpan` by segment, `Clear`, `Dispose` / `Dispose(JobHandle)`. Returned blocks merge with their free buddies; the buffer doubles when no free block is large enough, and segments (offsets) survive it. Bookkeeping: one byte per smallest block, free lists threaded through the free blocks.
- `Segment` — a rented block: `Offset`, `Order`, `Length` (2^`Order`); `default` is `Segment.Null`.

### Changed

- `UnsafeSlotAllocator.MetaPtr`, `IndicesPtr` and `IsValid` are now `readonly` members, so calls through an `in` parameter make no defensive copy.

## [0.3.0] - 2026-11-16

### Added

- `GenerationalStableIndexList<T>`, `UnsafeGenerationalStableIndexList<T>` and `NativeGenerationalStableIndexList<T>` — stable-index lists with a `uint Generation` counter (unchecked wrap).
  - Implemented as thin wrappers over the plain lists of the same tier, so all storage / handle logic is shared.
  - Generation bumps on `Add`, a successful `Remove` / `TryRemove`, `Clear` (bumps instead of resetting), `Resize` / `Length` set, and on value writes (`Set`, `SetAt`, setters) only when the value changes. Growth, `SetCapacity` and `TrimExcess` never bump.
  - `UnsafeGenerationalStableIndexList<T>` keeps untracked `ref` accessors plus `BumpGeneration()`; `NativeGenerationalStableIndexList<T>` is read-only (by-value indexers, `AsReadOnly()`, `AsReadOnlySpan()`), with writes through `Set` / `SetAt`.
- `NativeSlotAllocator` and `UnsafeSlotAllocator` - a standalone stable index slot allocator. `NativeSlotAllocator` exposes `IsValid` and `IsEmpty`.
- `TryRemove` on `UnsafeStableIndexList<T>` and `StableIndexList<T>` — removes by handle and returns whether anything was removed.
- `NativeStableIndexList<T>.IsEmpty`; the dense indexer now range-checks under `ENABLE_UNITY_COLLECTIONS_CHECKS`.

### Changed

- **Breaking:** minimum supported Unity version raised from 2021.3 to **2022.3** (the lowest version the package is tested on, with `com.unity.collections` 2.1.4).
- **Breaking:** `UnsafeStableIndexList<T>` and `StableIndexList<T>` now delegate handle / ID bookkeeping to `UnsafeSlotAllocator`.
  - `Clear()` keeps slot versions, so handles taken before `Clear` can no longer become valid again.
  - `SetCapacity` is grow-only; `TrimExcess` shrinks to the smallest ID space that still covers every live ID.
  - Unsafe `Remove` now validates the handle and ignores invalid or stale handles (Native / managed `Remove` still throw under `ENABLE_UNITY_COLLECTIONS_CHECKS`).
  - IDs handed out by `Length` / `Resize` growth are re-used pre-minted IDs and are no longer equal to dense indices.
  - `UnsafeStableIndexList<T>` public fields `m_length`, `m_capacity`, `m_idCapacity` and `Allocator` are replaced by the `Length`, `Capacity` and `Allocator` properties.
  - **Migration:** read `Length` / `Capacity` instead of `m_length` / `m_capacity`; don't rely on handle versions restarting at 1 after `Clear`.

### Fixed

- `UnsafeStableIndexList<T>`, `NativeStableIndexList<T>` and `StableIndexList<T>` now clears it's internal variables on deferred `Destroy(JobHandle)` call.
- `NativeStableIndexList<T>` now inherits from `INativeDisposable` instead of `IDisposable`.
- `StableIndexList<T>.TrimExcess` / `SetCapacity` no longer overflow the metadata buffers when more IDs exist than the new capacity.
- `UnsafeStableIndexList<T>.TrimExcess` / `SetCapacity` no longer lose live elements whose ID is at or above the new capacity.
- `NativeStableIndexList<T>` and `NativeSlotAllocator` can now be used in jobs: the list pointer is marked `[NativeDisableUnsafePtrRestriction]` and the `DisposeSentinel` `[NativeSetClassTypeToNullOnSchedule]` (scheduling previously threw).
- `NativeSlotAllocator.GetHashCode` no longer dereferences the allocator header.

## [0.2.0] - 2026-07-15

### Added

- `StableIndexList<T>.Clear()` — resets length and ID pool; clears managed `T[]` for GC without zeroing unmanaged buffers.
- Managed API parity: `IsCreated`, `IsEmpty`, dense `this[int]`, `SetCapacity`, `TrimExcess`.
- `CollectionUtils.CheckHandleValid` — debug-only handle validation under `ENABLE_UNITY_COLLECTIONS_CHECKS`.
- Growing `UnsafeStableIndexList` via `Length` / `Resize` now mints stable IDs and metadata for each new dense slot (same recycle/mint rules as `Add`).

### Changed

- **Breaking:** `StableIndexList<T>.Count` renamed to `Length` to match Native/Unsafe and `INativeList<T>`.
  - **Migration:** replace `list.Count` with `list.Length`.
- `Clear()` on Unsafe/Native resets both `m_length` and `m_idCapacity` (invalidates all prior handles) without MemClear.
- Native handle indexer uses `CheckWriteAndThrow` without bumping the secondary safety version (keeps `AsArray()` secondary views valid across handle `ref` access).
- Native/managed `Remove` validates handles in development builds (`ENABLE_UNITY_COLLECTIONS_CHECKS`); Unsafe `Remove` stays unchecked (zero-overhead).
- `NativeStableIndexList` now creates a `DisposeSentinel` and aligns `UntypedNativeStableList` layout with `UnsafeStableIndexList`.
- Dispose job helpers renamed to `NativeStableIndexListDispose` / `NativeStableIndexListDisposeJob` and `UnsafeStableIndexListDisposeJob`.

### Fixed

- SoA grow path in `UnsafeStableIndexList.ResizeExact` — meta and indices regions are copied separately (capacity-dependent indices offset).
- Managed `StableIndexList.Reallocate` now allocates/frees with the instance `_allocator` (no longer hardcodes `Allocator.Persistent`).
- `Resize(..., ClearMemory)` grows correctly; clears newly added `DataPtr` only (does not wipe recycled metadata).

### Removed

- ASCII provenance banners from Runtime sources (covered by LICENSE / README).

## [0.1.1] - 2026-07-02

### Added

- `CollectionUtils.AssumePositive(long)` overload — tells Burst that a `long` value is always non-negative (`[AssumeRange(0L, long.MaxValue)]`), matching the existing `int` overload.

### Changed

- **Installer:** replaced `Application.isBatchMode` auto-run guard with `IVAN_MURZAK_INSTALLER_PROJECT` preprocessor directive, so the installer now runs correctly in CI batch mode while still being suppressed when building the Installer project itself.
- **Installer:** flattened `SimpleJSON` into the parent `Unity.Collections.Specialized.Installer` namespace, removing unused `using` directives (`System.Linq`, `SimpleJSON` namespace).
- **Installer:** fixed test file paths in `ManifestInstallerTests` (was pointing at `Unity SoA Generator Installer`, now correctly references `Unity Collections Specialized Installer`).
- **Installer:** removed redundant test fixture JSON files and simplified `correct_manifest.json` to only validate dependency injection (scoped registries section removed from fixtures).
- **Installer:** removed unused `com.unity.multiplayer.center` dependency from the Installer project manifest.
- **Installer:** bumped installer version constant from `0.1.0` to `0.1.1`.

## [0.1.0] - 2026-07-01

### Added

- Initial preview release of Unity Collections Specialized.
- `StableIndexList<T>` managed collection with stable index handles and swap-back removal.
- `NativeStableIndexList<T>` and `UnsafeStableIndexList<T>` native/Burst-compatible variants.
- `StableIndexHandle` for generation-safe references into collections.
- Dependencies on `com.unity.collections` 2.0.0 and `com.unity.burst` 1.8.0.

[0.5.0]: https://github.com/Saesentsessis/Unity-Collections-Specialized/compare/0.4.1...0.5.0
[0.4.1]: https://github.com/Saesentsessis/Unity-Collections-Specialized/compare/0.4.0...0.4.1
[0.4.0]: https://github.com/Saesentsessis/Unity-Collections-Specialized/compare/0.3.1...0.4.0
[0.3.1]: https://github.com/Saesentsessis/Unity-Collections-Specialized/compare/0.3.0...0.3.1
[0.3.0]: https://github.com/Saesentsessis/Unity-Collections-Specialized/compare/0.2.0...0.3.0
[0.2.0]: https://github.com/Saesentsessis/Unity-Collections-Specialized/compare/0.1.1...0.2.0
[0.1.1]: https://github.com/Saesentsessis/Unity-Collections-Specialized/compare/0.1.0...0.1.1
[0.1.0]: https://github.com/Saesentsessis/Unity-Collections-Specialized/releases/tag/0.1.0
