using Saesentsessis.Collections.Benchmarks.SmallLists;
using Saesentsessis.Collections.Benchmarks.Stores.Native;
using Saesentsessis.Collections.Benchmarks.Stores.Unsafe;
using Saesentsessis.Collections.Benchmarks.Values;
using Saesentsessis.Collections.Benchmarks.Workloads;
using Unity.Jobs;

// The runner creates its jobs inside generic methods, where Burst can't see the concrete job types: every combination
// is listed here so Burst compiles it (in the Editor and for players).
[assembly: RegisterGenericJobType(typeof(WorkloadJob<UnsafeStableIndexListStore<Value4>, Value4>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<UnsafeStableIndexListStore<Value64>, Value64>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<UnsafeGenerationalStableIndexListStore<Value4>, Value4>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<UnsafeGenerationalStableIndexListStore<Value64>, Value64>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<UnsafeHashMapStore<Value4>, Value4>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<UnsafeHashMapStore<Value64>, Value64>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<UnsafeFreeListStore<Value4>, Value4>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<UnsafeFreeListStore<Value64>, Value64>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<UnsafeSwapBackListStore<Value4>, Value4>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<UnsafeSwapBackListStore<Value64>, Value64>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<NativeStableIndexListStore<Value4>, Value4>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<NativeStableIndexListStore<Value64>, Value64>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<NativeGenerationalStableIndexListStore<Value4>, Value4>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<NativeGenerationalStableIndexListStore<Value64>, Value64>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<NativeHashMapStore<Value4>, Value4>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<NativeHashMapStore<Value64>, Value64>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<NativeFreeListStore<Value4>, Value4>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<NativeFreeListStore<Value64>, Value64>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<NativeSwapBackListStore<Value4>, Value4>))]
[assembly: RegisterGenericJobType(typeof(WorkloadJob<NativeSwapBackListStore<Value64>, Value64>))]
[assembly: RegisterGenericJobType(typeof(SmallListsJob<SegmentListsStore<Value4>, Value4>))]
[assembly: RegisterGenericJobType(typeof(SmallListsJob<SegmentListsStore<Value64>, Value64>))]
[assembly: RegisterGenericJobType(typeof(SmallListsJob<UnsafeListPerListStore<Value4>, Value4>))]
[assembly: RegisterGenericJobType(typeof(SmallListsJob<UnsafeListPerListStore<Value64>, Value64>))]
[assembly: RegisterGenericJobType(typeof(SmallListsJob<MultiHashMapListsStore<Value4>, Value4>))]
[assembly: RegisterGenericJobType(typeof(SmallListsJob<MultiHashMapListsStore<Value64>, Value64>))]
[assembly: RegisterGenericJobType(typeof(SmallListsJob<FlatArrayListsStore<Value4>, Value4>))]
[assembly: RegisterGenericJobType(typeof(SmallListsJob<FlatArrayListsStore<Value64>, Value64>))]
