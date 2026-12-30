using NUnit.Framework;
using Unity.Collections;
using UnityEngine.Profiling;

namespace Saesentsessis.Collections.Tests
{
	/// <summary>
	/// Nothing leaks: each case uses and disposes a type so often that anything left behind would add up to far more than the limit. Release players don't
	/// count their memory; there these tests only run the calls.
	/// </summary>
	public unsafe class RecordingMemoryTests
	{
		private const long Limit = 8 << 20;

		private struct Lane : System.IDisposable
		{
			public CommandQueue<long> Queue;

			public void Dispose() => Queue.Dispose();
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(2)]
		public void CommandQueue_Dispose_FreesEveryChunk(int state)
		{
			var before = Profiler.GetTotalAllocatedMemoryLong();
			for (var round = 0; round < 1000; round++)
			{
				CommandQueue<long> queue = default;
				Fill(ref queue, 5000);
				if (state > 0)
				{
					queue.Snapshot();
					queue.TryRead(out _, out _);
					queue.TryRead(out _, out _);
				}

				if (state > 1)
				{
					while (queue.TryRead(out _, out _))
					{
					}

					queue.Recycle();
				}

				queue.Dispose();
			}

			AssertNoGrowth(before);
		}

		[Test]
		public void CommandQueue_IdleFreeing_FreesTheChunks()
		{
			var queues = new CommandQueue<long>[400];
			var before = Profiler.GetTotalAllocatedMemoryLong();
			for (var i = 0; i < queues.Length; i++)
			{
				ref var queue = ref queues[i];
				Fill(ref queue, 5000);
				queue.Snapshot();
				while (queue.TryRead(out _, out _))
				{
				}

				for (var k = 0; k <= CommandQueue<long>.IdleLimit + 1; k++)
					queue.Recycle();
			}

			// The chunk that is written to next stays: 2,048 or 4,096 items of 8 bytes.
			var kept = Profiler.GetTotalAllocatedMemoryLong() - before;
			for (var i = 0; i < queues.Length; i++)
				queues[i].Dispose();

			Assert.Less(kept, queues.Length * 4096L * sizeof(long) + Limit);
			AssertNoGrowth(before);
		}

		[Test]
		public void CommandLanes_Dispose_FreesLanesAndTheirQueues()
		{
			var before = Profiler.GetTotalAllocatedMemoryLong();
			for (var round = 0; round < 2000; round++)
			{
				var lanes = CommandLanes<Lane>.Create();
				Fill(ref lanes[0].Queue, 1000);
				Fill(ref lanes[7].Queue, 1000);
				lanes.Dispose();
			}

			AssertNoGrowth(before);
		}

		[Test]
		public void ConcurrentHandleTable_Dispose_FreesEveryChunk()
		{
			var before = Profiler.GetTotalAllocatedMemoryLong();
			var ids = new NativeArray<int>(5000, Allocator.Persistent);
			for (var round = 0; round < 1000; round++)
			{
				var table = new ConcurrentHandleTable(0, 5000);
				table.Take((int*)Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafePtr(ids), ids.Length);
				table.Dispose();
			}

			ids.Dispose();
			AssertNoGrowth(before);
		}

		[Test]
		public void ChangeConflicts_GrowingAndDispose_FreeTheMarks()
		{
			var before = Profiler.GetTotalAllocatedMemoryLong();
			for (var round = 0; round < 1000; round++)
			{
				ChangeConflicts conflicts = default;
				conflicts.Begin(20000, 2);
				conflicts.Begin(40000, 2);
				conflicts.Dispose();
			}

			AssertNoGrowth(before);
		}

		[Test]
		public void WriterGates_OpenAndClose_UseTheSameMemory()
		{
			var before = Profiler.GetTotalAllocatedMemoryLong();
			for (uint epoch = 1; epoch <= 20000; epoch++)
				WriterGates.Close(WriterGates.Open(epoch), epoch);

			AssertNoGrowth(before);
		}

		private static void Fill(ref CommandQueue<long> queue, int count)
		{
			for (var i = 0; i < count; i++)
				queue.Write(i);
		}

		private static void AssertNoGrowth(long before) => Assert.Less(Profiler.GetTotalAllocatedMemoryLong() - before, Limit);
	}
}
