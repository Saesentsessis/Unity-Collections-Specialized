using System;
using NUnit.Framework;
using Unity.Collections;

namespace Saesentsessis.Collections.Tests
{
	/// <summary>
	/// RemoveRange on every container: a batch must leave a list exactly as removing the same handles one at a time does
	/// (same length, same dense order, same live and dead handles), and report how many it removed.
	/// </summary>
	public unsafe class RemoveRangeTests
	{
		private const int ElementCount = 64;

		[Test]
		public void UnsafeList_RemoveRange_MatchesTryRemoveOneByOne()
		{
			var batch = new UnsafeStableIndexList<int>(4, Allocator.Temp);
			var single = new UnsafeStableIndexList<int>(4, Allocator.Temp);
			var handles = new StableIndexHandle[ElementCount];
			try
			{
				for (var i = 0; i < ElementCount; i++)
				{
					handles[i] = batch.Add(i);
					Assert.AreEqual(handles[i], single.Add(i));
				}

				var toRemove = MixedRemovals(handles, out var expectedRemoved);
				int removed;
				fixed (StableIndexHandle* pointer = toRemove)
					removed = batch.RemoveRange(pointer, toRemove.Length);

				var removedOneByOne = 0;
				foreach (var handle in toRemove)
				{
					if (single.TryRemove(handle))
						removedOneByOne++;
				}

				Assert.AreEqual(expectedRemoved, removed);
				Assert.AreEqual(removedOneByOne, removed);
				Assert.AreEqual(single.Length, batch.Length);
				for (var i = 0; i < batch.Length; i++)
					Assert.AreEqual(single[i], batch[i], $"dense index {i}");

				foreach (var handle in handles)
				{
					Assert.AreEqual(single.IsValid(handle), batch.IsValid(handle));
					if (batch.IsValid(handle))
						Assert.AreEqual(single[handle], batch[handle]);
				}
			}
			finally
			{
				batch.Dispose();
				single.Dispose();
			}
		}

		[Test]
		public void UnsafeList_RemoveRangeSpan_MatchesPointerOverload()
		{
			var fromSpan = new UnsafeStableIndexList<int>(4, Allocator.Temp);
			var fromPointer = new UnsafeStableIndexList<int>(4, Allocator.Temp);
			var handles = new StableIndexHandle[ElementCount];
			try
			{
				for (var i = 0; i < ElementCount; i++)
				{
					handles[i] = fromSpan.Add(i);
					fromPointer.Add(i);
				}

				var toRemove = MixedRemovals(handles, out var expectedRemoved);
				Assert.AreEqual(expectedRemoved, fromSpan.RemoveRange(toRemove));
				fixed (StableIndexHandle* pointer = toRemove)
					Assert.AreEqual(expectedRemoved, fromPointer.RemoveRange(pointer, toRemove.Length));

				Assert.AreEqual(fromPointer.Length, fromSpan.Length);
				for (var i = 0; i < fromSpan.Length; i++)
					Assert.AreEqual(fromPointer[i], fromSpan[i]);
			}
			finally
			{
				fromSpan.Dispose();
				fromPointer.Dispose();
			}
		}

		[Test]
		public void UnsafeList_RemoveRangeEverything_EmptiesTheListAndOldHandlesStayDead()
		{
			var list = new UnsafeStableIndexList<int>(4, Allocator.Temp);
			var handles = new StableIndexHandle[ElementCount];
			try
			{
				for (var i = 0; i < ElementCount; i++)
					handles[i] = list.Add(i);

				Shuffle(handles, 7);
				Assert.AreEqual(ElementCount, list.RemoveRange(handles));
				Assert.AreEqual(0, list.Length);

				var reused = list.Add(1000);
				foreach (var handle in handles)
					Assert.IsFalse(list.IsValid(handle));
				Assert.IsTrue(list.IsValid(reused));
				Assert.AreEqual(1000, list[reused]);
			}
			finally
			{
				list.Dispose();
			}
		}

		[Test]
		public void UnsafeList_RemoveRangeEmpty_RemovesNothing()
		{
			var list = new UnsafeStableIndexList<int>(4, Allocator.Temp);
			try
			{
				list.Add(1);
				Assert.AreEqual(0, list.RemoveRange(ReadOnlySpan<StableIndexHandle>.Empty));
				Assert.AreEqual(1, list.Length);
			}
			finally
			{
				list.Dispose();
			}
		}

