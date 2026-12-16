using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Collections.Benchmarks.SmallLists
{
	/// <summary>
	/// One flat array with a fixed number of slots per list: no allocation and no indirection, but every list reserves
	/// its maximum, so memory is <c>lists × MaxPerList</c> whatever the lists hold, and a full list refuses appends.
	/// </summary>
	[NoAlias]
	public unsafe struct FlatArrayListsStore<T> : ISmallListsStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		/// <summary>Four times the benchmarks' average list length.</summary>
		public const int MaxPerList = 32;

		[NativeDisableUnsafePtrRestriction]
		[NoAlias]
		private T* _elements;
		[NativeDisableUnsafePtrRestriction]
		[NoAlias]
		private int* _counts;
		private int _listCount;
		private AllocatorManager.AllocatorHandle _allocator;

		public void Create(int listCount, int elementHint, AllocatorManager.AllocatorHandle allocator)
		{
			_listCount = listCount;
			_allocator = allocator;
			_elements = AllocatorManager.Allocate<T>(allocator, listCount * MaxPerList);
			_counts = AllocatorManager.Allocate<int>(allocator, listCount);
			UnsafeUtility.MemClear(_counts, (long)listCount * sizeof(int));
		}

		public bool Append(int list, in T value)
		{
			var count = _counts[list];
			if (count == MaxPerList)
				return false;

			_elements[(long)list * MaxPerList + count] = value;
			_counts[list] = count + 1;
			return true;
		}

		public void RemoveAt(int list, int index)
		{
			var last = --_counts[list];
			var start = (long)list * MaxPerList;
			_elements[start + index] = _elements[start + last];
		}

		public int Count(int list) => _counts[list];

		public long Sum()
		{
			long sum = 0;
			for (var list = 0; list < _listCount; list++)
			{
				var count = _counts[list];
				var elements = _elements + (long)list * MaxPerList;
				for (var i = 0; i < count; i++)
					sum += elements[i].Value;
			}

			return sum;
		}

		public void Dispose()
		{
			if (_elements == null)
				return;

			AllocatorManager.Free(_allocator, _elements, _listCount * MaxPerList);
			AllocatorManager.Free(_allocator, _counts, _listCount);
			_elements = null;
			_counts = null;
		}
	}
}
