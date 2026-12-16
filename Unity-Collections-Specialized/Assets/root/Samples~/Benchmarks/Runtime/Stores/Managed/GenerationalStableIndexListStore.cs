using System;
using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Collections;

namespace Saesentsessis.Collections.Benchmarks.Stores.Managed
{
	/// <summary>This package's managed <see cref="GenerationalStableIndexList{T}"/>: the managed list plus a change counter.</summary>
	public struct GenerationalStableIndexListStore<T> : IBenchmarkStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		private GenerationalStableIndexList<T> _list;

		public bool HasStableHandles => true;

		public void Create(int capacity, AllocatorManager.AllocatorHandle allocator) =>
			_list = new GenerationalStableIndexList<T>(capacity, allocator.ToAllocator);

		public BenchmarkHandle Add(in T value)
		{
			var handle = _list.Add(value);
			return new BenchmarkHandle(handle.Index, handle.Version);
		}

		public void Remove(in BenchmarkHandle handle) => _list.Remove(handle.Stable);

		// BenchmarkHandle and StableIndexHandle share their layout (id, version).
		public unsafe void RemoveRange(BenchmarkHandle* handles, int count) =>
			_list.RemoveRange(new ReadOnlySpan<StableIndexHandle>(handles, count));

		public T Get(in BenchmarkHandle handle) => _list[handle.Stable];

		public bool IsValid(in BenchmarkHandle handle) => _list.IsValid(handle.Stable);

		public long Sum()
		{
			long sum = 0;
			var data = _list.Data;
			for (var i = 0; i < data.Length; i++)
				sum += data[i].Value;
			return sum;
		}

		public void Dispose()
		{
			_list?.Dispose();
			_list = null;
		}
	}
}
