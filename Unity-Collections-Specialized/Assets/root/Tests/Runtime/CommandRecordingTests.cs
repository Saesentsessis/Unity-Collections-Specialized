using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Random = Unity.Mathematics.Random;

namespace Saesentsessis.Collections.Tests
{
	/// <summary>
	/// All of the recording types together, as a store uses them: threads and jobs add, change and remove items while the main thread applies it.
	/// </summary>
	public unsafe class CommandRecordingTests
	{
		private struct AddCommand
		{
			public StableIndexHandle Handle;
			public int Value;
			public int ExtraCount;
		}

		private struct SetCommand
		{
			public StableIndexHandle Handle;
			public int Value;
		}

		private struct Lane : IDisposable
		{
			public CommandQueue<AddCommand> Adds;
			public CommandQueue<int> Extras;
			public CommandQueue<SetCommand> Sets;
			public CommandQueue<StableIndexHandle> Removes;
			public IdCache Ids;

			public void Dispose()
			{
				Adds.Dispose();
				Extras.Dispose();
				Sets.Dispose();
				Removes.Dispose();
			}
		}

		private struct Recorder
		{
			public ConcurrentHandleTable Handles;
			public CommandLanes<Lane> Lanes;

			public StableIndexHandle Add(int laneIndex, int value, int extraCount)
			{
				ref var lane = ref Lanes[laneIndex];
				var handle = lane.Ids.Next(ref Handles);
				for (var left = extraCount; left > 0;)
				{
					var extras = lane.Extras.BeginWrite(left, out var room);
					for (var i = 0; i < room; i++)
						extras[i] = value;

					lane.Extras.EndWrite(room);
					left -= room;
				}

				lane.Adds.Write(new AddCommand { Handle = handle, Value = value, ExtraCount = extraCount });
				return handle;
			}

			public bool Set(int laneIndex, in StableIndexHandle handle, int value)
			{
				if (Handles.IsAlive(handle) == false)
					return false;

				Lanes[laneIndex].Sets.Write(new SetCommand { Handle = handle, Value = value });
				return true;
			}

			public bool Remove(int laneIndex, in StableIndexHandle handle)
			{
				if (Handles.TryRemove(handle) == false)
					return false;

				Lanes[laneIndex].Removes.Write(handle);
				return true;
			}
		}

		/// <summary>
		/// What the commands are applied to.
		/// </summary>
		private sealed class Items
		{
			public readonly Dictionary<int, (int Version, int Value)> ById = new Dictionary<int, (int, int)>();
			public int Errors;

			/// <summary>
			/// Changes of an item that is gone or was replaced; they change nothing.
			/// </summary>
			public int Late;

