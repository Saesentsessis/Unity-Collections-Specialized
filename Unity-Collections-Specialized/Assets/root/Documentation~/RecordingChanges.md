# Recording changes from any thread

The lists take one writer at a time. When parallel jobs or your own threads add, change and remove elements, let each
of them **record** its changes, and **apply** all of them later on one thread, at a moment you choose. Job threads,
and threads with a lane of their own, don't wait for each other while they record. A new element's handle is known at
once, before the element exists.

| Type | What it does |
|---|---|
| `CommandQueue<T>` | A growing queue between one writing and one reading thread, without locks. |
| `CommandLanes<TLane>` | One lane, a struct of queues, per thread; made when the thread first uses it. |
| `CommandLaneIndex` | Which lane belongs to whom. |
| `ConcurrentHandleTable` | Issues handles and knows which are alive, from any thread. |
| `IdCache` | Takes 32 IDs at once for a thread, so threads don't compete for each one. |
| `WriterGates` | Keeps two threads out of one lane, and late threads away from freed memory. |
| `ChangeConflicts` | Counts changes of one element from two lanes, to warn about them (Editor and development builds). |

These are low-level building blocks: pointers and atomics, without safety handles. What several threads share lies in
cache lines of its own, so they don't slow each other down. This page builds a small store of
enemies from them. Its code needs **Allow 'unsafe' Code** and these usings:

<!-- cs: usings -->
```csharp
using System;
using Saesentsessis.Collections;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
```

## Decide what a thread records

Give every kind of change a queue. Together with an `IdCache` they make up a lane:

<!-- cs: types -->
```csharp
public struct Enemy
{
    public float Health;
}

public struct EnemyAdd
{
    public StableIndexHandle Handle;
    public Enemy Value;
}

public struct EnemyHealth
{
    public StableIndexHandle Handle;
    public float Health;
}

public struct EnemyLane : IDisposable
{
    public CommandQueue<EnemyAdd> Adds;
    public CommandQueue<EnemyHealth> Healths;
    public CommandQueue<StableIndexHandle> Removes;
    public IdCache Ids;

    public void Dispose()
    {
        Adds.Dispose();
        Healths.Dispose();
        Removes.Dispose();
    }
}
```

> [!NOTE]
> Use structs of your own as items, not tuples: Burst 2.0 (Unity 6000.7) doesn't compile queues of those.

The recorder holds the lanes and the handles. Its methods run on any thread, each with its own lane. The handle table
answers at once, so of several threads that remove the same enemy, only one gets `true`:

<!-- cs: types -->
```csharp
public struct EnemyRecorder
{
    public ConcurrentHandleTable Handles;
    public CommandLanes<EnemyLane> Lanes;

    public StableIndexHandle Add(int lane, in Enemy enemy)
    {
        ref var queues = ref Lanes[lane];
        var handle = queues.Ids.Next(ref Handles);
        queues.Adds.Write(new EnemyAdd { Handle = handle, Value = enemy });
        return handle;
    }

    public bool SetHealth(int lane, in StableIndexHandle handle, float health)
    {
        if (Handles.IsAlive(handle) == false)
            return false;

        Lanes[lane].Healths.Write(new EnemyHealth { Handle = handle, Health = health });
        return true;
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

## Create and dispose the store

Threads use the recorder through a pointer, so allocate it once, aligned to 64 bytes. The **epoch** tells the gates
one store from the next: use another number each time, never 0. This store keeps an enemy at the index of its ID, and
the version it is alive with, 0 for none:

<!-- cs: types -->
```csharp
public unsafe partial struct EnemyStore : IDisposable
{
    public EnemyRecorder* Recorder;
    public WriterGates* Gates;
    public uint Epoch;

    public NativeList<Enemy> Enemies;
    public NativeList<int> Versions;

