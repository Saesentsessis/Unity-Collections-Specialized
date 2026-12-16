using System;
using AOT;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Collections.Benchmarks.Runner
{
	/// <summary>
	/// A custom allocator that forwards every request to <see cref="Allocator.Persistent"/> and counts the bytes it holds.
	/// The memory measurement creates every store with it, so the count covers all of a container's own allocations
	/// (buckets, slot tables, headers, free lists) without knowing how the container lays out its memory.
	/// </summary>
	/// <remarks>
	/// A free doesn't always say how large the block was (<c>AllocatorManager.Free(handle, pointer)</c> passes no size), so
	/// the size of every live block is kept by address. Not thread-safe: the measurement fills stores on the main thread.
	/// Counts requested bytes; the backing allocator's own headers and alignment padding are not included.
	/// </remarks>
	[BurstCompile]
	public unsafe struct CountingAllocator : AllocatorManager.IAllocator
	{
		[BurstCompile]
		[MonoPInvokeCallback(typeof(AllocatorManager.TryFunction))]
		public static int AllocatorFunction(IntPtr allocator, ref AllocatorManager.Block block) =>
			((CountingAllocator*)allocator)->Try(ref block);

		private AllocatorManager.AllocatorHandle _handle;
		private UnsafeHashMap<long, long> _blockBytes;
		private long _liveBytes;

		public AllocatorManager.TryFunction Function => AllocatorFunction;

		public AllocatorManager.AllocatorHandle Handle
		{
			get => _handle;
			set => _handle = value;
		}

		public Allocator ToAllocator => _handle.ToAllocator;

		public bool IsCustomAllocator => _handle.IsCustomAllocator;

		public bool IsAutoDispose => false;

		/// <summary>The bytes of every block allocated through this allocator and not yet freed.</summary>
		public long LiveBytes => _liveBytes;

		/// <summary>The blocks allocated through this allocator and not yet freed.</summary>
		public int LiveBlocks => _blockBytes.Count;

		public void Initialize()
		{
			_blockBytes = new UnsafeHashMap<long, long>(1024, Allocator.Persistent);
			_liveBytes = 0;
		}

		/// <summary>
		/// Allocates, frees or reallocates through <see cref="Allocator.Persistent"/>, then books the change: the old block
		/// (if any) leaves the count, the new one (if any) joins it.
		/// </summary>
		public int Try(ref AllocatorManager.Block block)
		{
			var oldPointer = (long)block.Range.Pointer;
			var requestedBy = block.Range.Allocator;
			block.Range.Allocator = Allocator.Persistent;
			var error = AllocatorManager.Try(ref block);
			block.Range.Allocator = requestedBy;
			if (error != 0)
				return error;

			if (oldPointer != 0 && _blockBytes.TryGetValue(oldPointer, out var oldBytes))
			{
				_blockBytes.Remove(oldPointer);
				_liveBytes -= oldBytes;
			}

			var newPointer = (long)block.Range.Pointer;
			if (newPointer != 0)
			{
				_blockBytes[newPointer] = block.Bytes;
				_liveBytes += block.Bytes;
			}

			return 0;
		}

		public void Dispose()
		{
			if (_blockBytes.IsCreated)
				_blockBytes.Dispose();

			_handle.Dispose();
		}
	}
}