			public bool Commit(Recorder* recorder)
			{
				var lanes = recorder->Lanes;
				var end = lanes.End;
				var ready = 0;

				// Removals first and adds last, so that the add of everything named is part of it. What belongs to a command after the commands.
				for (var i = 0; i < end; i++)
					if (lanes.TryGet(i, out var lane))
						ready += lane->Removes.Snapshot();

				for (var i = 0; i < end; i++)
					if (lanes.TryGet(i, out var lane))
						ready += lane->Sets.Snapshot();

				// A lane may have been made meanwhile.
				var addEnd = lanes.End;
				for (var i = 0; i < addEnd; i++)
					if (lanes.TryGet(i, out var lane))
					{
						ready += lane->Adds.Snapshot();
						lane->Extras.Snapshot();
					}

				for (var i = 0; i < addEnd; i++)
				{
					if (lanes.TryGet(i, out var lane) == false)
						continue;

					while (lane->Adds.TryRead(out var adds, out var count))
						for (var k = 0; k < count; k++)
						{
							if (ById.ContainsKey(adds[k].Handle.Index))
								Errors++;

							ById[adds[k].Handle.Index] = (adds[k].Handle.Version, adds[k].Value);
							for (var left = adds[k].ExtraCount; left > 0;)
							{
								if (lane->Extras.TryRead(left, out var extras, out var n) == false)
								{
									Errors++;
									break;
								}

								for (var e = 0; e < n; e++)
									Errors += extras[e] == adds[k].Value ? 0 : 1;

								left -= n;
							}
						}
				}

				for (var i = 0; i < end; i++)
				{
					if (lanes.TryGet(i, out var lane) == false)
						continue;

					while (lane->Sets.TryRead(out var sets, out var count))
						for (var k = 0; k < count; k++)
							if (ById.TryGetValue(sets[k].Handle.Index, out var item) && item.Version == sets[k].Handle.Version)
								ById[sets[k].Handle.Index] = (item.Version, sets[k].Value);
							else
								Late++;
				}

				int first = 0, last = -1;
				for (var i = 0; i < end; i++)
				{
					if (lanes.TryGet(i, out var lane) == false)
						continue;

					while (lane->Removes.TryRead(out var removes, out var count))
						for (var k = 0; k < count; k++)
						{
							if (ById.TryGetValue(removes[k].Index, out var item) == false || item.Version != removes[k].Version)
								Errors++;

							ById.Remove(removes[k].Index);
							last = last < 0 ? removes[k].Index : last;
							recorder->Handles.Link(removes[k].Index, ref first);
						}
				}

				if (last >= 0)
					recorder->Handles.Free(first, last);

				for (var i = 0; i < addEnd; i++)
				{
					if (lanes.TryGet(i, out var lane) == false)
						continue;

					lane->Adds.Recycle();
					lane->Extras.Recycle();
					lane->Sets.Recycle();
					lane->Removes.Recycle();
				}

				return ready > 0;
			}
		}

