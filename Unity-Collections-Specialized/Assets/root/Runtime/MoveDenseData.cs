using System.Runtime.CompilerServices;
using Unity.Burst;

namespace Saesentsessis.Collections
{
	/// <summary>A <see cref="IReleasedSlotHandler"/> that swaps back a native data array along with the slots.</summary>
	internal unsafe struct MoveDenseData<T> : IReleasedSlotHandler where T : unmanaged
	{
		[NoAlias]
		private readonly T* _data;

		public MoveDenseData(T* data) => _data = data;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void OnReleased(int removedDense, int movedFromDense)
		{
			if (removedDense != movedFromDense)
				_data[removedDense] = _data[movedFromDense];
		}
	}
}