		[Test]
		public void SlotAllocator_RemoveRange_MatchesReleaseOneByOne()
		{
			var batch = new UnsafeSlotAllocator(4, Allocator.Temp);
			var single = new UnsafeSlotAllocator(4, Allocator.Temp);
			var handles = new StableIndexHandle[ElementCount];
			try
			{
				for (var i = 0; i < ElementCount; i++)
				{
					var id = batch.Allocate(out var version);
					handles[i] = new StableIndexHandle(id, version);
					Assert.AreEqual(id, single.Allocate(out var singleVersion));
					Assert.AreEqual(version, singleVersion);
				}

				var toRemove = MixedRemovals(handles, out var expectedRemoved);
				Assert.AreEqual(expectedRemoved, batch.RemoveRange(toRemove));
				foreach (var handle in toRemove)
					single.Release(handle.Index, handle.Version, out _, out _);

				Assert.AreEqual(single.Length, batch.Length);
				foreach (var handle in handles)
					Assert.AreEqual(single.IsValid(handle.Index, handle.Version), batch.IsValid(handle.Index, handle.Version));
			}
			finally
			{
				batch.Dispose();
				single.Dispose();
			}
		}

		[Test]
		public void UnsafeGenerationalList_RemoveRange_BumpsOnceOnlyWhenSomethingWasRemoved()
		{
			var list = new UnsafeGenerationalStableIndexList<int>(4, Allocator.Temp);
			try
			{
				var first = list.Add(1);
				var second = list.Add(2);
				list.Add(3);
				var before = list.Generation;

				Assert.AreEqual(2, list.RemoveRange(new[] { first, second }));
				Assert.AreEqual(before + 1, list.Generation);
				Assert.AreEqual(1, list.Length);

				Assert.AreEqual(0, list.RemoveRange(new[] { first, second }));
				Assert.AreEqual(before + 1, list.Generation);
			}
			finally
			{
				list.Dispose();
			}
		}

		[Test]
		public void NativeList_RemoveRange_MatchesRemoveOneByOne([Values] bool fromNativeArray)
		{
			var batch = new NativeStableIndexList<int>(4, Allocator.Temp);
			var single = new NativeStableIndexList<int>(4, Allocator.Temp);
			var handles = new StableIndexHandle[ElementCount];
			try
			{
				for (var i = 0; i < ElementCount; i++)
				{
					handles[i] = batch.Add(i);
					single.Add(i);
				}

				var toRemove = ValidRemovals(handles);
				int removed;
				if (fromNativeArray)
				{
					using var array = new NativeArray<StableIndexHandle>(toRemove, Allocator.Temp);
					removed = batch.RemoveRange(array);
				}
				else
					removed = batch.RemoveRange(toRemove);

				foreach (var handle in toRemove)
					single.Remove(handle);

				Assert.AreEqual(toRemove.Length, removed);
				Assert.AreEqual(single.Length, batch.Length);
				for (var i = 0; i < batch.Length; i++)
					Assert.AreEqual(single[i], batch[i], $"dense index {i}");
			}
			finally
			{
				batch.Dispose();
				single.Dispose();
			}
		}

		[Test]
		public void NativeGenerationalList_RemoveRange_RemovesAndBumpsOnce([Values] bool fromNativeArray)
		{
			var list = new NativeGenerationalStableIndexList<int>(4, Allocator.Temp);
			try
			{
				var first = list.Add(1);
				list.Add(2);
				var third = list.Add(3);
				var before = list.Generation;
				var toRemove = new[] { third, first };

				int removed;
				if (fromNativeArray)
				{
					using var array = new NativeArray<StableIndexHandle>(toRemove, Allocator.Temp);
					removed = list.RemoveRange(array);
				}
				else
					removed = list.RemoveRange(toRemove);

				Assert.AreEqual(2, removed);
				Assert.AreEqual(1, list.Length);
				Assert.AreEqual(2, list[0]);
				Assert.AreEqual(before + 1, list.Generation);
			}
			finally
			{
				list.Dispose();
			}
		}

		[Test]
		public void ManagedList_RemoveRange_MatchesRemoveOneByOne()
		{
			var batch = new StableIndexList<string>(4, Allocator.Temp);
			var single = new StableIndexList<string>(4, Allocator.Temp);
			var handles = new StableIndexHandle[ElementCount];
			try
			{
				for (var i = 0; i < ElementCount; i++)
				{
					handles[i] = batch.Add(i.ToString());
					single.Add(i.ToString());
				}

				var toRemove = ValidRemovals(handles);
				Assert.AreEqual(toRemove.Length, batch.RemoveRange(toRemove));
				foreach (var handle in toRemove)
					single.Remove(handle);

				Assert.AreEqual(single.Length, batch.Length);
				for (var i = 0; i < batch.Length; i++)
					Assert.AreEqual(single[i], batch[i], $"dense index {i}");
				foreach (var handle in handles)
					Assert.AreEqual(single.IsValid(handle), batch.IsValid(handle));
			}
			finally
			{
				batch.Dispose();
				single.Dispose();
			}
		}

