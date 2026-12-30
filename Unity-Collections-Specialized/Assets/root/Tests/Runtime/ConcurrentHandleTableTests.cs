using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Random = Unity.Mathematics.Random;

namespace Saesentsessis.Collections.Tests
{
	public unsafe class ConcurrentHandleTableTests
	{
		[Test]
		public void Layout_CountersAndChunksOfUsualTables_LieInDifferentCacheLines()
		{
			Assert.AreEqual(256, sizeof(ConcurrentHandleTable));
			var chunks = OffsetOf("_chunks");
			Assert.AreEqual(0, OffsetOf("_free"));
			Assert.AreEqual(16, chunks, "The counters leave no gap.");
			// The last one is chunk 0. Chunk 19 is the last one below 33 million IDs.
			Assert.LessOrEqual(chunks + 26 * 8, 256);
			Assert.GreaterOrEqual(chunks + (25 - 19) * 8, 64);
		}

		[Test]
		public void Default_KnowsNoHandle_AndHasNoIds()
		{
			ConcurrentHandleTable table = default;
			int id;
			Assert.AreEqual(0, table.Take(&id, 1));
			Assert.AreEqual(0, table.IssuedEnd);
			Assert.IsFalse(table.IsAlive(new StableIndexHandle(0, 1)));
			Assert.IsFalse(table.TryGetAlive(0, out _));
			table.Dispose();
		}

