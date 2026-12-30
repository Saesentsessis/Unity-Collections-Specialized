using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Saesentsessis.Collections.Tests
{
	public unsafe class WriterGatesTests
	{
		private const uint Epoch = 71;
		private const int Shared = CommandLaneIndex.FirstShared;

		[Test]
		public void Size_IsOneCacheLine_AndGatesStartAtOne()
		{
			Assert.AreEqual(64, sizeof(WriterGates));
			var gates = WriterGates.Open(Epoch);
			Assert.AreEqual(0, (long)gates % 64);
			WriterGates.Close(gates);
		}

		[Test]
		public void IsOpen_OnlyForItsEpoch_UntilClosed()
		{
			var gates = WriterGates.Open(Epoch);
			Assert.IsTrue(WriterGates.IsOpen(gates, Epoch));
			Assert.IsFalse(WriterGates.IsOpen(gates, Epoch + 1));
			Assert.IsFalse(WriterGates.IsOpen(gates, 0));
			Assert.IsFalse(WriterGates.IsOpen(null, Epoch));
			WriterGates.Close(gates);
			Assert.IsFalse(WriterGates.IsOpen(gates, Epoch));
			Assert.IsFalse(WriterGates.IsOpen(gates, 0), "Epoch 0 is nobody's.");
		}

		[Test]
		public void Open_AfterClose_UsesTheMemoryAgain_AndKeepsFormerWritersOut()
		{
			var gates = WriterGates.Open(Epoch);
			Assert.IsTrue(WriterGates.TryOwn(gates, out var lane, out var owner));
			WriterGates.Close(gates);
			var again = WriterGates.Open(Epoch + 1);
			Assert.IsTrue(gates == again);
			Assert.IsFalse(WriterGates.TryEnter(again, Epoch, Shared, 0));
			Assert.IsFalse(WriterGates.TryEnter(again, Epoch, lane, owner));
			Assert.IsFalse(WriterGates.TryEnter(again, Epoch + 1, lane, owner), "Nobody owns the lane any more.");
			WriterGates.Disown(again, Epoch, lane, owner);

			// All lanes are free again.
			for (var i = 0; i < CommandLaneIndex.OwnedCount; i++)
				Assert.IsTrue(WriterGates.TryOwn(again, out _, out _));

			WriterGates.Close(again);
		}

		[Test]
		public void Close_Twice_DoesNotShareTheMemory()
		{
			var gates = WriterGates.Open(Epoch);
			WriterGates.Close(gates);
			WriterGates.Close(gates);
			var a = WriterGates.Open(Epoch + 1);
			var b = WriterGates.Open(Epoch + 2);
			Assert.IsFalse(a == b);
			WriterGates.Close(a);
			Assert.IsTrue(WriterGates.IsOpen(b, Epoch + 2));
			WriterGates.Close(b);
		}

		[Test]
		public void TryEnter_EveryLaneButMain_ThenLeave()
		{
			var gates = WriterGates.Open(Epoch);
			for (var lane = Shared; lane < CommandLaneIndex.Count; lane++)
				Assert.IsTrue(WriterGates.TryEnter(gates, Epoch, lane, 0), $"Lane {lane}");

			for (var lane = Shared; lane < CommandLaneIndex.Count; lane++)
				WriterGates.Leave(gates, lane);

			Assert.IsTrue(WriterGates.IsOpen(gates, Epoch), "No gate lies on what they have in common.");
			for (var i = 0; i < 3; i++)
			{
				Assert.IsTrue(WriterGates.TryEnter(gates, Epoch, Shared, 0));
				WriterGates.Leave(gates, Shared);
			}

			WriterGates.Close(gates);
		}

		[Test]
		public void TryEnter_Refused_LeavesTheGateUnlocked()
		{
			var gates = WriterGates.Open(Epoch);
			Assert.IsTrue(WriterGates.TryOwn(gates, out var lane, out var owner));
			Assert.IsFalse(WriterGates.TryEnter(null, Epoch, lane, owner));
			Assert.IsFalse(WriterGates.TryEnter(gates, Epoch + 1, lane, owner));
			Assert.IsFalse(WriterGates.TryEnter(gates, Epoch, lane, 0), "Somebody owns it.");
			Assert.IsFalse(WriterGates.TryEnter(gates, Epoch, lane, owner + 1));
			Assert.IsTrue(WriterGates.TryEnter(gates, Epoch, lane, owner));
			WriterGates.Leave(gates, lane);
			WriterGates.Close(gates);
		}

		[Test]
		public void TryOwn_GivesEveryLaneOnce_ThenNone()
		{
			var gates = WriterGates.Open(Epoch);
			var lanes = new HashSet<int>();
			var owners = new HashSet<int>();
			for (var i = 0; i < CommandLaneIndex.OwnedCount; i++)
			{
				Assert.IsTrue(WriterGates.TryOwn(gates, out var lane, out var owner));
				Assert.IsTrue(lanes.Add(lane));
				Assert.IsTrue(owners.Add(owner));
				Assert.AreNotEqual(0, owner);
				Assert.GreaterOrEqual(lane, CommandLaneIndex.FirstOwned);
				Assert.Less(lane, CommandLaneIndex.Count);
			}

			Assert.IsFalse(WriterGates.TryOwn(gates, out var none, out var nobody));
			Assert.AreEqual(0, none);
			Assert.AreEqual(0, nobody);
			WriterGates.Close(gates);
		}

		[Test]
		public void Disown_FreesTheLane_ForSomebodyElseOnly()
		{
			var gates = WriterGates.Open(Epoch);
			for (var i = 1; i < CommandLaneIndex.OwnedCount; i++)
				WriterGates.TryOwn(gates, out _, out _);

			Assert.IsTrue(WriterGates.TryOwn(gates, out var lane, out var owner));
			WriterGates.Disown(gates, Epoch, lane, owner);
			Assert.IsFalse(WriterGates.TryEnter(gates, Epoch, lane, owner));
			Assert.IsTrue(WriterGates.TryOwn(gates, out var same, out var next));
			Assert.AreEqual(lane, same);
			Assert.AreNotEqual(owner, next);

			// A copy of the first writer is disposed late.
			WriterGates.Disown(gates, Epoch, lane, owner);
			Assert.IsTrue(WriterGates.TryEnter(gates, Epoch, lane, next));
			WriterGates.Leave(gates, lane);
			Assert.IsFalse(WriterGates.TryOwn(gates, out _, out _));
			WriterGates.Close(gates);
		}

		[Test]
		public void Disown_SharedWriterOrClosedGates_ChangesNothing()
		{
			var gates = WriterGates.Open(Epoch);
			WriterGates.Disown(gates, Epoch, Shared, 0);
			WriterGates.Disown(null, Epoch, Shared, 0);
			Assert.IsTrue(WriterGates.TryOwn(gates, out var lane, out var owner));
			WriterGates.Close(gates);
			Assert.DoesNotThrow(() => WriterGates.Disown(gates, Epoch, lane, owner));
		}

		[Test]
		public void TryEnter_LaneInUse_WaitsForLeave()
		{
			var gates = WriterGates.Open(Epoch);
			Assert.IsTrue(WriterGates.TryEnter(gates, Epoch, Shared, 0));
			var entered = 0;
			var thread = new Thread(() =>
			{
				if (WriterGates.TryEnter(gates, Epoch, Shared, 0))
				{
					Volatile.Write(ref entered, 1);
					WriterGates.Leave(gates, Shared);
				}
			});
			thread.Start();
			Thread.Sleep(30);
			Assert.AreEqual(0, Volatile.Read(ref entered));
			WriterGates.Leave(gates, Shared);
			Assert.IsTrue(thread.Join(5000));
			Assert.AreEqual(1, entered);
			WriterGates.Close(gates);
		}

		[Test]
		public void Close_WaitsForAWriterInside()
		{
			var gates = WriterGates.Open(Epoch);
			using var inside = new ManualResetEventSlim();
			var left = 0;
			var thread = new Thread(() =>
			{
				WriterGates.TryEnter(gates, Epoch, Shared + 1, 0);
				inside.Set();
				Thread.Sleep(50);
				Volatile.Write(ref left, 1);
				WriterGates.Leave(gates, Shared + 1);
			});
			thread.Start();
			inside.Wait();
			WriterGates.Close(gates);
			Assert.AreEqual(1, Volatile.Read(ref left));
			thread.Join();
		}

		[Test]
		public void ManyThreads_OnOneLane_TakeTurns()
		{
			const int perThread = 20000;
			var gates = WriterGates.Open(Epoch);
			var count = 0;
			var threads = new Thread[4];
			for (var t = 0; t < threads.Length; t++)
				threads[t] = new Thread(() =>
				{
					for (var i = 0; i < perThread; i++)
					{
						if (WriterGates.TryEnter(gates, Epoch, Shared, 0) == false)
							continue;

						count++;
						WriterGates.Leave(gates, Shared);
					}
				});

			foreach (var thread in threads)
				thread.Start();

			foreach (var thread in threads)
				thread.Join();

			WriterGates.Close(gates);
			Assert.AreEqual(threads.Length * perThread, count);
		}

		[Test]
		public void ManyThreads_OwnAndDisown_NeverShareALane()
		{
			var gates = WriterGates.Open(Epoch);
			var users = new int[CommandLaneIndex.Count];
			var errors = 0;
			var threads = new Thread[6];
			for (var t = 0; t < threads.Length; t++)
				threads[t] = new Thread(() =>
				{
					for (var i = 0; i < 10000; i++)
					{
						if (WriterGates.TryOwn(gates, out var lane, out var owner) == false || Interlocked.Increment(ref users[lane]) != 1
							|| WriterGates.TryEnter(gates, Epoch, lane, owner) == false)
						{
							Interlocked.Increment(ref errors);
							continue;
						}

						WriterGates.Leave(gates, lane);
						Interlocked.Decrement(ref users[lane]);
						WriterGates.Disown(gates, Epoch, lane, owner);
					}
				});

			foreach (var thread in threads)
				thread.Start();

			foreach (var thread in threads)
				thread.Join();

			Assert.AreEqual(0, errors);
			for (var i = 0; i < CommandLaneIndex.OwnedCount; i++)
				Assert.IsTrue(WriterGates.TryOwn(gates, out _, out _), "A lane got lost.");

			WriterGates.Close(gates);
		}

		/// <summary>
		/// The reason they exist: memory is given up while threads still record to it.
		/// </summary>
		[Test]
		public void Close_WhileThreadsWrite_NobodyIsInsideAfterwards()
		{
			for (uint round = 1; round <= 300; round++)
			{
				var gates = WriterGates.Open(round);
				var isGone = 0;
				var errors = 0;
				var running = 0;
				var threads = new Thread[4];
				for (var t = 0; t < threads.Length; t++)
				{
					var lane = Shared + t;
					var epoch = round;
					threads[t] = new Thread(() =>
					{
						Interlocked.Increment(ref running);
						while (WriterGates.TryEnter(gates, epoch, lane, 0))
						{
							if (Volatile.Read(ref isGone) != 0)
								Interlocked.Increment(ref errors);

							WriterGates.Leave(gates, lane);
						}
					});
					threads[t].Start();
				}

				while (Volatile.Read(ref running) < threads.Length)
					Thread.Yield();

				WriterGates.Close(gates);
				Volatile.Write(ref isGone, 1);
				foreach (var thread in threads)
					Assert.IsTrue(thread.Join(5000));

				Assert.AreEqual(0, errors);
			}
		}

		[Test]
		public void ParallelJob_InBurst_EntersTheLaneOfItsThread()
		{
			const int total = 100000;
			var gates = WriterGates.Open(Epoch);
			var counts = new NativeArray<int>(CommandLaneIndex.Count, Allocator.TempJob);
			new CountJob { Gates = gates, Epoch = Epoch, Counts = (int*)counts.GetUnsafePtr() }.Schedule(total, 16).Complete();
			var sum = 0;
			foreach (var count in counts)
				sum += count;

			Assert.AreEqual(total, sum);

			// The epoch is over: a job that comes late does nothing.
			WriterGates.Close(gates);
			new CountJob { Gates = gates, Epoch = Epoch, Counts = (int*)counts.GetUnsafePtr() }.Schedule(total, 16).Complete();
			foreach (var count in counts)
				sum -= count;

			counts.Dispose();
			Assert.AreEqual(0, sum);
		}

#if ENABLE_UNITY_COLLECTIONS_CHECKS
		[Test]
		public void BadEpochOrLane_Throws()
		{
			Assert.Throws<ArgumentException>(() => WriterGates.Open(0));
			var gates = WriterGates.Open(Epoch);
			Assert.Throws<ArgumentOutOfRangeException>(() => WriterGates.TryEnter(gates, Epoch, CommandLaneIndex.Main, 0));
			Assert.Throws<ArgumentOutOfRangeException>(() => WriterGates.TryEnter(gates, Epoch, CommandLaneIndex.Count, 0));
			Assert.Throws<ArgumentOutOfRangeException>(() => WriterGates.Leave(gates, -1));
			WriterGates.Close(gates);
		}
#endif

		[BurstCompile(CompileSynchronously = true)]
		private struct CountJob : IJobParallelFor
		{
			[NativeDisableUnsafePtrRestriction] public WriterGates* Gates;
			[NativeDisableUnsafePtrRestriction] public int* Counts;
			public uint Epoch;
			[NativeSetThreadIndex] private int _thread;

			public void Execute(int index)
			{
				var lane = CommandLaneIndex.FirstShared + _thread;
				if (WriterGates.TryEnter(Gates, Epoch, lane, 0) == false)
					return;

				Counts[lane]++;
				WriterGates.Leave(Gates, lane);
			}
		}
	}
}
