namespace Saesentsessis.Collections.Benchmarks.Runner
{
	/// <summary>The timing of one <see cref="BenchmarkCase"/>, in nanoseconds per unit of work (see <see cref="BenchmarkRunner.UnitOf"/>).</summary>
	public readonly struct BenchmarkResult
	{
		public readonly double MedianNanoseconds;
		public readonly double MinimumNanoseconds;
		/// <summary>The units of work one timed run did (operations or element visits).</summary>
		public readonly long WorkUnits;
		/// <summary>XOR of what the timed runs read: only there so the compiler can't drop the work.</summary>
		public readonly long Checksum;
		/// <summary>
		/// Garbage collections that ran inside the timed repetitions (managed stores only; jobs allocate no managed memory):
		/// a row with collections timed the collector too.
		/// </summary>
		public readonly int GarbageCollections;
		/// <summary>Memory rows only: the live native blocks plus managed arrays the store holds (0 for timed rows).</summary>
		public readonly int Allocations;
		public readonly BenchmarkCase Case;

		public BenchmarkResult(in BenchmarkCase benchmarkCase, double medianNanoseconds, double minimumNanoseconds,
			long workUnits, long checksum, int garbageCollections, int allocations = 0)
		{
			GarbageCollections = garbageCollections;
			Allocations = allocations;
			Case = benchmarkCase;
			MedianNanoseconds = medianNanoseconds;
			MinimumNanoseconds = minimumNanoseconds;
			WorkUnits = workUnits;
			Checksum = checksum;
		}
	}
}
