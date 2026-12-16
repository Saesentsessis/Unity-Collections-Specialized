using Saesentsessis.Collections.Benchmarks.Stores;
using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Collections.Benchmarks.Workloads
{
	/// <summary>
	/// Runs one <see cref="BenchmarkOperation"/> of the <see cref="BenchmarkWorkloads"/> on a native or unsafe store,
	/// Burst-compiled. Compiled synchronously, so the first timed run is never managed code waiting for Burst.
	/// </summary>
	[BurstCompile(CompileSynchronously = true)]
	public struct WorkloadJob<TStore, T> : IJob
		where TStore : struct, IBenchmarkStore<T>
		where T : unmanaged, IBenchmarkValue<T>
	{
		public TStore Store;
		public NativeArray<BenchmarkHandle> Handles;
		public NativeArray<BenchmarkHandle> Lookups;
		/// <summary>One element: the checksum of what the operation read, so nothing can be optimized away.</summary>
		public NativeArray<long> Result;
		public BenchmarkOperation Operation;
		public int Count;
		public int Passes;
		public int Frames;
		public uint Seed;

		public unsafe void Execute()
		{
			var handles = (BenchmarkHandle*)Handles.GetUnsafePtr();
			var lookups = (BenchmarkHandle*)Lookups.GetUnsafePtr();
			switch (Operation)
			{
				case BenchmarkOperation.Fill:
					BenchmarkWorkloads.Fill<TStore, T>(ref Store, handles, Count);
					break;
				case BenchmarkOperation.Add:
					BenchmarkWorkloads.Add<TStore, T>(ref Store, Count);
					break;
				case BenchmarkOperation.PrepareRemoval:
					BenchmarkWorkloads.PrepareRemoval(handles, Count, Store.HasStableHandles, Seed);
					break;
				case BenchmarkOperation.Remove:
					BenchmarkWorkloads.Remove<TStore, T>(ref Store, handles, Count);
					break;
				case BenchmarkOperation.RemoveRange:
					BenchmarkWorkloads.RemoveRange<TStore, T>(ref Store, handles, Count);
					break;
				case BenchmarkOperation.RemoveRangeTenth:
					BenchmarkWorkloads.RemoveRange<TStore, T>(ref Store, handles, BenchmarkWorkloads.TenthOf(Count));
					break;
				case BenchmarkOperation.PrepareLookups:
					BenchmarkWorkloads.PrepareLookups(handles, lookups, Lookups.Length, Count, Store.HasStableHandles, Seed);
					break;
				case BenchmarkOperation.PrepareValidation:
					Result[0] = BenchmarkWorkloads.PrepareValidation<TStore, T>(ref Store, handles, lookups, Lookups.Length, Count,
						Seed);
					break;
				case BenchmarkOperation.Validate:
					Result[0] = BenchmarkWorkloads.Validate<TStore, T>(ref Store, lookups, Lookups.Length);
					break;
				case BenchmarkOperation.Lookup:
					Result[0] = BenchmarkWorkloads.Lookup<TStore, T>(ref Store, lookups, Lookups.Length);
					break;
				case BenchmarkOperation.Iterate:
					Result[0] = BenchmarkWorkloads.Iterate<TStore, T>(ref Store, Passes);
					break;
				case BenchmarkOperation.Churn:
					Result[0] = BenchmarkWorkloads.Churn<TStore, T>(ref Store, handles, Count, Frames, Seed);
					break;
			}
		}
	}
}
