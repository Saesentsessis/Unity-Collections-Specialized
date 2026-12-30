using System;
using System.Diagnostics;
using System.Threading;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;

namespace Saesentsessis.Collections.Tests
{
	public unsafe class CommandLanesTests
	{
		private static int _disposed;

		private struct Lane : IDisposable
		{
			public CommandQueue<int> Queue;
			public int Value;

			public void Dispose()
			{
				Queue.Dispose();
				_disposed++;
			}
		}

		[Test]
		public void Size_IsOnePointer() => Assert.AreEqual(sizeof(void*), sizeof(CommandLanes<Lane>));

		[Test]
		public void LaneIndices_FollowEachOther_AndHaveRoomForEveryThread()
		{
			Assert.AreEqual(0, CommandLaneIndex.Main);
			Assert.AreEqual(1, CommandLaneIndex.FirstShared);
			Assert.AreEqual(1 + JobsUtility.ThreadIndexCount, CommandLaneIndex.FirstOwned);
			Assert.AreEqual(CommandLaneIndex.FirstOwned + CommandLaneIndex.OwnedCount, CommandLaneIndex.Count);
			Assert.LessOrEqual(CommandLaneIndex.Count, ChangeConflicts.MaxLanes);
		}

		[Test]
		public void Default_IsNotCreated_AndDisposesNothing()
		{
			CommandLanes<Lane> lanes = default;
			Assert.IsFalse(lanes.IsCreated);
			lanes.Dispose();
		}

		[Test]
		public void Create_MakesNoLane()
		{
			var lanes = CommandLanes<Lane>.Create();
			_disposed = 0;
			Assert.IsTrue(lanes.IsCreated);
			Assert.AreEqual(0, lanes.End);
			for (var i = 0; i < CommandLaneIndex.Count; i++)
			{
				Assert.IsFalse(lanes.TryGet(i, out var lane));
				Assert.IsTrue(lane == null);
			}

			lanes.Dispose();
			Assert.IsFalse(lanes.IsCreated);
			Assert.AreEqual(0, _disposed);
			lanes.Dispose();
		}

		[Test]
		public void Indexer_MakesALaneOnce_Empty_AtACacheLineOfItsOwn()
		{
			var lanes = CommandLanes<Lane>.Create();
			try
			{
				ref var lane = ref lanes[3];
				Assert.AreEqual(0, lane.Value);
				Assert.AreEqual(0, lane.Queue.Snapshot());
				lane.Value = 7;
				Assert.AreEqual(7, lanes[3].Value);
				Assert.IsTrue(lanes.TryGet(3, out var same));
				Assert.IsTrue(UnsafeUtility.AddressOf(ref lane) == same);
				Assert.AreEqual(0, (long)same % 128);
				Assert.IsFalse(lanes.TryGet(2, out _));
				Assert.IsFalse(lanes.TryGet(4, out _));
			}
			finally
			{
				lanes.Dispose();
			}
		}

		[Test]
		public void End_IsPastTheHighestLaneUsed_AndNeverGoesBack()
		{
			var lanes = CommandLanes<Lane>.Create();
			try
			{
				lanes[0].Value = 1;
				Assert.AreEqual(1, lanes.End);
				lanes[5].Value = 1;
				Assert.AreEqual(6, lanes.End);
				lanes[2].Value = 1;
				Assert.AreEqual(6, lanes.End);
				lanes[CommandLaneIndex.Count - 1].Value = 1;
				Assert.AreEqual(CommandLaneIndex.Count, lanes.End);
			}
			finally
			{
				lanes.Dispose();
			}
		}

		[Test]
		public void Copy_IsTheSameLanes()
		{
			var lanes = CommandLanes<Lane>.Create();
			try
			{
				var copy = lanes;
				copy[1].Value = 9;
				Assert.AreEqual(9, lanes[1].Value);
				Assert.AreEqual(2, lanes.End);
			}
			finally
			{
				lanes.Dispose();
			}
		}

		[Test]
		public void Dispose_DisposesEveryUsedLaneOnce()
		{
			var lanes = CommandLanes<Lane>.Create();
			lanes[0].Queue.Write(1);
			lanes[4].Queue.Write(1);
			lanes[CommandLaneIndex.Count - 1].Queue.Write(1);
			_disposed = 0;
			lanes.Dispose();
			Assert.AreEqual(3, _disposed);
			lanes.Dispose();
			Assert.AreEqual(3, _disposed);
		}

