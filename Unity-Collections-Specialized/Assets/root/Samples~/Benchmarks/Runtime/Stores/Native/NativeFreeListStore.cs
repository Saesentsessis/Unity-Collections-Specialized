using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Collections.Benchmarks.Stores.Native
{
	/// <summary>
	/// A hand-rolled slot map on <see cref="NativeList{T}"/>: removed slots go on a free list and are reused, a version per
	/// slot catches stale handles, and nothing is compacted, so iteration skips the holes. Odd versions are live slots.
	/// </summary>
	[NoAlias]
	public struct NativeFreeListStore<T> : IBenchmarkStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		[NoAlias]
		private NativeList<T> _data;
		[NoAlias]
		private NativeList<int> _versions;
		[NoAlias]
		private NativeList<int> _free;

		public bool HasStableHandles => true;

		public void Create(int capacity, AllocatorManager.AllocatorHandle allocator)
		{
			_data = new NativeList<T>(capacity, allocator);
			_versions = new NativeList<int>(capacity, allocator);
			_free = new NativeList<int>(capacity, allocator);
		}

		public BenchmarkHandle Add(in T value)
		{
			int slot;
			if (_free.Length > 0)
			{
				slot = _free[_free.Length - 1];
				_free.Length--;
				_data[slot] = value;
			}
			else
			{
				slot = _data.Length;
				_data.Add(value);
				_versions.Add(0);
				// The free list never holds more slots than the data has, so it grows with the data and Remove never allocates.
				if (_free.Capacity < _data.Capacity)
					_free.SetCapacity(_data.Capacity);
			}

			var version = _versions[slot] + 1;
			_versions[slot] = version;
			return new BenchmarkHandle(slot, version);
		}

		public void Remove(in BenchmarkHandle handle)
		{
			// Validates like the package's Remove: a stale or foreign handle is ignored.
			if ((uint)handle.Id >= (uint)_versions.Length || _versions[handle.Id] != handle.Version)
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
			(uint)handle.Id < (uint)_versions.Length && _versions[handle.Id] == handle.Version;

		public unsafe long Sum()
		{
			long sum = 0;
			var length = _data.Length;
			var data = (T*)_data.GetUnsafeReadOnlyPtr();
			var versions = (int*)_versions.GetUnsafeReadOnlyPtr();
			for (var i = 0; i < length; i++)
			{
				if ((versions[i] & 1) != 0)
					sum += data[i].Value;
			}

			return sum;
		}

		public void Dispose()
		{
			if (_data.IsCreated == false)
				return;

			_data.Dispose();
			_versions.Dispose();
			_free.Dispose();
		}
	}
}
