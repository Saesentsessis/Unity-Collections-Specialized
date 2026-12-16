using System;
using System.Globalization;
using System.IO;
using Unity.Burst;
using UnityEngine;

namespace Saesentsessis.Collections.Benchmarks.Runner
{
	/// <summary>
	/// Writes results as CSV: <c>#</c> comment lines describing the machine and configuration, a header row, then one row
	/// per case, written as each case finishes (a run stopped halfway keeps what it measured).
	/// </summary>
	/// <remarks>A class: it owns the open file for the length of a run.</remarks>
	public sealed class BenchmarkReport : IDisposable
	{
		private readonly StreamWriter _writer;

		public BenchmarkReport(string path, string label, BenchmarkRunner runner)
		{
			Path = path;
			var directory = System.IO.Path.GetDirectoryName(path);
			if (string.IsNullOrEmpty(directory) == false)
				Directory.CreateDirectory(directory);

			_writer = new StreamWriter(path, false);
			WriteEnvironment(label, runner);
			_writer.WriteLine("tier,container,element_bytes,size,operation,unit,median_ns,min_ns,work_units,checksum,gc_in_timed_runs,allocations");
			_writer.Flush();
		}

		public string Path { get; }

		/// <summary>The configuration this build runs in, as written in the report (e.g. "IL2CPP release player").</summary>
		public static string DescribeConfiguration()
		{
#if UNITY_EDITOR
			var where = "Editor";
#elif ENABLE_IL2CPP
			var where = (Debug.isDebugBuild ? "IL2CPP development player" : "IL2CPP release player") + Il2CppSettings();
#else
			var where = Debug.isDebugBuild ? "Mono development player" : "Mono release player";
#endif
#if ENABLE_UNITY_COLLECTIONS_CHECKS
			const string checks = "collection checks compiled in";
#else
			const string checks = "no collection checks";
#endif
			return $"{where}, {checks}, Burst {(BurstCompiler.IsEnabled ? "on" : "off")}";
		}

		/// <summary>
		/// The IL2CPP compiler configuration and code generation the benchmark menu built this player with (it passes
		/// them as scripting defines); empty for a player built some other way.
		/// </summary>
		private static string Il2CppSettings()
		{
#if SAESENTSESSIS_BENCHMARK_IL2CPP_MASTER
			const string compiler = "Master";
#elif SAESENTSESSIS_BENCHMARK_IL2CPP_RELEASE
			const string compiler = "Release";
#elif SAESENTSESSIS_BENCHMARK_IL2CPP_DEBUG
			const string compiler = "Debug";
#else
			const string compiler = null;
#endif
#if SAESENTSESSIS_BENCHMARK_IL2CPP_OPTIMIZE_SPEED
			const string generation = "faster runtime";
#elif SAESENTSESSIS_BENCHMARK_IL2CPP_OPTIMIZE_SIZE
			const string generation = "smaller builds";
#else
			const string generation = null;
#endif
			return compiler == null ? "" : $" (C++ {compiler}, code generation: {generation})";
		}

		public void Write(in BenchmarkResult result)
		{
			var benchmarkCase = result.Case;
			var line = string.Join(",",
				benchmarkCase.Tier.ToString(),
				Quote(BenchmarkRunner.StoreName(benchmarkCase)),
				benchmarkCase.Value == BenchmarkValueKind.Value4 ? "4" : "64",
				benchmarkCase.Size.ToString(CultureInfo.InvariantCulture),
				BenchmarkRunner.OperationName(benchmarkCase),
				Quote(BenchmarkRunner.UnitOf(benchmarkCase)),
				result.MedianNanoseconds.ToString("0.####", CultureInfo.InvariantCulture),
				result.MinimumNanoseconds.ToString("0.####", CultureInfo.InvariantCulture),
				result.WorkUnits.ToString(CultureInfo.InvariantCulture),
				result.Checksum.ToString(CultureInfo.InvariantCulture),
				result.GarbageCollections.ToString(CultureInfo.InvariantCulture),
				result.Allocations.ToString(CultureInfo.InvariantCulture));
			_writer.WriteLine(line);
			_writer.Flush();
		}

		private void WriteEnvironment(string label, BenchmarkRunner runner)
		{
			var settings = runner.Settings;
			_writer.WriteLine($"# label: {label}");
			_writer.WriteLine($"# configuration: {DescribeConfiguration()}");
			_writer.WriteLine($"# unity: {Application.unityVersion}, platform: {Application.platform}");
			_writer.WriteLine($"# cpu: {SystemInfo.processorType}, {SystemInfo.processorCount} logical cores, " +
				$"{SystemInfo.processorFrequency} MHz");
			_writer.WriteLine($"# os: {SystemInfo.operatingSystem}, memory: {SystemInfo.systemMemorySize} MB");
			_writer.WriteLine($"# date: {DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC");
			_writer.WriteLine($"# repetitions: {settings.Repetitions} timed after {settings.Warmups} warmups; " +
				"median and minimum per unit of work");
			_writer.WriteLine("# timing: Stopwatch.GetTimestamp around each timed run; setup untimed; " +
				"managed repetitions start with a full GC.Collect (untimed, before setup); job runs minus the measured cost of an empty job");
			_writer.WriteLine($"# priority: {BenchmarkPriority.Describe()}");
			_writer.WriteLine("# memory rows (unit bytes per element): median_ns and min_ns hold bytes per element: " +
				"native bytes requested through a counting allocator plus the managed arrays the store holds; " +
				"checksum holds the native bytes, allocations the live native blocks plus managed arrays");
		}

		private static string Quote(string text) => "\"" + text.Replace("\"", "\"\"") + "\"";

		public void Dispose() => _writer?.Dispose();
	}
}
