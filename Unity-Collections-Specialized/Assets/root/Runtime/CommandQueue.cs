using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Saesentsessis.Collections
{
	/// <summary>
	/// A growing queue between one writing thread and one reading thread. Neither ever waits for the other: items stay where they were
	/// written, and the reader only sees finished ones.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The writer calls <see cref="Write"/>, or <see cref="BeginWrite"/> and <see cref="EndWrite"/>. The reader calls <see cref="Snapshot"/>, then
	/// <see cref="TryRead(out T*, out int)"/> until it returns false, then <see cref="Recycle"/>. Both sides may change threads if something else puts the
	/// calls in order.
	/// </para>
	/// <para>
	/// <c>default</c> is an empty queue and holds no memory. Always use a queue where it lies: two copies don't see each other's items. It takes one
	/// cache line, and so does the head of every chunk, so queues in a row and their items don't slow each other's threads down.
	/// </para>
	/// <para>
	/// For Burst use a struct of your own as <typeparamref name="T"/>, not a tuple: Burst 2.0 (Unity 6000.7) reports BC1045 (auto layout) for those.
	/// </para>
	/// </remarks>
	[StructLayout(LayoutKind.Sequential, Size = CacheLine)]
	public unsafe struct CommandQueue<T> : IDisposable where T : unmanaged
	{
		private const int CacheLine = 64;
		private const int FirstCapacity = 64;
		private const int MaxCapacity = 4096;

		/// <summary>
		/// Unused chunks are freed after this many <see cref="Recycle"/> calls in a row without an item.
		/// </summary>
		public const int IdleLimit = 600;

		private struct Chunk
		{
			public Chunk* Next;
			public int Capacity;

			public static T* Items(Chunk* chunk) => (T*)((byte*)chunk + CacheLine);

			public static Chunk* Create(int capacity)
			{
				var chunk = (Chunk*)UnsafeUtility.Malloc(CacheLine + (long)capacity * sizeof(T), CacheLine, Allocator.Persistent);
				chunk->Next = null;
				chunk->Capacity = capacity;
				return chunk;
			}
		}

		/// <summary>
		/// Writer's: the chunk it fills. The first one is made by the first item, as most queues are never used.
		/// </summary>
		[NativeDisableUnsafePtrRestriction] private Chunk* _tail;

		/// <summary>
		/// Reader's: the chunk it reads. The writer sets it once, before it finishes the first item.
		/// </summary>
		[NativeDisableUnsafePtrRestriction] private Chunk* _head;

		/// <summary>
		/// Reader's: the oldest chunk not handed back yet.
		/// </summary>
		[NativeDisableUnsafePtrRestriction] private Chunk* _oldest;

		/// <summary>
		/// Chunks the reader is done with, for the writer to use again (a list; taken as a whole).
		/// </summary>
		private long _spare;

		private int _tailCount; // writer's
		private int _written; // the writer's; the reader reads it
		private int _headOffset; // reader's
		private int _read; // reader's
		private int _ready; // reader's
		private int _idle; // reader's: recycles in a row without an item
		private int _idleAt; // reader's

		/// <summary>
		/// Writer: appends an item.
		/// </summary>
		public void Write(in T item)
		{
			if (_tail == null || _tailCount == _tail->Capacity)
				NextChunk();

			Chunk.Items(_tail)[_tailCount++] = item;
			Volatile.Write(ref _written, _written + 1);
		}

		/// <summary>
		/// Writer: room for up to <paramref name="count"/> items in a row; <see cref="EndWrite"/> hands them over.
		/// </summary>
		/// <param name="count">How many are wanted, at least 0.</param>
		/// <param name="room">How many fit here: fewer than wanted at the end of a chunk, but at least 1 if any were wanted. Call again for the rest.</param>
		public T* BeginWrite(int count, out int room)
		{
			CheckNotNegative(count);
			if (_tail == null || _tailCount == _tail->Capacity)
				NextChunk();

			room = math.min(count, _tail->Capacity - _tailCount);
			return Chunk.Items(_tail) + _tailCount;
		}

		/// <summary>
		/// Writer: hands the first <paramref name="count"/> items of the last <see cref="BeginWrite"/> to the reader, 0 to <c>room</c>.
		/// </summary>
		public void EndWrite(int count)
		{
			CheckRoom(count);
			_tailCount += count;
			Volatile.Write(ref _written, _written + count);
		}

		/// <summary>
		/// Reader: fixes how far <see cref="TryRead(out T*, out int)"/> goes.
		/// </summary>
		/// <returns>How many items are ready.</returns>
		public int Snapshot()
		{
			_ready = Volatile.Read(ref _written);
			return _ready - _read;
		}

		/// <summary>
		/// Reader: the next items up to the snapshot; they stay valid until <see cref="Recycle"/>.
		/// </summary>
		/// <returns>False if there are none left.</returns>
		public bool TryRead(out T* items, out int count) => TryRead(int.MaxValue, out items, out count);

		/// <summary>
		/// Reader: like <see cref="TryRead(out T*, out int)"/>, but no more than <paramref name="most"/> items. For items that belong to something else
		/// that says how many they are, such as the boxes of a command.
		/// </summary>
		/// <remarks>
		/// They are all there if the writer writes them before what they belong to, and the reader calls <see cref="Snapshot"/> on their queue after it did on the
		/// other.
		/// </remarks>
		/// <param name="count">Fewer than <paramref name="most"/> at the end of a chunk. Call again for the rest.</param>
		/// <returns>False if there are none left, or <paramref name="most"/> isn't above 0.</returns>
		public bool TryRead(int most, out T* items, out int count)
		{
			items = null;
			count = math.min(most, _ready - _read);
			if (count <= 0)
			{
				count = 0;
				return false;
			}

			if (_headOffset == _head->Capacity)
			{
				_head = _head->Next;
				_headOffset = 0;
			}

			if (_oldest == null)
				_oldest = _head;

			count = math.min(count, _head->Capacity - _headOffset);
			items = Chunk.Items(_head) + _headOffset;
			_headOffset += count;
			_read += count;
			return true;
		}

		/// <summary>
		/// Reader: hands the chunks it has read to the end back to the writer; nothing <see cref="TryRead(out T*, out int)"/> returned is used any more.
		/// </summary>
		/// <remarks>
		/// Call it also when there was nothing to read: that is how memory of a burst of items is freed after a while (<see cref="IdleLimit"/>).
		/// </remarks>
		public void Recycle()
		{
			// None read yet (the writer may just have made the first one), or none read to the end.
			if (_oldest == null || _oldest == _head)
			{
				_idle = _ready == _idleAt ? _idle + 1 : 0;
				_idleAt = _ready;
				if (_idle == IdleLimit)
					FreeAll((Chunk*)Interlocked.Exchange(ref _spare, 0));

				return;
			}

			var last = _oldest;
			while (last->Next != _head)
				last = last->Next;

			Give(_oldest, last);
			_oldest = _head;
		}

		/// <summary>
		/// Frees everything, read or not. No other thread uses the queue any more. It is an empty one afterwards.
		/// </summary>
		public void Dispose()
		{
			FreeAll(_oldest != null ? _oldest : _head);
			FreeAll((Chunk*)_spare);
			this = default;
		}

		/// <summary>
		/// For tests, while no other thread uses the queue: chunks with items or room for them, and unused ones.
		/// </summary>
		internal readonly void CountChunks(out int used, out int spare)
		{
			used = Count(_oldest != null ? _oldest : _head);
			spare = Count((Chunk*)_spare);
		}

		private static int Count(Chunk* chunk)
		{
			var count = 0;
			for (; chunk != null; chunk = chunk->Next)
				count++;

			return count;
		}

		private static void FreeAll(Chunk* chunk)
		{
			while (chunk != null)
			{
				var next = chunk->Next;
				UnsafeUtility.Free(chunk, Allocator.Persistent);
				chunk = next;
			}
		}

		/// <summary>
		/// Puts a list of chunks in front of the spare ones.
		/// </summary>
		private void Give(Chunk* first, Chunk* last)
		{
			var seen = Volatile.Read(ref _spare);
			while (true)
			{
				last->Next = (Chunk*)seen;
				var before = Interlocked.CompareExchange(ref _spare, (long)first, seen);
				if (before == seen)
					return;

				seen = before;
			}
		}

		private void NextChunk()
		{
			var capacity = _tail == null ? FirstCapacity : math.min(_tail->Capacity * 2, MaxCapacity);
			var chunk = (Chunk*)Interlocked.Exchange(ref _spare, 0);
			if (chunk == null)
			{
				chunk = Chunk.Create(capacity);
			}
			else if (chunk->Next != null)
			{
				var last = chunk->Next;
				while (last->Next != null)
					last = last->Next;

				Give(chunk->Next, last);
			}

			chunk->Next = null;
			if (_tail == null)
				_head = chunk;
			else
				_tail->Next = chunk;

			_tail = chunk;
			_tailCount = 0;
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		private static void CheckNotNegative(int count)
		{
			if (count < 0)
				throw new ArgumentOutOfRangeException($"Count {count} must not be negative.");
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		private readonly void CheckRoom(int count)
		{
			var room = _tail == null ? 0 : _tail->Capacity - _tailCount;
			if ((uint)count > (uint)room)
				throw new ArgumentOutOfRangeException($"Count {count} must be between 0 and the room BeginWrite gave (at most {room}).");
		}
	}
}
