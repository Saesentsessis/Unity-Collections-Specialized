using System.Runtime.CompilerServices;

namespace Saesentsessis.Collections
{
	/// <summary>
	/// A <see cref="IReleasedSlotHandler"/> that swaps back a managed data array along with the slots and drops the
	/// vacated reference, as <see cref="StableIndexList{T}.TryRemove"/> does.
	/// </summary>
	internal readonly struct MoveManagedData<T> : IReleasedSlotHandler
	{
		private readonly T[] _data;

		public MoveManagedData(T[] data) => _data = data;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void OnReleased(int removedDense, int movedFromDense)
		{
			if (removedDense != movedFromDense)
				_data[removedDense] = _data[movedFromDense];

			_data[movedFromDense] = default;
		}
	}
}
