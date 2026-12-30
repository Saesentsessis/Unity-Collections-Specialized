using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

namespace Saesentsessis.Collections
{
	/// <summary>
	/// What stands between writers on other threads and the memory they record to: a lock per lane (<see cref="CommandLaneIndex"/>), held during a call, and an
	/// epoch that the owner closes before it frees anything. So a writer whose owner is gone does nothing, and two threads that share a lane by mistake take
	/// turns.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <see cref="Open"/> and <see cref="Close"/> are for the main thread, everything else for any thread and for Burst. Whoever uses gates keeps the pointer and
	/// the epoch together: other owners get the same memory later, and only the epoch tells them apart. A writer wraps each call in <see cref="TryEnter"/> and
	/// <see cref="Leave"/>.
	/// </para>
	/// <para>
	/// The locks are never contended when every thread has its own lane, and reading the lanes doesn't take them. Memory is never freed, only used again by the
	/// next <see cref="Open"/>: a thread may keep a writer for as long as it likes. One cache line per lane.
	/// </para>
	/// </remarks>
#if UNITY_6000_5_OR_NEWER
	// The spare ones must survive play-mode switches: writers of the last mode may still look at them.
	[NoAutoStaticsCleanup]
#endif
	[StructLayout(LayoutKind.Sequential, Size = CacheLine)]
	public unsafe struct WriterGates
	{
		private const int CacheLine = 64;

		/// <summary>
		/// In the line that belongs to its lane. The one of <see cref="CommandLaneIndex.Main"/>, which writers don't use, also holds what all gates have in
		/// common.
		/// </summary>
		[StructLayout(LayoutKind.Sequential, Size = CacheLine)]
		private struct Gate
		{
			public Fields Value;

			public struct Fields
			{
				public int Held;

				/// <summary>
				/// Of a lane one writer owns: which one. 0: nobody.
				/// </summary>
				public int Owner;
			}
		}

		private static readonly Stack<IntPtr> Spare = new Stack<IntPtr>();

		/// <summary>
		/// The main lane's.
		/// </summary>
		private Gate.Fields _main;

		private int _epoch;
		private int _lastOwner;

		/// <summary>
		/// A bit per lane one writer can own: set while it is free.
		/// </summary>
		private int _free;

		private int _laneCount;

		/// <summary>
		/// Main thread: gates for something that is allocated under <paramref name="epoch"/>.
		/// </summary>
		/// <param name="epoch">Not 0, and another one each time, or writers of something that is gone would be let in.</param>
		public static WriterGates* Open(uint epoch)
		{
			CheckEpoch(epoch);
			WriterGates* gates;
			if (Spare.Count > 0)
			{
				gates = (WriterGates*)Spare.Pop();
			}
			else
			{
				var count = CommandLaneIndex.Count;
				var bytes = (long)CacheLine * count;
				gates = (WriterGates*)UnsafeUtility.Malloc(bytes, CacheLine, Allocator.Persistent);
				UnsafeUtility.MemClear(gates, bytes);
				gates->_laneCount = count;
			}

			for (var i = 0; i < CommandLaneIndex.OwnedCount; i++)
				GateOf(gates, FirstOwned(gates) + i)->Owner = 0;

			Volatile.Write(ref gates->_free, -1);
			Volatile.Write(ref gates->_epoch, (int)epoch);
			return gates;
		}

		/// <summary>
		/// Main thread: no writer of this epoch is inside any more once this returns, and none gets in. Does nothing if they are closed already, also if somebody
		/// else has them by now. Not from inside of a gate: that never returns.
		/// </summary>
		/// <param name="epoch">What <see cref="Open"/> was called with.</param>
		public static void Close(WriterGates* gates, uint epoch)
		{
			if (gates == null || epoch == 0 || Interlocked.CompareExchange(ref gates->_epoch, 0, (int)epoch) != (int)epoch)
				return;

			// Writers lock first and look at the epoch then.
			Thread.MemoryBarrier();
			for (var lane = 0; lane < gates->_laneCount; lane++)
			{
				var wait = new SpinWait();
				while (Volatile.Read(ref GateOf(gates, lane)->Held) != 0)
					wait.SpinOnce();
			}

			Spare.Push((IntPtr)gates);
		}

		public static bool IsOpen(WriterGates* gates, uint epoch) => gates != null && epoch != 0 && Volatile.Read(ref gates->_epoch) == (int)epoch;

