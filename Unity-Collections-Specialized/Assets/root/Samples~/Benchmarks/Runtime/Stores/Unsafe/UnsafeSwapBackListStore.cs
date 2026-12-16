using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Collections.Benchmarks.Stores.Unsafe
{
	/// <summary>
	/// A plain <see cref="UnsafeList{T}"/> with swap-back removal: the speed floor. It has no stable handles (a "handle"
	/// is the current dense index, which moves on every removal), so it does less work than any store above it.
	/// </summary>
	[NoAlias]
	public unsafe struct UnsafeSwapBackListStore<T> : IBenchmarkStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		[NativeDisableUnsafePtrRestriction]
		[NoAlias]
		private UnsafeList<T>* _list;

		public bool HasStableHandles => false;

		public void Create(int capacity, AllocatorManager.AllocatorHandle allocator) =>
			_list = UnsafeList<T>.Create(capacity, allocator);

		public BenchmarkHandle Add(in T value)
		{
			var index = _list->Length;
			_list->Add(value);
			return new BenchmarkHandle(index, 0);
		}

		public void Remove(in BenchmarkHandle handle) => _list->RemoveAtSwapBack(handle.Id);

		/// <summary>No batch removal in this container: the same as <see cref="Remove"/> for each handle.</summary>
		public unsafe void RemoveRange(BenchmarkHandle* handles, int count)
		{
			for (var i = 0; i < count; i++)
				Remove(handles[i]);
		}

		public T Get(in BenchmarkHandle handle) => (*_list)[handle.Id];

		public bool IsValid(in BenchmarkHandle handle) => (uint)handle.Id < (uint)_list->Length;

		public long Sum()
		{
			long sum = 0;
			var length = _list->Length;
			var data = _list->Ptr;
			for (var i = 0; i < length; i++)
				sum += data[i].Value;
			return sum;
		}

		public void Dispose()
		{
			if (_list == null)
				return;

			UnsafeList<T>.Destroy(_list);
			_list = null;
		}
	}
}
