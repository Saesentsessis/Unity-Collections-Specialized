namespace Saesentsessis.Collections.Benchmarks.Runner
{
	/// <summary>Which family of containers a case measures.</summary>
	public enum BenchmarkTier : byte
	{
		/// <summary>Unsafe containers in Burst jobs.</summary>
		Unsafe,
		/// <summary>Native containers (with safety handles) in Burst jobs.</summary>
		Native,
		/// <summary>Managed containers as plain C# on the main thread.</summary>
		Managed,
		/// <summary>Many small lists in Burst jobs.</summary>
		SmallLists,
	}
}
