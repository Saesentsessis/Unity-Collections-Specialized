using Saesentsessis.Collections.Benchmarks.Stores.Unsafe;
using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Collections.Benchmarks.SmallLists
{
	/// <summary>
	/// This package's <see cref="UnsafeSegmentAllocator{T}"/>: every list is a <see cref="Segment"/> rented from one shared
	/// buffer, grown in place when its buddy is free.
	/// </summary>
	[NoAlias]
	public unsafe struct SegmentListsStore<T> : ISmallListsStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		private const int CacheLineBytes = 64;

		private static int FirstSegmentLength => CacheLineBytes / sizeof(T) > 1 ? CacheLineBytes / sizeof(T) : 1;

		[NativeDisableUnsafePtrRestriction]
		[NoAlias]
		private UnsafeSegmentAllocator<T>* _segments;
		[NativeDisableUnsafePtrRestriction]
		[NoAlias]
		private Segment* _lists;
		[NativeDisableUnsafePtrRestriction]
		[NoAlias]
		private int* _counts;
		private int _listCount;
		private AllocatorManager.AllocatorHandle _allocator;

		public void Create(int listCount, int elementHint, AllocatorManager.AllocatorHandle allocator)
		{
			_listCount = listCount;
			_allocator = allocator;
			_segments = UnsafeBox.Allocate(new UnsafeSegmentAllocator<T>(elementHint, allocator));
			_lists = AllocatorManager.Allocate<Segment>(allocator, listCount);
			_counts = AllocatorManager.Allocate<int>(allocator, listCount);
			UnsafeUtility.MemClear(_lists, (long)listCount * sizeof(Segment));
			UnsafeUtility.MemClear(_counts, (long)listCount * sizeof(int));
		}

		public bool Append(int list, in T value)
		{
			// A list's first segment holds one cache line, like UnsafeList's minimum capacity, so both layouts start
			// alike and then double.
			var count = _counts[list];
			if (count == _lists[list].Length)
				_segments->Resize(ref _lists[list], count == 0 ? FirstSegmentLength : count + 1);

			_segments->ElementAt(_lists[list], count) = value;
			_counts[list] = count + 1;
			return true;
		}

		public void RemoveAt(int list, int index)
		{
			var last = --_counts[list];
			_segments->ElementAt(_lists[list], index) = _segments->ElementAt(_lists[list], last);
		}

		public int Count(int list) => _counts[list];

		public long Sum()
		{
			long sum = 0;
			for (var list = 0; list < _listCount; list++)
			{
				var count = _counts[list];
				if (count == 0)
					continue;

				var elements = _segments->GetUnsafePtr(_lists[list]);
				for (var i = 0; i < count; i++)
					sum += elements[i].Value;
			}

			return sum;
		}

		public void Dispose()
		{
			if (_segments == null)
				return;

			_segments->Dispose();
			UnsafeBox.Free(_segments);
			AllocatorManager.Free(_allocator, _lists, _listCount);
			AllocatorManager.Free(_allocator, _counts, _listCount);
			_segments = null;
			_lists = null;
			_counts = null;
		}
	}
}
