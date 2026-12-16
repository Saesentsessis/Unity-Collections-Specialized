using System.Collections.Generic;
using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Collections;

namespace Saesentsessis.Collections.Benchmarks.Stores.Managed
{
	/// <summary><see cref="Dictionary{TKey,TValue}"/> keyed by an ever-increasing <c>int</c>: the usual managed way to get stable IDs.</summary>
	public struct DictionaryStore<T> : IBenchmarkStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		private Dictionary<int, T> _map;
		private int _nextKey;

		public bool HasStableHandles => true;

		public void Create(int capacity, AllocatorManager.AllocatorHandle allocator)
		{
			_map = new Dictionary<int, T>(capacity);
			_nextKey = 0;
		}

		public BenchmarkHandle Add(in T value)
		{
			var key = _nextKey++;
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

		public void Dispose() => _map = null;
	}
}
