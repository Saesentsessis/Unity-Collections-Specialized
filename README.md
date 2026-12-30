<div align="center">
    <h1>Unity Collections Specialized</h1>

[![OpenUPM](https://img.shields.io/npm/v/com.saesentsessis.unity-collections-specialized?label=OpenUPM&registry_uri=https://package.openupm.com&labelColor=333A41 'OpenUPM package')](https://openupm.com/packages/com.saesentsessis.unity-collections-specialized/)
[![Unity Editor](https://img.shields.io/badge/Editor-X?style=flat&logo=unity&labelColor=333A41&color=2A2A2A 'Unity Editor supported')](https://unity.com/releases/editor/archive)
[![Unity Runtime](https://img.shields.io/badge/Runtime-X?style=flat&logo=unity&labelColor=333A41&color=2A2A2A 'Unity Runtime supported')](https://unity.com/releases/editor/archive)
[![Tests Passed](https://github.com/Saesentsessis/Unity-Collections-Specialized/actions/workflows/release.yml/badge.svg 'Tests Passed')](https://github.com/Saesentsessis/Unity-Collections-Specialized/actions/workflows/release.yml)<br/>
[![Releases](https://img.shields.io/github/release/Saesentsessis/Unity-Collections-Specialized.svg)](https://github.com/Saesentsessis/Unity-Collections-Specialized/releases)
[![Stars](https://img.shields.io/github/stars/Saesentsessis/Unity-Collections-Specialized 'Stars')](https://github.com/Saesentsessis/Unity-Collections-Specialized/stargazers)
[![License](https://img.shields.io/github/license/Saesentsessis/Unity-Collections-Specialized?label=License&labelColor=333A41)](https://github.com/Saesentsessis/Unity-Collections-Specialized/blob/main/LICENSE)

</div>

_A custom-made, third-party package for High-Performance C# (HPC#). Not affiliated with or endorsed by Unity Technologies._

**Unity Collections Specialized** extends the standard `Unity.Collections` library
with high-performance data structures featuring **stable index handles**. It allows
you to add and remove elements from dense native arrays without invalidating unrelated
handles, preventing memory fragmentation while maintaining contiguous memory for fast
iteration.

Every type lives in the `Saesentsessis.Collections` namespace and assembly (`Unity.Collections.Specialized`
before 0.4.0: see [Migrating from 0.3.x](#migrating-from-03x)).

## Core Design & Architecture

### Generation-Safe Stable Handles

Instead of standard integer indices, `Add` operations return a `StableIndexHandle`
consisting of a stable ID and a generation version. When an element is removed and its
slot is later reused, the version increments. This guarantees that old, stale handles
cannot accidentally alias newly inserted data.

### Swap-Back Compaction

To maintain contiguous memory for cache-friendly linear iteration, removals utilize
swap-back compaction. When an element is removed, the last element in the collection
is moved into the vacated slot. While the internal dense index order changes, your
external `StableIndexHandle` references remain perfectly intact and accurate.

## Zero-Overhead Access Philosophy

**Architectural Note:** callers are strictly responsible for validating handles prior
to data access using `IsValid(handle)` method.

By deliberately omitting mandatory bounds and version-checking during the actual
`list[handle]` retrieval, the API guarantees **zero-overhead access** in performance
critical sections, where the caller can already guarantee the handle validity.

Native and managed `Remove` throw on invalid handles when
`ENABLE_UNITY_COLLECTIONS_CHECKS` is enabled. Unsafe `Remove` validates through the
slot allocator and ignores invalid or stale handles; `TryRemove` reports whether an
element was removed.

### Length and Resize growth

On `UnsafeStableIndexList<T>`, growing via `Length` or `Resize` hands out slots from
the internal `UnsafeSlotAllocator` (same rules as `Add`; IDs need not equal dense indices). Shrinking
truncates the dense length; handles into truncated slots fail `IsValid` via bounds.
Prefer `Add` / `Remove` for normal handle-oriented lifecycle; use `Length` /
`Resize` when you need bulk dense sizing with handle-consistent slots.

`SetCapacity` only grows. `TrimExcess` shrinks to the smallest ID space that still
covers every live handle, so trimming never invalidates live handles.

### Batch removal

`RemoveRange` removes many handles in one call, with the same result as calling `Remove`
for each handle in order. It keeps the list's bookkeeping in registers for the whole
batch and writes the length back once, so it beats a loop of `Remove`. It returns how
many elements it removed.

```csharp
// NativeArray<StableIndexHandle> or ReadOnlySpan<StableIndexHandle>; unsafe lists also take a pointer and a count.
var removed = list.RemoveRange(handlesToRemove);
```

Unsafe `RemoveRange` skips invalid, stale and repeated handles. Native and managed
`RemoveRange` throw before removing anything when a handle is invalid, stale or repeated
and `ENABLE_UNITY_COLLECTIONS_CHECKS` is enabled, like `Remove`. The generational lists
bump their generation once per batch.

## Key types

| Type                                   | Description                                                                          |
|----------------------------------------|--------------------------------------------------------------------------------------|
| `StableIndexList<T>`                   | Managed list (any `T`) with stable handles and swap-back removal                     |
| `GenerationalStableIndexList<T>`       | `StableIndexList<T>` plus a `Generation` counter that changes on every content change |
| `NativeStableIndexList<T>`             | Native container with safety handles and job-safe disposal                           |
| `NativeGenerationalStableIndexList<T>` | `NativeStableIndexList<T>` plus a `Generation` counter; read-only element access      |
| `UnsafeStableIndexList<T>`             | Unmanaged pointer-based list for Burst and low-level code                            |
| `UnsafeGenerationalStableIndexList<T>` | `UnsafeStableIndexList<T>` plus a `Generation` counter; keeps untracked `ref` access  |
| `UnsafeSegmentAllocator<T>`            | One buffer renting power-of-two blocks (`Segment`) to many small growing arrays (buddy allocator) |
| `UnsafeSlotAllocator` / `NativeSlotAllocator` | The handle / ID bookkeeping every list is built on, usable on its own         |
| `StableIndexHandle`                    | Generation-safe handle; stale after the referenced element is removed                |
| `CommandQueue<T>`, `CommandLanes<TLane>`, `ConcurrentHandleTable`, `IdCache`, `WriterGates`, `ChangeConflicts` | Building blocks for recording changes from any thread and applying them at one point |

Managed and native/unsafe variants expose `Length` (element count) and `Capacity`
(allocated slots). Prefer `Length` for sizing checks.

### Generations

The generational lists expose `uint Generation` (unchecked wrap) so observers can cheaply detect
changes. It bumps on `Add`, a successful `Remove` / `TryRemove`, `Clear` (bumps instead of resetting,
so a cached value never matches again by accident), `Resize` / `Length` set, and on value writes
(`Set`, `SetAt`, setters) only when the new value differs. Growth, `SetCapacity` and `TrimExcess`
never bump.

`UnsafeGenerationalStableIndexList<T>` keeps `ref` accessors for zero-overhead writes; those writes
are not tracked, so call `BumpGeneration()` after them if observers must notice. The Native variant
only offers read-only access and writes through `Set` / `SetAt`, so its generation sees every change.

### Many small arrays in one buffer

`UnsafeSegmentAllocator<T>` rents power-of-two blocks of one native buffer, so many short lists that grow
and shrink (an object's users, adjacency lists) cost no allocation each. It is a buddy allocator: a
returned block merges with its free buddy, so freed space coalesces back into large blocks, and the
buffer doubles when no free block is large enough. A `Segment` is an offset and an order, so it stays
valid when the buffer moves; pointers and spans from `GetUnsafePtr` / `AsSpan` last until the next
`Rent` or `Resize`.

```csharp
var segments = new UnsafeSegmentAllocator<int>(64, Allocator.Persistent);

var users = Segment.Null;
var count = 0;

// Add: grow when full (in place when the block's upper buddy is free).
if (count == users.Length)
    segments.Resize(ref users, count + 1);
segments.ElementAt(users, count++) = userId;

// Remove at index: swap back; return the block with the last element.
segments.ElementAt(users, index) = segments.ElementAt(users, --count);
if (count == 0)
{
    segments.Return(users);
    users = Segment.Null;
}

segments.Dispose();
```

Blocks hold at least 8 bytes (their free-list links), so `MinOrder` is 1 for 4-byte elements: the
smallest segment of `int` holds 2.

### Recording changes from any thread

Jobs and threads often want to add, change and remove elements while something else reads them. These types let
every thread record its changes without waiting, and one thread apply all of them later, at one point:

| Type | Job |
|------|-----|
| `CommandQueue<T>` | Growing queue between one writing and one reading thread, without locks |
| `CommandLanes<TLane>`, `CommandLaneIndex` | A set of queues per thread, made on first use |
| `ConcurrentHandleTable` | Issues and checks handles from any thread, before the element exists |
| `IdCache` | 32 IDs a thread takes at once |
| `WriterGates` | Keeps writers out once the owner has freed its memory |
| `ChangeConflicts` | Counts changes of one element by two threads (Editor and development builds) |

They are pointers and atomics without safety handles: keep each one in a place that doesn't move, and pass it by
`ref` or pointer. What threads share lies in cache lines of its own.

```csharp
struct AddCommand // not a tuple: Burst 2.0 (Unity 6000.7) doesn't compile queues of those
{
    public StableIndexHandle Handle;
    public float Value;
}

struct Lane : IDisposable
{
    public CommandQueue<AddCommand> Adds;
    public CommandQueue<StableIndexHandle> Removes;
    public IdCache Ids;

    public void Dispose()
    {
        Adds.Dispose();
        Removes.Dispose();
    }
}

struct Recorder // allocated once, with 64-byte alignment
{
    public ConcurrentHandleTable Handles; // new ConcurrentHandleTable(0, int.MaxValue)
    public CommandLanes<Lane> Lanes;      // CommandLanes<Lane>.Create()

    // Exactly one thread uses a lane at a time: CommandLaneIndex.Main is for the main thread, the others go through WriterGates (below).
    public StableIndexHandle Add(int lane, float value)
    {
        ref var queues = ref Lanes[lane];
        var handle = queues.Ids.Next(ref Handles);
        queues.Adds.Write(new AddCommand { Handle = handle, Value = value });
        return handle;
    }

    public bool Remove(int lane, in StableIndexHandle handle)
    {
        if (Handles.TryRemove(handle) == false)
            return false;

        Lanes[lane].Removes.Write(handle);
        return true;
    }
}
```

The thread that applies the changes goes through the lanes up to `Lanes.End`:

1. `Snapshot` every queue in one pass per kind, removals first and adds last. The add of everything a command names is
   then always part of the same round. Read `Lanes.End` again for each pass: a thread may just have made its lane.
2. Read the queues with `TryRead` until it returns false: adds, then changes, then removals. Skip an add whose handle
   is dead already, and remember each element's handle version: a change is only for the element with the same version.
   One that was recorded while another thread removed the element can arrive after its ID was issued again.
3. Give the IDs of what was removed back with `Link` and one `Free`. They aren't issued again before that.
4. `Recycle` every queue, also when there was nothing to read.

If commands have data of any length (the points of a path, say), put it into a queue of its own: write it before the
command, `Snapshot` it after the commands' queue, and read it with `TryRead(count, ...)`.

Every writer but the main thread goes through `WriterGates`. It keeps two threads out of one lane, and writers away
from memory that is gone:

```csharp
// Main thread. The epoch is another number for every recorder, never 0.
var gates = WriterGates.Open(epoch);

// In a job: the lane of its thread, with a [NativeSetThreadIndex] field. Threads that aren't job threads share index 0.
var lane = CommandLaneIndex.FirstShared + threadIndex;
if (WriterGates.TryEnter(gates, epoch, lane, 0))
{
    recorder->Add(lane, value);
    WriterGates.Leave(gates, lane);
}

// A C# thread that records much gets a lane of its own, and gives it back with Disown.
WriterGates.TryOwn(gates, epoch, out var ownLane, out var owner); // then TryEnter(gates, epoch, ownLane, owner)

// Main thread, before the recorder's memory is freed: returns once no writer is inside. Later calls do nothing.
WriterGates.Close(gates, epoch);
```

## Migrating from 0.3.x

| Change | Action |
|--------|--------|
| Namespace `Unity.Collections.Specialized` is now `Saesentsessis.Collections` | Replace `using Unity.Collections.Specialized;` with `using Saesentsessis.Collections;` |
| Assembly `Unity.Collections.Specialized` is now `Saesentsessis.Collections` | Update assembly definitions that reference it by name; references by GUID keep working |

## Migrating from 0.1.x

| Change | Action |
|--------|--------|
| `StableIndexList<T>.Count` | Rename usages to `.Length` |
| Optional managed parity | `IsCreated`, `IsEmpty`, dense `this[int]`, `Clear()`, `SetCapacity`, `TrimExcess` are available |

## Usage Examples

### Safe Native Usage

Ideal for integration into the Unity Job System with standard safety checks.

```csharp
using UnityEngine;
using Unity.Collections;
using Saesentsessis.Collections;

// Allocate the safe native container.
var list = new NativeStableIndexList<int>(Allocator.Temp);

// Add an element and store its stable handle.
var handle = list.Add(42);

// Validate and access.
if (list.IsValid(handle))
    Debug.Log(list[handle]); // 42

Debug.Log(list.Length); // 1

// Don't forget to release unmanaged memory.
list.Dispose();
```

### Managed Usage

If you need the stable-index paradigm outside of native memory applications.

```csharp
using Unity.Collections;
using Saesentsessis.Collections;

var list = new StableIndexList<string>(Allocator.Temp);
var handle = list.Add("42");

list.Remove(handle);

// Will safely evaluate to false because the handle is now stale
if (list.IsValid(handle))
{
    // ...
}

list.Clear(); // resets Length; handles taken before Clear stay invalid
Debug.Log(list.Length); // 0

// Don't forget to release unmanaged memory.
list.Dispose();
```

## Benchmarks

The package's **Benchmarks** sample (Package Manager > Unity Collections Specialized >
Samples) measures these collections against the usual alternatives: `NativeHashMap` /
`UnsafeHashMap` / `Dictionary` with increasing keys, a list with a free list and
generations, and a swap-back list without stable handles; `UnsafeSegmentAllocator<T>`
against one `UnsafeList` per list, `NativeParallelMultiHashMap` and a flat array. Sizes run
from 1,000 to 1,000,000 elements of 4 and 64 bytes, in Burst jobs and in plain C#. Besides
timings, it reports memory per element and the number of allocations each container holds.

After importing it, run it from **Tools > Saesentsessis > Collections Benchmarks**: in the
Editor with Burst safety checks on or off, or as a release IL2CPP player built from the same
menu (C++ Master, faster-runtime code generation). The Editor writes its CSV report to
`Logs/CollectionsBenchmarks/`; the player writes to its persistent data path, or to the
path given by `-benchmarkOutput`. Prefer the player's numbers: in the Editor, plain C#
runs on Mono and always with collection checks, whatever the Burst safety setting.

## Requirements

- Unity **2022.3.20f1** or newer
- [`com.unity.collections`](https://docs.unity3d.com/Packages/com.unity.collections@latest) **2.1.4** or newer
- [`com.unity.burst`](https://docs.unity3d.com/Packages/com.unity.burst@latest) **1.8.0** or newer

## Installation

### Method 1: OpenUPM (Recommended)

You can install this package via the [OpenUPM](https://openupm.com/) CLI:

```bash
openupm add com.saesentsessis.unity-collections-specialized
```

Or manually add the scoped registry to your `Packages/manifest.json`:

```json
{
  "dependencies": {
    "com.saesentsessis.unity-collections-specialized": "0.5.0"
  },
  "scopedRegistries": [
    {
      "name": "OpenUPM",
      "url": "https://package.openupm.com",
      "scopes": [
        "com.saesentsessis"
      ]
    }
  ]
}
```

### Method 2: Unity package installer

1. Download the latest `.unitypackage` from [GitHub Releases page](https://github.com/Saesentsessis/Unity-Collections-Specialized/releases).
   - _Direct Link:_ [Unity-Collections-Specialized-Installer.unitypackage](https://github.com/Saesentsessis/Unity-Collections-Specialized/releases/download/0.5.0/Unity-Collections-Specialized-Installer.unitypackage)
2. Import the downloaded package into your Unity project.
3. The installer will automatically configure OpenUPM in your `manifest.json` file and install the package dependencies.

### Method 3: Manual installation

1. Open Unity and navigate to `Window` -> `Package Manager`.
2. Click on the `+` icon in the top left corner and select `Add package from git URL...`.
3. Enter the following URL:
```txt
https://github.com/Saesentsessis/Unity-Collections-Specialized.git?path=Unity-Collections-Specialized/Assets/root
```
4. Click Add.

You can specify exact release version of this package like this:

```txt
https://github.com/Saesentsessis/Unity-Collections-Specialized.git?path=Unity-Collections-Specialized/Assets/root#0.5.0
```

## License

Licensed under [MIT License](./LICENSE).