		[Test]
		public void ThreadsAndJobsRecord_WhileTheMainThreadCommits_NothingIsLost()
		{
			const int threadCount = 5;
			const int perThread = 20000;
			const int jobAdds = 100000;
			const uint epoch = 9;
			var recorder = (Recorder*)UnsafeUtility.Malloc(sizeof(Recorder), 64, Allocator.Persistent);
			*recorder = new Recorder { Handles = new ConcurrentHandleTable(0, int.MaxValue), Lanes = CommandLanes<Lane>.Create() };
			var gates = WriterGates.Open(epoch);
			var items = new Items();
			var kept = new Dictionary<StableIndexHandle, int>[threadCount];
			var errors = new int[threadCount];
			var sharedRemoved = new int[threadCount];
			var shared = new StableIndexHandle[3000];
			for (var i = 0; i < shared.Length; i++)
				shared[i] = recorder->Add(CommandLaneIndex.Main, -1 - i, i % 4);

			var threads = new Thread[threadCount];
			for (var t = 0; t < threadCount; t++)
			{
				var index = t;
				Assert.IsTrue(WriterGates.TryOwn(gates, epoch, out var lane, out var owner));
				threads[t] = new Thread(() =>
				{
					var random = new Random((uint)index + 1);
					var mine = new List<StableIndexHandle>();
					var values = kept[index] = new Dictionary<StableIndexHandle, int>();
					for (var i = 0; i < perThread; i++)
					{
						if (WriterGates.TryEnter(gates, epoch, lane, owner) == false)
						{
							errors[index]++;
							return;
						}

						var value = index * perThread + i + 1;
						var added = recorder->Add(lane, value, random.NextInt(8) == 0 ? random.NextInt(200) : 0);
						mine.Add(added);
						values[added] = value;

						var pick = random.NextInt(mine.Count);
						if (i % 3 == 0)
						{
							values[mine[pick]] = -value;
							errors[index] += recorder->Set(lane, mine[pick], -value) ? 0 : 1;
						}
						else if (i % 3 == 1)
						{
							errors[index] += recorder->Remove(lane, mine[pick]) ? 0 : 1;
							errors[index] += recorder->Set(lane, mine[pick], 5) || recorder->Remove(lane, mine[pick]) ? 1 : 0;
							values.Remove(mine[pick]);
							mine[pick] = mine[mine.Count - 1];
							mine.RemoveAt(mine.Count - 1);
						}

						if (i < shared.Length && recorder->Remove(lane, shared[i]))
							sharedRemoved[index]++;

						WriterGates.Leave(gates, lane);

						// Slow enough for many commits to run in between.
						Thread.SpinWait(random.NextInt(0, 100));
					}

					WriterGates.Disown(gates, epoch, lane, owner);
				});
			}

			var jobHandles = new NativeArray<StableIndexHandle>(jobAdds, Allocator.TempJob);
			var job = new RecordJob { Recorder = recorder, Gates = gates, Epoch = epoch, Handles = jobHandles }.Schedule(jobAdds, 64);
			JobHandle.ScheduleBatchedJobs();
			foreach (var thread in threads)
				thread.Start();

			var commits = 0;
			try
			{
				for (var isRunning = true; isRunning;)
				{
					isRunning = job.IsCompleted == false;
					foreach (var thread in threads)
						isRunning |= thread.IsAlive;

					commits += items.Commit(recorder) ? 1 : 0;
				}

				job.Complete();
				items.Commit(recorder);
				Assert.IsFalse(items.Commit(recorder), "Nothing is left.");
				Assert.Greater(commits, 1);
				Assert.AreEqual(0, items.Errors);
				Assert.AreEqual(0, items.Late, "Nobody here changes what another thread removes.");

				var expected = 0;
				var removed = 0;
				for (var t = 0; t < threadCount; t++)
				{
					Assert.AreEqual(0, errors[t], $"Thread {t}");
					removed += sharedRemoved[t];
					expected += kept[t].Count;
					foreach (var pair in kept[t])
						if (items.ById.TryGetValue(pair.Key.Index, out var item) == false || item.Version != pair.Key.Version || item.Value != pair.Value)
							Assert.Fail($"Thread {t}: ID {pair.Key.Index} is missing or wrong.");
				}

				Assert.AreEqual(shared.Length, removed, "Of the threads that remove one item a single one succeeds.");

				// Every third one of the job's is removed again by the job itself, every other one changed.
				for (var i = 0; i < jobAdds; i++)
				{
					var isThere = items.ById.TryGetValue(jobHandles[i].Index, out var item) && item.Version == jobHandles[i].Version;
					if (isThere != (i % 3 != 0) || isThere && item.Value != (i % 3 == 1 ? i * 2 : i))
						Assert.Fail($"Item {i} of the job is wrong.");

					expected += isThere ? 1 : 0;
				}

				Assert.AreEqual(expected, items.ById.Count);
				foreach (var pair in items.ById)
					if (recorder->Handles.IsAlive(new StableIndexHandle(pair.Key, pair.Value.Version)) == false)
						Assert.Fail($"ID {pair.Key} is dead.");
			}
			finally
			{
				job.Complete();
				foreach (var thread in threads)
					thread.Join();

				jobHandles.Dispose();
				WriterGates.Close(gates, epoch);
				recorder->Lanes.Dispose();
				recorder->Handles.Dispose();
				UnsafeUtility.Free(recorder, Allocator.Persistent);
			}
		}

