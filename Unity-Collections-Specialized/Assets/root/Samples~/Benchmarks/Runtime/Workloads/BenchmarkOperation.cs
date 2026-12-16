namespace Saesentsessis.Collections.Benchmarks.Workloads
{
	/// <summary>What one run of a workload does. The Prepare and Fill steps are never timed.</summary>
	public enum BenchmarkOperation : byte
	{
		/// <summary>Nothing: measures the fixed cost of running a job, subtracted from every timed job.</summary>
		None,
		/// <summary>Adds <c>Count</c> elements and keeps their handles (setup).</summary>
		Fill,
		/// <summary>Adds <c>Count</c> elements to an empty store created at a small capacity, so growth is included.</summary>
		Add,
		/// <summary>Shuffles the handles into a random removal order (setup).</summary>
		PrepareRemoval,
		/// <summary>Removes every element in random order.</summary>
		Remove,
		/// <summary>Picks random live handles to look up (setup).</summary>
		PrepareLookups,
		/// <summary>Reads elements through random handles.</summary>
		Lookup,
		/// <summary>Visits every element, several passes for small stores.</summary>
		Iterate,
		/// <summary>
		/// Game-like frames: remove 10% of the elements at random, add as many, look 10% up through random handles, then
		/// visit every element.
		/// </summary>
		Churn,
		/// <summary>
		/// Removes every element in random order in one batch call (the same order as <see cref="Remove"/>); containers
		/// without batch removal remove one at a time.
		/// </summary>
		RemoveRange,
		/// <summary>
		/// Removes a random tenth of the elements in one batch call: a batch much smaller than the container, as when a
		/// frame removes the objects it destroyed.
		/// </summary>
		RemoveRangeTenth,
		/// <summary>Setup for <see cref="Validate"/>: removes a random half, mixes live and stale handles.</summary>
		PrepareValidation,
		/// <summary><c>IsValid</c> on a shuffled mix of live and stale handles (about half each).</summary>
		Validate,
		/// <summary>Not timed: bytes per element after filling from the small initial capacity (growth slack included).</summary>
		MemoryGrown,
		/// <summary>Not timed: bytes per element after filling a store created with room for every element.</summary>
		MemoryPresized,
	}
}
