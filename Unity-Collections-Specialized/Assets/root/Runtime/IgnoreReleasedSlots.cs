namespace Saesentsessis.Collections
{
	/// <summary>A <see cref="IReleasedSlotHandler"/> for the slot allocator on its own: there is no data to move.</summary>
	internal struct IgnoreReleasedSlots : IReleasedSlotHandler
	{
		public void OnReleased(int removedDense, int movedFromDense) { }
	}
}
