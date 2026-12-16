namespace Saesentsessis.Collections.Benchmarks.Runner
{
	/// <summary>
	/// One measurement: a container, an element size, a size and an operation. <see cref="Operation"/> is a
	/// <see cref="Workloads.BenchmarkOperation"/>, or a <see cref="SmallLists.SmallListsOperation"/> for the
	/// <see cref="BenchmarkTier.SmallLists"/> tier.
	/// </summary>
	public readonly struct BenchmarkCase
	{
		public readonly int Size;                 // 4 B
		public readonly BenchmarkTier Tier;       // 1 B
		public readonly BenchmarkStoreKind Store; // 1 B
		public readonly BenchmarkValueKind Value; // 1 B
		public readonly byte Operation;           // 1 B

		public BenchmarkCase(BenchmarkTier tier, BenchmarkStoreKind store, BenchmarkValueKind value, int size, byte operation)
		{
			Size = size;
			Tier = tier;
			Store = store;
			Value = value;
			Operation = operation;
		}
	}
}
