using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using Random = Unity.Mathematics.Random;

namespace Saesentsessis.Collections.Tests
{
	public unsafe class CommandQueueTests
	{
		private struct Big
		{
			public int Value;
			public fixed int Rest[49];
		}

		[Test]
		public void Size_IsOneCacheLine_ForEveryItem()
		{
			Assert.AreEqual(64, sizeof(CommandQueue<byte>));
			Assert.AreEqual(64, sizeof(CommandQueue<int>));
			Assert.AreEqual(64, sizeof(CommandQueue<Big>));
		}

		[Test]
		public void Default_IsEmpty_AndHoldsNoMemory()
		{
			CommandQueue<int> queue = default;
			Assert.AreEqual(0, queue.Snapshot());
			Assert.IsFalse(queue.TryRead(out var items, out var count));
			Assert.IsTrue(items == null);
			Assert.AreEqual(0, count);
			queue.Recycle();
			AssertChunks(ref queue, 0, 0);
			queue.Dispose();
			queue.Dispose();
		}

		[Test]
		public void Write_OneItem_IsReadOnce()
		{
			CommandQueue<int> queue = default;
			try
			{
				queue.Write(42);
				Assert.AreEqual(1, queue.Snapshot());
				Assert.IsTrue(queue.TryRead(out var items, out var count));
				Assert.AreEqual(1, count);
				Assert.AreEqual(42, items[0]);
				Assert.IsFalse(queue.TryRead(out _, out _));
				Assert.AreEqual(0, queue.Snapshot());
				Assert.IsFalse(queue.TryRead(out _, out _));
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void Items_StartAtACacheLine()
		{
			CommandQueue<Big> queue = default;
			try
			{
				for (var i = 0; i < 1000; i++)
					queue.Write(new Big { Value = i });

				queue.Snapshot();
				while (queue.TryRead(out var items, out _))
					Assert.AreEqual(0, (long)items % 64);
			}
			finally
			{
				queue.Dispose();
			}
		}

		[TestCase(1)]
		[TestCase(63)]
		[TestCase(64)]
		[TestCase(65)]
		[TestCase(192)]
		[TestCase(193)]
		[TestCase(20000)]
		public void Write_AcrossChunks_KeepsOrder(int total)
		{
			CommandQueue<Big> queue = default;
			try
			{
				for (var i = 0; i < total; i++)
					queue.Write(new Big { Value = i });

				Assert.AreEqual(total, queue.Snapshot());
				var next = 0;
				while (queue.TryRead(out var items, out var count))
				{
					Assert.Greater(count, 0);
					for (var i = 0; i < count; i++)
						Assert.AreEqual(next++, items[i].Value);
				}

				Assert.AreEqual(total, next);
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void Chunks_DoubleFrom64To4096Items()
		{
			CommandQueue<int> queue = default;
			try
			{
				for (var i = 0; i < 64 + 128 + 256 + 512 + 1024 + 2048 + 4096 + 4096 + 1; i++)
					queue.Write(i);

				queue.Snapshot();
				foreach (var expected in new[] { 64, 128, 256, 512, 1024, 2048, 4096, 4096, 1 })
				{
					Assert.IsTrue(queue.TryRead(out _, out var count));
					Assert.AreEqual(expected, count);
				}

				Assert.IsFalse(queue.TryRead(out _, out _));
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void BeginWrite_AtTheEndOfAChunk_GivesWhatIsLeft_ThenAWholeChunk()
		{
			CommandQueue<int> queue = default;
			try
			{
				queue.BeginWrite(60, out var room);
				Assert.AreEqual(60, room);
				queue.EndWrite(60);
				queue.BeginWrite(10, out room);
				Assert.AreEqual(4, room);
				queue.EndWrite(4);
				queue.BeginWrite(1000, out room);
				Assert.AreEqual(128, room);
				queue.EndWrite(0);
				Assert.AreEqual(64, queue.Snapshot());
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void EndWrite_FewerThanTheRoom_HandsOverOnlyThose_AndTheRestIsWrittenAgain()
		{
			CommandQueue<int> queue = default;
			try
			{
				var items = queue.BeginWrite(8, out var room);
				Assert.AreEqual(8, room);
				for (var i = 0; i < 8; i++)
					items[i] = i;

				queue.EndWrite(3);
				queue.Write(100);
				CollectionAssert.AreEqual(new[] { 0, 1, 2, 100 }, ReadAll(ref queue));
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void BeginWrite_Zero_GivesNoRoom()
		{
			CommandQueue<int> queue = default;
			try
			{
				queue.BeginWrite(0, out var room);
				Assert.AreEqual(0, room);
				queue.EndWrite(0);
				Assert.AreEqual(0, queue.Snapshot());
				Assert.IsFalse(queue.TryRead(out _, out _));
				queue.Recycle();
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void BeginWrite_NotEnded_IsNotSeen()
		{
			CommandQueue<int> queue = default;
			try
			{
				queue.BeginWrite(5, out _)[0] = 7;
				Assert.AreEqual(0, queue.Snapshot());
				Assert.IsFalse(queue.TryRead(out _, out _));
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void TryRead_StopsAtTheSnapshot()
		{
			CommandQueue<int> queue = default;
			try
			{
				queue.Write(1);
				Assert.IsFalse(queue.TryRead(out _, out _), "Nothing before the first snapshot.");
				queue.Snapshot();
				queue.Write(2);
				Assert.IsTrue(queue.TryRead(out var items, out var count));
				Assert.AreEqual(1, count);
				Assert.AreEqual(1, items[0]);
				Assert.IsFalse(queue.TryRead(out _, out _));
				Assert.AreEqual(1, queue.Snapshot());
				Assert.IsTrue(queue.TryRead(out items, out count));
				Assert.AreEqual(1, count);
				Assert.AreEqual(2, items[0]);
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void Snapshot_Again_CountsWhatIsNotReadYet()
		{
			CommandQueue<int> queue = default;
			try
			{
				for (var i = 0; i < 10; i++)
					queue.Write(i);

				Assert.AreEqual(10, queue.Snapshot());
				queue.TryRead(4, out _, out _);
				Assert.AreEqual(6, queue.Snapshot());
				queue.Write(10);
				Assert.AreEqual(7, queue.Snapshot());
			}
			finally
			{
				queue.Dispose();
			}
		}

		[TestCase(0)]
		[TestCase(-1)]
		[TestCase(int.MinValue)]
		public void TryRead_MostNotAboveZero_ReadsNothing(int most)
		{
			CommandQueue<int> queue = default;
			try
			{
				queue.Write(5);
				queue.Snapshot();
				Assert.IsFalse(queue.TryRead(most, out var items, out var count));
				Assert.IsTrue(items == null);
				Assert.AreEqual(0, count);
				CollectionAssert.AreEqual(new[] { 5 }, ReadAll(ref queue), "Nothing was lost.");
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void TryRead_Most_SplitsAtChunkEnds_AndLosesNothing()
		{
			CommandQueue<int> queue = default;
			try
			{
				for (var i = 0; i < 1000; i++)
					queue.Write(i);

				queue.Snapshot();
				int next = 0, wanted = 0;
				while (next < 1000)
				{
					// 0 to 90 items that belong together
					wanted = (wanted + 37) % 91;
					for (var left = math.min(wanted, 1000 - next); left > 0;)
					{
						Assert.IsTrue(queue.TryRead(left, out var items, out var count));
						Assert.LessOrEqual(count, left);
						for (var i = 0; i < count; i++)
							Assert.AreEqual(next++, items[i]);

						left -= count;
					}
				}

				Assert.IsFalse(queue.TryRead(1, out _, out _));
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void TryRead_ItemsStayValid_WhileTheWriterGoesOn()
		{
			CommandQueue<int> queue = default;
			try
			{
				for (var i = 0; i < 200; i++)
					queue.Write(i);

				queue.Snapshot();
				var read = new List<(IntPtr Items, int Count)>();
				while (queue.TryRead(out var items, out var count))
					read.Add(((IntPtr)items, count));

				for (var i = 0; i < 20000; i++)
					queue.Write(-1);

				var next = 0;
				foreach (var (items, count) in read)
					for (var i = 0; i < count; i++)
						Assert.AreEqual(next++, ((int*)items)[i]);

				Assert.AreEqual(200, next);
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void Recycle_GivesOnlyChunksReadToTheEndBack()
		{
			CommandQueue<int> queue = default;
			try
			{
				for (var i = 0; i < 64 + 128 + 10; i++)
					queue.Write(i);

				AssertChunks(ref queue, 3, 0);
				queue.Snapshot();
				queue.TryRead(out _, out _);
				queue.Recycle();
				AssertChunks(ref queue, 3, 0, "Read to the end, but the reader hasn't left it.");
				queue.TryRead(1, out _, out _);
				queue.Recycle();
				AssertChunks(ref queue, 2, 1);
				queue.TryRead(out _, out _);
				queue.TryRead(out _, out _);
				queue.Recycle();
				AssertChunks(ref queue, 1, 2);
				queue.Recycle();
				AssertChunks(ref queue, 1, 2);
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void Recycle_UnreadItems_AreKept()
		{
			CommandQueue<int> queue = default;
			try
			{
				for (var i = 0; i < 300; i++)
					queue.Write(i);

				queue.Snapshot();
				var next = 0;
				while (queue.TryRead(7, out var items, out var count))
				{
					for (var i = 0; i < count; i++)
						Assert.AreEqual(next++, items[i]);

					queue.Recycle();
					queue.Write(-1);
				}

				Assert.AreEqual(300, next);
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void Write_AfterRecycle_UsesTheSameChunks()
		{
			CommandQueue<int> queue = default;
			try
			{
				Fill(ref queue, 5000);
				ReadAll(ref queue);
				queue.Recycle();
				queue.CountChunks(out var used, out var spare);
				var chunks = used + spare;
				for (var round = 0; round < 200; round++)
				{
					Fill(ref queue, 1000);
					Assert.AreEqual(1000, ReadAll(ref queue).Count);
					queue.Recycle();
					queue.CountChunks(out used, out spare);
					Assert.AreEqual(chunks, used + spare, "The queue grew without need, or lost a chunk.");
				}
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void Recycle_IdleForLong_FreesUnusedChunks_ButNotBefore()
		{
			CommandQueue<int> queue = default;
			try
			{
				Fill(ref queue, 5000);
				ReadAll(ref queue);
				queue.Recycle();
				queue.CountChunks(out _, out var spare);
				Assert.Greater(spare, 0);

				// An item in between starts the count again.
				for (var i = 0; i < CommandQueue<int>.IdleLimit - 1; i++)
					queue.Recycle();

				Fill(ref queue, 1);
				ReadAll(ref queue);
				queue.Recycle();
				for (var i = 0; i < CommandQueue<int>.IdleLimit - 1; i++)
				{
					queue.Snapshot();
					queue.Recycle();
				}

				AssertChunks(ref queue, 1, spare);
				queue.Recycle();
				AssertChunks(ref queue, 1, 0);
				queue.Recycle();
				Fill(ref queue, 10000);
				Assert.AreEqual(10000, ReadAll(ref queue).Count, "It works as before afterwards.");
			}
			finally
			{
				queue.Dispose();
			}
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(2)]
		[TestCase(3)]
		public void Dispose_InEveryState_LeavesAnEmptyQueueThatWorksAgain(int state)
		{
			CommandQueue<int> queue = default;
			Fill(ref queue, 1000);
			if (state > 0)
			{
				queue.Snapshot();
				queue.TryRead(out _, out _);
				queue.TryRead(out _, out _);
			}

			if (state > 1)
				queue.Recycle();

			if (state > 2)
				ReadAll(ref queue);

			queue.Dispose();
			Assert.AreEqual(0, queue.Snapshot());
			AssertChunks(ref queue, 0, 0);
			queue.Write(3);
			CollectionAssert.AreEqual(new[] { 3 }, ReadAll(ref queue));
			queue.Dispose();
		}

		[Test]
		public void Counters_PastIntMaxValue_GoOn()
		{
			CommandQueue<int> queue = default;
			try
			{
				// As after two billion items
				const int start = int.MaxValue - 100;
				foreach (var name in new[] { "_written", "_read", "_ready", "_idleAt" })
				{
					var field = typeof(CommandQueue<int>).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
					Assert.IsNotNull(field, name);
					*(int*)((byte*)&queue + UnsafeUtility.GetFieldOffset(field)) = start;
				}

				Assert.AreEqual(0, queue.Snapshot());
				for (var round = 0; round < 5; round++)
				{
					Fill(ref queue, 150);
					Assert.AreEqual(150, queue.Snapshot());
					var items = ReadAll(ref queue);
					Assert.AreEqual(150, items.Count);
					for (var i = 0; i < items.Count; i++)
						Assert.AreEqual(i, items[i]);

					queue.Recycle();
				}
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void RandomCalls_MatchAManagedQueue([Values(1u, 2u, 3u, 4u, 5u, 6u)] uint seed)
		{
			var random = new Random(seed);
			CommandQueue<int> queue = default;
			var expected = new Queue<int>();
			int next = 0, visible = 0;
			try
			{
				for (var step = 0; step < 20000; step++)
				{
					switch (random.NextInt(6))
					{
						case 0:
							queue.Write(next);
							expected.Enqueue(next++);
							break;
						case 1:
							var items = queue.BeginWrite(random.NextInt(300), out var room);
							var given = random.NextInt(room + 1);
							for (var i = 0; i < given; i++)
							{
								items[i] = next;
								expected.Enqueue(next++);
							}

							queue.EndWrite(given);
							break;
						case 2:
							visible = queue.Snapshot();
							Assert.AreEqual(expected.Count, visible);
							break;
						case 3:
						case 4:
							var most = random.NextInt(400);
							Assert.AreEqual(most > 0 && visible > 0, queue.TryRead(most, out var read, out var count));
							Assert.LessOrEqual(count, math.min(most, visible));
							for (var i = 0; i < count; i++)
								Assert.AreEqual(expected.Dequeue(), read[i]);

							visible -= count;
							break;
						default:
							queue.Recycle();
							break;
					}
				}
			}
			finally
			{
				queue.Dispose();
			}
		}

		[Test]
		public void OneWriterThread_OneReader_LosesNothing([Values(1, 50)] int batch)
		{
			const int total = 1000000;
			var queue = (CommandQueue<int>*)UnsafeUtility.Malloc(sizeof(CommandQueue<int>), 64, Unity.Collections.Allocator.Persistent);
			*queue = default;
			var writer = new Thread(() => WriteJob.WriteAll(queue, total, batch));
			try
			{
				writer.Start();
				Assert.AreEqual(total, ReadInOrder(queue, total, () => writer.IsAlive));
			}
			finally
			{
				writer.Join();
				queue->Dispose();
				UnsafeUtility.Free(queue, Unity.Collections.Allocator.Persistent);
			}
		}

		[Test]
		public void OneWriterJob_InBurst_LosesNothing([Values(1, 50)] int batch)
		{
			const int total = 5000000;
			var queue = (CommandQueue<int>*)UnsafeUtility.Malloc(sizeof(CommandQueue<int>), 64, Unity.Collections.Allocator.Persistent);
			*queue = default;
			var job = new WriteJob { Queue = queue, Total = total, Batch = batch }.Schedule();
			JobHandle.ScheduleBatchedJobs();
			try
			{
				Assert.AreEqual(total, ReadInOrder(queue, total, () => job.IsCompleted == false));
			}
			finally
			{
				job.Complete();
				queue->Dispose();
				UnsafeUtility.Free(queue, Unity.Collections.Allocator.Persistent);
			}
		}

		/// <summary>
		/// Data that belongs to a command is written before it and has its snapshot after it. The other way round the reader sees the command alone.
		/// </summary>
		[Test]
		public void Payload_SnapshotBeforeTheCommands_CanMissIt_AfterThemItCannot()
		{
			CommandQueue<int> commands = default;
			CommandQueue<int> payload = default;
			try
			{
				payload.Snapshot();
				for (var i = 0; i < 3; i++)
					payload.Write(i);

				commands.Write(3);
				commands.Snapshot();
				Assert.IsTrue(commands.TryRead(out var command, out _));
				Assert.IsFalse(payload.TryRead(*command, out _, out _), "Wrong order");
				payload.Snapshot();
				Assert.IsTrue(payload.TryRead(*command, out var items, out var count));
				Assert.AreEqual(3, count);
				Assert.AreEqual(2, items[2]);
			}
			finally
			{
				commands.Dispose();
				payload.Dispose();
			}
		}

		[Test]
		public void Payload_WrittenFirstAndSnapshotLast_IsAlwaysComplete()
		{
			const int total = 100000;
			var queues = (CommandQueue<int>*)UnsafeUtility.Malloc(2 * sizeof(CommandQueue<int>), 64, Unity.Collections.Allocator.Persistent);
			queues[0] = default;
			queues[1] = default;
			var writer = new Thread(() =>
			{
				var random = new Random(3);
				for (var i = 0; i < total; i++)
				{
					var length = random.NextInt(6);
					for (var k = 0; k < length; k++)
						queues[1].Write(i);

					queues[0].Write(length);
				}
			});
			writer.Start();
			var read = 0;
			var errors = 0;
			try
			{
				for (var isRunning = true; isRunning;)
				{
					isRunning = writer.IsAlive;
					queues[0].Snapshot();
					queues[1].Snapshot();
					while (queues[0].TryRead(out var lengths, out var count))
						for (var i = 0; i < count; i++, read++)
							for (var left = lengths[i]; left > 0;)
							{
								if (queues[1].TryRead(left, out var items, out var n) == false)
								{
									errors++;
									break;
								}

								for (var k = 0; k < n; k++)
									errors += items[k] == read ? 0 : 1;

								left -= n;
							}

					queues[0].Recycle();
					queues[1].Recycle();
				}
			}
			finally
			{
				writer.Join();
				queues[0].Dispose();
				queues[1].Dispose();
				UnsafeUtility.Free(queues, Unity.Collections.Allocator.Persistent);
			}

			Assert.AreEqual(0, errors);
			Assert.AreEqual(total, read);
		}

#if ENABLE_UNITY_COLLECTIONS_CHECKS
		[Test]
		public void BeginWrite_Negative_Throws()
		{
			CommandQueue<int> queue = default;
			Assert.Throws<ArgumentOutOfRangeException>(() => queue.BeginWrite(-1, out _));
			queue.Dispose();
		}

		[Test]
		public void EndWrite_OutsideTheRoom_Throws()
		{
			CommandQueue<int> queue = default;
			Assert.Throws<ArgumentOutOfRangeException>(() => queue.EndWrite(1), "Nothing was begun.");
			queue.BeginWrite(64, out _);
			Assert.Throws<ArgumentOutOfRangeException>(() => queue.EndWrite(65));
			Assert.Throws<ArgumentOutOfRangeException>(() => queue.EndWrite(-1));
			queue.EndWrite(64);
			Assert.AreEqual(64, queue.Snapshot());
			queue.Dispose();
		}
#endif

		private static void Fill(ref CommandQueue<int> queue, int count)
		{
			for (var i = 0; i < count; i++)
				queue.Write(i);
		}

		private static List<int> ReadAll(ref CommandQueue<int> queue)
		{
			var all = new List<int>();
			queue.Snapshot();
			while (queue.TryRead(out var items, out var count))
				for (var i = 0; i < count; i++)
					all.Add(items[i]);

			return all;
		}

		private static void AssertChunks(ref CommandQueue<int> queue, int used, int spare, string message = null)
		{
			queue.CountChunks(out var hasUsed, out var hasSpare);
			Assert.AreEqual(used, hasUsed, message);
			Assert.AreEqual(spare, hasSpare, message);
		}

		/// <returns>How many items came in the right order.</returns>
		private static int ReadInOrder(CommandQueue<int>* queue, int total, Func<bool> isWriting)
		{
			var next = 0;
			while (next < total)
			{
				// Asked first, so that nothing written before the end is missed.
				var goesOn = isWriting();
				var ready = queue->Snapshot();
				while (queue->TryRead(out var items, out var count))
				{
					ready -= count;
					for (var i = 0; i < count; i++)
						if (items[i] != next++)
							return next - 1;
				}

				if (ready != 0 || goesOn == false && next < total)
					return next;

				queue->Recycle();
			}

			return next;
		}

		[BurstCompile(CompileSynchronously = true)]
		private struct WriteJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public CommandQueue<int>* Queue;
			public int Total;
			public int Batch;

			public void Execute() => WriteAll(Queue, Total, Batch);

			public static void WriteAll(CommandQueue<int>* queue, int total, int batch)
			{
				for (var i = 0; i < total;)
				{
					if (batch == 1)
					{
						queue->Write(i++);
						continue;
					}

					var items = queue->BeginWrite(math.min(batch, total - i), out var room);
					for (var k = 0; k < room; k++)
						items[k] = i++;

					queue->EndWrite(room);
				}
			}
		}
	}
}
