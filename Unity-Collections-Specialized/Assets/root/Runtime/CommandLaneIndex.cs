using Unity.Jobs.LowLevel.Unsafe;

namespace Saesentsessis.Collections
{
	/// <summary>
	/// Who records to which lane of a <see cref="CommandLanes{TLane}"/>. <see cref="WriterGates"/> has a gate for every lane but <see cref="Main"/>.
	/// </summary>
	/// <remarks>
	/// In this order: the owner's own lane, one per thread index for writers that all threads share, and <see cref="OwnedCount"/> for writers with a lane of
	/// their own.
	/// </remarks>
	public static class CommandLaneIndex
	{
		/// <summary>
		/// For the calls of whoever owns the lanes, usually on the main thread. No writer uses it.
		/// </summary>
		public const int Main = 0;

		/// <summary>
		/// The lane of thread index 0; add the thread index of a job (<c>[NativeSetThreadIndex]</c>). Every thread that isn't a job thread has index 0, so
		/// they take turns there.
		/// </summary>
		public const int FirstShared = Main + 1;

		/// <summary>
		/// How many writers can have a lane of their own (<see cref="WriterGates.TryOwn"/>).
		/// </summary>
		public const int OwnedCount = 32;

		/// <summary>
		/// The first lane that a single writer can own.
		/// </summary>
		public static int FirstOwned => FirstShared + JobsUtility.ThreadIndexCount;

		/// <summary>
		/// How many lanes there are. The same for the whole run of the program.
		/// </summary>
		public static int Count => FirstOwned + OwnedCount;
	}
}
