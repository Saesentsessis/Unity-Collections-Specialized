namespace Saesentsessis.Collections
{
	/// <summary>
	/// Called by <see cref="UnsafeSlotAllocator"/>'s batch release for every element it releases, so a list keeps its
	/// data in step with the swap-back. A struct: the call is inlined, with no interface dispatch.
	/// </summary>
	internal interface IReleasedSlotHandler
	{
		/// <param name="removedDense">The dense index the released element held.</param>
		/// <param name="movedFromDense">The dense index of the element moved into the gap; equal to
		/// <paramref name="removedDense"/> when the released element was the last one (nothing moved).</param>
		void OnReleased(int removedDense, int movedFromDense);
	}
}