		[Test]
		public void ManagedGenerationalList_RemoveRange_BumpsOnce()
		{
			var list = new GenerationalStableIndexList<int>(4, Allocator.Temp);
			try
			{
				var first = list.Add(1);
				var second = list.Add(2);
				var before = list.Generation;

				Assert.AreEqual(2, list.RemoveRange(new[] { second, first }));
				Assert.AreEqual(0, list.Length);
				Assert.AreEqual(before + 1, list.Generation);
			}
			finally
			{
				list.Dispose();
			}
		}

#if ENABLE_UNITY_COLLECTIONS_CHECKS
		[Test]
		public void CheckedLists_RemoveRangeWithAStaleOrRepeatedHandle_ThrowsAndRemovesNothing()
		{
			var native = new NativeStableIndexList<int>(4, Allocator.Temp);
			var managed = new StableIndexList<int>(4, Allocator.Temp);
			try
			{
				var nativeKept = native.Add(1);
				var nativeStale = native.Add(2);
				native.Remove(nativeStale);
				var managedKept = managed.Add(1);
				var managedStale = managed.Add(2);
				managed.Remove(managedStale);

				Assert.Throws<ArgumentException>(() => native.RemoveRange(new[] { nativeKept, nativeStale }));
				Assert.Throws<ArgumentException>(() => native.RemoveRange(new[] { nativeKept, nativeKept }));
				Assert.Throws<ArgumentException>(() => managed.RemoveRange(new[] { managedKept, managedStale }));
				Assert.Throws<ArgumentException>(() => managed.RemoveRange(new[] { managedKept, managedKept }));

				Assert.IsTrue(native.IsValid(nativeKept));
				Assert.AreEqual(1, native.Length);
				Assert.IsTrue(managed.IsValid(managedKept));
				Assert.AreEqual(1, managed.Length);
			}
			finally
			{
				native.Dispose();
				managed.Dispose();
			}
		}

		[Test]
		public void UnsafeList_RemoveRangeNegativeCount_Throws()
		{
			var list = new UnsafeStableIndexList<int>(4, Allocator.Temp);
			try
			{
				var handle = list.Add(1);
				var threw = false;
				try
				{
					list.RemoveRange(&handle, -1);
				}
				catch (ArgumentOutOfRangeException)
				{
					threw = true;
				}

				Assert.IsTrue(threw);
				Assert.AreEqual(1, list.Length);
			}
			finally
			{
				list.Dispose();
			}
		}
#endif

		/// <summary>
		/// Every third handle in a shuffled order, plus a stale handle (version off by one), an out-of-range handle,
		/// <see cref="StableIndexHandle.Null"/> and a repeat of the first removal: the unsafe tier must skip the last four.
		/// </summary>
		private static StableIndexHandle[] MixedRemovals(StableIndexHandle[] handles, out int expectedRemoved)
		{
			var valid = ValidRemovals(handles);
			var removals = new StableIndexHandle[valid.Length + 4];
			Array.Copy(valid, removals, valid.Length);
			removals[valid.Length] = new StableIndexHandle(handles[1].Index, handles[1].Version + 1);
			removals[valid.Length + 1] = new StableIndexHandle(ElementCount * 1000, 1);
			removals[valid.Length + 2] = StableIndexHandle.Null;
			removals[valid.Length + 3] = valid[0];
			expectedRemoved = valid.Length;
			return removals;
		}

		/// <summary>Every third handle, shuffled with a fixed seed.</summary>
		private static StableIndexHandle[] ValidRemovals(StableIndexHandle[] handles)
		{
			var removals = new StableIndexHandle[(handles.Length + 2) / 3];
			for (var i = 0; i < removals.Length; i++)
				removals[i] = handles[i * 3];

			Shuffle(removals, 11);
			return removals;
		}

		private static void Shuffle(StableIndexHandle[] handles, int seed)
		{
			var random = new Random(seed);
			for (var i = handles.Length - 1; i > 0; i--)
			{
				var j = random.Next(i + 1);
				(handles[i], handles[j]) = (handles[j], handles[i]);
			}
		}
	}
}
