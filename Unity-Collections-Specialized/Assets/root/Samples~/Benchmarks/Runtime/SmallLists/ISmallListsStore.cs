using Saesentsessis.Collections.Benchmarks.Values;
using Unity.Collections;

namespace Saesentsessis.Collections.Benchmarks.SmallLists
{
	/// <summary>
	/// Many short lists that grow and shrink (an object's users, adjacency lists), behind the same small surface for every
	/// layout. Implementations are structs whose state lives behind pointers or in native containers (see
	/// <see cref="Stores.IBenchmarkStore{T}"/>).
	/// </summary>
	public interface ISmallListsStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		/// <summary>Allocates <paramref name="listCount"/> empty lists; <paramref name="elementHint"/> is the expected total.</summary>
		/// <summary>
		/// Creates <paramref name="listCount"/> empty lists, allocating from <paramref name="allocator"/> (the memory
		/// measurement passes a counting allocator).
		/// </summary>
		void Create(int listCount, int elementHint, AllocatorManager.AllocatorHandle allocator);

		/// <summary>Appends to one list. False when the layout has no room left in that list (the flat array only).</summary>
		bool Append(int list, in T value);

		/// <summary>Removes the element at <paramref name="index"/> of one list (swap-back).</summary>
		void RemoveAt(int list, int index);

		int Count(int list);

		/// <summary>Visits every element of every list once and returns the sum of their values.</summary>
		long Sum();

		void Dispose();
	}
}
