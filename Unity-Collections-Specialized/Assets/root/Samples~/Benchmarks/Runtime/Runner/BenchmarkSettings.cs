namespace Saesentsessis.Collections.Benchmarks.Runner
{
	/// <summary>How much a run measures and how often.</summary>
	public readonly struct BenchmarkSettings
	{
		public readonly BenchmarkScope Scope;
		public readonly int Warmups;
		public readonly int Repetitions;

		public BenchmarkSettings(BenchmarkScope scope)
		{
			Scope = scope;
			Warmups = 2;
			Repetitions = scope switch
			{
				BenchmarkScope.Quick => 5,
				BenchmarkScope.RemovalSweep => 15,
				_ => 9,
			};
		}

		public static BenchmarkSettings Full => new(BenchmarkScope.Full);
	}
}
