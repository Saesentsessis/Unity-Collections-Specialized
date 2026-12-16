using Saesentsessis.Collections.Benchmarks.Values;

namespace Saesentsessis.Collections.Benchmarks.Stores
{
	/// <summary>
	/// One container under test, behind the same small surface for every workload. Implementations are structs, so the
	/// workloads are specialized per store (Burst and IL2CPP inline the calls: no interface dispatch is measured).
	/// </summary>
	/// <remarks>
	/// A store's state must survive being copied into a job and back: containers are held by pointer or as native
	/// containers (which share their data between copies), never as plain fields that a job would update on its copy.
	/// </remarks>
	public interface IBenchmarkStore<T> where T : unmanaged, IBenchmarkValue<T>
	{
		/// <summary>
		/// Whether a handle stays valid while other elements are added and removed. False for the swap-back list, whose
		/// "handle" is a dense index: workloads then pick random indices instead of random live handles.
		/// </summary>
		bool HasStableHandles { get; }

		/// <summary>Allocates the container with the given initial capacity.</summary>
		void Create(int capacity);

		BenchmarkHandle Add(in T value);

		/// <summary>Removes a live element. Workloads only pass live handles.</summary>
		void Remove(in BenchmarkHandle handle);

		/// <summary>
		/// Removes live elements in order: the container's batch removal where it has one, else <see cref="Remove"/> for
		/// each.
		/// </summary>
		unsafe void RemoveRange(BenchmarkHandle* handles, int count);

		T Get(in BenchmarkHandle handle);

		/// <summary>Visits every live element once and returns the sum of their values.</summary>
		long Sum();

		void Dispose();
	}
}
