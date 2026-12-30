using System;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

namespace Saesentsessis.Collections.Tests
{
	public unsafe class ChangeConflictsTests
	{
#if UNITY_EDITOR || DEVELOPMENT_BUILD
		private const int One = 1;
#else
		private const int One = 0;
#endif

		[Test]
		public void Size_HasNoGaps() => Assert.AreEqual(sizeof(void*) + 2 * sizeof(int), sizeof(ChangeConflicts));

		[Test]
		public void Note_AnotherLane_Counts_TheSameLaneDoesNot()
		{
			ChangeConflicts conflicts = default;
			var count = 0;
			try
			{
				conflicts.Begin(4, 3);
				conflicts.Note(0, 0, ref count);
				conflicts.Note(0, 0, ref count);
				conflicts.Note(1, 1, ref count);
				conflicts.Note(3, 2, ref count);
				Assert.AreEqual(0, count);
				conflicts.Note(0, 1, ref count);
				Assert.AreEqual(One, count);
				conflicts.Note(0, 1, ref count);
				Assert.AreEqual(One, count);
				conflicts.Note(0, 0, ref count);
				Assert.AreEqual(2 * One, count);
				conflicts.Note(3, 0, ref count);
				Assert.AreEqual(3 * One, count);
			}
			finally
			{
				conflicts.Dispose();
			}
		}

		[Test]
		public void Begin_ForgetsWhatWasBefore()
		{
			ChangeConflicts conflicts = default;
			var count = 0;
			try
			{
				for (var i = 0; i < 5; i++)
				{
					conflicts.Begin(100, 2);
					for (var item = 0; item < 100; item++)
						conflicts.Note(item, i % 2, ref count);
				}

				Assert.AreEqual(0, count);
			}
			finally
			{
				conflicts.Dispose();
			}
		}

		[TestCase(0)]
		[TestCase(1)]
		public void Begin_OneLane_LooksForNothing(int lanes)
		{
			ChangeConflicts conflicts = default;
			var count = 0;
			try
			{
				conflicts.Begin(10, 2);
				conflicts.Note(3, 1, ref count);
				conflicts.Begin(10, lanes);
				conflicts.Note(3, 0, ref count);
				conflicts.Note(3, 1, ref count);
				conflicts.Note(9999, 1, ref count);
				Assert.AreEqual(0, count);
			}
			finally
			{
				conflicts.Dispose();
			}
		}

		[Test]
		public void Default_AndNoItems_DoNothing()
		{
			ChangeConflicts conflicts = default;
			var count = 0;
			conflicts.Note(5, 1, ref count);
			conflicts.Begin(0, 2);
			conflicts.Note(5, 1, ref count);
			Assert.AreEqual(0, count);
			conflicts.Dispose();
			conflicts.Dispose();
		}

		[Test]
		public void Begin_MoreAndFewerItems_CoversEveryItem()
		{
			ChangeConflicts conflicts = default;
			try
			{
				foreach (var items in new[] { 1, 7, 8, 9, 5000, 3, 5000, 5001 })
				{
					var count = 0;
					conflicts.Begin(items, 2);
					for (var lane = 0; lane < 2; lane++)
						for (var i = 0; i < items; i++)
							conflicts.Note(i, lane, ref count);

					Assert.AreEqual(items * One, count);
				}
			}
			finally
			{
				conflicts.Dispose();
			}
		}

		[Test]
		public void Note_HighestLane_IsToldApart()
		{
			ChangeConflicts conflicts = default;
			var count = 0;
			try
			{
				conflicts.Begin(1, 2);
				conflicts.Note(0, ChangeConflicts.MaxLanes - 1, ref count);
				conflicts.Note(0, ChangeConflicts.MaxLanes - 1, ref count);
				Assert.AreEqual(0, count);
				conflicts.Note(0, 0, ref count);
				Assert.AreEqual(One, count);
			}
			finally
			{
				conflicts.Dispose();
			}
		}

		[Test]
		public void Job_InBurst_Counts()
		{
			using var count = new NativeArray<int>(1, Allocator.TempJob);
			new NoteJob { Count = count }.Schedule().Complete();
			Assert.AreEqual(1000 * One, count[0]);
		}

		/// <summary>
		/// Without checks a lane too high for a mark must not look like another one.
		/// </summary>
		[Test]
		public void Note_LaneTooHigh_WithoutChecks_IsLeftOut()
		{
			using var count = new NativeArray<int>(1, Allocator.TempJob);
			new TooHighJob { Count = count }.Schedule().Complete();
			Assert.AreEqual(One, count[0], "Only lane 4 after lane 3 counts.");
		}

#if ENABLE_UNITY_COLLECTIONS_CHECKS && (UNITY_EDITOR || DEVELOPMENT_BUILD)
		[Test]
		public void Note_OutOfRange_Throws()
		{
			ChangeConflicts conflicts = default;
			var count = 0;
			try
			{
				conflicts.Begin(4, 2);
				Assert.Throws<IndexOutOfRangeException>(() => conflicts.Note(4, 0, ref count));
				Assert.Throws<IndexOutOfRangeException>(() => conflicts.Note(-1, 0, ref count));
				Assert.Throws<IndexOutOfRangeException>(() => conflicts.Note(0, ChangeConflicts.MaxLanes, ref count));
				Assert.Throws<IndexOutOfRangeException>(() => conflicts.Note(0, -1, ref count));
			}
			finally
			{
				conflicts.Dispose();
			}
		}
#endif

		[BurstCompile(CompileSynchronously = true, DisableSafetyChecks = true)]
		private struct TooHighJob : IJob
		{
			public NativeArray<int> Count;

			public void Execute()
			{
				ChangeConflicts conflicts = default;
				var count = 0;
				conflicts.Begin(2, 3);

				// 255 would become the mark for "none", 256 the one of lane 0.
				conflicts.Note(0, 3, ref count);
				conflicts.Note(0, ChangeConflicts.MaxLanes, ref count);
				conflicts.Note(0, ChangeConflicts.MaxLanes + 1, ref count);
				conflicts.Note(0, -1, ref count);
				conflicts.Note(0, 3, ref count);
				conflicts.Note(0, 4, ref count);
				conflicts.Note(1, ChangeConflicts.MaxLanes + 1, ref count);
				conflicts.Note(1, 5, ref count);
				conflicts.Dispose();
				Count[0] = count;
			}
		}

		[BurstCompile(CompileSynchronously = true)]
		private struct NoteJob : IJob
		{
			public NativeArray<int> Count;

			public void Execute()
			{
				ChangeConflicts conflicts = default;
				var count = 0;
				conflicts.Begin(1000, 2);
				for (var i = 0; i < 2000; i++)
					conflicts.Note(i % 1000, i / 1000, ref count);

				conflicts.Dispose();
				Count[0] = count;
			}
		}
	}
}
