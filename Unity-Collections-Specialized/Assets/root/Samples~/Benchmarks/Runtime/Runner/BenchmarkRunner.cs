using System;
using Saesentsessis.Collections.Benchmarks.SmallLists;
using Saesentsessis.Collections.Benchmarks.Stores;
using Saesentsessis.Collections.Benchmarks.Stores.Managed;
using Saesentsessis.Collections.Benchmarks.Stores.Native;
using Saesentsessis.Collections.Benchmarks.Stores.Unsafe;
using Saesentsessis.Collections.Benchmarks.Values;
using Saesentsessis.Collections.Benchmarks.Workloads;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace Saesentsessis.Collections.Benchmarks.Runner
{
	/// <summary>
	/// Builds the list of cases and measures them one at a time, so a caller can show progress between cases (the Editor
	/// menu, the player scene). Every timed run is bracketed by <see cref="BenchmarkTimer.Now"/>; setup (filling a store,
	/// shuffling handles) is never timed, managed repetitions start with a full garbage collection, and the fixed cost of
	/// running a job is subtracted from job timings.
	/// </summary>
	/// <remarks>A class: one long-lived owner of the case list per run.</remarks>
	public sealed class BenchmarkRunner : IDisposable
	{
		/// <summary>Capacity every store is created with, so Add measures growth from nearly empty.</summary>
		public const int InitialCapacity = 8;
		/// <summary>Lookups per timed run at least, so small stores still time enough work.</summary>
		public const int MinimumLookups = 1 << 18;
		/// <summary>Element visits per timed iteration run at least (passes over small stores).</summary>
		public const int MinimumVisits = 1 << 22;
		public const int ChurnFrames = 8;

		private static readonly int[] FullSizes = { 1_000, 10_000, 100_000, 1_000_000 };
		private static readonly int[] QuickSizes = { 1_000, 10_000, 100_000 };

		private static readonly BenchmarkOperation[] StoreOperations =
		{
			BenchmarkOperation.Add, BenchmarkOperation.Remove, BenchmarkOperation.RemoveRange, BenchmarkOperation.Lookup,
			BenchmarkOperation.Validate, BenchmarkOperation.Iterate, BenchmarkOperation.Churn, BenchmarkOperation.MemoryGrown,
			BenchmarkOperation.MemoryPresized,
		};

		private static readonly BenchmarkOperation[] RemovalSweepOperations =
		{
			BenchmarkOperation.Remove, BenchmarkOperation.RemoveRange, BenchmarkOperation.RemoveRangeTenth,
		};

		private static readonly SmallListsOperation[] SmallListsOperations =
		{
			SmallListsOperation.Append, SmallListsOperation.Churn, SmallListsOperation.Iterate, SmallListsOperation.Memory,
		};

		private readonly BenchmarkSettings _settings;
		private NativeList<BenchmarkCase> _cases;
		private double _jobOverheadNanoseconds = -1;
		private AllocatorHelper<CountingAllocator> _counting;
		private bool _countingCreated;

		public BenchmarkRunner(in BenchmarkSettings settings)
		{
			_settings = settings;
			_cases = new NativeList<BenchmarkCase>(1024, Allocator.Persistent);
			BuildCases();
		}

		public int CaseCount => _cases.Length;

		/// <summary>The fixed cost of running an empty job, measured before the first case (nanoseconds).</summary>
		public double JobOverheadNanoseconds => _jobOverheadNanoseconds;

		public BenchmarkSettings Settings => _settings;

		public BenchmarkCase CaseAt(int index) => _cases[index];

		/// <summary>Measures one case: warmups, then the timed repetitions.</summary>
		public BenchmarkResult Run(int index)
		{
			if (_jobOverheadNanoseconds < 0)
				_jobOverheadNanoseconds = MeasureJobOverhead();

			var benchmarkCase = _cases[index];
			return benchmarkCase.Value == BenchmarkValueKind.Value4
				? Measure<Value4>(benchmarkCase)
				: Measure<Value64>(benchmarkCase);
		}

		/// <summary>What one unit of a case's work is (the result is nanoseconds per unit).</summary>
		public static string UnitOf(in BenchmarkCase benchmarkCase)
		{
			if (benchmarkCase.Tier == BenchmarkTier.SmallLists)
			{
				return (SmallListsOperation)benchmarkCase.Operation switch
				{
					SmallListsOperation.Iterate => "ns per element visited",
					SmallListsOperation.Memory => "bytes per element",
					_ => "ns per operation",
				};
			}

			return (BenchmarkOperation)benchmarkCase.Operation switch
			{
				BenchmarkOperation.MemoryGrown or BenchmarkOperation.MemoryPresized => "bytes per element",
				BenchmarkOperation.Iterate => "ns per element visited",
				BenchmarkOperation.Churn => "ns per element per frame",
				_ => "ns per operation",
			};
		}

		public static string OperationName(in BenchmarkCase benchmarkCase) => benchmarkCase.Tier == BenchmarkTier.SmallLists
			? ((SmallListsOperation)benchmarkCase.Operation).ToString()
			: ((BenchmarkOperation)benchmarkCase.Operation).ToString();

		/// <summary>The container's real type name, as a user would write it.</summary>
		public static string StoreName(in BenchmarkCase benchmarkCase) => (benchmarkCase.Tier, benchmarkCase.Store) switch
		{
			(BenchmarkTier.Unsafe, BenchmarkStoreKind.StableIndexList) => "UnsafeStableIndexList",
			(BenchmarkTier.Unsafe, BenchmarkStoreKind.GenerationalStableIndexList) => "UnsafeGenerationalStableIndexList",
			(BenchmarkTier.Unsafe, BenchmarkStoreKind.HashMap) => "UnsafeHashMap",
			(BenchmarkTier.Unsafe, BenchmarkStoreKind.FreeList) => "UnsafeList + free list",
			(BenchmarkTier.Unsafe, BenchmarkStoreKind.SwapBackList) => "UnsafeList (swap-back, no stable handles)",
			(BenchmarkTier.Native, BenchmarkStoreKind.StableIndexList) => "NativeStableIndexList",
			(BenchmarkTier.Native, BenchmarkStoreKind.GenerationalStableIndexList) => "NativeGenerationalStableIndexList",
			(BenchmarkTier.Native, BenchmarkStoreKind.HashMap) => "NativeHashMap",
			(BenchmarkTier.Native, BenchmarkStoreKind.FreeList) => "NativeList + free list",
			(BenchmarkTier.Native, BenchmarkStoreKind.SwapBackList) => "NativeList (swap-back, no stable handles)",
			(BenchmarkTier.Managed, BenchmarkStoreKind.StableIndexList) => "StableIndexList",
			(BenchmarkTier.Managed, BenchmarkStoreKind.GenerationalStableIndexList) => "GenerationalStableIndexList",
			(BenchmarkTier.Managed, BenchmarkStoreKind.HashMap) => "Dictionary",
			(BenchmarkTier.Managed, BenchmarkStoreKind.FreeList) => "List + free list",
			(BenchmarkTier.Managed, BenchmarkStoreKind.SwapBackList) => "List (swap-back, no stable handles)",
			(_, BenchmarkStoreKind.SegmentAllocator) => "UnsafeSegmentAllocator",
			(_, BenchmarkStoreKind.ListPerList) => "UnsafeList per list",
			(_, BenchmarkStoreKind.MultiHashMap) => "NativeParallelMultiHashMap",
			(_, BenchmarkStoreKind.FlatArray) => "Flat array (32 per list)",
			_ => benchmarkCase.Store.ToString(),
		};

		private void BuildCases()
		{
			if (_settings.Scope == BenchmarkScope.RemovalSweep)
			{
				BuildRemovalSweep();
				return;
			}

			var sizes = _settings.Scope == BenchmarkScope.Quick ? QuickSizes : FullSizes;
			var tiers = new[] { BenchmarkTier.Unsafe, BenchmarkTier.Native, BenchmarkTier.Managed };
			foreach (var tier in tiers)
			{
				for (var store = BenchmarkStoreKind.StableIndexList; store <= BenchmarkStoreKind.SwapBackList; store++)
					AddCases(tier, store, sizes, StoreOperations);
			}

			for (var store = BenchmarkStoreKind.SegmentAllocator; store <= BenchmarkStoreKind.FlatArray; store++)
			{
				for (var value = BenchmarkValueKind.Value4; value <= BenchmarkValueKind.Value64; value++)
				{
					foreach (var size in sizes)
					{
						foreach (var operation in SmallListsOperations)
							_cases.Add(new BenchmarkCase(BenchmarkTier.SmallLists, store, value, size, (byte)operation));
					}
				}
			}
		}

		private void BuildRemovalSweep()
		{
			var sizes = new int[11];
			for (var i = 0; i < sizes.Length; i++)
				sizes[i] = 1024 << i;

			var stores = new[]
			{
				BenchmarkStoreKind.StableIndexList, BenchmarkStoreKind.GenerationalStableIndexList, BenchmarkStoreKind.HashMap,
			};
			foreach (var tier in new[] { BenchmarkTier.Unsafe, BenchmarkTier.Native })
			{
				foreach (var store in stores)
					AddCases(tier, store, sizes, RemovalSweepOperations);
			}
		}

		private void AddCases(BenchmarkTier tier, BenchmarkStoreKind store, int[] sizes, BenchmarkOperation[] operations)
		{
			for (var value = BenchmarkValueKind.Value4; value <= BenchmarkValueKind.Value64; value++)
			{
				foreach (var size in sizes)
				{
					foreach (var operation in operations)
					{
						// Validate needs stable handles; the swap-back list has none.
						if (operation == BenchmarkOperation.Validate && store == BenchmarkStoreKind.SwapBackList)
							continue;

						_cases.Add(new BenchmarkCase(tier, store, value, size, (byte)operation));
					}
				}
			}
		}

		private BenchmarkResult Measure<T>(in BenchmarkCase benchmarkCase) where T : unmanaged, IBenchmarkValue<T>
		{
			switch (benchmarkCase.Tier)
			{
				case BenchmarkTier.Unsafe:
					return benchmarkCase.Store switch
					{
						BenchmarkStoreKind.StableIndexList => MeasureJobStore<UnsafeStableIndexListStore<T>, T>(benchmarkCase),
						BenchmarkStoreKind.GenerationalStableIndexList =>
							MeasureJobStore<UnsafeGenerationalStableIndexListStore<T>, T>(benchmarkCase),
						BenchmarkStoreKind.HashMap => MeasureJobStore<UnsafeHashMapStore<T>, T>(benchmarkCase),
						BenchmarkStoreKind.FreeList => MeasureJobStore<UnsafeFreeListStore<T>, T>(benchmarkCase),
						_ => MeasureJobStore<UnsafeSwapBackListStore<T>, T>(benchmarkCase),
					};
				case BenchmarkTier.Native:
					return benchmarkCase.Store switch
					{
						BenchmarkStoreKind.StableIndexList => MeasureJobStore<NativeStableIndexListStore<T>, T>(benchmarkCase),
						BenchmarkStoreKind.GenerationalStableIndexList =>
							MeasureJobStore<NativeGenerationalStableIndexListStore<T>, T>(benchmarkCase),
						BenchmarkStoreKind.HashMap => MeasureJobStore<NativeHashMapStore<T>, T>(benchmarkCase),
						BenchmarkStoreKind.FreeList => MeasureJobStore<NativeFreeListStore<T>, T>(benchmarkCase),
						_ => MeasureJobStore<NativeSwapBackListStore<T>, T>(benchmarkCase),
					};
				case BenchmarkTier.Managed:
					return benchmarkCase.Store switch
					{
						BenchmarkStoreKind.StableIndexList => MeasureManagedStore<StableIndexListStore<T>, T>(benchmarkCase),
						BenchmarkStoreKind.GenerationalStableIndexList =>
							MeasureManagedStore<GenerationalStableIndexListStore<T>, T>(benchmarkCase),
						BenchmarkStoreKind.HashMap => MeasureManagedStore<DictionaryStore<T>, T>(benchmarkCase),
						BenchmarkStoreKind.FreeList => MeasureManagedStore<ListFreeListStore<T>, T>(benchmarkCase),
						_ => MeasureManagedStore<ListSwapBackStore<T>, T>(benchmarkCase),
					};
				default:
					return benchmarkCase.Store switch
					{
						BenchmarkStoreKind.SegmentAllocator => MeasureSmallListsStore<SegmentListsStore<T>, T>(benchmarkCase),
						BenchmarkStoreKind.ListPerList => MeasureSmallListsStore<UnsafeListPerListStore<T>, T>(benchmarkCase),
						BenchmarkStoreKind.MultiHashMap => MeasureSmallListsStore<MultiHashMapListsStore<T>, T>(benchmarkCase),
						_ => MeasureSmallListsStore<FlatArrayListsStore<T>, T>(benchmarkCase),
					};
			}
		}

		private BenchmarkResult MeasureJobStore<TStore, T>(in BenchmarkCase benchmarkCase)
			where TStore : struct, IBenchmarkStore<T>
			where T : unmanaged, IBenchmarkValue<T> =>
			IsMemory(benchmarkCase) ? MeasureMemory<TStore, T>(benchmarkCase) : MeasureJob<TStore, T>(benchmarkCase);

		private BenchmarkResult MeasureManagedStore<TStore, T>(in BenchmarkCase benchmarkCase)
			where TStore : struct, IBenchmarkStore<T>
			where T : unmanaged, IBenchmarkValue<T> =>
			IsMemory(benchmarkCase) ? MeasureMemory<TStore, T>(benchmarkCase) : MeasureManaged<TStore, T>(benchmarkCase);

		private BenchmarkResult MeasureSmallListsStore<TStore, T>(in BenchmarkCase benchmarkCase)
			where TStore : struct, ISmallListsStore<T>
			where T : unmanaged, IBenchmarkValue<T> =>
			(SmallListsOperation)benchmarkCase.Operation == SmallListsOperation.Memory
				? MeasureSmallListsMemory<TStore, T>(benchmarkCase)
				: MeasureSmallLists<TStore, T>(benchmarkCase);

		/// <summary>
		/// Bytes per element of a filled store: what it allocated through the counting allocator (every native block it
		/// holds) plus the managed arrays it holds (<see cref="ManagedFootprint"/>). Not timed.
		/// </summary>
		private unsafe BenchmarkResult MeasureMemory<TStore, T>(in BenchmarkCase benchmarkCase)
			where TStore : struct, IBenchmarkStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var size = benchmarkCase.Size;
			var presized = (BenchmarkOperation)benchmarkCase.Operation == BenchmarkOperation.MemoryPresized;
			var handleArray = new NativeArray<BenchmarkHandle>(size, Allocator.Persistent,
				NativeArrayOptions.UninitializedMemory);
			ref var counting = ref CountingAllocator();

			var nativeBefore = counting.LiveBytes;
			var blocksBefore = counting.LiveBlocks;
			var store = new TStore();
			store.Create(presized ? size : InitialCapacity, counting.Handle);
			BenchmarkWorkloads.Fill<TStore, T>(ref store, (BenchmarkHandle*)handleArray.GetUnsafePtr(), size);
			var nativeBytes = counting.LiveBytes - nativeBefore;
			var nativeBlocks = counting.LiveBlocks - blocksBefore;
			var managed = ManagedFootprint.Of(store);
			store.Dispose();
			handleArray.Dispose();

			CheckReleased(benchmarkCase, counting.LiveBytes - nativeBefore);
			var bytesPerElement = (double)(nativeBytes + managed.Bytes) / size;
			return new BenchmarkResult(benchmarkCase, bytesPerElement, bytesPerElement, size, nativeBytes, 0,
				nativeBlocks + managed.Arrays);
		}

		/// <summary>Bytes per element of the small-lists layouts after appending every element. Not timed.</summary>
		private BenchmarkResult MeasureSmallListsMemory<TStore, T>(in BenchmarkCase benchmarkCase)
			where TStore : struct, ISmallListsStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var size = benchmarkCase.Size;
			var listCount = SmallListsWorkloads.ListCountFor(size);
			ref var counting = ref CountingAllocator();

			var nativeBefore = counting.LiveBytes;
			var blocksBefore = counting.LiveBlocks;
			var store = new TStore();
			store.Create(listCount, size, counting.Handle);
			SmallListsWorkloads.Append<TStore, T>(ref store, listCount, size, SeedOf(0));
			var nativeBytes = counting.LiveBytes - nativeBefore;
			var nativeBlocks = counting.LiveBlocks - blocksBefore;
			store.Dispose();

			CheckReleased(benchmarkCase, counting.LiveBytes - nativeBefore);
			var bytesPerElement = (double)nativeBytes / size;
			return new BenchmarkResult(benchmarkCase, bytesPerElement, bytesPerElement, size, nativeBytes, 0, nativeBlocks);
		}

		private ref CountingAllocator CountingAllocator()
		{
			if (_countingCreated == false)
			{
				_counting = new AllocatorHelper<CountingAllocator>(Allocator.Persistent);
				_counting.Allocator.Initialize();
				_countingCreated = true;
			}

			return ref _counting.Allocator;
		}

		private static void CheckReleased(in BenchmarkCase benchmarkCase, long leakedBytes)
		{
			if (leakedBytes != 0)
				Debug.LogError($"[Collections Benchmarks] {StoreName(benchmarkCase)} kept {leakedBytes} bytes after Dispose.");
		}

		private static bool IsMemory(in BenchmarkCase benchmarkCase) =>
			(BenchmarkOperation)benchmarkCase.Operation is BenchmarkOperation.MemoryGrown or BenchmarkOperation.MemoryPresized;

		private BenchmarkResult MeasureJob<TStore, T>(in BenchmarkCase benchmarkCase)
			where TStore : struct, IBenchmarkStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var operation = (BenchmarkOperation)benchmarkCase.Operation;
			var size = benchmarkCase.Size;
			var lookups = UsesLookups(operation) ? math.max(size, MinimumLookups) : 1;
			var passes = PassesFor(size);
			var handles = new NativeArray<BenchmarkHandle>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
			var lookupHandles = new NativeArray<BenchmarkHandle>(lookups, Allocator.Persistent,
				NativeArrayOptions.UninitializedMemory);
			var result = new NativeArray<long>(1, Allocator.Persistent);
			var samples = new NativeArray<double>(_settings.Repetitions, Allocator.Temp);
			long checksum = 0;

			for (var run = 0; run < _settings.Warmups + _settings.Repetitions; run++)
			{
				var job = new WorkloadJob<TStore, T>
				{
					Handles = handles,
					Lookups = lookupHandles,
					Result = result,
					Count = size,
					Passes = passes,
					Frames = ChurnFrames,
					Seed = SeedOf(run),
				};
				job.Store.Create(InitialCapacity, Allocator.Persistent);

				if (operation != BenchmarkOperation.Add)
					RunStep(ref job, BenchmarkOperation.Fill);
				if (IsRemoval(operation))
					RunStep(ref job, BenchmarkOperation.PrepareRemoval);
				if (operation == BenchmarkOperation.Lookup)
					RunStep(ref job, BenchmarkOperation.PrepareLookups);
				long expectedLive = 0;
				if (operation == BenchmarkOperation.Validate)
				{
					RunStep(ref job, BenchmarkOperation.PrepareValidation);
					expectedLive = result[0];
				}

				job.Operation = operation;
				var start = BenchmarkTimer.Now();
				job.Run();
				var end = BenchmarkTimer.Now();
				job.Store.Dispose();

				if (operation == BenchmarkOperation.Validate)
					CheckValidation(benchmarkCase, result[0], expectedLive);
				checksum ^= result[0];
				if (run >= _settings.Warmups)
					samples[run - _settings.Warmups] = BenchmarkTimer.Nanoseconds(start, end) - _jobOverheadNanoseconds;
			}

			handles.Dispose();
			lookupHandles.Dispose();
			result.Dispose();
			return Summarize(benchmarkCase, samples, WorkUnitsOf(operation, size, lookups, passes), checksum, 0);
		}

		private unsafe BenchmarkResult MeasureManaged<TStore, T>(in BenchmarkCase benchmarkCase)
			where TStore : struct, IBenchmarkStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var operation = (BenchmarkOperation)benchmarkCase.Operation;
			var size = benchmarkCase.Size;
			var lookups = UsesLookups(operation) ? math.max(size, MinimumLookups) : 1;
			var passes = PassesFor(size);
			var handleArray = new NativeArray<BenchmarkHandle>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
			var lookupArray = new NativeArray<BenchmarkHandle>(lookups, Allocator.Persistent,
				NativeArrayOptions.UninitializedMemory);
			var handles = (BenchmarkHandle*)handleArray.GetUnsafePtr();
			var lookupHandles = (BenchmarkHandle*)lookupArray.GetUnsafePtr();
			var samples = new NativeArray<double>(_settings.Repetitions, Allocator.Temp);
			long checksum = 0;
			var collections = 0;

			for (var run = 0; run < _settings.Warmups + _settings.Repetitions; run++)
			{
				CollectGarbage();
				var store = new TStore();
				store.Create(InitialCapacity, Allocator.Persistent);
				var seed = SeedOf(run);

				if (operation != BenchmarkOperation.Add)
					BenchmarkWorkloads.Fill<TStore, T>(ref store, handles, size);
				if (IsRemoval(operation))
					BenchmarkWorkloads.PrepareRemoval(handles, size, store.HasStableHandles, seed);
				if (operation == BenchmarkOperation.Lookup)
					BenchmarkWorkloads.PrepareLookups(handles, lookupHandles, lookups, size, store.HasStableHandles, seed);
				long expectedLive = 0;
				if (operation == BenchmarkOperation.Validate)
				{
					expectedLive = BenchmarkWorkloads.PrepareValidation<TStore, T>(ref store, handles, lookupHandles, lookups, size,
						seed);
				}

				long read = 0;
				var collectionsBefore = GC.CollectionCount(0);
				var start = BenchmarkTimer.Now();
				switch (operation)
				{
					case BenchmarkOperation.Add:
						BenchmarkWorkloads.Add<TStore, T>(ref store, size);
						break;
					case BenchmarkOperation.Remove:
						BenchmarkWorkloads.Remove<TStore, T>(ref store, handles, size);
						break;
					case BenchmarkOperation.RemoveRange:
						BenchmarkWorkloads.RemoveRange<TStore, T>(ref store, handles, size);
						break;
					case BenchmarkOperation.RemoveRangeTenth:
						BenchmarkWorkloads.RemoveRange<TStore, T>(ref store, handles, BenchmarkWorkloads.TenthOf(size));
						break;
					case BenchmarkOperation.Lookup:
						read = BenchmarkWorkloads.Lookup<TStore, T>(ref store, lookupHandles, lookups);
						break;
					case BenchmarkOperation.Validate:
						read = BenchmarkWorkloads.Validate<TStore, T>(ref store, lookupHandles, lookups);
						break;
					case BenchmarkOperation.Iterate:
						read = BenchmarkWorkloads.Iterate<TStore, T>(ref store, passes);
						break;
					case BenchmarkOperation.Churn:
						read = BenchmarkWorkloads.Churn<TStore, T>(ref store, handles, size, ChurnFrames, seed);
						break;
				}

				var end = BenchmarkTimer.Now();
				var collectionsDuring = GC.CollectionCount(0) - collectionsBefore;
				store.Dispose();

				if (operation == BenchmarkOperation.Validate)
					CheckValidation(benchmarkCase, read, expectedLive);

				checksum ^= read;
				if (run >= _settings.Warmups)
				{
					samples[run - _settings.Warmups] = BenchmarkTimer.Nanoseconds(start, end);
					collections += collectionsDuring;
				}
			}

			handleArray.Dispose();
			lookupArray.Dispose();
			return Summarize(benchmarkCase, samples, WorkUnitsOf(operation, size, lookups, passes), checksum, collections);
		}

		private BenchmarkResult MeasureSmallLists<TStore, T>(in BenchmarkCase benchmarkCase)
			where TStore : struct, ISmallListsStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var operation = (SmallListsOperation)benchmarkCase.Operation;
			var size = benchmarkCase.Size;
			var listCount = SmallListsWorkloads.ListCountFor(size);
			var passes = PassesFor(size);
			var result = new NativeArray<long>(1, Allocator.Persistent);
			var samples = new NativeArray<double>(_settings.Repetitions, Allocator.Temp);
			long checksum = 0;

			for (var run = 0; run < _settings.Warmups + _settings.Repetitions; run++)
			{
				var job = new SmallListsJob<TStore, T>
				{
					Result = result,
					ListCount = listCount,
					Count = size,
					Passes = passes,
					Frames = ChurnFrames,
					Seed = SeedOf(run),
				};
				job.Store.Create(listCount, size, Allocator.Persistent);

				if (operation != SmallListsOperation.Append)
				{
					job.Operation = SmallListsOperation.Append;
					job.Run();
				}

				job.Operation = operation;
				var start = BenchmarkTimer.Now();
				job.Run();
				var end = BenchmarkTimer.Now();
				job.Store.Dispose();

				checksum ^= result[0];
				if (run >= _settings.Warmups)
					samples[run - _settings.Warmups] = BenchmarkTimer.Nanoseconds(start, end) - _jobOverheadNanoseconds;
			}

			result.Dispose();
			var workUnits = operation switch
			{
				SmallListsOperation.Iterate => (long)passes * size,
				SmallListsOperation.Churn => ChurnFrames * SmallListsWorkloads.ChurnWorkPerFrame(size),
				_ => size,
			};
			return Summarize(benchmarkCase, samples, workUnits, checksum, 0);
		}

		private static void RunStep<TStore, T>(ref WorkloadJob<TStore, T> job, BenchmarkOperation step)
			where TStore : struct, IBenchmarkStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			job.Operation = step;
			job.Run();
		}

		/// <summary>
		/// A full, untimed collection at the start of every managed repetition, before its setup, so garbage from earlier
		/// repetitions (the managed stores' arrays) is never collected inside a timed run. Not right before the timer: a full
		/// collection walks the managed heap and evicts the store from the caches, which made small sizes measure cache
		/// misses (up to 3x slower at 1k elements in the Editor); the setup that follows warms them again. Burst tiers allocate
		/// no managed memory, so they skip it.
		/// </summary>
		private static void CollectGarbage()
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
		}

		/// <summary>The median of many empty job runs: what <c>Run()</c> costs before any work.</summary>
		private static double MeasureJobOverhead()
		{
			const int runs = 101;
			var handles = new NativeArray<BenchmarkHandle>(1, Allocator.Persistent);
			var lookups = new NativeArray<BenchmarkHandle>(1, Allocator.Persistent);
			var result = new NativeArray<long>(1, Allocator.Persistent);
			var samples = new NativeArray<double>(runs, Allocator.Temp);
			var job = new WorkloadJob<UnsafeSwapBackListStore<Value4>, Value4>
			{
				Handles = handles,
				Lookups = lookups,
				Result = result,
				Operation = BenchmarkOperation.None,
			};

			for (var warmup = 0; warmup < 8; warmup++)
				job.Run();

			for (var run = 0; run < runs; run++)
			{
				var start = BenchmarkTimer.Now();
				job.Run();
				samples[run] = BenchmarkTimer.Nanoseconds(start, BenchmarkTimer.Now());
			}

			samples.Sort();
			var median = samples[runs / 2];
			handles.Dispose();
			lookups.Dispose();
			result.Dispose();
			return median;
		}

		private static BenchmarkResult Summarize(in BenchmarkCase benchmarkCase, NativeArray<double> samples, long workUnits,
			long checksum, int garbageCollections)
		{
			samples.Sort();
			var median = samples[samples.Length / 2];
			var minimum = samples[0];
			samples.Dispose();
			return new BenchmarkResult(benchmarkCase, math.max(median, 0) / workUnits, math.max(minimum, 0) / workUnits,
				workUnits, checksum, garbageCollections);
		}

		private static long WorkUnitsOf(BenchmarkOperation operation, int size, int lookups, int passes) => operation switch
		{
			BenchmarkOperation.Lookup or BenchmarkOperation.Validate => lookups,
			BenchmarkOperation.Iterate => (long)passes * size,
			BenchmarkOperation.Churn => (long)ChurnFrames * size,
			BenchmarkOperation.RemoveRangeTenth => BenchmarkWorkloads.TenthOf(size),
			_ => size,
		};

		private static bool UsesLookups(BenchmarkOperation operation) =>
			operation is BenchmarkOperation.Lookup or BenchmarkOperation.Validate;

		/// <summary>Every store must count the same live handles: a wrong count means its validation is wrong.</summary>
		private static void CheckValidation(in BenchmarkCase benchmarkCase, long counted, long expected)
		{
			if (counted != expected)
			{
				Debug.LogError($"[Collections Benchmarks] {StoreName(benchmarkCase)} counted {counted} live handles " +
					$"of {expected}.");
			}
		}

		private static bool IsRemoval(BenchmarkOperation operation) => operation == BenchmarkOperation.Remove ||
			operation == BenchmarkOperation.RemoveRange || operation == BenchmarkOperation.RemoveRangeTenth;

		private static int PassesFor(int size) => math.max(1, MinimumVisits / size);

		/// <summary>A different, non-zero seed per run (Unity.Mathematics.Random needs one).</summary>
		private static uint SeedOf(int run) => (uint)(run + 1) * 0x9E3779B9u;

		public void Dispose()
		{
			if (_cases.IsCreated)
				_cases.Dispose();

			if (_countingCreated)
			{
				_counting.Allocator.Dispose();
				_counting.Dispose();
				_countingCreated = false;
			}
		}
	}
}