		/// <summary>
		/// A thread finds an item alive, and before it records its change, another one removes the item and the ID is issued again.
		/// </summary>
		[Test]
		public void LateChange_AfterTheIdWasIssuedAgain_LeavesTheNewItemAlone()
		{
			var recorder = Create();
			var items = new Items();
			try
			{
				var old = recorder->Add(CommandLaneIndex.Main, 1, 0);
				items.Commit(recorder);
				Assert.IsTrue(recorder->Handles.IsAlive(old), "What the late thread sees");
				Assert.IsTrue(recorder->Remove(CommandLaneIndex.Main, old));
				items.Commit(recorder);

				// A lane without cached IDs takes the free one.
				var replacement = recorder->Add(CommandLaneIndex.FirstShared, 2, 0);
				Assert.AreEqual(old.Index, replacement.Index);
				Assert.AreNotEqual(old.Version, replacement.Version);
				items.Commit(recorder);
				recorder->Lanes[CommandLaneIndex.FirstOwned].Sets.Write(new SetCommand { Handle = old, Value = 99 });
				items.Commit(recorder);
				Assert.AreEqual(1, items.Late);
				Assert.AreEqual((replacement.Version, 2), items.ById[replacement.Index]);
				Assert.AreEqual(0, items.Errors);
			}
			finally
			{
				Free(recorder);
			}
		}

		/// <summary>
		/// The table knows a handle before its add can be read, and may have forgotten it when the add is: what is alive there needn't exist yet, and the other
		/// way round.
		/// </summary>
		[Test]
		public void Handle_LivesBeforeItsAddIsRead_AndMayBeDeadByThen()
		{
			var recorder = Create();
			var items = new Items();
			try
			{
				var handle = recorder->Lanes[1].Ids.Next(ref recorder->Handles);
				Assert.IsTrue(recorder->Handles.TryGetAlive(handle.Index, out var alive));
				Assert.AreEqual(handle, alive);
				Assert.IsFalse(items.Commit(recorder), "No add yet");
				recorder->Lanes[1].Adds.Write(new AddCommand { Handle = handle, Value = 4 });
				Assert.IsTrue(recorder->Remove(CommandLaneIndex.Main, handle));
				Assert.IsFalse(recorder->Handles.TryGetAlive(handle.Index, out _));
				Assert.IsTrue(items.Commit(recorder));
				Assert.AreEqual(0, items.ById.Count);
				Assert.AreEqual(0, items.Errors);
			}
			finally
			{
				Free(recorder);
			}
		}

		/// <summary>
		/// C# threads and jobs that run on the main thread all have thread index 0, so they meet in one lane.
		/// </summary>
		[Test]
		public void SharedLane_ThreadsAndAJobOnTheMainThread_LoseNothing()
		{
			const uint epoch = 12;
			const int perThread = 10000;
			const int jobAdds = 9000;
			var recorder = Create();
			var gates = WriterGates.Open(epoch);
			var items = new Items();
			var handles = new NativeArray<StableIndexHandle>(jobAdds, Allocator.TempJob);
			var threads = new Thread[3];
			for (var t = 0; t < threads.Length; t++)
			{
				threads[t] = new Thread(() =>
				{
					for (var i = 0; i < perThread; i++)
						if (WriterGates.TryEnter(gates, epoch, CommandLaneIndex.FirstShared, 0))
						{
							recorder->Add(CommandLaneIndex.FirstShared, i, i % 3);
							WriterGates.Leave(gates, CommandLaneIndex.FirstShared);
						}
				});
				threads[t].Start();
			}

			try
			{
				new RecordJob { Recorder = recorder, Gates = gates, Epoch = epoch, Handles = handles }.Run(jobAdds);
				foreach (var thread in threads)
					thread.Join();

				Assert.AreEqual(CommandLaneIndex.FirstShared + 1, recorder->Lanes.End, "They all used the same lane.");
				items.Commit(recorder);
				Assert.AreEqual(0, items.Errors);
				Assert.AreEqual(threads.Length * perThread + jobAdds / 3 * 2, items.ById.Count);
			}
			finally
			{
				foreach (var thread in threads)
					thread.Join();

				handles.Dispose();
				WriterGates.Close(gates, epoch);
				Free(recorder);
			}
		}

