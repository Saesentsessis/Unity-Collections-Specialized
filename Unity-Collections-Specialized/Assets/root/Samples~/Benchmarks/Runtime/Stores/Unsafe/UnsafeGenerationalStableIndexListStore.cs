using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Collections.Benchmarks.Stores.Unsafe
{
	/// <summary>This package's <see cref="UnsafeGenerationalStableIndexList{T}"/>: the stable-index list plus a change counter.</summary>
	[NoAlias]
	public unsafe struct UnsafeGenerationalStableIndexListStore<T> : IBenchmarkStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		[NativeDisableUnsafePtrRestriction]
		[NoAlias]
		private UnsafeGenerationalStableIndexList<T>* _list;

		public bool HasStableHandles => true;

		public void Create(int capacity, AllocatorManager.AllocatorHandle allocator) =>
			_list = UnsafeBox.Allocate(new UnsafeGenerationalStableIndexList<T>(capacity, allocator));

		public BenchmarkHandle Add(in T value)
		{
			var handle = _list->Add(value);
			return new BenchmarkHandle(handle.Index, handle.Version);
		}

		public void Remove(in BenchmarkHandle handle) => _list->Remove(handle.Stable);

		// BenchmarkHandle and StableIndexHandle share their layout (id, version).
		public void RemoveRange(BenchmarkHandle* handles, int count) => _list->RemoveRange((StableIndexHandle*)handles, count);

		public T Get(in BenchmarkHandle handle) => _list->ElementAt(handle.Stable);

		public bool IsValid(in BenchmarkHandle handle) => _list->IsValid(handle.Stable);

		public long Sum()
		{
			long sum = 0;
			var length = _list->Length;
			for (var i = 0; i < length; i++)
				sum += _list->ElementAt(i).Value;
			return sum;
		}

		public void Dispose()
		{
			if (_list == null)
				return;

			_list->Dispose();
			UnsafeBox.Free(_list);
			_list = null;
		}
	}
}
