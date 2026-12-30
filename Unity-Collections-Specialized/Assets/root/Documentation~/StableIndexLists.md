# Stable-index lists

Dense lists whose elements you reach through handles that stay correct while other elements come and go. This page
starts with a walkthrough, then covers the variants, jobs, change detection and the rules.

## Getting started

This walkthrough keeps a list of enemies in native memory, holds on to two of them through handles, and removes one.
Each step's code follows the previous one.

### Reference the assembly

Every type lives in the `Saesentsessis.Collections` namespace and assembly.

1. If your scripts are in an assembly definition (`.asmdef`), add **Saesentsessis.Collections** to its **Assembly
   Definition References** (and **Unity.Collections**, which you need for `Allocator`). Scripts without an assembly
   definition see it automatically.
2. Add the using directives to your script:

<!-- cs: usings -->
```csharp
using Saesentsessis.Collections;
using Unity.Collections;
```

### Create a list

The element type of a native list must be unmanaged (no class references):

<!-- cs: types -->
```csharp
public struct Enemy
{
    public float Health;
}
```

<!-- cs: body group=tutorial -->
```csharp
var enemies = new NativeStableIndexList<Enemy>(Allocator.Persistent);
```

### Add elements and keep their handles

`Add` returns the element's handle. Store it wherever you would store a reference: in a component, in another struct,
in another list.

<!-- cs: body group=tutorial -->
```csharp
StableIndexHandle boss = enemies.Add(new Enemy { Health = 500f });
StableIndexHandle minion = enemies.Add(new Enemy { Health = 20f });
```

### Read and write through a handle

The handle indexer returns a reference, so you can change the element in place. It does **no** checks, which keeps it
as fast as an array access: call `IsValid` first wherever the handle might be stale.

<!-- cs: body group=tutorial -->
```csharp
if (enemies.IsValid(boss))
    enemies[boss].Health -= 100f; // 400
```

### Iterate the dense data

The elements are one contiguous array, `Length` long. Iterate it as a span (or a `NativeArray` through `AsArray()`).
Its order is not the order you added the elements in: removals move elements.

<!-- cs: body group=tutorial -->
```csharp
foreach (ref var enemy in enemies.AsSpan())
    enemy.Health += 1f;
```

### Remove elements

`Remove` takes O(1): the last element moves into the freed place, and every other handle still points at its own
element. The removed handle becomes stale and stays stale, even when its slot is reused.

<!-- cs: body group=tutorial -->
```csharp
enemies.Remove(minion);

enemies.Add(new Enemy { Health = 30f }); // may reuse the minion's slot
bool alive = enemies.IsValid(minion);    // false: the version changed
```

When you already collect handles in a `NativeArray`, `NativeList` or span (the enemies defeated this frame, say), pass
them all to `RemoveRange`. It gives the same result as calling `Remove` for each handle in order, but runs faster,
because it keeps the list's bookkeeping in registers for the whole batch, and returns how many elements it removed.

<!-- cs: body group=tutorial -->
```csharp
// Filled during the frame, wherever an enemy is defeated.
var defeated = new NativeList<StableIndexHandle>(Allocator.Temp);
defeated.Add(boss);

int removed = enemies.RemoveRange(defeated.AsArray());
defeated.Dispose();
```

> [!NOTE]
> **A few handles:** don't create a container just to call `RemoveRange`. For a handful of handles (as a rule of
> thumb, fewer than about 16), allocating and filling a `NativeArray` costs more than the batch saves: call `Remove`
> for each instead.

### Dispose

Native memory isn't garbage collected. Dispose the list when you no longer need it, for example in `OnDestroy`. While
a job still uses it, pass the job's handle instead: `enemies.Dispose(jobHandle)`.

<!-- cs: body group=tutorial -->
```csharp
enemies.Dispose();
```

## Choosing a variant

