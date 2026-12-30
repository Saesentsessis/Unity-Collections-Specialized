# Stable handles for your own data

The [lists](StableIndexLists.md) are built on `UnsafeSlotAllocator` (and its safe wrapper `NativeSlotAllocator`),
which only does the handle bookkeeping. Use it directly when your data doesn't fit one list, for example several
parallel arrays (structure of arrays) that must share handles:

- `Allocate` returns a new ID and its version; the new element's dense index is the old `Length`, so append your data
  at the end.
- `Release` reports which dense index was freed and which one moved into it: do the same swap-back in every array (the
  two are equal when the last element was released).
- `IndicesPtr[id]` is an element's current dense index.

<!-- cs: types -->
```csharp
using System;
using Saesentsessis.Collections;
using Unity.Collections;
using Unity.Mathematics;

public unsafe struct Particles : IDisposable
{
    public UnsafeSlotAllocator Slots;
    public NativeList<float3> Positions; // dense, in the allocator's order
    public NativeList<float3> Velocities;

    public Particles(int capacity)
    {
        Slots = new UnsafeSlotAllocator(capacity, Allocator.Persistent);
        Positions = new NativeList<float3>(capacity, Allocator.Persistent);
        Velocities = new NativeList<float3>(capacity, Allocator.Persistent);
    }

    public StableIndexHandle Add(float3 position, float3 velocity)
    {
        var id = Slots.Allocate(out var version);
        Positions.Add(position);
        Velocities.Add(velocity);
        return new StableIndexHandle(id, version);
    }

    public float3 PositionOf(in StableIndexHandle handle) =>
        Positions[Slots.IndicesPtr[handle.Index]];

    public bool Remove(in StableIndexHandle handle)
    {
        if (Slots.Release(handle.Index, handle.Version, out var removed, out _) == false)
            return false;

        Positions.RemoveAtSwapBack(removed); // the same swap-back as the allocator's
        Velocities.RemoveAtSwapBack(removed);
        return true;
    }

    public void Dispose()
    {
        Slots.Dispose();
        Positions.Dispose();
        Velocities.Dispose();
    }
}
```

This example uses pointers, so its assembly needs **Allow 'unsafe' Code** enabled.

## Reference

| Member | Description |
|---|---|
| `Allocate(out version)` | A new ID and its version. Its dense index is the old `Length`. |
| `Release(id, version, out removed, out movedFrom)` | Frees an ID; the entry at dense index `movedFrom` moved to `removed`. Returns false for a stale or invalid ID. |
| `IsValid(id, version)` | Whether the ID is live with that version. |
| `IndicesPtr`, `MetaPtr` | Unsafe allocator: dense index per ID, and ID plus version per dense index. |
| `RemoveRange(handles)` | Unsafe allocator: releases many IDs (no move information). |
| `Length`, `Capacity`, `Clear()`, `Dispose()` | As in the lists. |