		/// <summary>
		/// The reading side in Burst, which also makes its code part of what commands/check_burst_targets.py looks at.
		/// </summary>
		[Test]
		public void ApplyJob_InBurst_ReadsEverything_AndFreesTheIds()
		{
			const int count = 1000;
			var recorder = Create();
			var results = new NativeArray<int>(4, Allocator.TempJob);
			try
			{
				var handles = new StableIndexHandle[count];
				for (var i = 0; i < count; i++)
					handles[i] = recorder->Add(CommandLaneIndex.FirstShared + i % 2, i, 2);

				for (var i = 0; i < count; i += 4)
					Assert.IsTrue(recorder->Remove(CommandLaneIndex.Main, handles[i]));

				new ApplyJob { Recorder = recorder, Results = results }.Schedule().Complete();
				CollectionAssert.AreEqual(new[] { count, count / 4, 2 * count, count / 4 * 3 }, results.ToArray());
				int taken;
				Assert.AreEqual(1, recorder->Handles.Take(&taken, 1));
				var id = taken;
				Assert.IsTrue(Array.Exists(handles, handle => handle.Index == id && recorder->Handles.IsAlive(handle) == false), "A freed one");
			}
			finally
			{
				results.Dispose();
				Free(recorder);
			}
		}

		private static Recorder* Create()
		{
			var recorder = (Recorder*)UnsafeUtility.Malloc(sizeof(Recorder), 64, Allocator.Persistent);
			*recorder = new Recorder { Handles = new ConcurrentHandleTable(0, int.MaxValue), Lanes = CommandLanes<Lane>.Create() };
			return recorder;
		}

		private static void Free(Recorder* recorder)
		{
			recorder->Lanes.Dispose();
			recorder->Handles.Dispose();
			UnsafeUtility.Free(recorder, Allocator.Persistent);
		}

		[BurstCompile(CompileSynchronously = true)]
		private struct ApplyJob : IJob
		{
			[NativeDisableUnsafePtrRestriction] public Recorder* Recorder;

			/// <summary>
			/// Adds, removals, extras, and how many are alive.
			/// </summary>
			public NativeArray<int> Results;

			public void Execute()
			{
				int first = 0, last = -1;
				var end = Recorder->Lanes.End;
				for (var i = 0; i < end; i++)
				{
					if (Recorder->Lanes.TryGet(i, out var lane) == false)
						continue;

					lane->Removes.Snapshot();
					lane->Adds.Snapshot();
					lane->Extras.Snapshot();
					while (lane->Adds.TryRead(out _, out var count))
						Results[0] += count;

					while (lane->Extras.TryRead(100, out _, out var count))
						Results[2] += count;

					while (lane->Removes.TryRead(out var removes, out var count))
						for (var k = 0; k < count; k++, Results[1]++)
						{
							last = last < 0 ? removes[k].Index : last;
							Recorder->Handles.Link(removes[k].Index, ref first);
						}

					lane->Adds.Recycle();
					lane->Extras.Recycle();
					lane->Removes.Recycle();
				}

				if (last >= 0)
					Recorder->Handles.Free(first, last);

				for (var id = 0; id < Recorder->Handles.IssuedEnd; id++)
					Results[3] += Recorder->Handles.TryGetAlive(id, out _) ? 1 : 0;
			}
		}

		[BurstCompile(CompileSynchronously = true)]
		private struct RecordJob : IJobParallelFor
		{
			[NativeDisableUnsafePtrRestriction] public Recorder* Recorder;
			[NativeDisableUnsafePtrRestriction] public WriterGates* Gates;
			public uint Epoch;
			public NativeArray<StableIndexHandle> Handles;
			[NativeSetThreadIndex] private int _thread;

			public void Execute(int index)
			{
				var lane = CommandLaneIndex.FirstShared + _thread;
				if (WriterGates.TryEnter(Gates, Epoch, lane, 0) == false)
					return;

				var handle = Recorder->Add(lane, index, index % 5);
				Handles[index] = handle;
				if (index % 3 == 0)
					Recorder->Remove(lane, handle);
				else if (index % 3 == 1)
					Recorder->Set(lane, handle, index * 2);

				WriterGates.Leave(Gates, lane);
			}
		}
	}
}
