namespace Saesentsessis.Collections.Benchmarks.Values
{
	/// <summary>
	/// An element stored by the benchmarks: built from an integer and read back as one, so every workload folds what it
	/// read into a checksum the compiler can't drop.
	/// </summary>
	public interface IBenchmarkValue<out T> where T : unmanaged
	{
		int Value { get; }

		T Create(int value);
	}
}
