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

**Unity Collections Specialized** extends `Unity.Collections` with lists that keep their data dense and still let you hold on to
an element: `Add` returns a **stable handle** that stays correct while other elements come and go.

A plain array is fast to iterate, but removing from its middle leaves a hole or moves elements, and every index you stored
elsewhere goes wrong. A hash map keeps its keys, but its data is scattered. These lists give you both, for entities, projectiles,
lights or anything else that comes and goes while other code refers to it.

## Features

- **Stable handles:** a handle is an ID and a version. It finds its element wherever that has moved.
- **Dense data:** removing an element moves the last one into its place, so there are never holes to skip.
- **Stale handles are recognized:** `IsValid` returns false once an element is removed, even when its slot is in use again.
- **Add, remove and look up in O(1)**, without hashing. `RemoveRange` removes many elements in one call.
- **For managed code, jobs and Burst:** a managed, a native and an unsafe variant with the same design.
- **Change detection:** the generational lists count every change of their content.
- **More building blocks:** many small arrays in one buffer, handles for your own data layout, and recording changes from any thread.

## Quick start

<!-- cs: body group=start -->
```csharp
using Saesentsessis.Collections;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

var positions = new NativeStableIndexList<float3>(Allocator.Persistent);

// Add returns a handle. Store it wherever you need the element later.
StableIndexHandle player = positions.Add(new float3(0f, 1f, 0f));
StableIndexHandle enemy = positions.Add(new float3(5f, 1f, 0f));

// Check a handle that may be stale, then read or write through it.
if (positions.IsValid(player))
    positions[player] += new float3(0f, 0f, 1f);

// The last element moves into the free place. Other handles still find their own element.
positions.Remove(enemy);
Debug.Log(positions.IsValid(enemy)); // False
Debug.Log(positions.Length);         // 1
```

The data is one contiguous array, so a job can go through it on all worker threads:

<!-- cs: types -->
```csharp
using Unity.Burst;
using Unity.Jobs;

[BurstCompile]
public struct FallJob : IJobFor
{
    public NativeArray<float3> Positions;
    public float Distance;

    public void Execute(int index) => Positions[index] -= new float3(0f, Distance, 0f);
}
```

<!-- cs: body group=start -->
```csharp
var falling = new FallJob { Positions = positions.AsArray(), Distance = 0.1f }
    .ScheduleParallel(positions.Length, 64, default);

// Native memory has to be freed. This does it once the job has finished.
positions.Dispose(falling);
```

The [walkthrough](https://github.com/Saesentsessis/Unity-Collections-Specialized/blob/main/Unity-Collections-Specialized/Assets/root/Documentation~/StableIndexLists.md#getting-started) explains every step.

## Which type do I need?

| You want to | Use | Read |
|---|---|---|
| keep native data for jobs and Burst, with Unity's safety checks | `NativeStableIndexList<T>` | [Stable-index lists](https://github.com/Saesentsessis/Unity-Collections-Specialized/blob/main/Unity-Collections-Specialized/Assets/root/Documentation~/StableIndexLists.md) |
| keep managed objects or strings | `StableIndexList<T>` | [Choosing a variant](https://github.com/Saesentsessis/Unity-Collections-Specialized/blob/main/Unity-Collections-Specialized/Assets/root/Documentation~/StableIndexLists.md#choosing-a-variant) |
| nest a list in another native container, or work with pointers | `UnsafeStableIndexList<T>` | [Choosing a variant](https://github.com/Saesentsessis/Unity-Collections-Specialized/blob/main/Unity-Collections-Specialized/Assets/root/Documentation~/StableIndexLists.md#choosing-a-variant) |
| notice cheaply that a list has changed | `GenerationalStableIndexList<T>`, `NativeGenerationalStableIndexList<T>`, `UnsafeGenerationalStableIndexList<T>` | [Detecting changes](https://github.com/Saesentsessis/Unity-Collections-Specialized/blob/main/Unity-Collections-Specialized/Assets/root/Documentation~/StableIndexLists.md#detecting-changes-with-generations) |
| keep thousands of short arrays that grow and shrink | `UnsafeSegmentAllocator<T>` | [Many small arrays in one buffer](https://github.com/Saesentsessis/Unity-Collections-Specialized/blob/main/Unity-Collections-Specialized/Assets/root/Documentation~/SegmentAllocator.md) |
| have stable handles for a data layout of your own, such as parallel arrays | `NativeSlotAllocator`, `UnsafeSlotAllocator` | [Stable handles for your own data](https://github.com/Saesentsessis/Unity-Collections-Specialized/blob/main/Unity-Collections-Specialized/Assets/root/Documentation~/SlotAllocator.md) |
| add, change and remove elements from several threads at once | `CommandQueue<T>`, `CommandLanes<TLane>`, `ConcurrentHandleTable`, `IdCache`, `WriterGates`, `ChangeConflicts` | [Recording changes from any thread](https://github.com/Saesentsessis/Unity-Collections-Specialized/blob/main/Unity-Collections-Specialized/Assets/root/Documentation~/RecordingChanges.md) |

Every type is in the `Saesentsessis.Collections` namespace and assembly.

## Important rules

- **Check, then access.** `list[handle]` checks nothing, which makes it as fast as an array access. Call `IsValid(handle)` first
  wherever a handle may be stale.
- **Store handles, not indices.** Removing an element changes the order of the dense data.
- **One writer at a time.** Several jobs may read a list at once, but only one may add or remove. To do that from several
  threads, [record the changes](https://github.com/Saesentsessis/Unity-Collections-Specialized/blob/main/Unity-Collections-Specialized/Assets/root/Documentation~/RecordingChanges.md) and apply them at one point.
- **Dispose every list,** also the managed `StableIndexList<T>`: its bookkeeping lies in native memory.

[Rules and safety checks](https://github.com/Saesentsessis/Unity-Collections-Specialized/blob/main/Unity-Collections-Specialized/Assets/root/Documentation~/StableIndexLists.md#rules-and-safety-checks) has the details, for example what happens with invalid
handles in the Editor and in a player.

## Benchmarks

The package has a **Benchmarks** sample that measures these collections against hash maps, free lists and other usual ways, from
1,000 to 1,000,000 elements, in the Editor or in a player. [How to run it](https://github.com/Saesentsessis/Unity-Collections-Specialized/blob/main/Unity-Collections-Specialized/Assets/root/Documentation~/Benchmarks.md).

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

## Documentation

- [Manual](https://github.com/Saesentsessis/Unity-Collections-Specialized/blob/main/Unity-Collections-Specialized/Assets/root/Documentation~/index.md): every type with examples, rules and a reference
- `Documentation.pdf` in the package: the same manual for reading offline
- [Changelog](https://github.com/Saesentsessis/Unity-Collections-Specialized/blob/main/Unity-Collections-Specialized/Assets/root/CHANGELOG.md): every change, and how to migrate from older versions

## License

Licensed under [MIT License](https://github.com/Saesentsessis/Unity-Collections-Specialized/blob/main/LICENSE).