    public EnemyStore(uint epoch)
    {
        var size = sizeof(EnemyRecorder);
        Recorder = (EnemyRecorder*)UnsafeUtility.Malloc(size, 64, Allocator.Persistent);
        *Recorder = new EnemyRecorder
        {
            Handles = new ConcurrentHandleTable(0, int.MaxValue),
            Lanes = CommandLanes<EnemyLane>.Create()
        };
        Gates = WriterGates.Open(epoch);
        Epoch = epoch;
        Enemies = new NativeList<Enemy>(Allocator.Persistent);
        Versions = new NativeList<int>(Allocator.Persistent);
    }

    public void Dispose()
    {
        // Waits for writers inside a call. Those that come later aren't let in.
        WriterGates.Close(Gates, Epoch);

        Recorder->Lanes.Dispose();
        Recorder->Handles.Dispose();
        UnsafeUtility.Free(Recorder, Allocator.Persistent);
        Enemies.Dispose();
        Versions.Dispose();
    }
}
```

## Record from jobs and threads

Exactly one thread may use a lane at a time:

| Who | Lane | Gate |
|---|---|---|
| The main thread | `CommandLaneIndex.Main` | not needed |
| A job | `CommandLaneIndex.FirstShared` + its thread index | `TryEnter` with owner 0, then `Leave` |
| Your own thread | the one `TryOwn` gives it, up to 32 at once | `TryEnter` with its owner, then `Leave` |

A job gets its thread index from a field with `[NativeSetThreadIndex]`:

<!-- cs: types -->
```csharp
[BurstCompile]
public unsafe struct SpawnJob : IJobParallelFor
{
    [NativeDisableUnsafePtrRestriction] public EnemyRecorder* Recorder;
    [NativeDisableUnsafePtrRestriction] public WriterGates* Gates;
    public uint Epoch;

    [NativeSetThreadIndex] private int _threadIndex;

    public void Execute(int index)
    {
        var lane = CommandLaneIndex.FirstShared + _threadIndex;
        if (WriterGates.TryEnter(Gates, Epoch, lane, 0) == false)
            return; // the store is gone

        Recorder->Add(lane, new Enemy { Health = 10f + index });
        WriterGates.Leave(Gates, lane);
    }
}
```

<!-- cs: body group=recording -->
```csharp
var store = new EnemyStore(1);

// The main thread records without a gate. The handle works at once.
var boss = store.Recorder->Add(CommandLaneIndex.Main, new Enemy { Health = 500f });
store.Recorder->SetHealth(CommandLaneIndex.Main, boss, 400f);

