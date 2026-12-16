namespace Saesentsessis.Collections.Benchmarks.Stores
{
	/// <summary>
	/// What a store hands out for an added element: a stable-index handle (id + version), a hash map key (id), a free-list
	/// slot (id + version), or, for stores without stable handles, the element's current dense index (id).
	/// </summary>
	/// <remarks>
	/// It holds a <see cref="StableIndexHandle"/> (the same id + version layout), so the package's stores pass
	/// <see cref="Stable"/> by reference instead of building a new handle per call: a handle built from two 4-byte fields
	/// and read back as one 8-byte value stalls store forwarding, which IL2CPP's generated code hit on every lookup
	/// (measured: GenerationalStableIndexList lookups 8.6 ns instead of 3.0 ns in a Master player).
	/// </remarks>
	public readonly struct BenchmarkHandle
	{
		public readonly StableIndexHandle Stable; // 8 B: id, version

		public BenchmarkHandle(int id, int version) => Stable = new StableIndexHandle(id, version);

		public int Id => Stable.Index;

		public int Version => Stable.Version;
	}
}