		[Test]
		public void Issue_NewIds_CountUpFromFirst_WithVersion1()
		{
			var table = new ConcurrentHandleTable(5, 1000);
			try
			{
				Assert.AreEqual(5, table.IssuedEnd);
				for (var i = 0; i < 200; i++)
				{
					var handle = Add(ref table);
					Assert.AreEqual(new StableIndexHandle(5 + i, 1), handle);
					Assert.IsTrue(handle.IsValid);
					Assert.IsTrue(table.IsAlive(handle));
					Assert.AreEqual(6 + i, table.IssuedEnd);
				}
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void Take_ABlock_HasTheLowestIdLast()
		{
			var table = new ConcurrentHandleTable(0, 1000);
			try
			{
				var ids = stackalloc int[10];
				Assert.AreEqual(10, table.Take(ids, 10));
				for (var i = 0; i < 10; i++)
					Assert.AreEqual(9 - i, ids[i]);

				Assert.AreEqual(10, table.IssuedEnd);
				Assert.IsFalse(table.TryGetAlive(3, out _), "Taken isn't alive yet.");
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void Take_MoreThanAreLeft_GivesTheRest_ThenNone()
		{
			var table = new ConcurrentHandleTable(0, 10);
			try
			{
				var ids = stackalloc int[32];
				Assert.AreEqual(7, table.Take(ids, 7));
				Assert.AreEqual(3, table.Take(ids, 32));
				Assert.AreEqual(9, ids[0]);
				Assert.AreEqual(7, ids[2]);
				Assert.AreEqual(0, table.Take(ids, 32));
				Assert.AreEqual(0, table.Take(ids, 1));
				Assert.AreEqual(10, table.IssuedEnd);
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void Take_AcrossManyChunks_MakesAllOfThem()
		{
			const int count = 5000;
			var table = new ConcurrentHandleTable(0, count);
			var ids = new NativeArray<int>(count, Allocator.Temp);
			try
			{
				Assert.AreEqual(count, table.Take((int*)ids.GetUnsafePtr(), count));
				for (var i = 0; i < count; i++)
					Assert.IsTrue(table.IsAlive(table.Issue(ids[i])));
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void EveryId_HasAnEntryOfItsOwn_AroundChunkEnds()
		{
			const int count = 70000;
			var table = new ConcurrentHandleTable(0, count);
			try
			{
				for (var i = 0; i < count; i++)
					Add(ref table);

				foreach (var end in new[] { 64, 128, 256, 512, 1024, 2048, 4096, 32768, 65536 })
				{
					Assert.IsTrue(table.TryRemove(new StableIndexHandle(end, 1)));
					Assert.IsTrue(table.IsAlive(new StableIndexHandle(end - 1, 1)), $"Before {end}");
					Assert.IsTrue(table.IsAlive(new StableIndexHandle(end + 1, 1)), $"After {end}");
				}

				var alive = 0;
				for (var i = 0; i < count; i++)
					alive += table.TryGetAlive(i, out _) ? 1 : 0;

				Assert.AreEqual(count - 9, alive);
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void HighestIds_WorkUpToIntMaxValue()
		{
			// Only the numbers: the entries of the highest chunk would take 8 GB.
			var chunkOf = typeof(ConcurrentHandleTable).GetMethod("ChunkOf", BindingFlags.Static | BindingFlags.NonPublic);
			var sizeOf = typeof(ConcurrentHandleTable).GetMethod("SizeOf", BindingFlags.Static | BindingFlags.NonPublic);
			long start = 0;
			for (var chunk = 0; chunk < 26; chunk++)
			{
				var size = (int)sizeOf.Invoke(null, new object[] { chunk });
				foreach (var index in new[] { 0, size - 1 })
				{
					var arguments = new object[] { (int)(start + index), null };
					Assert.AreEqual(chunk, (int)chunkOf.Invoke(null, arguments));
					Assert.AreEqual(index, (int)arguments[1]);
				}

				start += size;
			}

			Assert.AreEqual(1L << 31, start, "26 chunks hold every ID an int can have.");

			var table = new ConcurrentHandleTable(0, int.MaxValue);
			Assert.IsFalse(table.IsAlive(new StableIndexHandle(int.MaxValue, 1)));
			Assert.IsFalse(table.TryGetAlive(int.MaxValue, out _));
			table.Dispose();
		}

		[Test]
		public void HighFirstId_WorksInRealMemory_WithoutTheChunksBelow()
		{
			// Around the start of the chunk for 8 MB of entries.
			const int first = (1 << 20) - 3;
			var table = new ConcurrentHandleTable(first, int.MaxValue);
			try
			{
				var handles = new StableIndexHandle[6];
				for (var i = 0; i < handles.Length; i++)
				{
					handles[i] = Add(ref table);
					Assert.AreEqual(new StableIndexHandle(first + i, 1), handles[i]);
				}

				Assert.IsFalse(table.TryGetAlive(0, out _));
				Assert.IsFalse(table.IsAlive(new StableIndexHandle(first / 2 - 1, 1)));
				Assert.IsTrue(table.TryRemove(handles[3]));
				for (var i = 0; i < handles.Length; i++)
					Assert.AreEqual(i != 3, table.IsAlive(handles[i]));
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void IsAlive_AnythingNotIssued_IsFalse()
		{
			var table = new ConcurrentHandleTable(2, 1000);
			try
			{
				var handle = Add(ref table);
				Assert.IsFalse(table.IsAlive(StableIndexHandle.Null));
				Assert.IsFalse(table.IsAlive(default));
				Assert.IsFalse(table.IsAlive(new StableIndexHandle(handle.Index, 0)));
				Assert.IsFalse(table.IsAlive(new StableIndexHandle(handle.Index, 2)));
				Assert.IsFalse(table.IsAlive(new StableIndexHandle(handle.Index, -1)));
				Assert.IsFalse(table.IsAlive(new StableIndexHandle(handle.Index + 1, 1)));
				Assert.IsFalse(table.IsAlive(new StableIndexHandle(0, 1)), "Below the first ID");
				Assert.IsFalse(table.IsAlive(new StableIndexHandle(100000, 1)), "In a chunk that isn't there");
				Assert.IsFalse(table.IsAlive(new StableIndexHandle(-5, 1)));
				Assert.IsFalse(table.IsAlive(new StableIndexHandle(int.MinValue, 1)));
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void TryRemove_OnlyTheFirstTime()
		{
			var table = new ConcurrentHandleTable(0, 1000);
			try
			{
				var handle = Add(ref table);
				Assert.IsFalse(table.TryRemove(new StableIndexHandle(handle.Index, handle.Version + 1)));
				Assert.IsFalse(table.TryRemove(StableIndexHandle.Null));
				Assert.IsTrue(table.TryRemove(handle));
				Assert.IsFalse(table.IsAlive(handle));
				Assert.IsFalse(table.IsAlive(new StableIndexHandle(handle.Index, -handle.Version)), "What the entry holds now is no handle.");
				Assert.IsFalse(table.TryRemove(handle));
				Assert.IsFalse(table.TryGetAlive(handle.Index, out var none));
				Assert.AreEqual(StableIndexHandle.Null, none);
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void TryGetAlive_GivesTheLivingHandle()
		{
			var table = new ConcurrentHandleTable(0, 1000);
			try
			{
				var handle = Add(ref table);
				Assert.IsTrue(table.TryGetAlive(handle.Index, out var found));
				Assert.AreEqual(handle, found);
				Assert.IsFalse(table.TryGetAlive(-1, out found));
				Assert.AreEqual(StableIndexHandle.Null, found);
				Assert.IsFalse(table.TryGetAlive(int.MinValue, out _));
				Assert.IsFalse(table.TryGetAlive(500000, out _));
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void RemovedId_IsNotTakenAgain_BeforeItIsFree()
		{
			var table = new ConcurrentHandleTable(0, 1000);
			try
			{
				var handle = Add(ref table);
				table.TryRemove(handle);
				Assert.AreNotEqual(handle.Index, Add(ref table).Index);
				FreeOne(ref table, handle.Index);
				var again = Add(ref table);
				Assert.AreEqual(handle.Index, again.Index);
				Assert.AreEqual(handle.Version + 1, again.Version);
				Assert.IsFalse(table.IsAlive(handle), "The old handle stays dead.");
				Assert.IsFalse(table.TryRemove(handle));
				Assert.IsTrue(table.IsAlive(again));
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void Free_AList_GivesItsIdsBack_LastLinkedFirst_AndKeepsFormerOnes()
		{
			var table = new ConcurrentHandleTable(0, 8);
			try
			{
				var handles = new StableIndexHandle[8];
				for (var i = 0; i < 8; i++)
					handles[i] = Add(ref table);

				foreach (var list in new[] { new[] { 1, 4 }, new[] { 6, 2, 7 } })
				{
					var first = 0;
					foreach (var id in list)
					{
						Assert.IsTrue(table.TryRemove(handles[id]));
						table.Link(id, ref first);
					}

					Assert.AreEqual(list[list.Length - 1] + 1, first);
					table.Free(first, list[0]);
				}

				var ids = stackalloc int[8];
				Assert.AreEqual(5, table.Take(ids, 8), "Free ones only, although more were wanted");
				CollectionAssert.AreEqual(new[] { 7, 2, 6, 4, 1 }, new[] { ids[0], ids[1], ids[2], ids[3], ids[4] });
				Assert.AreEqual(0, table.Take(ids, 8));
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void Take_FewerThanAreFree_LeavesTheRest()
		{
			var table = new ConcurrentHandleTable(0, 5);
			try
			{
				var first = 0;
				for (var i = 0; i < 5; i++)
				{
					table.TryRemove(Add(ref table));
					table.Link(i, ref first);
				}

				table.Free(first, 0);
				var ids = stackalloc int[5];
				Assert.AreEqual(2, table.Take(ids, 2));
				Assert.AreEqual(4, ids[0]);
				Assert.AreEqual(3, ids[1]);
				Assert.AreEqual(3, table.Take(ids, 5));
				Assert.AreEqual(2, ids[0]);
				Assert.AreEqual(0, ids[2]);
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void Version_AfterTheHighest_StartsAgainAt1()
		{
			var table = new ConcurrentHandleTable(0, 10);
			try
			{
				var handle = Add(ref table);
				table.TryRemove(handle);
				// As after two billion lives: the state is the first field of the first entry.
				var chunk0 = *(int**)((byte*)&table + OffsetOf("_chunks") + 25 * 8);
				Assert.AreEqual(-1, chunk0[0]);
				chunk0[0] = -(int.MaxValue - 1);
				FreeOne(ref table, 0);
				handle = Add(ref table);
				Assert.AreEqual(int.MaxValue, handle.Version);
				Assert.IsTrue(table.IsAlive(handle));
				Assert.IsTrue(table.TryRemove(handle));
				FreeOne(ref table, 0);
				handle = Add(ref table);
				Assert.AreEqual(1, handle.Version);
				Assert.IsTrue(table.IsAlive(handle));
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void Dispose_KillsEveryHandle_AndTwiceIsFine()
		{
			var table = new ConcurrentHandleTable(0, 1000);
			var handle = Add(ref table);
			table.Dispose();
			Assert.IsFalse(table.IsAlive(handle));
			int id;
			Assert.AreEqual(0, table.Take(&id, 1));
			table.Dispose();
		}

		[Test]
		public void RandomCalls_MatchAModel([Values(1u, 2u, 3u, 4u)] uint seed)
		{
			var random = new Random(seed);
			const int end = 700;
			var table = new ConcurrentHandleTable(0, end);
			var alive = new List<StableIndexHandle>();
			var dead = new List<StableIndexHandle>();
			var removed = new List<int>();
			var versions = new Dictionary<int, int>();
			try
			{
				for (var step = 0; step < 20000; step++)
				{
					var what = random.NextInt(10);
					if (what < 5)
					{
						var handle = Add(ref table);
						if (handle.IsValid == false)
						{
							Assert.AreEqual(end, alive.Count + removed.Count, "None left although some are free");
							continue;
						}

						versions.TryGetValue(handle.Index, out var version);
						Assert.AreEqual(version + 1, handle.Version);
						versions[handle.Index] = handle.Version;
						Assert.IsFalse(removed.Contains(handle.Index), "Its place is still in use.");
						alive.Add(handle);
					}
					else if (what < 9 && alive.Count > 0)
					{
						var pick = random.NextInt(alive.Count);
						Assert.IsTrue(table.TryRemove(alive[pick]));
						removed.Add(alive[pick].Index);
						dead.Add(alive[pick]);
						alive.RemoveAt(pick);
					}
					else if (what == 9 && removed.Count > 0 && random.NextInt(8) == 0)
					{
						var first = 0;
						foreach (var id in removed)
							table.Link(id, ref first);

						table.Free(first, removed[0]);
						removed.Clear();
					}

					if (step % 500 != 0)
						continue;

					foreach (var handle in alive)
						Assert.IsTrue(table.IsAlive(handle));

					foreach (var handle in dead)
						Assert.IsFalse(table.IsAlive(handle));

					var found = 0;
					for (var id = 0; id < table.IssuedEnd; id++)
						found += table.TryGetAlive(id, out _) ? 1 : 0;

					Assert.AreEqual(alive.Count, found);
				}
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void ManyThreads_TakeIssueRemoveAndFree_NeverShareAnId([Values(1, 7)] int block)
		{
			const int threadCount = 8;
			const int rounds = 20000;
			const int end = 4000;
			var table = (ConcurrentHandleTable*)UnsafeUtility.Malloc(sizeof(ConcurrentHandleTable), 64, Allocator.Persistent);
			*table = new ConcurrentHandleTable(0, end);
			var users = new int[end];
			var errors = 0;
			var threads = new Thread[threadCount];
			for (var t = 0; t < threadCount; t++)
			{
				var seed = (uint)t + 1;
				threads[t] = new Thread(() =>
				{
					var random = new Random(seed);
					var mine = new List<StableIndexHandle>();
					var ids = stackalloc int[block];
					for (var i = 0; i < rounds; i++)
					{
						if (mine.Count < 300 && random.NextBool())
						{
							var taken = table->Take(ids, block);
							for (var k = 0; k < taken; k++)
							{
								if (Interlocked.Increment(ref users[ids[k]]) != 1)
									Interlocked.Increment(ref errors);

								mine.Add(table->Issue(ids[k]));
							}
						}
						else if (mine.Count > 0)
						{
							int first = 0, last = -1;
							for (var k = random.NextInt(1, 5); k > 0 && mine.Count > 0; k--)
							{
								var handle = mine[mine.Count - 1];
								mine.RemoveAt(mine.Count - 1);
								if (table->IsAlive(handle) == false || table->TryRemove(handle) == false)
									Interlocked.Increment(ref errors);

								last = last < 0 ? handle.Index : last;
								Interlocked.Decrement(ref users[handle.Index]);
								table->Link(handle.Index, ref first);
							}

							table->Free(first, last);
						}
					}

					foreach (var handle in mine)
						if (table->IsAlive(handle) == false)
							Interlocked.Increment(ref errors);
				});
			}

			try
			{
				foreach (var thread in threads)
					thread.Start();

				foreach (var thread in threads)
					thread.Join();

				Assert.AreEqual(0, errors);
				Assert.LessOrEqual(table->IssuedEnd, end);
				var alive = 0;
				for (var id = 0; id < table->IssuedEnd; id++)
					alive += table->TryGetAlive(id, out _) ? 1 : 0;

				var used = 0;
				foreach (var count in users)
					used += count;

				Assert.AreEqual(used, alive);

				// Every ID is still there: nothing got lost from the free list.
				var left = new NativeArray<int>(end, Allocator.Temp);
				var total = 0;
				for (int n; (n = table->Take((int*)left.GetUnsafePtr(), end)) > 0;)
					total += n;

				Assert.AreEqual(end, total + alive);
			}
			finally
			{
				table->Dispose();
				UnsafeUtility.Free(table, Allocator.Persistent);
			}
		}

		[Test]
		public void ManyThreads_RemoveTheSameHandles_EachIsRemovedOnce()
		{
			const int count = 50000;
			const int threadCount = 6;
			var table = new ConcurrentHandleTable(0, count);
			var pointer = &table;
			for (var i = 0; i < count; i++)
				Add(ref table);

			var removed = new int[threadCount];
			var threads = new Thread[threadCount];
			for (var t = 0; t < threadCount; t++)
			{
				var index = t;
				threads[t] = new Thread(() =>
				{
					for (var i = 0; i < count; i++)
						removed[index] += pointer->TryRemove(new StableIndexHandle(i, 1)) ? 1 : 0;
				});
			}

			foreach (var thread in threads)
				thread.Start();

			foreach (var thread in threads)
				thread.Join();

			var total = 0;
			foreach (var n in removed)
				total += n;

			table.Dispose();
			Assert.AreEqual(count, total);
		}

		[Test]
		public void ParallelJob_InBurst_IssuesDifferentIds()
		{
			const int count = 300000;
			var table = (ConcurrentHandleTable*)UnsafeUtility.Malloc(sizeof(ConcurrentHandleTable), 64, Allocator.Persistent);
			*table = new ConcurrentHandleTable(0, count);
			using var handles = new NativeArray<StableIndexHandle>(count, Allocator.TempJob);
			try
			{
				new AddJob { Table = table, Handles = handles }.Schedule(count, 64).Complete();
				var seen = new bool[count];
				foreach (var handle in handles)
				{
					if (table->IsAlive(handle) == false || seen[handle.Index])
						Assert.Fail($"ID {handle.Index} is dead or came twice.");

					seen[handle.Index] = true;
				}
			}
			finally
			{
				table->Dispose();
				UnsafeUtility.Free(table, Allocator.Persistent);
			}
		}

#if ENABLE_UNITY_COLLECTIONS_CHECKS
		[Test]
		public void Constructor_BadRange_Throws()
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new ConcurrentHandleTable(-1, 5));
			Assert.Throws<ArgumentOutOfRangeException>(() => new ConcurrentHandleTable(5, 4));
			Assert.DoesNotThrow(() => new ConcurrentHandleTable(5, 5));
		}

		[Test]
		public void MisusedIds_Throw()
		{
			var table = new ConcurrentHandleTable(0, 100000);
			try
			{
				var handle = Add(ref table);
				var first = 0;
				Assert.Throws<ArgumentOutOfRangeException>(() => table.Take(null, 0));
				Assert.Throws<ArgumentException>(() => table.Issue(-1));
				Assert.Throws<ArgumentException>(() => table.Issue(5000), "Its chunk isn't there.");
				Assert.Throws<InvalidOperationException>(() => table.Issue(handle.Index), "Alive");
				Assert.Throws<InvalidOperationException>(() => table.Link(handle.Index, ref first), "Alive");
				Assert.AreEqual(0, first);
				Assert.Throws<InvalidOperationException>(() => table.Link(1, ref first), "Never issued");
				Assert.Throws<ArgumentException>(() => table.Free(0, 0), "An empty list");
				Assert.IsTrue(table.IsAlive(handle));
			}
			finally
			{
				table.Dispose();
			}
		}
#endif

		private static int OffsetOf(string field)
			=> UnsafeUtility.GetFieldOffset(typeof(ConcurrentHandleTable).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic));

		private static StableIndexHandle Add(ref ConcurrentHandleTable table)
		{
			int id;
			return table.Take(&id, 1) == 1 ? table.Issue(id) : StableIndexHandle.Null;
		}

		private static void FreeOne(ref ConcurrentHandleTable table, int id)
		{
			var first = 0;
			table.Link(id, ref first);
			table.Free(first, id);
		}

		[BurstCompile(CompileSynchronously = true)]
		private struct AddJob : IJobParallelFor
		{
			[NativeDisableUnsafePtrRestriction] public ConcurrentHandleTable* Table;
			public NativeArray<StableIndexHandle> Handles;

			public void Execute(int index)
			{
				int id;
				Handles[index] = Table->Take(&id, 1) == 1 ? Table->Issue(id) : StableIndexHandle.Null;
			}
		}
	}
}