Each list comes in three variants that share the same design and API, plus a generational version of each
([below](#detecting-changes-with-generations)):

| Type | Element type | Use it for |
|---|---|---|
| `StableIndexList<T>` | any type | Managed code and class references (strings, objects). Not usable in Burst. |
| `NativeStableIndexList<T>` | unmanaged | The default for native data: jobs and Burst, with Unity's safety checks (use after dispose, read/write conflicts between jobs) and job-safe disposal. |
| `UnsafeStableIndexList<T>` | unmanaged | Low-level code and nesting inside other native containers: no safety handle, pointer access (`DataPtr`), `Resize` and `TrimExcess`. |

The managed list works like the native one:

<!-- cs: body group=managed -->
```csharp
var names = new StableIndexList<string>(Allocator.Persistent);
var handle = names.Add("Boss");

if (names.IsValid(handle))
    UnityEngine.Debug.Log(names[handle]); // Boss

names.Remove(handle);
names.Dispose(); // its bookkeeping lives in native memory
```

## Using the lists in Burst jobs

`NativeStableIndexList<T>` is a native container, and Burst compiles every operation on it. Because the elements are
dense, a job that updates every element doesn't need the list at all: pass `AsArray()`, a `NativeArray` view of the
elements, to an `IJobFor` and spread it over all worker threads with `ScheduleParallel`.

<!-- cs: types -->
```csharp
using Unity.Burst;
using Unity.Jobs;

[BurstCompile]
public struct RegenerateHealthJob : IJobFor
{
    public NativeArray<Enemy> Enemies;
    public float Amount;

    public void Execute(int index)
    {
        var enemy = Enemies[index];
        enemy.Health += Amount;
        Enemies[index] = enemy;
    }
}
```

<!-- cs: body group=jobs -->
```csharp
var enemies = new NativeStableIndexList<Enemy>(Allocator.Persistent);
enemies.Add(new Enemy { Health = 100f });

var job = new RegenerateHealthJob { Enemies = enemies.AsArray(), Amount = 5f }
    .ScheduleParallel(enemies.Length, 64, default);
enemies.Dispose(job); // frees the list once the job has finished
```

The view stays valid until the list's next `Add`, `Remove` or `Clear`; take a new one after those. A job that adds,
removes or looks elements up through handles takes the list itself as a field, like a `NativeArray`, and runs as an
`IJob`. With collection checks on (the Editor default), Unity reports a job that writes to a list while another job or
the main thread uses it.

> [!NOTE]
> **Parallel jobs:** the lists support one writer at a time. Several jobs may read a list at once (mark the field
> `[ReadOnly]`), and parallel workers may write elements through the `AsArray()` view, each to its own index, but
> adding or removing from parallel workers is not supported. To do that, record the changes and apply them later:
> [Recording changes from any thread](RecordingChanges.md).

## Detecting changes with generations

The generational lists (`GenerationalStableIndexList<T>`, `NativeGenerationalStableIndexList<T>`,
`UnsafeGenerationalStableIndexList<T>`) add a `uint Generation` counter that changes on every change of content. Code
that caches something built from the list (a GPU buffer, a sorted copy) compares the counter instead of the data.

- It changes on `Add`, a successful `Remove` / `TryRemove`, once per `RemoveRange`, on `Clear`, `Resize` and setting
  `Length`. `Clear` raises it instead of resetting it, so a remembered value never matches again by accident.
- Writes through `Set` / `SetAt` change it only when the new value differs.
- Growth, `SetCapacity` and `TrimExcess` never change it.
- The native variant gives read-only access and writes through `Set`, so it sees every change. The unsafe variant
  keeps `ref` access for speed; call `BumpGeneration()` after writing through it.

<!-- cs: body group=generations -->
```csharp
var items = new NativeGenerationalStableIndexList<int>(Allocator.Persistent);
uint seen = items.Generation;

var handle = items.Add(1);
items.Set(handle, 1); // same value: no change

if (items.Generation != seen)
{
    // Rebuild whatever depends on the list, then remember the generation.
    seen = items.Generation;
}

items.Dispose();
```

## Capacity and length

- `Length` is the number of elements, `Capacity` the number of allocated slots. The lists grow by doubling.
- `SetCapacity` only grows. `TrimExcess` shrinks to the smallest range of IDs that still covers every live handle, so
  trimming never invalidates one. The managed and the unsafe lists have both.
- On the unsafe lists, setting `Length` or calling `Resize` changes the number of elements in one step. Growing gives
  the new elements handles by the same rules as `Add`, so their IDs need not equal their dense indices. Shrinking cuts
  off the end of the dense data; handles of those elements fail `IsValid`. Use it for filling a list in bulk, and
  `Add` and `Remove` for everything else.

## Rules and safety checks

- **Validate, then access.** `list[handle]` and `ElementAt(handle)` skip all checks for speed. Call `IsValid(handle)`
  wherever a handle may be stale or come from another list. Reading through a stale handle returns another element's
  data or unused memory.
- **Removing an invalid handle.** Native and managed `Remove` and `RemoveRange` throw on an invalid, stale or repeated
  handle while `ENABLE_UNITY_COLLECTIONS_CHECKS` is on (the Editor default); a batch throws before removing anything.
  Unsafe `Remove` and `RemoveRange` skip such handles. `TryRemove` reports whether an element was removed.
- **Dense order changes.** Removal moves the last element; never store dense indices across removals. Store handles.
- **Clear** empties the list; handles taken before it stay invalid.
- **Unsafe types** (`UnsafeStableIndexList`, `UnsafeSlotAllocator`, `UnsafeSegmentAllocator`) have no safety handle:
  keep one instance and pass it by `ref`, and dispose it yourself exactly once.
- **Threads.** One writer at a time; reads from several jobs at once are fine. The types of
  [Recording changes from any thread](RecordingChanges.md) have rules of their own.
- **Dispose** every list, including the managed `StableIndexList<T>`: its bookkeeping lives in native memory.

## Reference

The full API documentation is in the XML comments, which your IDE shows.

### StableIndexHandle

| Member | Description |
|---|---|
| `Index`, `Version` | The stable ID and the slot version the handle was issued for. |
| `Null` | A handle that never points at anything. |
| `IsValid` (property) | Whether the handle is not `Null`. It doesn't check a list: use the list's `IsValid(handle)`. |
| `==`, `Equals`, `GetHashCode` | Handles compare by ID and version, so they work as dictionary keys. |

### Lists: StableIndexList, NativeStableIndexList, UnsafeStableIndexList

| Member | Description |
|---|---|
| `new …(capacity, allocator)` | Creates an empty list. The capacity rounds up to a power of two. |
| `Add(value)` | Appends an element and returns its handle. O(1), amortised. |
| `IsValid(handle)` | Whether the handle points at a live element of this list. |
| `this[handle]` | The element of a valid handle; by reference in the native and unsafe lists. No checks. |
| `this[int]` | The element at a dense index, `0` to `Length - 1`. |
| `Remove(handle)` | Removes the element; the last element moves into its place. O(1). |
| `TryRemove(handle)` | Like `Remove`; returns whether an element was removed (managed and unsafe lists). |
| `RemoveRange(handles)` | Removes many elements in one call; returns the number removed. Takes a `NativeArray`, a `ReadOnlySpan` or, in the unsafe list, a pointer and a count. |
| `Length`, `Capacity`, `IsEmpty` | Element count, allocated slots, and whether the list is empty. |
| `AsSpan()`, `AsReadOnlySpan()`, `AsArray()` | The dense elements (native list; the managed list has `Data`, the unsafe list `DataPtr`). |
| `Clear()` | Removes every element; all handles become invalid. |
| `SetCapacity(n)`, `TrimExcess()` | Grow the storage ahead of time, or give unused memory back (managed and unsafe lists). |
| `Resize(n)`, `Length` setter | Unsafe list only: set the element count in one step; new elements get fresh handles. |
| `IsCreated`, `Dispose()`, `Dispose(JobHandle)` | Whether the list is allocated; free it now or after a job. |

### Generational lists

`GenerationalStableIndexList<T>`, `NativeGenerationalStableIndexList<T>` and `UnsafeGenerationalStableIndexList<T>`
have the members of their list, plus:

| Member | Description |
|---|---|
| `Generation` | A counter that changes on every change of content ([above](#detecting-changes-with-generations)). |
| `Set(handle, value)`, `SetAt(index, value)` | Write an element; the generation changes only if the value differs. |
| `BumpGeneration()` | Unsafe variant: mark a change made through `ref` access. |
