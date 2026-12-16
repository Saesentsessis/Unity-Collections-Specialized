using System;
using System.Runtime.InteropServices;

namespace Saesentsessis.Collections.Benchmarks.Runner
{
	/// <summary>
	/// Raises the process to the High priority class and the calling thread (the one that runs the benchmark: jobs run
	/// with <c>Run()</c> on it) to time-critical for a benchmark run, so background processes don't preempt the timed
	/// runs; <see cref="Dispose"/> restores both. Must be disposed on the thread that raised it.
	/// </summary>
	/// <remarks>
	/// Windows only; elsewhere it does nothing. The Realtime class is never requested: it needs administrator rights (Windows
	/// grants High instead) and, when granted, can starve input and the system's own threads. High with a time-critical
	/// thread is the highest priority an ordinary process gets.
	/// </remarks>
	public struct BenchmarkPriority : IDisposable
	{
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
		private const uint NormalPriorityClass = 0x20;
		private const uint IdlePriorityClass = 0x40;
		private const uint HighPriorityClass = 0x80;
		private const uint RealtimePriorityClass = 0x100;
		private const uint BelowNormalPriorityClass = 0x4000;
		private const uint AboveNormalPriorityClass = 0x8000;
		private const int ThreadPriorityTimeCritical = 15;

		private uint _previousClass;
		private int _previousThreadPriority;

		/// <summary>Raises the priorities; returns the handle that restores them.</summary>
		public static BenchmarkPriority Raise()
		{
			var process = GetCurrentProcess();
			var thread = GetCurrentThread();
			var priority = new BenchmarkPriority
			{
				_previousClass = GetPriorityClass(process),
				_previousThreadPriority = GetThreadPriority(thread),
			};
			SetPriorityClass(process, HighPriorityClass);
			SetThreadPriority(thread, ThreadPriorityTimeCritical);
			return priority;
		}

		/// <summary>The process's priority class and the calling thread's priority, as the report records them.</summary>
		public static string Describe()
		{
			var priorityClass = GetPriorityClass(GetCurrentProcess()) switch
			{
				IdlePriorityClass => "Idle",
				BelowNormalPriorityClass => "BelowNormal",
				NormalPriorityClass => "Normal",
				AboveNormalPriorityClass => "AboveNormal",
				HighPriorityClass => "High",
				RealtimePriorityClass => "Realtime",
				var other => $"0x{other:X}",
			};
			var threadPriority = GetThreadPriority(GetCurrentThread());
			return $"process {priorityClass}, benchmark thread " +
				(threadPriority == ThreadPriorityTimeCritical ? "TimeCritical" : threadPriority.ToString());
		}

		public void Dispose()
		{
			if (_previousClass == 0)
				return;

			SetPriorityClass(GetCurrentProcess(), _previousClass);
			SetThreadPriority(GetCurrentThread(), _previousThreadPriority);
			_previousClass = 0;
		}

		[DllImport("kernel32.dll")]
		private static extern IntPtr GetCurrentProcess();

		[DllImport("kernel32.dll")]
		private static extern IntPtr GetCurrentThread();

		[DllImport("kernel32.dll")]
		private static extern uint GetPriorityClass(IntPtr process);

		[DllImport("kernel32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool SetPriorityClass(IntPtr process, uint priorityClass);

		[DllImport("kernel32.dll")]
		private static extern int GetThreadPriority(IntPtr thread);

		[DllImport("kernel32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool SetThreadPriority(IntPtr thread, int priority);
#else
		/// <summary>Raises the priorities; returns the handle that restores them (nothing on this platform).</summary>
		public static BenchmarkPriority Raise() => default;

		/// <summary>The process's priority class and the calling thread's priority, as the report records them.</summary>
		public static string Describe() => "default (not raised on this platform)";

		public void Dispose() { }
#endif
	}
}
