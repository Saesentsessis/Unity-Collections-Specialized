using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Collections.Benchmarks.Stores.Unsafe
{
	/// <summary>
	/// Puts a container struct in persistent memory, so copies of a store (into a job and back) share one container
	/// instead of each updating its own length and capacity.
	/// </summary>
	internal static unsafe class UnsafeBox
	{
		public static T* Allocate<T>(in T value) where T : unmanaged
		{
			var pointer = (T*)UnsafeUtility.Malloc(UnsafeUtility.SizeOf<T>(), UnsafeUtility.AlignOf<T>(), Allocator.Persistent);
			*pointer = value;
			return pointer;
		}

		public static void Free<T>(T* pointer) where T : unmanaged
		{
			if (pointer != null)
				UnsafeUtility.Free(pointer, Allocator.Persistent);
		}
	}
}