		/// <summary>
		/// Gives a writer a lane of its own.
		/// </summary>
		/// <returns>False if all <see cref="CommandLaneIndex.OwnedCount"/> are taken, or the gates are closed.</returns>
		public static bool TryOwn(WriterGates* gates, uint epoch, out int lane, out int owner)
		{
			lane = 0;
			owner = 0;
			while (IsOpen(gates, epoch))
			{
				var free = Volatile.Read(ref gates->_free);
				if (free == 0)
					return false;

				// Under the lane's lock: the gates can't be closed and opened again meanwhile, so the lane is taken in the right epoch.
				var candidate = FirstOwned(gates) + math.tzcnt(free);
				var gate = Lock(gates, candidate);
				if (IsOpen(gates, epoch) && TryTakeFree(gates, free & -free))
				{
					do
						owner = Interlocked.Increment(ref gates->_lastOwner);
					while (owner == 0);

					lane = candidate;
					gate->Owner = owner;
					Leave(gates, candidate);
					return true;
				}

				Leave(gates, candidate);
			}

			return false;
		}

		/// <summary>
		/// Takes a writer's lane back; does nothing if it was given back already (by a copy of the writer).
		/// </summary>
		public static void Disown(WriterGates* gates, uint epoch, int lane, int owner)
		{
			if (owner == 0 || TryEnter(gates, epoch, lane, owner) == false)
				return;

			GateOf(gates, lane)->Owner = 0;
			var bit = 1 << (lane - FirstOwned(gates));
			var free = Volatile.Read(ref gates->_free);
			while (true)
			{
				var seen = Interlocked.CompareExchange(ref gates->_free, free | bit, free);
				if (seen == free)
					break;

				free = seen;
			}

			Leave(gates, lane);
		}

		/// <summary>
		/// Begins a writer's call. While it lasts, <see cref="Close"/> waits, so nothing is freed. Not twice at once on one thread and lane: that never returns.
		/// </summary>
		/// <param name="gates">May be null; nobody gets in then.</param>
		/// <param name="lane">The lane to record to and to <see cref="Leave"/>.</param>
		/// <param name="owner">What <see cref="TryOwn"/> gave with it; 0 for a shared one.</param>
		/// <returns>False if the gates are closed, or the lane isn't this writer's any more. Don't call <see cref="Leave"/> then.</returns>
		public static bool TryEnter(WriterGates* gates, uint epoch, int lane, int owner)
		{
			if (IsOpen(gates, epoch) == false)
				return false;

			// The epoch again: the owner closes first and looks at the locks then.
			var gate = Lock(gates, lane);
			if (IsOpen(gates, epoch) && Volatile.Read(ref gate->Owner) == owner)
				return true;

			Leave(gates, lane);
			return false;
		}

		/// <summary>
		/// Ends a call that <see cref="TryEnter"/> let in.
		/// </summary>
		public static void Leave(WriterGates* gates, int lane) => Volatile.Write(ref GateOf(gates, lane)->Held, 0);

		private static int FirstOwned(WriterGates* gates) => gates->_laneCount - CommandLaneIndex.OwnedCount;

		private static Gate.Fields* GateOf(WriterGates* gates, int lane)
		{
			CheckLane(lane, gates->_laneCount);
			return &((Gate*)gates + lane)->Value;
		}

		/// <summary>
		/// Waits for the lane. Everything read afterwards is read after the lock is visible to others.
		/// </summary>
		private static Gate.Fields* Lock(WriterGates* gates, int lane)
		{
			var gate = GateOf(gates, lane);
			while (Interlocked.Exchange(ref gate->Held, 1) != 0)
				Common.Pause();

			BarrierUnlessX86();
			return gate;
		}

		/// <summary>
		/// On ARM an exchange alone may become visible after a later read.
		/// </summary>
		/// <remarks>
		/// A method of its own that returns early. With the barrier in an <c>if</c> and more code after it, Burst 2.0 compiled that code to an abort for ARM.
		/// </remarks>
		private static void BarrierUnlessX86()
		{
			if (X86.Sse2.IsSse2Supported)
				return;

			Thread.MemoryBarrier();
		}

		private static bool TryTakeFree(WriterGates* gates, int bit)
		{
			var free = Volatile.Read(ref gates->_free);
			while ((free & bit) != 0)
			{
				var seen = Interlocked.CompareExchange(ref gates->_free, free & ~bit, free);
				if (seen == free)
					return true;

				free = seen;
			}

			return false;
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		private static void CheckEpoch(uint epoch)
		{
			if (epoch == 0)
				throw new ArgumentException("Epoch 0 stands for closed gates.");
		}

		[Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
		private static void CheckLane(int lane, int count)
		{
			if ((uint)lane >= (uint)count)
				throw new ArgumentOutOfRangeException($"Lane {lane} has no gate: they go from 0 to {count - 1}.");
		}
	}
}
