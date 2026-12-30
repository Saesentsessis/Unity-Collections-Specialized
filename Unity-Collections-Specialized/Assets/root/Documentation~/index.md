# Collections Specialized

A plain array gives you fast, contiguous iteration, but removing from the middle either leaves holes or shifts
elements, and every index you stored elsewhere goes wrong. A hash map keeps keys stable, but its data is scattered and
iterating it is slow. The lists in this package give you both:

- **Stable handles.** `Add` returns a `StableIndexHandle`: a stable ID plus a version. The handle keeps pointing at
  its element however many other elements are added or removed.
- **Dense storage.** Removing an element moves the last element into its place (swap-back), so the data is always one
  contiguous array with no holes to skip.
- **Stale handles fail safely.** When an element is removed, its slot's version changes. A handle taken before the
  removal fails `IsValid`, even after the slot is reused for a new element.
- **O(1)** add, remove and lookup, with no hashing.

Typical uses: entities, projectiles, lights or any objects that come and go while other code holds references to them,
and data that Burst jobs iterate every frame.

Every type is in the `Saesentsessis.Collections` namespace and assembly.

<!-- web-only -->

## Pages

| Page | What it is for |
|---|---|
| [Stable-index lists](StableIndexLists.md) | `StableIndexList<T>`, `NativeStableIndexList<T>`, `UnsafeStableIndexList<T>` and their generational versions: a walkthrough, jobs, change detection, rules, reference |
| [Many small arrays in one buffer](SegmentAllocator.md) | `UnsafeSegmentAllocator<T>` and `Segment` |
| [Stable handles for your own data](SlotAllocator.md) | `UnsafeSlotAllocator` and `NativeSlotAllocator`: the bookkeeping of the lists, on its own |
| [Recording changes from any thread](RecordingChanges.md) | `CommandQueue<T>`, `CommandLanes<TLane>`, `ConcurrentHandleTable`, `IdCache`, `WriterGates` and `ChangeConflicts`: a complete example |
| [Benchmarks sample](Benchmarks.md) | Measuring the collections yourself |

`Documentation.pdf` in the package has the same pages for reading offline. How to install the package is in the
[README](https://github.com/Saesentsessis/Unity-Collections-Specialized#installation).

<!-- /web-only -->
