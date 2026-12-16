using System.Collections.Generic;
using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Collections;

namespace Saesentsessis.Collections.Benchmarks.Stores.Managed
{
	/// <summary>
	/// A plain <see cref="List{T}"/> with swap-back removal: the managed speed floor. It has no stable handles (a "handle"
	/// is the current dense index, which moves on every removal).
	/// </summary>
	public struct ListSwapBackStore<T> : IBenchmarkStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		private List<T> _list;

		public bool HasStableHandles => false;

		public void Create(int capacity, AllocatorManager.AllocatorHandle allocator) =>
			_list = new List<T>(capacity);

		public BenchmarkHandle Add(in T value)
		{
			var index = _list.Count;
			_list.Add(value);
			return new BenchmarkHandle(index, 0);
		}

		public void Remove(in BenchmarkHandle handle)
		{
			var last = _list.Count - 1;
			_list[handle.Id] = _list[last];
			_list.RemoveAt(last);
		}

		/// <summary>No batch removal in this container: the same as <see cref="Remove"/> for each handle.</summary>
		public unsafe void RemoveRange(BenchmarkHandle* handles, int count)
		{
			for (var i = 0; i < count; i++)
				Remove(handles[i]);
		}

		public T Get(in BenchmarkHandle handle) => _list[handle.Id];

		public bool IsValid(in BenchmarkHandle handle) => (uint)handle.Id < (uint)_list.Count;

		public long Sum()
		{
			long sum = 0;
			var count = _list.Count;
			for (var i = 0; i < count; i++)
				sum += _list[i].Value;
			return sum;
		}

		public void Dispose() => _list = null;
	}
}
