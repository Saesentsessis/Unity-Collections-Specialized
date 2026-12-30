namespace Saesentsessis.Collections
{
	/// <summary>
	/// IDs one thread took from a <see cref="ConcurrentHandleTable"/> in advance, so most new handles don't touch what other threads write.
	/// </summary>
	/// <remarks>
	/// <c>default</c> is an empty one. One thread uses it at a time, always with the same table. IDs it still holds when it is dropped are never issued.
	/// </remarks>
	public unsafe struct IdCache
	{
		/// <summary>
		/// How many IDs it takes at once: four cache lines of the table's entries, so that threads with new IDs write to different ones
		/// (if the table's first ID is a multiple of 8, and every block is taken by a cache).
		/// </summary>
		public const int Block = 32;

		private int _count;
		private fixed int _ids[Block];

		/// <summary>
		/// A new handle, alive from here on.
		/// </summary>
		/// <returns><see cref="StableIndexHandle.Null"/> if every ID is in use.</returns>
		public StableIndexHandle Next(ref ConcurrentHandleTable handles)
		{
			if (_count == 0)
			{
				fixed (int* ids = _ids)
					_count = handles.Take(ids, Block);

				if (_count == 0)
					return StableIndexHandle.Null;
			}

			return handles.Issue(_ids[--_count]);
		}
	}
}
