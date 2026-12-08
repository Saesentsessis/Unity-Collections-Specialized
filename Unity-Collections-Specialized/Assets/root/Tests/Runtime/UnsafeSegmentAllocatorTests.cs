using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;

namespace Saesentsessis.Collections.Tests
{
	public class UnsafeSegmentAllocatorTests
	{
		[Test]
		public void Constructor_RoundsCapacityToAPowerOfTwo_AndStartsAllFree()
		{
			var segments = new UnsafeSegmentAllocator<int>(5, Allocator.Temp);
			try
			{
				Assert.IsTrue(segments.IsCreated);
				Assert.AreEqual(8, segments.Capacity);
				Assert.AreEqual(0, segments.RentedLength);
				Assert.AreEqual(1, segments.MinOrder, "4-byte elements: blocks of at least 2 (8 bytes).");

				// All free: one segment of the whole buffer fits without growing.
				var whole = segments.Rent(8);
				Assert.AreEqual(0, whole.Offset);
				Assert.AreEqual(8, segments.Capacity);
			}
			finally
			{
				segments.Dispose();
			}
		}

		[TestCase(1, 3)]
		[TestCase(2, 2)]
		[TestCase(4, 1)]
		[TestCase(8, 0)]
		[TestCase(12, 0)]
		public void MinOrder_MakesBlocksAtLeastEightBytes(int elementSize, int minOrder)
		{
			Assert.AreEqual(minOrder, MinOrder(elementSize));
		}

		[Test]
		public void Rent_RoundsUpToAPowerOfTwo_AndNeverOverlaps()
		{
			var segments = new UnsafeSegmentAllocator<int>(64, Allocator.Temp);
			try
			{
				var a = segments.Rent(1);
				var b = segments.Rent(3);
				var c = segments.Rent(9);
				var d = segments.Rent(2);

				Assert.AreEqual(2, a.Length, "At least the minimum order.");
				Assert.AreEqual(4, b.Length);
				Assert.AreEqual(16, c.Length);
				Assert.AreEqual(2, d.Length);
				Assert.AreEqual(24, segments.RentedLength);
				AssertDisjoint(a, b, c, d);
				foreach (var segment in new[] { a, b, c, d })
					Assert.AreEqual(0, segment.Offset % segment.Length, "A segment starts at a multiple of its length.");
			}
			finally
			{
				segments.Dispose();
			}
		}

		[Test]
		public void Return_CoalescesBuddies_BackIntoTheWholeBuffer()
		{
			var segments = new UnsafeSegmentAllocator<int>(32, Allocator.Temp);
			try
			{
				var rented = new List<Segment>();
				for (var i = 0; i < 16; i++)
					rented.Add(segments.Rent(2));

				Assert.AreEqual(32, segments.Capacity);

				// Return in a scrambled order: every pair still merges.
				foreach (var i in new[] { 5, 0, 15, 3, 8, 1, 12, 2, 9, 4, 14, 6, 11, 7, 13, 10 })
					segments.Return(rented[i]);

				Assert.AreEqual(0, segments.RentedLength);
				var whole = segments.Rent(32);
				Assert.AreEqual(0, whole.Offset);
				Assert.AreEqual(32, segments.Capacity, "The whole buffer was one free block again: no growth.");
			}
			finally
			{
				segments.Dispose();
			}
		}

		[Test]
		public void Rent_GrowsTheBuffer_AndKeepsEveryRentedElement()
		{
			var segments = new UnsafeSegmentAllocator<int>(4, Allocator.Temp);
			try
			{
				var rented = new List<Segment>();
				for (var i = 0; i < 40; i++)
				{
					var segment = segments.Rent(1 + i % 7);
					Fill(ref segments, segment, i);
					rented.Add(segment);
				}

				Assert.GreaterOrEqual(segments.Capacity, segments.RentedLength);
				AssertDisjoint(rented.ToArray());
				for (var i = 0; i < rented.Count; i++)
					AssertFilled(ref segments, rented[i], i);
			}
			finally
			{
				segments.Dispose();
			}
		}

		[Test]
		public void Grow_WithEverythingFree_MergesTheOldBufferWithTheNewHalf()
		{
			var segments = new UnsafeSegmentAllocator<int>(8, Allocator.Temp);
			try
			{
				var big = segments.Rent(32);
				Assert.AreEqual(32, segments.Capacity);
				segments.Return(big);

				var whole = segments.Rent(32);
				Assert.AreEqual(0, whole.Offset);
				Assert.AreEqual(32, segments.Capacity);
			}
			finally
			{
				segments.Dispose();
			}
		}

