using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Collections.Benchmarks.SmallLists
{
	/// <summary>
	/// One <see cref="UnsafeList{T}"/> per list, created on its first append: an allocation per list and per growth, each
	/// list somewhere else in memory.
	/// </summary>
	[NoAlias]
	public unsafe struct UnsafeListPerListStore<T> : ISmallListsStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		[NativeDisableUnsafePtrRestriction]
		[NoAlias]
		private UnsafeList<T>* _lists;
		private int _listCount;

		public void Create(int listCount, int elementHint)
		{
			_listCount = listCount;
			var bytes = (long)listCount * UnsafeUtility.SizeOf<UnsafeList<T>>();
			_lists = (UnsafeList<T>*)UnsafeUtility.Malloc(bytes, UnsafeUtility.AlignOf<UnsafeList<T>>(), Allocator.Persistent);
			UnsafeUtility.MemClear(_lists, bytes);
		}

		public bool Append(int list, in T value)
		{
			if (_lists[list].IsCreated == false)
				_lists[list] = new UnsafeList<T>(1, Allocator.Persistent);

			_lists[list].Add(value);
			return true;
		}

		public void RemoveAt(int list, int index) => _lists[list].RemoveAtSwapBack(index);

		public int Count(int list) => _lists[list].Length;

		public long Sum()
		{
			long sum = 0;
			for (var list = 0; list < _listCount; list++)
			{
				var count = _lists[list].Length;
				var elements = _lists[list].Ptr;
				for (var i = 0; i < count; i++)
					sum += elements[i].Value;
			}

			return sum;
		}

		public void Dispose()
		{
			if (_lists == null)
				return;

			for (var list = 0; list < _listCount; list++)
			{
				if (_lists[list].IsCreated)
					_lists[list].Dispose();
			}

			UnsafeUtility.Free(_lists, Allocator.Persistent);
			_lists = null;
		}
	}
}
