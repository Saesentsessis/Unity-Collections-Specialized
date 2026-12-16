using System;
using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Burst;
using Unity.Collections;

namespace Saesentsessis.Collections.Benchmarks.Stores.Native
{
	/// <summary>This package's <see cref="NativeGenerationalStableIndexList{T}"/>: the native list plus a change counter.</summary>
	[NoAlias]
	public struct NativeGenerationalStableIndexListStore<T> : IBenchmarkStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		[NoAlias]
		private NativeGenerationalStableIndexList<T> _list;

		public bool HasStableHandles => true;

		public void Create(int capacity, AllocatorManager.AllocatorHandle allocator) =>
			_list = new NativeGenerationalStableIndexList<T>(capacity, allocator.ToAllocator);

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
			var span = _list.AsReadOnlySpan();
			for (var i = 0; i < span.Length; i++)
				sum += span[i].Value;
			return sum;
		}

		public void Dispose()
		{
			if (_list.IsCreated)
				_list.Dispose();
		}
	}
}