		[Test]
		public void Resize_GrowsInPlace_WhenTheUpperBuddyIsFree()
		{
			var segments = new UnsafeSegmentAllocator<int>(64, Allocator.Temp);
			try
			{
				var segment = segments.Rent(2);
				Fill(ref segments, segment, 7);
				var offset = segment.Offset;

				Assert.IsTrue(segments.Resize(ref segment, 16));
				Assert.AreEqual(offset, segment.Offset, "Grown in place.");
				Assert.AreEqual(16, segment.Length);
				Assert.AreEqual(16, segments.RentedLength);
				for (var i = 0; i < 2; i++)
					Assert.AreEqual(7 * 1000 + i, segments.ElementAt(segment, i));
			}
			finally
			{
				segments.Dispose();
			}
		}

		[Test]
		public void Resize_MovesAndCopies_WhenTheBuddyIsTaken()
		{
			var segments = new UnsafeSegmentAllocator<int>(64, Allocator.Temp);
			try
			{
				var segment = segments.Rent(4);
				var neighbour = segments.Rent(4);
				Fill(ref segments, segment, 3);
				Fill(ref segments, neighbour, 4);

				Assert.IsTrue(segments.Resize(ref segment, 5));
				Assert.AreEqual(8, segment.Length);
				Assert.AreEqual(12, segments.RentedLength);
				AssertDisjoint(segment, neighbour);
				for (var i = 0; i < 4; i++)
					Assert.AreEqual(3 * 1000 + i, segments.ElementAt(segment, i));

				AssertFilled(ref segments, neighbour, 4);
				Assert.IsFalse(segments.Resize(ref segment, 8), "Already long enough.");
			}
			finally
			{
				segments.Dispose();
			}
		}

		[Test]
		public void Resize_OfNull_Rents()
		{
			var segments = new UnsafeSegmentAllocator<int>(8, Allocator.Temp);
			try
			{
				var segment = Segment.Null;
				Assert.IsTrue(segments.Resize(ref segment, 3));
				Assert.AreEqual(4, segment.Length);
				segments.Return(Segment.Null);
				Assert.AreEqual(4, segments.RentedLength);
			}
			finally
			{
				segments.Dispose();
			}
		}

		[Test]
		public void Segment_DefaultIsNull()
		{
			Assert.IsTrue(default(Segment).IsNull);
			Assert.AreEqual(0, default(Segment).Length);
			Assert.AreEqual(-1, Segment.Null.Offset);
			Assert.IsFalse(new Segment(0, 1).IsNull);
		}

		[Test]
		public void Clear_ReturnsEverything()
		{
			var segments = new UnsafeSegmentAllocator<int>(16, Allocator.Temp);
			try
			{
				segments.Rent(4);
				segments.Rent(8);
				segments.Clear();
				Assert.AreEqual(0, segments.RentedLength);
				Assert.AreEqual(0, segments.Rent(16).Offset);
			}
			finally
			{
				segments.Dispose();
			}
		}

#if ENABLE_UNITY_COLLECTIONS_CHECKS
		[Test]
		public void Return_Twice_Throws()
		{
			var segments = new UnsafeSegmentAllocator<int>(16, Allocator.Temp);
			try
			{
				var segment = segments.Rent(4);
				segments.Rent(4);
				segments.Return(segment);
				Assert.Throws<ArgumentException>(() => segments.Return(segment));
			}
			finally
			{
				segments.Dispose();
			}
		}
#endif

		// Odd-sized elements: free list links are read and written unaligned.
		[Test]
		public void OddSizedElements_RentAndReturn()
		{
			var segments = new UnsafeSegmentAllocator<Bytes3>(4, Allocator.Temp);
			try
			{
				Assert.AreEqual(2, segments.MinOrder, "3-byte elements: blocks of at least 4 (12 bytes).");
				var rented = new List<Segment>();
				for (var i = 0; i < 20; i++)
				{
					var segment = segments.Rent(1 + i % 5);
					for (var j = 0; j < segment.Length; j++)
						segments.ElementAt(segment, j) = new Bytes3((byte)i);

					rented.Add(segment);
				}

				for (var i = 0; i < rented.Count; i += 2)
					segments.Return(rented[i]);

				for (var i = 1; i < rented.Count; i += 2)
				{
					for (var j = 0; j < rented[i].Length; j++)
						Assert.AreEqual((byte)i, segments.ElementAt(rented[i], j).A);
				}
			}
			finally
			{
				segments.Dispose();
			}
		}

