using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Burst;
using Unity.Collections;

namespace Saesentsessis.Collections.Benchmarks.Stores.Native
{
	/// <summary>
	/// <see cref="NativeHashMap{TKey,TValue}"/> keyed by an ever-increasing <c>int</c>: the usual way to get stable IDs
	/// from Unity's own containers.
	/// </summary>
	[NoAlias]
	public struct NativeHashMapStore<T> : IBenchmarkStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		[NoAlias]
		private NativeHashMap<int, T> _map;
		[NoAlias]
		private NativeArray<int> _nextKey;

		public bool HasStableHandles => true;

		public void Create(int capacity, AllocatorManager.AllocatorHandle allocator)
		{
			_map = new NativeHashMap<int, T>(capacity, allocator);
			_nextKey = new NativeArray<int>(1, Allocator.Persistent);
		}

		public BenchmarkHandle Add(in T value)
		{
			var key = _nextKey[0];
			_nextKey[0] = key + 1;
			_map.Add(key, value);
			return new BenchmarkHandle(key, 0);
		}

		public void Remove(in BenchmarkHandle handle) => _map.Remove(handle.Id);

		/// <summary>No batch removal in this container: the same as <see cref="Remove"/> for each handle.</summary>
		public unsafe void RemoveRange(BenchmarkHandle* handles, int count)
		{
			for (var i = 0; i < count; i++)
				Remove(handles[i]);
		}

		public T Get(in BenchmarkHandle handle)
		{
			_map.TryGetValue(handle.Id, out var value);
			return value;
		}

		public bool IsValid(in BenchmarkHandle handle) => _map.ContainsKey(handle.Id);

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
			_nextKey.Dispose();
		}
	}
}
