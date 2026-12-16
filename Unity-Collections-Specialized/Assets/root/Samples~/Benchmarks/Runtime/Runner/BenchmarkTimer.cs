using System.Diagnostics;

namespace Saesentsessis.Collections.Benchmarks.Runner
{
	/// <summary>
	/// Time stamps from <see cref="Stopwatch.GetTimestamp"/> (the high-resolution counter, no allocation) and their
	/// conversion to nanoseconds.
	/// </summary>
	public static class BenchmarkTimer
	{
		private static readonly double NanosecondsPerTick = 1e9 / Stopwatch.Frequency;

		public static long Now() => Stopwatch.GetTimestamp();

		public static double Nanoseconds(long start, long end) => (end - start) * NanosecondsPerTick;
	}
}
