using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Collections.Benchmarks.Stores.Unsafe
{
	/// <summary>
	/// A hand-rolled slot map on <see cref="UnsafeList{T}"/>: removed slots go on a free list and are reused, a version per
	/// slot catches stale handles, and nothing is compacted, so iteration skips the holes. Odd versions are live slots.
	/// </summary>
	[NoAlias]
	public unsafe struct UnsafeFreeListStore<T> : IBenchmarkStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		[NativeDisableUnsafePtrRestriction]
		[NoAlias]
		private UnsafeList<T>* _data;
		[NativeDisableUnsafePtrRestriction]
		[NoAlias]
		private UnsafeList<int>* _versions;
		[NativeDisableUnsafePtrRestriction]
		[NoAlias]
		private UnsafeList<int>* _free;

		public bool HasStableHandles => true;

		public void Create(int capacity, AllocatorManager.AllocatorHandle allocator)
		{
			_data = UnsafeList<T>.Create(capacity, allocator);
			_versions = UnsafeList<int>.Create(capacity, allocator);
			_free = UnsafeList<int>.Create(capacity, allocator);
		}

		public BenchmarkHandle Add(in T value)
		{
			int slot;
			if (_free->Length > 0)
			{
				slot = (*_free)[_free->Length - 1];
				_free->Length--;
				(*_data)[slot] = value;
			}
			else
			{
				slot = _data->Length;
				_data->Add(value);
				_versions->Add(0);
				// The free list never holds more slots than the data has, so it grows with the data and Remove never allocates.
				if (_free->Capacity < _data->Capacity)
					_free->SetCapacity(_data->Capacity);
			}

			var version = ++(*_versions)[slot];
			return new BenchmarkHandle(slot, version);
		}

		public void Remove(in BenchmarkHandle handle)
		{
			// Validates like the package's Remove: a stale or foreign handle is ignored.
			if ((uint)handle.Id >= (uint)_versions->Length || (*_versions)[handle.Id] != handle.Version)
				return;

			(*_versions)[handle.Id]++;
			_free->Add(handle.Id);
		}

		/// <summary>No batch removal in this container: the same as <see cref="Remove"/> for each handle.</summary>
		public unsafe void RemoveRange(BenchmarkHandle* handles, int count)
		{
			for (var i = 0; i < count; i++)
				Remove(handles[i]);
		}

		public T Get(in BenchmarkHandle handle) => (*_data)[handle.Id];

		public bool IsValid(in BenchmarkHandle handle) =>
			(uint)handle.Id < (uint)_versions->Length && (*_versions)[handle.Id] == handle.Version;

		public long Sum()
		{
			long sum = 0;
			var length = _data->Length;
			var data = _data->Ptr;
			var versions = _versions->Ptr;
			for (var i = 0; i < length; i++)
			{
				if ((versions[i] & 1) != 0)
					sum += data[i].Value;
			}

			return sum;
		}

		public void Dispose()
		{
			if (_data == null)
				return;

			UnsafeList<T>.Destroy(_data);
			UnsafeList<int>.Destroy(_versions);
			UnsafeList<int>.Destroy(_free);
			_data = null;
			_versions = null;
			_free = null;
		}
	}
}
