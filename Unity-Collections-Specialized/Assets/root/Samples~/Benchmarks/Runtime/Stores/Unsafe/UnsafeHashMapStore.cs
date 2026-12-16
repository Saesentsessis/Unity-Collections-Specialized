using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Collections.Benchmarks.Stores.Unsafe
{
	/// <summary>
	/// <see cref="UnsafeHashMap{TKey,TValue}"/> keyed by an ever-increasing <c>int</c>: the usual way to get stable IDs
	/// from Unity's own containers.
	/// </summary>
	[NoAlias]
	public unsafe struct UnsafeHashMapStore<T> : IBenchmarkStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		[NativeDisableUnsafePtrRestriction]
		[NoAlias]
		private UnsafeHashMap<int, T>* _map;
		[NativeDisableUnsafePtrRestriction]
		[NoAlias]
		private int* _nextKey;

		public bool HasStableHandles => true;

		public void Create(int capacity, AllocatorManager.AllocatorHandle allocator)
		{
			_map = UnsafeBox.Allocate(new UnsafeHashMap<int, T>(capacity, allocator));
			_nextKey = UnsafeBox.Allocate(0);
		}

		public BenchmarkHandle Add(in T value)
		{
			var key = (*_nextKey)++;
			_map->Add(key, value);
			return new BenchmarkHandle(key, 0);
		}

		public void Remove(in BenchmarkHandle handle) => _map->Remove(handle.Id);

		/// <summary>No batch removal in this container: the same as <see cref="Remove"/> for each handle.</summary>
		public unsafe void RemoveRange(BenchmarkHandle* handles, int count)
		{
			for (var i = 0; i < count; i++)
				Remove(handles[i]);
		}

		public T Get(in BenchmarkHandle handle)
		{
			_map->TryGetValue(handle.Id, out var value);
			return value;
		}

		public bool IsValid(in BenchmarkHandle handle) => _map->ContainsKey(handle.Id);

		public long Sum()
		{
			long sum = 0;
			foreach (var pair in *_map)
				sum += pair.Value.Value;
			return sum;
		}

		public void Dispose()
		{
			if (_map == null)
				return;

			_map->Dispose();
			UnsafeBox.Free(_map);
			UnsafeBox.Free(_nextKey);
			_map = null;
			_nextKey = null;
		}
	}
}
