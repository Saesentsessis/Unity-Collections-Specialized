using System;
using System.Diagnostics;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Saesentsessis.Collections
{
	/// <summary>
	/// Counts items of which two lanes changed the same property between two commits, to warn about it. In the Editor and development builds only; elsewhere the
	/// calls are left out.
	/// </summary>
	/// <remarks>
	/// For the thread that applies the commands. <c>default</c> is ready to use. One byte per item while there is something to look for.
	/// </remarks>
	public unsafe struct ChangeConflicts : IDisposable
	{
		/// <summary>
		/// Lanes from 0 to one below this can be told apart.
		/// </summary>
		public const int MaxLanes = byte.MaxValue;

		/// <summary>
		/// Per item: the lane of its last change + 1; 0 for none.
		/// </summary>
		[NativeDisableUnsafePtrRestriction] private byte* _lanes;

		private int _capacity;

		/// <summary>
		/// 0: nothing to look for.
		/// </summary>
		private int _count;

		/// <summary>
		/// Before the changes of one property.
		/// </summary>
		/// <param name="count">How many items there are.</param>
		/// <param name="lanes">Lanes with such changes; with one there is nothing to look for.</param>
		[Conditional("UNITY_EDITOR"), Conditional("DEVELOPMENT_BUILD")]
		public void Begin(int count, int lanes)
		{
			_count = lanes > 1 ? count : 0;
			if (_count <= 0)
			{
				_count = 0;
				return;
			}

			if (_count > _capacity)
			{
				Free();
				_capacity = _count <= 1 << 30 ? math.ceilpow2(_count) : _count;
				_lanes = (byte*)UnsafeUtility.Malloc(_capacity, 16, Allocator.Persistent);
			}

			UnsafeUtility.MemClear(_lanes, _count);
		}

		/// <summary>
		/// A change of item <paramref name="index"/>, recorded on <paramref name="lane"/>.
		/// </summary>
		/// <param name="conflicts">One higher if the item's last change came from another lane.</param>
		[Conditional("UNITY_EDITOR"), Conditional("DEVELOPMENT_BUILD")]
		public void Note(int index, int lane, ref int conflicts)
		{
			if (_count == 0)
				return;

			CollectionUtils.CheckIndexInRange(index, _count);
			CollectionUtils.CheckIndexInRange(lane, MaxLanes);
			var mark = (byte)(lane + 1);
			if (_lanes[index] != 0 && _lanes[index] != mark)
				conflicts++;

			_lanes[index] = mark;
		}

		public void Dispose()
		{
			Free();
			this = default;
		}

		private readonly void Free()
		{
			if (_lanes != null)
				UnsafeUtility.Free(_lanes, Allocator.Persistent);
		}
	}
}