		[Test]
		public void ManyThreads_MakeTheirLanesAtTheSameTime()
		{
			for (var round = 0; round < 50; round++)
			{
				var lanes = CommandLanes<Lane>.Create();
				var threads = new Thread[8];
				using var start = new ManualResetEventSlim();
				for (var t = 0; t < threads.Length; t++)
				{
					var index = t * 3;
					threads[t] = new Thread(() =>
					{
						start.Wait();
						for (var i = 0; i < 100; i++)
							lanes[index].Queue.Write(index * 1000 + i);
					});
					threads[t].Start();
				}

				start.Set();
				foreach (var thread in threads)
					thread.Join();

				Assert.AreEqual((threads.Length - 1) * 3 + 1, lanes.End);
				for (var i = 0; i < lanes.End; i++)
				{
					Assert.AreEqual(i % 3 == 0, lanes.TryGet(i, out var lane));
					if (lane == null)
						continue;

					Assert.AreEqual(100, lane->Queue.Snapshot());
					lane->Queue.TryRead(out var items, out _);
					Assert.AreEqual(i * 1000, items[0]);
				}

				lanes.Dispose();
			}
		}

		[Test]
		public void ManyThreads_MakeLanesAtOnce_EndCoversTheHighest()
		{
			const int threadCount = 4;
			const int rounds = 10000;
			CommandLanes<Lane> lanes = default;
			var wrong = 0;
			var started = 0;
			var finished = 0;
			var threads = new Thread[threadCount];
			for (var t = 0; t < threadCount; t++)
			{
				var index = t;
				threads[t] = new Thread(() =>
				{
					// Spinning, so that they start within nanoseconds of each other.
					for (var round = 1; ; round++)
					{
						if (WaitFor(ref started, round) == false)
							return;

						lanes[(index + round) % threadCount].Value = 1;
						Interlocked.Increment(ref finished);
					}
				});
				threads[t].Start();
			}

			// With fewer cores than threads each round takes far longer.
			var time = Stopwatch.StartNew();
			for (var round = 1; round <= rounds && time.ElapsedMilliseconds < 2000; round++)
			{
				lanes = CommandLanes<Lane>.Create();
				Volatile.Write(ref finished, 0);
				Volatile.Write(ref started, round);
				WaitFor(ref finished, threadCount);
				wrong += lanes.End == threadCount ? 0 : 1;
				lanes.Dispose();
			}

			Volatile.Write(ref started, -1);
			foreach (var thread in threads)
				thread.Join();

			Assert.AreEqual(0, wrong);
		}

		/// <returns>False once the value is -1.</returns>
		private static bool WaitFor(ref int value, int wanted)
		{
			for (var spins = 0; ; spins++)
			{
				var now = Volatile.Read(ref value);
				if (now == wanted || now == -1)
					return now == wanted;

				if (spins > 10000)
					Thread.Yield();
			}
		}

		[Test]
		public void ParallelJob_InBurst_RecordsToTheLaneOfItsThread()
		{
			const int total = 200000;
			var lanes = CommandLanes<Lane>.Create();
			try
			{
				new RecordJob { Lanes = lanes }.Schedule(total, 64).Complete();
				var seen = new bool[total];
				var count = 0;
				Assert.IsFalse(lanes.TryGet(CommandLaneIndex.Main, out _));
				for (var i = 0; i < lanes.End; i++)
				{
					if (lanes.TryGet(i, out var lane) == false)
						continue;

					lane->Queue.Snapshot();
					while (lane->Queue.TryRead(out var items, out var n))
						for (var k = 0; k < n; k++, count++)
						{
							if (seen[items[k]])
								Assert.Fail($"Item {items[k]} came twice.");

							seen[items[k]] = true;
						}
				}

				Assert.AreEqual(total, count);
			}
			finally
			{
				lanes.Dispose();
			}
		}

#if ENABLE_UNITY_COLLECTIONS_CHECKS
		[Test]
		public void LaneOutOfRange_Throws()
		{
			var lanes = CommandLanes<Lane>.Create();
			try
			{
				Assert.Throws<IndexOutOfRangeException>(() => lanes[-1].Value = 1);
				Assert.Throws<IndexOutOfRangeException>(() => lanes[CommandLaneIndex.Count].Value = 1);
				Assert.Throws<IndexOutOfRangeException>(() => lanes.TryGet(-1, out _));
				Assert.Throws<IndexOutOfRangeException>(() => lanes.TryGet(CommandLaneIndex.Count, out _));
			}
			finally
			{
				lanes.Dispose();
			}
		}
#endif

		[BurstCompile(CompileSynchronously = true)]
		private struct RecordJob : IJobParallelFor
		{
			public CommandLanes<Lane> Lanes;
			[NativeSetThreadIndex] private int _thread;

			public void Execute(int index) => Lanes[CommandLaneIndex.FirstShared + _thread].Queue.Write(index);
		}
	}
}
