using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Mathematics;

namespace Saesentsessis.Collections.Benchmarks.SmallLists
{
	/// <summary>The many-small-lists workloads: random lists, an average of <see cref="AverageListLength"/> elements each.</summary>
	public static class SmallListsWorkloads
	{
		public const int AverageListLength = 8;
		public const float ChurnFraction = 0.1f;

		public static int ListCountFor(int elementCount) => math.max(1, elementCount / AverageListLength);

		public static void Append<TStore, T>(ref TStore store, int listCount, int count, uint seed)
			where TStore : struct, ISmallListsStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var local = store;
			var random = new Random(seed);
			for (var i = 0; i < count; i++)
				AppendSomewhere<TStore, T>(ref local, random.NextInt(listCount), listCount, default(T).Create(i));
		}

		public static long Iterate<TStore, T>(ref TStore store, int passes)
			where TStore : struct, ISmallListsStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var local = store;
			long sum = 0;
			for (var pass = 0; pass < passes; pass++)
				sum += local.Sum();
			return sum;
		}

		/// <summary>Frames of removals from random non-empty lists, then as many appends to random lists.</summary>
		public static void Churn<TStore, T>(ref TStore store, int listCount, int count, int frames, uint seed)
			where TStore : struct, ISmallListsStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var local = store;
			var random = new Random(seed);
			var changes = math.max(1, (int)(count * ChurnFraction));
			var nextValue = count;

			for (var frame = 0; frame < frames; frame++)
			{
				for (var i = 0; i < changes; i++)
				{
					var list = random.NextInt(listCount);
					while (local.Count(list) == 0)
						list = list + 1 == listCount ? 0 : list + 1;

					local.RemoveAt(list, random.NextInt(local.Count(list)));
				}

				for (var i = 0; i < changes; i++)
					AppendSomewhere<TStore, T>(ref local, random.NextInt(listCount), listCount, default(T).Create(nextValue++));
			}
		}

		/// <summary>Operations per churn frame: the removals and the appends.</summary>
		public static long ChurnWorkPerFrame(int count) => 2L * math.max(1, (int)(count * ChurnFraction));

		/// <summary>Appends to <paramref name="list"/>, or to the next list with room when a fixed layout is full.</summary>
		private static void AppendSomewhere<TStore, T>(ref TStore store, int list, int listCount, in T value)
			where TStore : struct, ISmallListsStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			while (store.Append(list, value) == false)
				list = list + 1 == listCount ? 0 : list + 1;
		}
	}
}
