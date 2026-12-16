namespace Saesentsessis.Collections.Benchmarks.Runner
{
	/// <summary>The container a case measures, read together with its <see cref="BenchmarkTier"/>.</summary>
	public enum BenchmarkStoreKind : byte
	{
		/// <summary>This package's stable-index list of the tier.</summary>
		StableIndexList,
		/// <summary>This package's generational stable-index list of the tier.</summary>
		GenerationalStableIndexList,
		/// <summary>The tier's hash map with ever-increasing int keys.</summary>
		HashMap,
		/// <summary>The tier's list with a hand-rolled free list and versions.</summary>
		FreeList,
		/// <summary>The tier's plain list with swap-back removal (no stable handles).</summary>
		SwapBackList,
		/// <summary>Small lists: this package's segment allocator.</summary>
		SegmentAllocator,
		/// <summary>Small lists: one UnsafeList per list.</summary>
		ListPerList,
		/// <summary>Small lists: a multi hash map keyed by list.</summary>
		MultiHashMap,
		/// <summary>Small lists: one flat array with a fixed maximum per list.</summary>
		FlatArray,
	}
}
