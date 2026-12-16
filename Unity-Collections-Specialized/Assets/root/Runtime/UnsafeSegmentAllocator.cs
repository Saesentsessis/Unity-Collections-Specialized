using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;

namespace Saesentsessis.Collections
{
	[BurstCompile(DisableSafetyChecks = true)]
	public unsafe struct UnsafeSegmentAllocatorDisposeJob : IJob
	{
		[NativeDisableUnsafePtrRestriction]
		public void* Buffer;

		[NativeDisableUnsafePtrRestriction]
		public void* Meta;

		public AllocatorManager.AllocatorHandle Allocator;

		public void Execute()
		{
			AllocatorManager.Free(Allocator, Buffer);
			AllocatorManager.Free(Allocator, Meta);
		}
	}

	/// <summary>
	/// One buffer of <typeparamref name="T"/> that hands out (rents) power-of-two blocks of it, <see cref="Segment"/>s,
	/// instead of one allocation per small array: many short, growing lists (users of an object, children, adjacency)
	/// share one allocation and one free pool.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A buddy allocator: a segment of order k holds 2^k elements and starts at a multiple of 2^k. Renting takes the
	/// smallest free block that fits and splits it in halves down to the requested order; returning merges the block
	/// with its buddy (the other half of their parent) while that buddy is free and whole, so freed space coalesces
	/// back into large blocks. Both are O(log capacity) at worst, O(1) when a block of the exact order is free. When no
	/// free block is large enough, the buffer doubles (its new half is one free block, merged with the old half if that
	/// is all free); segments are offsets, so they survive the move.
	/// </para>
	/// <para>
	/// Free blocks are kept in one doubly linked list per order, threaded through the free blocks themselves (two ints
	/// in their first 8 bytes), so the only bookkeeping is one byte per smallest block. Blocks are therefore at least
	/// 8 bytes: <see cref="MinOrder"/> is 0 for elements of 8 bytes or more, 1 for 4-byte elements, and so on.
	/// </para>
	/// <para>
	/// Like the other unsafe containers it has no safety handle: copies of the struct share the buffer but not its
	/// bookkeeping after a growth, so keep one instance (a field passed by <c>ref</c>).
	/// </para>
	/// </remarks>
	[NoAlias]
	public unsafe struct UnsafeSegmentAllocator<T> : INativeDisposable where T : unmanaged
	{
		/// <summary>
		/// Largest order: a segment and the buffer hold at most 2^30 elements.
		/// </summary>
		public const int MaxOrder = 30;

		private const int NoBlock = -1;

		/// <summary>
		/// The elements; free blocks hold their list links instead.
		/// </summary>
		[NativeDisableUnsafePtrRestriction]
		[NoAlias]
		private T* m_buffer;

		/// <summary>
		/// [MaxOrder + 1 free list heads (offsets, -1 for none)][one byte per smallest block: the order + 1 of the free
		/// block starting there, 0 when none starts there].
		/// </summary>
		[NativeDisableUnsafePtrRestriction]
		[NoAlias]
		private int* m_meta;

		private int m_capacity;
		private int m_capacityOrder;
		private int m_minOrder;
		private int m_rentedLength;

		/// <summary>
		/// Bit <c>order</c> set while that order's free list is not empty, so <see cref="FindFreeOrder"/> is one bit scan
		/// instead of a walk over the heads.
		/// </summary>
		private uint m_freeOrders;

		private AllocatorManager.AllocatorHandle m_allocator;

		/// <param name="initialCapacity">Elements to allocate at first, rounded up to a power of two (and to at least
		/// one smallest block).</param>
		public UnsafeSegmentAllocator(int initialCapacity, AllocatorManager.AllocatorHandle allocator)
		{
			m_buffer = null;
			m_meta = null;
			m_allocator = allocator;
			m_rentedLength = 0;
			m_freeOrders = 0;
			m_minOrder = MinOrderFor(sizeof(T));

			CheckLength(initialCapacity);
			m_capacityOrder = math.max(m_minOrder, math.ceillog2(math.max(initialCapacity, 1)));
			m_capacity = 1 << m_capacityOrder;

			m_buffer = (T*)AllocatorManager.Allocate(allocator, sizeof(T), UnsafeUtility.AlignOf<T>(), m_capacity);
			m_meta = (int*)AllocatorManager.Allocate(allocator, 1, UnsafeUtility.AlignOf<int>(), MetaBytes(m_capacity, m_minOrder));
			Reset();
		}

