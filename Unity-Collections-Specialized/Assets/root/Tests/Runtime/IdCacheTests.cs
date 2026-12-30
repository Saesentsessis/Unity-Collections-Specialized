using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;

namespace Saesentsessis.Collections.Tests
{
	public unsafe class IdCacheTests
	{
		[Test]
		public void Size_HasNoGaps_AndABlockFillsCacheLinesOfTheTable()
		{
			Assert.AreEqual((IdCache.Block + 1) * sizeof(int), sizeof(IdCache));
			Assert.AreEqual(0, IdCache.Block * 8 % 64, "Threads with new IDs would write to the same line.");
		}

		[Test]
		public void Next_TakesABlockAtOnce_AndIssuesInOrder()
		{
			var table = new ConcurrentHandleTable(0, 1000);
			IdCache cache = default;
			try
			{
				for (var i = 0; i < IdCache.Block * 3; i++)
				{
					var handle = cache.Next(ref table);
					Assert.AreEqual(new StableIndexHandle(i, 1), handle);
					Assert.IsTrue(table.IsAlive(handle));
					Assert.AreEqual((i / IdCache.Block + 1) * IdCache.Block, table.IssuedEnd);
				}
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void Next_TwoCaches_WriteToDifferentCacheLines()
		{
			const int idsPerLine = 8;
			var table = new ConcurrentHandleTable(0, 10000);
			var caches = new IdCache[2];
			var ownerOfLine = new Dictionary<int, int>();
			try
			{
				for (var i = 0; i < 5 * IdCache.Block; i++)
					for (var owner = 0; owner < caches.Length; owner++)
					{
						var line = caches[owner].Next(ref table).Index / idsPerLine;
						if (ownerOfLine.TryGetValue(line, out var before) && before != owner)
							Assert.Fail($"IDs from {line * idsPerLine} on belong to both.");

						ownerOfLine[line] = owner;
					}
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void Next_CachedIds_AreNotAliveYet()
		{
			var table = new ConcurrentHandleTable(0, 1000);
			IdCache cache = default;
			try
			{
				cache.Next(ref table);
				for (var id = 1; id < IdCache.Block; id++)
					Assert.IsFalse(table.TryGetAlive(id, out _));
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void Next_FewerThanABlockLeft_IssuesAll_ThenNull_ThenFreedOnes()
		{
			const int end = IdCache.Block + 5;
			var table = new ConcurrentHandleTable(0, end);
			IdCache cache = default;
			try
			{
				for (var i = 0; i < end; i++)
					Assert.AreEqual(i, cache.Next(ref table).Index);

				Assert.AreEqual(StableIndexHandle.Null, cache.Next(ref table));
				Assert.AreEqual(StableIndexHandle.Null, cache.Next(ref table));

				var first = 0;
				Assert.IsTrue(table.TryRemove(new StableIndexHandle(3, 1)));
				table.Link(3, ref first);
				table.Free(first, 3);
				Assert.AreEqual(new StableIndexHandle(3, 2), cache.Next(ref table));
				Assert.AreEqual(StableIndexHandle.Null, cache.Next(ref table));
			}
			finally
			{
				table.Dispose();
			}
		}

		[Test]
		public void Next_OnManyThreads_GivesDifferentIds()
		{
			const int perThread = 20000;
			var table = new ConcurrentHandleTable(0, int.MaxValue);
			var pointer = &table;
			var handles = new StableIndexHandle[6][];
			var threads = new Thread[handles.Length];
			for (var t = 0; t < threads.Length; t++)
			{
				var index = t;
				threads[t] = new Thread(() =>
				{
					IdCache cache = default;
					handles[index] = new StableIndexHandle[perThread];
					for (var i = 0; i < perThread; i++)
						handles[index][i] = cache.Next(ref *pointer);
				});
			}

			try
			{
				foreach (var thread in threads)
					thread.Start();

				foreach (var thread in threads)
					thread.Join();

				var seen = new HashSet<int>();
				foreach (var list in handles)
					foreach (var handle in list)
						if (table.IsAlive(handle) == false || seen.Add(handle.Index) == false)
							Assert.Fail($"ID {handle.Index} is dead or came twice.");

				Assert.Less(table.IssuedEnd, threads.Length * (perThread + IdCache.Block), "At most one block per thread is unused.");
			}
			finally
			{
				table.Dispose();
			}
		}
	}
}
