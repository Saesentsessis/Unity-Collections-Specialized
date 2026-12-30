using System;
using System.Runtime.InteropServices;
using System.Threading;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Collections
{
	/// <summary>
	/// A lane per thread, such as a struct of <see cref="CommandQueue{T}"/>s, made when the thread first uses it. <see cref="CommandLaneIndex"/> says which
	/// lane is whose.
	/// </summary>
	/// <remarks>
	/// Exactly one thread uses a lane at a time; a reader next to it may only call what the lane's own types allow. Lanes never move, and no two of them share
	/// a cache line. Copies of this struct are the same lanes.
	/// </remarks>
	/// <typeparam name="TLane">Starts with all bytes 0. Disposed with the lanes.</typeparam>
	public unsafe struct CommandLanes<TLane> : IDisposable where TLane : unmanaged, IDisposable
	{
		private const int LaneAlignment = 128;

		/// <summary>
		/// In front of the lanes' pointers, in the place of one.
		/// </summary>
		[StructLayout(LayoutKind.Sequential, Size = sizeof(long))]
		private struct Header
		{
			public int End;
			public int Count;
		}

		/// <summary>
		/// Per thread: its lane, or null.
		/// </summary>
		[NativeDisableUnsafePtrRestriction] private long* _lanes;

		/// <summary>
		/// Room for <see cref="CommandLaneIndex.Count"/> lanes, none of them made yet. Their memory is <see cref="Allocator.Persistent"/>, because any thread may
		/// make one.
		/// </summary>
		public static CommandLanes<TLane> Create()
		{
			var count = CommandLaneIndex.Count;
			var bytes = (long)(count + 1) * sizeof(long);
			var memory = (long*)UnsafeUtility.Malloc(bytes, 64, Allocator.Persistent);
			UnsafeUtility.MemClear(memory, bytes);
			((Header*)memory)->Count = count;
			return new CommandLanes<TLane> { _lanes = memory + 1 };
		}

		public readonly bool IsCreated => _lanes != null;

		/// <summary>
		/// Reader: no lane from here on was ever used. Mostly 1, for the owner's own lane, so there is no need to look at all of them.
		/// </summary>
		public readonly int End => Volatile.Read(ref HeaderOf(_lanes)->End);

		/// <summary>
		/// The lane of the thread that calls, made now if it is the first time.
		/// </summary>
		public readonly ref TLane this[int index]
		{
			get
			{
				CollectionUtils.CheckIndexInRange(index, HeaderOf(_lanes)->Count);
				var lane = (TLane*)_lanes[index];
				if (lane == null)
					lane = Make(index);

				return ref *lane;
			}
		}

		/// <summary>
		/// Reader: the lane, if it was ever used.
		/// </summary>
		public readonly bool TryGet(int index, out TLane* lane)
		{
			CollectionUtils.CheckIndexInRange(index, HeaderOf(_lanes)->Count);
			lane = (TLane*)Volatile.Read(ref _lanes[index]);
			return lane != null;
		}

		/// <summary>
		/// Disposes and frees every lane. No other thread uses them any more.
		/// </summary>
		public void Dispose()
		{
			if (_lanes == null)
				return;

			for (int i = 0, end = End; i < end; i++)
			{
				if (_lanes[i] == 0)
					continue;

				((TLane*)_lanes[i])->Dispose();
				UnsafeUtility.Free((void*)_lanes[i], Allocator.Persistent);
			}

			UnsafeUtility.Free(HeaderOf(_lanes), Allocator.Persistent);
			_lanes = null;
		}

		private static Header* HeaderOf(long* lanes) => (Header*)(lanes - 1);

		private readonly TLane* Make(int index)
		{
			var lane = (TLane*)UnsafeUtility.Malloc(sizeof(TLane), LaneAlignment, Allocator.Persistent);
			UnsafeUtility.MemClear(lane, sizeof(TLane));
			Volatile.Write(ref _lanes[index], (long)lane);

			var header = HeaderOf(_lanes);
			var end = Volatile.Read(ref header->End);
			while (end <= index)
			{
				var before = Interlocked.CompareExchange(ref header->End, index + 1, end);
				if (before == end)
					break;

				end = before;
			}

			return lane;
		}
	}
}