		/// <summary>
		/// Smallest segment order: blocks are at least 8 bytes, the size of a free block's list links.
		/// </summary>
		public readonly int MinOrder
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => m_minOrder;
		}

		/// <summary>
		/// Elements in the buffer (a power of two).
		/// </summary>
		public readonly int Capacity
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => m_capacity;
		}

		/// <summary>
		/// Elements in rented segments (their full power-of-two lengths).
		/// </summary>
		public readonly int RentedLength
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => m_rentedLength;
		}

		public readonly bool IsCreated
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => m_buffer != null;
		}

		public readonly AllocatorManager.AllocatorHandle Allocator => m_allocator;

		/// <summary>
		/// The order of the smallest segment holding <paramref name="length"/> elements.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public readonly int OrderFor(int length) => math.max(m_minOrder, math.ceillog2(math.max(length, 1)));

		/// <summary>
		/// Rents a segment of at least <paramref name="length"/> elements (rounded up to a power of two, at least
		/// 2^<see cref="MinOrder"/>). Its content is undefined. Grows the buffer when no free block is large enough.
		/// </summary>
		public Segment Rent(int length)
		{
			CheckCreated();
			CheckLength(length);
			var order = OrderFor(length);

			var found = FindFreeOrder(order);
			while (found < 0)
			{
				Grow();
				found = FindFreeOrder(order);
			}

			var offset = Heads[found];
			RemoveFree(offset, found);

			// Split down to the requested order; the upper halves stay free.
			while (found > order)
			{
				found--;
				PushFree(offset + (1 << found), found);
			}

			m_rentedLength += 1 << order;
			return new Segment(offset, order);
		}

		/// <summary>
		/// Gives <paramref name="segment"/> back; it merges with its free buddies. Returning <see cref="Segment.Null"/> does
		/// nothing.
		/// </summary>
		public void Return(Segment segment)
		{
			if (segment.IsNull)
				return;

			CheckCreated();
			CheckRented(segment);
			m_rentedLength -= segment.Length;
			Free(segment.Offset, segment.Order);
		}

		/// <summary>
		/// Makes <paramref name="segment"/> hold at least <paramref name="length"/> elements, keeping its content (the
		/// first <c>segment.Length</c> elements). Grows in place while the segment is the lower half of a free buddy;
		/// otherwise rents a larger segment, copies and returns the old one. A null segment is rented; a segment already
		/// long enough is kept.
		/// </summary>
		/// <returns>Whether the segment changed.</returns>
		public bool Resize(ref Segment segment, int length)
		{
			if (segment.IsNull)
			{
				segment = Rent(length);
				return true;
			}

			CheckCreated();
			CheckRented(segment);
			CheckLength(length);
			var order = OrderFor(length);
			if (order <= segment.Order)
				return false;

			// In place: absorb free upper buddies of matching order.
			var offset = segment.Offset;
			var grown = segment.Order;
			while (grown < order && (offset & (1 << grown)) == 0 && grown < m_capacityOrder && IsFreeBlock(offset + (1 << grown), grown))
			{
				RemoveFree(offset + (1 << grown), grown);
				m_rentedLength += 1 << grown;
				grown++;
			}

			if (grown == order)
			{
				segment = new Segment(offset, order);
				return true;
			}

			// Elsewhere: the copy keeps the original content only. Renting may move the buffer: offsets, not pointers.
			var copyLength = segment.Length;
			var larger = Rent(length);
			UnsafeUtility.MemCpy(m_buffer + larger.Offset, m_buffer + offset, (long)copyLength * sizeof(T));
			m_rentedLength -= 1 << grown;
			Free(offset, grown);
			segment = larger;
			return true;
		}

		/// <summary>
		/// The element at <paramref name="index"/> of <paramref name="segment"/>.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public readonly ref T ElementAt(in Segment segment, int index)
		{
			CheckInBuffer(segment);
			CollectionUtils.CheckIndexInRange(index, segment.Length);
			return ref m_buffer[segment.Offset + index];
		}

		/// <summary>
		/// The first element of <paramref name="segment"/>; valid until the buffer grows (the next <see cref="Rent"/> or
		/// <see cref="Resize"/>).
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public readonly T* GetUnsafePtr(in Segment segment)
		{
			CheckInBuffer(segment);
			return m_buffer + segment.Offset;
		}

		/// <summary>
		/// The elements of <paramref name="segment"/>; valid until the buffer grows.
		/// </summary>
		public readonly Span<T> AsSpan(in Segment segment)
		{
			CheckInBuffer(segment);
			return new Span<T>(m_buffer + segment.Offset, segment.Length);
		}

		/// <summary>
		/// Returns every segment at once (those held elsewhere become invalid); the capacity stays.
		/// </summary>
		public void Clear()
		{
			CheckCreated();
			Reset();
		}

		/// <summary>
		/// Releases the buffer and bookkeeping. Every segment becomes invalid.
		/// </summary>
		public void Dispose()
		{
			if (IsCreated == false)
				return;

			if (CollectionUtils.ShouldDeallocate(m_allocator))
			{
				AllocatorManager.Free(m_allocator, m_buffer);
				AllocatorManager.Free(m_allocator, m_meta);
				m_allocator = AllocatorManager.Invalid;
			}

			ForgetMemory();
		}

		public JobHandle Dispose(JobHandle inputDeps)
		{
			if (IsCreated == false)
				return inputDeps;

			if (CollectionUtils.ShouldDeallocate(m_allocator))
			{
				var jobHandle = new UnsafeSegmentAllocatorDisposeJob
				{
					Buffer = m_buffer,
					Meta = m_meta,
					Allocator = m_allocator
				}.Schedule(inputDeps);

				m_allocator = AllocatorManager.Invalid;
				ForgetMemory();
				return jobHandle;
			}

			ForgetMemory();
			return inputDeps;
		}

		private static int MinOrderFor(int elementSize) => math.ceillog2((8 + elementSize - 1) / elementSize);

		private static int MetaBytes(int capacity, int minOrder) => (MaxOrder + 1) * sizeof(int) + (capacity >> minOrder);

		private readonly int* Heads
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => m_meta;
		}

		/// <summary>
		/// Per smallest block: order + 1 of the free block starting there, else 0.
		/// </summary>
		private readonly byte* States
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => (byte*)(m_meta + MaxOrder + 1);
		}

		private void ForgetMemory()
		{
			m_buffer = null;
			m_meta = null;
			m_capacity = 0;
			m_capacityOrder = 0;
			m_rentedLength = 0;
			m_freeOrders = 0;
		}

		/// <summary>
		/// Everything free: one block of the whole buffer.
		/// </summary>
		private void Reset()
		{
			for (var order = 0; order <= MaxOrder; order++)
				Heads[order] = NoBlock;

			UnsafeUtility.MemClear(States, m_capacity >> m_minOrder);
			m_rentedLength = 0;
			m_freeOrders = 0;
			PushFree(0, m_capacityOrder);
		}

		private readonly int FindFreeOrder(int order)
		{
			var candidates = m_freeOrders & (~0u << order);
			return candidates == 0 ? NoBlock : math.tzcnt(candidates);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private readonly bool IsFreeBlock(int offset, int order) => States[offset >> m_minOrder] == order + 1;

		/// <summary>
		/// Frees the block, merging it with its buddy while that buddy is a free block of the same order.
		/// </summary>
		private void Free(int offset, int order)
		{
			while (order < m_capacityOrder)
			{
				var buddy = offset ^ (1 << order);
				if (IsFreeBlock(buddy, order) == false)
					break;

				RemoveFree(buddy, order);
				offset &= ~(1 << order);
				order++;
			}

			PushFree(offset, order);
		}

		/// <summary>
		/// Doubles the buffer: the new upper half is one free block (merged with the old buffer if all of it is free).
		/// </summary>
		private void Grow()
		{
			if (m_capacityOrder >= MaxOrder)
				throw new InvalidOperationException($"UnsafeSegmentAllocator can't grow past 2^{MaxOrder} elements.");

			var oldCapacity = m_capacity;
			var oldOrder = m_capacityOrder;
			var newCapacity = oldCapacity << 1;

			var buffer = (T*)AllocatorManager.Allocate(m_allocator, sizeof(T), UnsafeUtility.AlignOf<T>(), newCapacity);
			UnsafeUtility.MemCpy(buffer, m_buffer, (long)oldCapacity * sizeof(T));
			var meta = (int*)AllocatorManager.Allocate(m_allocator, 1, UnsafeUtility.AlignOf<int>(), MetaBytes(newCapacity, m_minOrder));
			var oldMetaBytes = MetaBytes(oldCapacity, m_minOrder);
			UnsafeUtility.MemCpy(meta, m_meta, oldMetaBytes);
			UnsafeUtility.MemClear((byte*)meta + oldMetaBytes, MetaBytes(newCapacity, m_minOrder) - oldMetaBytes);

			if (CollectionUtils.ShouldDeallocate(m_allocator))
			{
				AllocatorManager.Free(m_allocator, m_buffer);
				AllocatorManager.Free(m_allocator, m_meta);
			}

			m_buffer = buffer;
			m_meta = meta;
			m_capacity = newCapacity;
			m_capacityOrder = oldOrder + 1;
			Free(oldCapacity, oldOrder);
		}

		private void PushFree(int offset, int order)
		{
			var head = Heads[order];
			SetLinks(offset, NoBlock, head);
			if (head != NoBlock)
				SetPrevious(head, offset);

			Heads[order] = offset;
			m_freeOrders |= 1u << order;
			States[offset >> m_minOrder] = (byte)(order + 1);
		}

		private void RemoveFree(int offset, int order)
		{
			GetLinks(offset, out var previous, out var next);
			if (previous != NoBlock)
			{
				SetNext(previous, next);
			}
			else
			{
				Heads[order] = next;
				if (next == NoBlock)
					m_freeOrders &= ~(1u << order);
			}

			if (next != NoBlock)
				SetPrevious(next, previous);

			States[offset >> m_minOrder] = 0;
		}

		// A free block's first 8 bytes: previous and next free block of its order. Read and written unaligned (an
		// element of odd size can place a block at any byte).

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private readonly void GetLinks(int offset, out int previous, out int next)
		{
			var links = (byte*)(m_buffer + offset);
			previous = UnsafeUtility.ReadArrayElement<int>(links, 0);
			next = UnsafeUtility.ReadArrayElement<int>(links, 1);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private readonly void SetLinks(int offset, int previous, int next)
		{
			var links = (byte*)(m_buffer + offset);
			UnsafeUtility.WriteArrayElement(links, 0, previous);
			UnsafeUtility.WriteArrayElement(links, 1, next);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private readonly void SetPrevious(int offset, int previous) => UnsafeUtility.WriteArrayElement((byte*)(m_buffer + offset), 0, previous);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private readonly void SetNext(int offset, int next) => UnsafeUtility.WriteArrayElement((byte*)(m_buffer + offset), 1, next);

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		private readonly void CheckCreated()
		{
			if (m_buffer == null)
				throw new InvalidOperationException("UnsafeSegmentAllocator has yet to be created or has been disposed.");
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		private static void CheckLength(int length)
		{
			if (length < 0 || length > 1 << MaxOrder)
				throw new ArgumentOutOfRangeException(nameof(length), length, $"A segment holds 0 to 2^{MaxOrder} elements.");
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		private readonly void CheckInBuffer(in Segment segment)
		{
			if (segment.IsNull || segment.Order < m_minOrder || segment.Offset < 0 || (segment.Offset & ((1 << segment.Order) - 1)) != 0 ||
			    (long)segment.Offset + segment.Length > m_capacity)
				throw new ArgumentException($"{segment} isn't a segment of this allocator (capacity {m_capacity}).", nameof(segment));
		}

		/// <summary>
		/// The segment lies in the buffer and isn't free (a double return or a segment of another allocator).
		/// </summary>
		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		private readonly void CheckRented(in Segment segment)
		{
			CheckInBuffer(segment);
			if (States[segment.Offset >> m_minOrder] != 0)
				throw new ArgumentException($"{segment} is free: returned twice, or not rented from this allocator.", nameof(segment));
		}
	}
}
