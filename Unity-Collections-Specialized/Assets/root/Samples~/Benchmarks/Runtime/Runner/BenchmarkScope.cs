namespace Saesentsessis.Collections.Benchmarks.Runner
{
	/// <summary>Which cases a run measures.</summary>
	public enum BenchmarkScope : byte
	{
		/// <summary>Every container and operation at 1k, 10k, 100k and 1M elements.</summary>
		Full,
		/// <summary>Every container and operation at 1k, 10k and 100k, fewer repetitions: a quick check, not for publishing.</summary>
		Quick,
		/// <summary>
		/// Removal only, at every power of two from 1k to 1M elements, with more repetitions: Remove, RemoveRange and
		/// RemoveRange of a tenth, for the stable-index lists and the hash map. Finds where batch removal's prefetching
		/// starts to pay.
		/// </summary>
		RemovalSweep,
	}
}
