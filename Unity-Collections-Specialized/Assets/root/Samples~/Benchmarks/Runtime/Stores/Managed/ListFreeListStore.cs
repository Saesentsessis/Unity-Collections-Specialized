using System.Collections.Generic;
using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Collections;

namespace Saesentsessis.Collections.Benchmarks.Stores.Managed
{
	/// <summary>
	/// A hand-rolled managed slot map on <see cref="List{T}"/>: removed slots go on a free list and are reused, a version
	/// per slot catches stale handles, and nothing is compacted, so iteration skips the holes. Odd versions are live slots.
	/// </summary>
	public struct ListFreeListStore<T> : IBenchmarkStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		private List<T> _data;
		private List<int> _versions;
		private List<int> _free;

		public bool HasStableHandles => true;

		public void Create(int capacity, AllocatorManager.AllocatorHandle allocator)
		{
			_data = new List<T>(capacity);
			_versions = new List<int>(capacity);
			_free = new List<int>(capacity);
		}

		public BenchmarkHandle Add(in T value)
		{
			int slot;
			var freeCount = _free.Count;
			if (freeCount > 0)
			{
				slot = _free[freeCount - 1];
				_free.RemoveAt(freeCount - 1);
				_data[slot] = value;
			}
			else
			{
				slot = _data.Count;
				_data.Add(value);
				_versions.Add(0);
				// The free list never holds more slots than the data has, so it grows with the data and Remove never allocates.
				if (_free.Capacity < _data.Capacity)
					_free.Capacity = _data.Capacity;
			}

			var version = _versions[slot] + 1;
			_versions[slot] = version;
			return new BenchmarkHandle(slot, version);
		}

		public void Remove(in BenchmarkHandle handle)
		{
			// Validates like the package's Remove: a stale or foreign handle is ignored.
			if ((uint)handle.Id >= (uint)_versions.Count || _versions[handle.Id] != handle.Version)
				return;

			_versions[handle.Id] += 1;
			_free.Add(handle.Id);
		}

		/// <summary>No batch removal in this container: the same as <see cref="Remove"/> for each handle.</summary>
		public unsafe void RemoveRange(BenchmarkHandle* handles, int count)
		{
			for (var i = 0; i < count; i++)
				Remove(handles[i]);
		}

		public T Get(in BenchmarkHandle handle) => _data[handle.Id];

		public bool IsValid(in BenchmarkHandle handle) =>
			(uint)handle.Id < (uint)_versions.Count && _versions[handle.Id] == handle.Version;

		public long Sum()
		{
			long sum = 0;
			var count = _data.Count;
			for (var i = 0; i < count; i++)
			{
				if ((_versions[i] & 1) != 0)
					sum += _data[i].Value;
			}

			return sum;
		}

		public void Dispose()
		{
			_data = null;
			_versions = null;
			_free = null;
		}
	}
}
