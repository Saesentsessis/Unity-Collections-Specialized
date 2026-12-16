using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

namespace Saesentsessis.Collections.Benchmarks.SmallLists
{
	/// <summary>Runs one <see cref="SmallListsOperation"/> on a small-lists store, Burst-compiled synchronously.</summary>
	[BurstCompile(CompileSynchronously = true)]
	public struct SmallListsJob<TStore, T> : IJob
		where TStore : struct, ISmallListsStore<T>
		where T : unmanaged, IBenchmarkValue<T>
	{
		public TStore Store;
		/// <summary>One element: the checksum of what the operation read.</summary>
		public NativeArray<long> Result;
		public SmallListsOperation Operation;
		public int ListCount;
		public int Count;
		public int Passes;
		public int Frames;
		public uint Seed;

		public void Execute()
		{
			switch (Operation)
			{
				case SmallListsOperation.Append:
					SmallListsWorkloads.Append<TStore, T>(ref Store, ListCount, Count, Seed);
					break;
				case SmallListsOperation.Churn:
					SmallListsWorkloads.Churn<TStore, T>(ref Store, ListCount, Count, Frames, Seed);
					break;
				case SmallListsOperation.Iterate:
					Result[0] = SmallListsWorkloads.Iterate<TStore, T>(ref Store, Passes);
					break;
			}
		}
	}
}