		// Random rents, returns and resizes against a model: no overlap, content kept, everything coalesces at the end.
		[TestCase(1)]
		[TestCase(2)]
		[TestCase(3)]
		public void RandomOperations_MatchAModel(int seed)
		{
			var random = new Random(seed);
			var segments = new UnsafeSegmentAllocator<int>(1, Allocator.Temp);
			var live = new List<(Segment Segment, int Tag)>();
			try
			{
				for (var step = 0; step < 3000; step++)
				{
					var operation = random.Next(10);
					if (live.Count == 0 || operation < 4)
					{
						var segment = segments.Rent(random.Next(1, 40));
						Fill(ref segments, segment, step);
						live.Add((segment, step));
					}
					else if (operation < 7)
					{
						var index = random.Next(live.Count);
						segments.Return(live[index].Segment);
						live[index] = live[^1];
						live.RemoveAt(live.Count - 1);
					}
					else
					{
						var index = random.Next(live.Count);
						var (segment, tag) = live[index];
						var oldLength = segment.Length;
						segments.Resize(ref segment, random.Next(1, 70));
						for (var i = 0; i < oldLength; i++)
							Assert.AreEqual(tag * 1000 + i, segments.ElementAt(segment, i), $"step {step}: resize lost content");

						Fill(ref segments, segment, tag);
						live[index] = (segment, tag);
					}

					if (step % 97 == 0)
					{
						var all = live.ConvertAll(entry => entry.Segment).ToArray();
						AssertDisjoint(all);
						var rentedLength = 0;
						foreach (var (segment, tag) in live)
						{
							AssertFilled(ref segments, segment, tag);
							rentedLength += segment.Length;
						}

						Assert.AreEqual(rentedLength, segments.RentedLength);
					}
				}

				foreach (var (segment, _) in live)
					segments.Return(segment);

				Assert.AreEqual(0, segments.RentedLength);
				Assert.AreEqual(0, segments.Rent(segments.Capacity).Offset, "Everything coalesced into one block.");
			}
			finally
			{
				segments.Dispose();
			}
		}

		private static int MinOrder(int elementSize)
		{
			switch (elementSize)
			{
				case 1: return MinOrderOf<byte>();
				case 2: return MinOrderOf<short>();
				case 4: return MinOrderOf<int>();
				case 8: return MinOrderOf<long>();
				default: return MinOrderOf<Bytes12>();
			}
		}

		private static int MinOrderOf<T>() where T : unmanaged
		{
			var segments = new UnsafeSegmentAllocator<T>(1, Allocator.Temp);
			var minOrder = segments.MinOrder;
			segments.Dispose();
			return minOrder;
		}

		private static void Fill(ref UnsafeSegmentAllocator<int> segments, Segment segment, int tag)
		{
			for (var i = 0; i < segment.Length; i++)
				segments.ElementAt(segment, i) = tag * 1000 + i;
		}

		private static void AssertFilled(ref UnsafeSegmentAllocator<int> segments, Segment segment, int tag)
		{
			for (var i = 0; i < segment.Length; i++)
				Assert.AreEqual(tag * 1000 + i, segments.ElementAt(segment, i), $"{segment} element {i}");
		}

		private static void AssertDisjoint(params Segment[] segments)
		{
			var sorted = (Segment[])segments.Clone();
			Array.Sort(sorted, (a, b) => a.Offset.CompareTo(b.Offset));
			for (var i = 1; i < sorted.Length; i++)
				Assert.LessOrEqual(sorted[i - 1].Offset + sorted[i - 1].Length, sorted[i].Offset, $"{sorted[i - 1]} overlaps {sorted[i]}");
		}

		private struct Bytes12
		{
			public int A;
			public int B;
			public int C;
		}

		private readonly struct Bytes3
		{
			public readonly byte A;
			public readonly byte B;
			public readonly byte C;

			public Bytes3(byte value)
			{
				A = value;
				B = value;
				C = value;
			}
		}
	}
}