var spawning = new SpawnJob
{
    Recorder = store.Recorder,
    Gates = store.Gates,
    Epoch = store.Epoch
}.Schedule(1000, 64);
```

A thread of your own takes a lane when it starts and gives it back with `Disown` when it is done:

<!-- cs: body group=recording -->
```csharp
var thread = new System.Threading.Thread(() =>
{
    if (WriterGates.TryOwn(store.Gates, store.Epoch, out var lane, out var owner) == false)
        return; // all 32 are taken, or the store is gone

    if (WriterGates.TryEnter(store.Gates, store.Epoch, lane, owner))
    {
        store.Recorder->Remove(lane, boss);
        WriterGates.Leave(store.Gates, lane);
    }

    WriterGates.Disown(store.Gates, store.Epoch, lane, owner);
});
thread.Start();
```

## Apply the changes

One thread applies everything that was recorded so far, for example once per frame. Others may go on recording
meanwhile; what they add after the snapshot waits for the next time.

1. **Snapshot** every queue, one kind after the other: removals first, adds last. The add of every enemy that a change
   or a removal names is then part of the same round.
2. **Read** the queues with `TryRead` until it returns false: adds, then changes, then removals.
3. **Free** the IDs of removed enemies: `Link` each one, then call `Free` once. They aren't issued again before that.
4. **Recycle** every queue, also when there was nothing to read: it keeps the memory for the next frames and frees it
   after 600 idle ones.

<!-- cs: types -->
```csharp
public unsafe partial struct EnemyStore
{
    public void Apply()
    {
        ref var handles = ref Recorder->Handles;
        ref var lanes = ref Recorder->Lanes;

        // Lanes.End is read again in every loop: a thread may just have made its lane.
        for (var i = 0; i < lanes.End; i++)
            if (lanes.TryGet(i, out var lane))
                lane->Removes.Snapshot();

        for (var i = 0; i < lanes.End; i++)
            if (lanes.TryGet(i, out var lane))
                lane->Healths.Snapshot();

        for (var i = 0; i < lanes.End; i++)
            if (lanes.TryGet(i, out var lane))
                lane->Adds.Snapshot();

        Enemies.Resize(handles.IssuedEnd, NativeArrayOptions.ClearMemory);
        Versions.Resize(handles.IssuedEnd, NativeArrayOptions.ClearMemory);

        for (var i = 0; i < lanes.End; i++)
            if (lanes.TryGet(i, out var lane))
                ApplyAdds(ref lane->Adds, ref handles);

        for (var i = 0; i < lanes.End; i++)
            if (lanes.TryGet(i, out var lane))
                ApplyHealths(ref lane->Healths);

        int first = 0, last = 0;
        for (var i = 0; i < lanes.End; i++)
            if (lanes.TryGet(i, out var lane))
                ApplyRemoves(ref lane->Removes, ref handles, ref first, ref last);

        if (first != 0)
            handles.Free(first, last);

        for (var i = 0; i < lanes.End; i++)
            if (lanes.TryGet(i, out var lane))
            {
                lane->Adds.Recycle();
                lane->Healths.Recycle();
                lane->Removes.Recycle();
            }
    }
}
```

`TryRead` gives the items in blocks. Compare versions before you touch an enemy: a change that was recorded while
another thread removed its enemy can arrive after the ID was issued again, and must not reach the new one.

<!-- cs: types -->
```csharp
public unsafe partial struct EnemyStore
{
    private void ApplyAdds(ref CommandQueue<EnemyAdd> queue, ref ConcurrentHandleTable handles)
    {
        while (queue.TryRead(out var adds, out var count))
            for (var i = 0; i < count; i++)
            {
                var handle = adds[i].Handle;
                if (handles.IsAlive(handle) == false)
                    continue; // removed already

                Enemies[handle.Index] = adds[i].Value;
                Versions[handle.Index] = handle.Version;
            }
    }

    private void ApplyHealths(ref CommandQueue<EnemyHealth> queue)
    {
        while (queue.TryRead(out var changes, out var count))
            for (var i = 0; i < count; i++)
                if (Versions[changes[i].Handle.Index] == changes[i].Handle.Version)
                    Enemies.ElementAt(changes[i].Handle.Index).Health = changes[i].Health;
    }

    private void ApplyRemoves(ref CommandQueue<StableIndexHandle> queue,
        ref ConcurrentHandleTable handles, ref int first, ref int last)
    {
        while (queue.TryRead(out var removes, out var count))
            for (var i = 0; i < count; i++)
            {
                var id = removes[i].Index;
                if (Versions[id] == removes[i].Version)
                    Versions[id] = 0;

                if (first == 0)
                    last = id; // the one linked first is the list's last
                handles.Link(id, ref first);
            }
    }
}
```

<!-- cs: body group=recording -->
```csharp
spawning.Complete();
thread.Join();
store.Apply(); // 1,000 enemies; the boss was removed before it ever appeared

