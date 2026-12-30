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
	/// Issues <see cref="StableIndexHandle"/>s and answers whether they are alive, from any thread and without locks. For items that are added and removed by
	/// recorded commands: a handle is alive from the call that adds the item to the call that removes it, whenever those are carried out.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The life of an ID: <see cref="Take"/> it (in blocks, see <see cref="IdCache"/>), <see cref="Issue"/> its handle, <see cref="TryRemove"/> that, and
	/// give the ID back with <see cref="Link"/> and <see cref="Free"/> once nothing uses its place any more. Until then it isn't issued again. The version is
	/// 1 for an ID's first handle and one higher for each later one.
	/// </para>
	/// <para>
	/// Always use a table where it lies: a copy would issue the same IDs again. Memory: 256 bytes, and 8 per ID in chunks of 64, 64, 128, 256... IDs that never
	/// move. What <see cref="Take"/> and <see cref="Free"/> write has a cache line of its own; put the table at a multiple of 64 bytes to make use of that.
	/// </para>
	/// </remarks>
	[StructLayout(LayoutKind.Explicit, Size = 256)]
	public unsafe struct ConcurrentHandleTable : IDisposable
	{
		private const int FirstChunkSize = 64;
		private const int ChunkCount = 26;

		private struct Entry
		{
			/// <summary>
			/// The version while alive, minus the version once removed, 0 before the first time.
			/// </summary>
			public int State;

			/// <summary>
			/// Of the list of free IDs: the next one + 1, or 0.
			/// </summary>
			public int NextFree;
		}

		/// <summary>
		/// First free ID + 1 (0: none) in the low half; the high half counts changes, so a list that changed and changed back is noticed.
		/// </summary>
		[FieldOffset(0)] private long _free;

		/// <summary>
		/// IDs from here on were never taken.
		/// </summary>
		[FieldOffset(8)] private int _fresh;

		/// <summary>
		/// IDs end here.
		/// </summary>
		[FieldOffset(12)] private int _end;

		/// <summary>
		/// Chunks of 64, 64, 128, 256... entries, the last one first: that way only chunks for more than 33 million IDs lie next to <see cref="_free"/>, and
		/// writes to that don't slow down threads that look up others.
		/// </summary>
		[FieldOffset(16)] private fixed long _chunks[ChunkCount];

		/// <param name="first">The first ID to issue.</param>
		/// <param name="end">One past the last.</param>
		public ConcurrentHandleTable(int first, int end)
		{
			CheckRange(first, end);
			this = default;
			_fresh = first;
			_end = end;
		}

		/// <summary>
		/// One past the highest ID that was ever taken.
		/// </summary>
		public int IssuedEnd => Volatile.Read(ref _fresh);

		/// <summary>
		/// Takes up to <paramref name="count"/> IDs: free ones, or else never used ones, the lowest last.
		/// </summary>
		/// <returns>How many were taken, possibly fewer than wanted; 0 only if every ID is in use.</returns>
		public int Take(int* ids, int count)
		{
			CheckCount(count);
			var head = Volatile.Read(ref _free);
			while ((int)head != 0)
			{
				// Another writer may take these meanwhile; the exchange then fails and nothing read here is used.
				var taken = 0;
				var next = (int)head;
				while (next != 0 && taken < count)
				{
					ids[taken++] = next - 1;
					next = Volatile.Read(ref EntryOf(next - 1)->NextFree);
				}

				var seen = Interlocked.CompareExchange(ref _free, Tagged(head, next), head);
				if (seen == head)
					return taken;

				head = seen;
			}

			var first = Volatile.Read(ref _fresh);
			while (true)
			{
				count = math.min(count, _end - first);
				if (count <= 0)
					return 0;

				var seen = Interlocked.CompareExchange(ref _fresh, first + count, first);
				if (seen == first)
					break;

				first = seen;
			}

			var last = ChunkOf(first + count - 1, out _);
			for (var chunk = ChunkOf(first, out _); chunk <= last; chunk++)
				EnsureChunk(chunk);

			// Whoever takes a block uses it from the end.
			for (var i = 0; i < count; i++)
				ids[i] = first + count - 1 - i;

			return count;
		}

		/// <summary>
		/// Makes an ID from <see cref="Take"/> alive.
		/// </summary>
		public StableIndexHandle Issue(int id)
		{
			var entry = EntryOf(id);
			CheckNotAlive(entry->State, id);

			// After the highest version comes 1 again.
			var version = math.max(1 - entry->State, 1);
			Volatile.Write(ref entry->State, version);
			return new StableIndexHandle(id, version);
		}

		/// <summary>
		/// Whether the handle was issued here and not removed yet. Any other handle is fine, too, <see cref="StableIndexHandle.Null"/> included.
		/// </summary>
		public bool IsAlive(in StableIndexHandle handle)
		{
			if (handle.Index < 0 || handle.Version <= 0)
				return false;

			var entry = FindEntry(handle.Index);
			return entry != null && Volatile.Read(ref entry->State) == handle.Version;
		}

		/// <summary>
		/// The handle an ID is alive with now. To go through all of them: IDs from 0 to <see cref="IssuedEnd"/>.
		/// </summary>
		/// <returns>False, and <see cref="StableIndexHandle.Null"/>, if it isn't alive.</returns>
		public bool TryGetAlive(int id, out StableIndexHandle handle)
		{
			// The ID of a block another thread is just taking may have no chunk yet.
			var entry = id < 0 ? null : FindEntry(id);
			var state = entry == null ? 0 : Volatile.Read(ref entry->State);
			handle = state > 0 ? new StableIndexHandle(id, state) : StableIndexHandle.Null;
			return state > 0;
		}

		/// <summary>
		/// Ends a handle's life. Its ID isn't free yet, see <see cref="Free"/>.
		/// </summary>
		/// <returns>False if it was dead; of several threads that remove the same one, a single one gets true.</returns>
		public bool TryRemove(in StableIndexHandle handle) => IsAlive(handle)
			&& Interlocked.CompareExchange(ref EntryOf(handle.Index)->State, -handle.Version, handle.Version) == handle.Version;

		/// <summary>
		/// Puts a removed handle's ID in front of a list, for <see cref="Free"/>. Each ID only once per removal.
		/// </summary>
		/// <param name="first">The list: its first ID + 1, or 0 for an empty one. One thread at a time.</param>
		public readonly void Link(int id, ref int first)
		{
			var entry = EntryOf(id);
			CheckRemoved(entry->State, id);
			entry->NextFree = first;
			first = id + 1;
		}

		/// <summary>
		/// The IDs of a list may be taken again. One exchange for all of them.
		/// </summary>
		/// <param name="first">What <see cref="Link"/> left. Not 0.</param>
		/// <param name="last">The ID linked first, so the list's last one.</param>
		public void Free(int first, int last)
		{
			CheckList(first);
			var entry = EntryOf(last);
			var head = Volatile.Read(ref _free);
			while (true)
			{
				Volatile.Write(ref entry->NextFree, (int)head);
				var seen = Interlocked.CompareExchange(ref _free, Tagged(head, first), head);
				if (seen == head)
					return;

				head = seen;
			}
		}

		/// <summary>
		/// Frees the memory. No other thread uses the table any more. Every handle is dead afterwards, and no ID is left to take.
		/// </summary>
		public void Dispose()
		{
			for (var i = 0; i < ChunkCount; i++)
				if (_chunks[i] != 0)
					UnsafeUtility.Free((void*)_chunks[i], Allocator.Persistent);

			this = default;
		}

		private static long Tagged(long previous, int head) => ((previous >> 32) + 1) << 32 | (uint)head;

		private static int ChunkOf(int id, out int index)
		{
			var block = (uint)id / FirstChunkSize;
			if (block == 0)
			{
				index = id;
				return 0;
			}

			var chunk = 32 - math.lzcnt(block);
			index = id - (FirstChunkSize << (chunk - 1));
			return chunk;
		}

		private static int SizeOf(int chunk) => chunk == 0 ? FirstChunkSize : FirstChunkSize << (chunk - 1);

		/// <summary>
		/// Of an ID that was taken.
		/// </summary>
		private readonly Entry* EntryOf(int id)
		{
			CheckTaken(id);
			var chunk = ChunkOf(id, out var index);
			return (Entry*)_chunks[ChunkCount - 1 - chunk] + index;
		}

		/// <returns>Null if the ID was never taken.</returns>
		private Entry* FindEntry(int id)
		{
			var chunk = ChunkOf(id, out var index);
			var entries = (Entry*)Volatile.Read(ref _chunks[ChunkCount - 1 - chunk]);
			return entries == null ? null : entries + index;
		}

		private void EnsureChunk(int chunk)
		{
			ref var place = ref _chunks[ChunkCount - 1 - chunk];
			if (Volatile.Read(ref place) != 0)
				return;

			var bytes = (long)SizeOf(chunk) * sizeof(Entry);
			var made = UnsafeUtility.Malloc(bytes, 64, Allocator.Persistent);
			UnsafeUtility.MemClear(made, bytes);

			// Another thread may have been first.
			if (Interlocked.CompareExchange(ref place, (long)made, 0) != 0)
				UnsafeUtility.Free(made, Allocator.Persistent);
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		private static void CheckRange(int first, int end)
		{
			if (first < 0 || end < first)
				throw new ArgumentOutOfRangeException($"IDs from {first} to {end}: the first must be at least 0, the end not below it.");
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		private static void CheckCount(int count)
		{
			if (count <= 0)
				throw new ArgumentOutOfRangeException($"Count {count} must be above 0.");
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		private readonly void CheckTaken(int id)
		{
			if (id < 0 || _chunks[ChunkCount - 1 - ChunkOf(id, out _)] == 0)
				throw new ArgumentException($"ID {id} was never taken from this table.");
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		private static void CheckNotAlive(int state, int id)
		{
			if (state > 0)
				throw new InvalidOperationException($"ID {id} is alive already.");
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		private static void CheckRemoved(int state, int id)
		{
			if (state >= 0)
				throw new InvalidOperationException($"ID {id} is alive or was never issued: only removed ones can be freed.");
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		private static void CheckList(int first)
		{
			if (first <= 0)
				throw new ArgumentException("The list is empty: Free takes what Link left.");
		}
	}
}
