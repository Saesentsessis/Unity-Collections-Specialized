using Saesentsessis.Collections.Benchmarks.Stores;
using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Burst;
using Unity.Mathematics;

namespace Saesentsessis.Collections.Benchmarks.Workloads
{
	/// <summary>
	/// The workloads every store runs. The same code runs inside Burst jobs (native and unsafe stores) and as plain C#
	/// (managed stores), so the tiers differ only in the store and the compiler.
	/// </summary>
	/// <remarks>
	/// <para>Stores with stable handles keep the live handles in <c>handles</c> and pick random ones from it; the swap-back
	/// list has no stable handles, so it picks random dense indices instead. Keeping that handle list costs the stable
	/// stores a little extra work the floor doesn't do, which only makes their numbers conservative.</para>
	/// <para>Kept out of the measurement (checked in the generated assembly): each workload runs on a local copy of the
	/// store (its state is behind pointers, so the copy is the same store), so its pointers stay in registers instead of
	/// being reloaded through the <c>ref</c> after every write; the handle arrays are raw <c>[NoAlias]</c> pointers, so
	/// the Editor's safety checks don't add bounds checks to the harness itself.</para>
	/// </remarks>
	public static unsafe class BenchmarkWorkloads
	{
		public const float ChurnFraction = 0.1f;

		/// <summary>The batch size of <see cref="BenchmarkOperation.RemoveRangeTenth"/>.</summary>
		public static int TenthOf(int count) => math.max(1, count / 10);

		public static void Fill<TStore, T>(ref TStore store, [NoAlias] BenchmarkHandle* handles, int count)
			where TStore : struct, IBenchmarkStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var local = store;
			for (var i = 0; i < count; i++)
				handles[i] = local.Add(default(T).Create(i));
			store = local;
		}

		/// <summary>
		/// Removes a random half of the <paramref name="count"/> filled elements, then fills <paramref name="lookups"/> with
		/// handles picked at random from all of them, so about half are stale and the order is shuffled.
		/// </summary>
		/// <returns>How many of <paramref name="lookups"/> are live: what <see cref="Validate{TStore,T}"/> must count.</returns>
		public static long PrepareValidation<TStore, T>(ref TStore store, [NoAlias] BenchmarkHandle* handles,
			[NoAlias] BenchmarkHandle* lookups, int lookupCount, int count, uint seed)
			where TStore : struct, IBenchmarkStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			PrepareRemoval(handles, count, true, seed);
			var stale = count / 2;
			var local = store;
			for (var i = 0; i < stale; i++)
				local.Remove(handles[i]);
			store = local;

			var random = new Random(seed ^ 0x5BD1E995u);
			long live = 0;
			for (var i = 0; i < lookupCount; i++)
			{
				var index = random.NextInt(count);
				lookups[i] = handles[index];
				if (index >= stale)
					live++;
			}

			return live;
		}

		/// <summary>Counts the live handles in <paramref name="lookups"/> with the store's <c>IsValid</c>.</summary>
		public static long Validate<TStore, T>(ref TStore store, [NoAlias] BenchmarkHandle* lookups, int lookupCount)
			where TStore : struct, IBenchmarkStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var local = store;
			long live = 0;
			for (var i = 0; i < lookupCount; i++)
				live += local.IsValid(lookups[i]) ? 1 : 0;
			return live;
		}

		public static void Add<TStore, T>(ref TStore store, int count)
			where TStore : struct, IBenchmarkStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var local = store;
			for (var i = 0; i < count; i++)
				local.Add(default(T).Create(i));
			store = local;
		}

		public static void PrepareRemoval([NoAlias] BenchmarkHandle* handles, int count, bool stableHandles, uint seed)
		{
			var random = new Random(seed);
			if (stableHandles)
			{
				for (var i = count - 1; i > 0; i--)
				{
					var j = random.NextInt(i + 1);
					var swapped = handles[i];
					handles[i] = handles[j];
					handles[j] = swapped;
				}

				return;
			}

			// Dense indices: the i-th removal picks among the count - i elements still there.
			for (var i = 0; i < count; i++)
				handles[i] = new BenchmarkHandle(random.NextInt(count - i), 0);
		}

		public static void Remove<TStore, T>(ref TStore store, [NoAlias] BenchmarkHandle* order, int count)
			where TStore : struct, IBenchmarkStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var local = store;
			for (var i = 0; i < count; i++)
				local.Remove(order[i]);
			store = local;
		}

		/// <summary><see cref="Remove{TStore,T}"/> in one call: the order handed to the store's batch removal.</summary>
		public static void RemoveRange<TStore, T>(ref TStore store, [NoAlias] BenchmarkHandle* order, int count)
			where TStore : struct, IBenchmarkStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var local = store;
			local.RemoveRange(order, count);
			store = local;
		}

		public static void PrepareLookups([NoAlias] BenchmarkHandle* handles, [NoAlias] BenchmarkHandle* lookups,
			int lookupCount, int count, bool stableHandles, uint seed)
		{
			var random = new Random(seed);
			for (var i = 0; i < lookupCount; i++)
			{
				var index = random.NextInt(count);
				lookups[i] = stableHandles ? handles[index] : new BenchmarkHandle(index, 0);
			}
		}

		public static long Lookup<TStore, T>(ref TStore store, [NoAlias] BenchmarkHandle* lookups, int lookupCount)
			where TStore : struct, IBenchmarkStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var local = store;
			long sum = 0;
			for (var i = 0; i < lookupCount; i++)
				sum += local.Get(lookups[i]).Value;
			return sum;
		}

		public static long Iterate<TStore, T>(ref TStore store, int passes)
			where TStore : struct, IBenchmarkStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var local = store;
			long sum = 0;
			for (var pass = 0; pass < passes; pass++)
				sum += local.Sum();
			return sum;
		}

		/// <summary>Runs <paramref name="frames"/> churn frames on a store filled with <paramref name="count"/> elements.</summary>
		public static long Churn<TStore, T>(ref TStore store, [NoAlias] BenchmarkHandle* handles, int count, int frames,
			uint seed)
			where TStore : struct, IBenchmarkStore<T>
			where T : unmanaged, IBenchmarkValue<T>
		{
			var local = store;
			var random = new Random(seed);
			var stable = local.HasStableHandles;
			var changes = math.max(1, (int)(count * ChurnFraction));
			var live = count;
			var nextValue = count;
			long sum = 0;

			for (var frame = 0; frame < frames; frame++)
			{
				for (var i = 0; i < changes; i++)
				{
					var index = random.NextInt(live);
					if (stable)
					{
						local.Remove(handles[index]);
						handles[index] = handles[live - 1];
					}
					else
						local.Remove(new BenchmarkHandle(index, 0));

					live--;
				}

				for (var i = 0; i < changes; i++)
				{
					var handle = local.Add(default(T).Create(nextValue++));
					if (stable)
						handles[live] = handle;
					live++;
				}

				for (var i = 0; i < changes; i++)
				{
					var index = random.NextInt(live);
					sum += local.Get(stable ? handles[index] : new BenchmarkHandle(index, 0)).Value;
				}

				sum += local.Sum();
			}

			store = local;
			return sum;
		}
	}
}
