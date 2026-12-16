namespace Saesentsessis.Collections.Benchmarks.SmallLists
{
	/// <summary>What one run of the many-small-lists workload does.</summary>
	public enum SmallListsOperation : byte
	{
		/// <summary>Nothing: measures the fixed cost of running a job.</summary>
		None,
		/// <summary>Appends <c>Count</c> elements to random lists, growing them from empty.</summary>
		Append,
		/// <summary>Frames of removing 10% of the elements from random lists and appending as many to random lists.</summary>
		Churn,
		/// <summary>Visits every element of every list, several passes for small totals.</summary>
		Iterate,
		/// <summary>Not timed: bytes per element after appending every element.</summary>
		Memory,
	}
}
