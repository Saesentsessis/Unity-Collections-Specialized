using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Collections.Benchmarks.SmallLists
{
	/// <summary>
	/// <see cref="NativeParallelMultiHashMap{TKey,TValue}"/> keyed by list: Unity's usual tool for "many small lists".
	/// Removing the i-th element of a list walks that key's values up to it.
	/// </summary>
	[NoAlias]
	public struct MultiHashMapListsStore<T> : ISmallListsStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		[NoAlias]
		private NativeParallelMultiHashMap<int, T> _map;
		[NoAlias]
		private NativeArray<int> _counts;

		public void Create(int listCount, int elementHint, AllocatorManager.AllocatorHandle allocator)
		{
			_map = new NativeParallelMultiHashMap<int, T>(elementHint, allocator);
			_counts = CollectionHelper.CreateNativeArray<int>(listCount, allocator);
		}

		public bool Append(int list, in T value)
		{
			_map.Add(list, value);
			_counts[list] += 1;
			return true;
		}

		public void RemoveAt(int list, int index)
		{
			_map.TryGetFirstValue(list, out _, out var iterator);
			for (var i = 0; i < index; i++)
				_map.TryGetNextValue(out _, ref iterator);

			_map.Remove(iterator);
			_counts[list] -= 1;
		}

		public int Count(int list) => _counts[list];

		public long Sum()
		{
			long sum = 0;
			foreach (var pair in _map)
				sum += pair.Value.Value;
			return sum;
		}

		public void Dispose()
		{
			if (_map.IsCreated == false)
				return;

			_map.Dispose();
			CollectionHelper.Dispose(_counts);
		}
	}
}