store.Dispose();
```

Waiting for the job and the thread isn't required: `Apply` and `Dispose` work while they are still recording. Here it
makes the result certain.

## Rules

- **Keep the recorder in one place** and pass a pointer or `ref`. Copies of a queue or of the handle table don't share
  their state.
- **Enter shared lanes through their gate.** Every thread that isn't a job thread has thread index 0, also the main
  thread while it runs a job, so several can meet in that lane.
- **Keep the time between `TryEnter` and `Leave` short,** and never enter a lane twice or call `Close` in between:
  that waits forever.
- **A handle can be alive before its element exists,** until the next `Apply`. The table's `IsAlive` answers whether
  you may record changes for it, the store's `Versions` whether there is anything to read.
- **Order:** one lane's changes of the same kind keep their order. Between lanes there is none: when two threads
  change the same enemy, the higher lane wins. `ChangeConflicts` counts such cases.
- **Data of any length** that belongs to a command (the points of a path) goes into a queue of its own. Write it
  before the command, `Snapshot` it after the commands' queue, and read it with `TryRead(count, …)`.

This store has gaps where enemies were removed. If you iterate all of them every frame, keep the data dense instead
and store each enemy's dense index per ID, with a swap-back as in
[Stable handles for your own data](SlotAllocator.md).

## Reference

### `CommandQueue<T>`

| Member | Description |
|---|---|
| `Write(item)` | Writer: appends an item. `default` is an empty queue and allocates nothing before the first item. |
| `BeginWrite(count, out room)`, `EndWrite(count)` | Writer: room for up to `count` items in a row, then hands over the ones written. Repeat for the rest. |
| `Snapshot()` | Reader: how far `TryRead` goes. Returns the number of items ready. |
| `TryRead(out items, out count)`, `TryRead(most, …)` | Reader: the next block of items, at most `most`. They stay valid until `Recycle`. |
| `Recycle()` | Reader: gives back the memory of what was read; call it once per round. |
| `Dispose()` | Frees the memory, once nobody uses the queue any more. |

### `CommandLanes<TLane>` and `CommandLaneIndex`

| Member | Description |
|---|---|
| `CommandLanes<TLane>.Create()` | An empty set of lanes. Copies are the same set. |
| `this[lane]` | Writer: its lane by reference, made on first use. |
| `TryGet(lane, out pointer)`, `End` | Reader: a lane, if it was ever used; one past the highest one used. |
| `Dispose()` | Disposes and frees every lane. |
| `Main`, `FirstShared`, `FirstOwned` | `CommandLaneIndex`: the main thread's lane, the one of thread index 0, the first for a single writer. |
| `OwnedCount`, `Count` | `CommandLaneIndex`: lanes for single writers (32), and all of them. |

### `ConcurrentHandleTable` and `IdCache`

| Member | Description |
|---|---|
| `new ConcurrentHandleTable(first, end)` | IDs from `first` to `end - 1`. Memory is allocated as they are used, 8 bytes each. |
| `IdCache.Next(ref table)` | A new, living handle; `StableIndexHandle.Null` if every ID is in use. |
| `Take(ids, count)`, `Issue(id)` | What `IdCache` does: reserve up to `count` IDs, then make one alive. |
| `IsAlive(handle)`, `TryGetAlive(id, out handle)` | Whether a handle is alive; the handle an ID is alive with. |
| `TryRemove(handle)` | Ends a handle's life. Of several threads, a single one gets true. |
| `Link(id, ref first)`, `Free(first, last)` | Reader: collect the IDs of removed handles, then let all of them be issued again. |
| `IssuedEnd`, `Dispose()` | One past the highest ID ever taken; free the memory. |

### `WriterGates` and `ChangeConflicts`

| Member | Description |
|---|---|
| `Open(epoch)`, `Close(gates, epoch)` | Main thread: gates for a new recorder; wait until no writer is inside and let none in again. |
| `IsOpen(gates, epoch)` | Whether the recorder still exists. |
| `TryEnter(gates, epoch, lane, owner)`, `Leave(gates, lane)` | Around every writer's call. Don't call `Leave` after a `TryEnter` that returned false. |
| `TryOwn(gates, epoch, out lane, out owner)`, `Disown(…)` | Take a lane for one writer, and give it back. |
| `ChangeConflicts.Begin(count, lanes)` | Before one kind of change is applied: the number of elements, and of lanes that have such changes. |
| `ChangeConflicts.Note(index, lane, ref conflicts)` | For each change: raises `conflicts` if the element's last change came from another lane. |
