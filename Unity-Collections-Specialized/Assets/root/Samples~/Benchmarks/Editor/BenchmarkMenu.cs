using System;
using System.Globalization;
using System.IO;
using Saesentsessis.Collections.Benchmarks.Runner;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Saesentsessis.Collections.Benchmarks.Editor
{
	/// <summary>
	/// Tools &gt; Saesentsessis &gt; Collections Benchmarks: runs the benchmarks in the Editor (Burst safety checks on or
	/// off) and builds the release player whose numbers are the ones to publish.
	/// </summary>
	/// <remarks>
	/// Batch mode: <c>-executeMethod Saesentsessis.Collections.Benchmarks.Editor.BenchmarkMenu.RunFromCommandLine</c>
	/// with <c>-benchmarkChecks on|off</c>, and
	/// <c>-executeMethod Saesentsessis.Collections.Benchmarks.Editor.BenchmarkMenu.BuildPlayerFromCommandLine</c> with
	/// <c>-benchmarkPlayer &lt;exe path&gt;</c> (optional <c>-benchmarkIl2CppCompiler Debug|Release|Master</c> and
	/// <c>-benchmarkIl2CppCodeGeneration OptimizeSpeed|OptimizeSize</c>, default Master and OptimizeSpeed). A run takes
	/// <c>-benchmarkQuick</c> or <c>-benchmarkSweep</c>, <c>-benchmarkOutput</c> and <c>-benchmarkLabel</c>; it raises the
	/// process and its thread to the highest priority an ordinary process gets (<see cref="BenchmarkPriority"/>).
	/// </remarks>
	public static class BenchmarkMenu
	{
		private const string MenuRoot = "Tools/Saesentsessis/Collections Benchmarks/";
		private const string SceneName = "CollectionsBenchmarks";

		[MenuItem(MenuRoot + "Run in Editor (Safety Checks On)")]
		private static void RunWithChecks() => RunInEditor(true, BenchmarkScope.Full, null, null);

		[MenuItem(MenuRoot + "Run in Editor (Safety Checks Off)")]
		private static void RunWithoutChecks() => RunInEditor(false, BenchmarkScope.Full, null, null);

		[MenuItem(MenuRoot + "Quick Run in Editor (Safety Checks Off)")]
		private static void QuickRun() => RunInEditor(false, BenchmarkScope.Quick, null, null);

		[MenuItem(MenuRoot + "Removal Sweep in Editor (Safety Checks Off)")]
		private static void RemovalSweep() => RunInEditor(false, BenchmarkScope.RemovalSweep, null, null);

		[MenuItem(MenuRoot + "Build Release Player (IL2CPP, Fastest Code)")]
		private static void BuildPlayerFromMenu()
		{
			var path = EditorUtility.SaveFilePanel("Benchmark player", "", "CollectionsBenchmarks", "exe");
			if (string.IsNullOrEmpty(path) == false)
				BuildPlayer(path);
		}

		public static void RunFromCommandLine()
		{
			var checks = string.Equals(ArgumentValue("-benchmarkChecks"), "on", StringComparison.OrdinalIgnoreCase);
			var scope = HasArgument("-benchmarkSweep") ? BenchmarkScope.RemovalSweep
				: HasArgument("-benchmarkQuick") ? BenchmarkScope.Quick
				: BenchmarkScope.Full;
			var path = RunInEditor(checks, scope, ArgumentValue("-benchmarkOutput"),
				ArgumentValue("-benchmarkLabel"));
			EditorApplication.Exit(path == null ? 1 : 0);
		}

		public static void BuildPlayerFromCommandLine()
		{
			var path = ArgumentValue("-benchmarkPlayer");
			var compiler = ParseOr("-benchmarkIl2CppCompiler", Il2CppCompilerConfiguration.Master);
			var generation = ParseOr("-benchmarkIl2CppCodeGeneration", Il2CppCodeGeneration.OptimizeSpeed);
			EditorApplication.Exit(path != null && BuildPlayer(path, compiler, generation) ? 0 : 1);
		}

		/// <summary>Runs every case in the Editor; returns the report path, or null when cancelled.</summary>
		public static string RunInEditor(bool safetyChecks, BenchmarkScope scope, string outputPath, string label)
		{
			var previousChecks = BurstCompiler.Options.EnableBurstSafetyChecks;
			var previousLeaks = NativeLeakDetection.Mode;
			var previousDebugger = JobsUtility.JobDebuggerEnabled;
			var configuration = safetyChecks ? "Editor, Burst safety checks on" : "Editor, Burst safety checks off";
			outputPath ??= Path.Combine("Logs", "CollectionsBenchmarks",
				$"editor-checks-{(safetyChecks ? "on" : "off")}-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.csv");

			try
			{
				using var priority = BenchmarkPriority.Raise();
				BurstCompiler.Options.EnableBurstSafetyChecks = safetyChecks;
				JobsUtility.JobDebuggerEnabled = safetyChecks;
				NativeLeakDetection.Mode = safetyChecks ? previousLeaks : NativeLeakDetectionMode.Disabled;

				using var runner = new BenchmarkRunner(new BenchmarkSettings(scope));
				using var report = new BenchmarkReport(outputPath, label ?? configuration, runner);
				for (var i = 0; i < runner.CaseCount; i++)
				{
					var benchmarkCase = runner.CaseAt(i);
					if (Application.isBatchMode == false && EditorUtility.DisplayCancelableProgressBar("Collections Benchmarks",
						$"{BenchmarkRunner.StoreName(benchmarkCase)}, {benchmarkCase.Size} elements, " +
						$"{BenchmarkRunner.OperationName(benchmarkCase)}", (float)i / runner.CaseCount))
					{
						Debug.Log($"[Collections Benchmarks] Cancelled; partial report: {Path.GetFullPath(outputPath)}");
						return null;
					}

					report.Write(runner.Run(i));
				}

				Debug.Log($"[Collections Benchmarks] Wrote {Path.GetFullPath(outputPath)}");
				return outputPath;
			}
			finally
			{
				EditorUtility.ClearProgressBar();
				BurstCompiler.Options.EnableBurstSafetyChecks = previousChecks;
				JobsUtility.JobDebuggerEnabled = previousDebugger;
				NativeLeakDetection.Mode = previousLeaks;
			}
		}

		/// <summary>
		/// Builds a release (non-development) standalone player of the benchmark scene with IL2CPP for the fastest code: the
		/// Master C++ compiler configuration and code generation for faster runtime.
		/// </summary>
		public static bool BuildPlayer(string path) =>
			BuildPlayer(path, Il2CppCompilerConfiguration.Master, Il2CppCodeGeneration.OptimizeSpeed);

		/// <summary>
		/// Builds a release (non-development) standalone player of the benchmark scene with IL2CPP and the given C++ compiler
		/// configuration and code generation, restoring the project's settings afterwards. The report names both.
		/// </summary>
		public static bool BuildPlayer(string path, Il2CppCompilerConfiguration compiler, Il2CppCodeGeneration generation)
		{
			var scene = FindScene();
			if (scene == null)
			{
				Debug.LogError($"[Collections Benchmarks] Scene '{SceneName}' not found: import the Benchmarks sample first.");
				return false;
			}

			var target = EditorUserBuildSettings.selectedStandaloneTarget;
			var previousBackend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone);
			var previousCompiler = PlayerSettings.GetIl2CppCompilerConfiguration(NamedBuildTarget.Standalone);
			var previousGeneration = PlayerSettings.GetIl2CppCodeGeneration(NamedBuildTarget.Standalone);
			try
			{
				PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.IL2CPP);
				PlayerSettings.SetIl2CppCompilerConfiguration(NamedBuildTarget.Standalone, compiler);
				PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.Standalone, generation);
				var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
				{
					scenes = new[] { scene },
					locationPathName = path,
					target = target,
					options = BuildOptions.None,
					extraScriptingDefines = new[]
					{
						"SAESENTSESSIS_BENCHMARK_IL2CPP_" + compiler.ToString().ToUpperInvariant(),
						generation == Il2CppCodeGeneration.OptimizeSpeed
							? "SAESENTSESSIS_BENCHMARK_IL2CPP_OPTIMIZE_SPEED"
							: "SAESENTSESSIS_BENCHMARK_IL2CPP_OPTIMIZE_SIZE",
					},
				});
				var succeeded = report.summary.result == BuildResult.Succeeded;
				Debug.Log($"[Collections Benchmarks] Player build {report.summary.result} (C++ {compiler}, {generation}): {path}");
				return succeeded;
			}
			finally
			{
				PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, previousBackend);
				PlayerSettings.SetIl2CppCompilerConfiguration(NamedBuildTarget.Standalone, previousCompiler);
				PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.Standalone, previousGeneration);
			}
		}

		private static string FindScene()
		{
			foreach (var guid in AssetDatabase.FindAssets($"{SceneName} t:Scene"))
			{
				var path = AssetDatabase.GUIDToAssetPath(guid);
				if (Path.GetFileNameWithoutExtension(path) == SceneName)
					return path;
			}

			return null;
		}

		private static TEnum ParseOr<TEnum>(string argument, TEnum fallback) where TEnum : struct, Enum =>
			Enum.TryParse(ArgumentValue(argument), true, out TEnum value) ? value : fallback;

		private static bool HasArgument(string name) => Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0;

		private static string ArgumentValue(string name)
		{
			var arguments = Environment.GetCommandLineArgs();
			var index = Array.IndexOf(arguments, name);
			return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
		}
	}
}
