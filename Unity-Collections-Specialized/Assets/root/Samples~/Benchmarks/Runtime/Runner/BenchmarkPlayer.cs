using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Saesentsessis.Collections.Benchmarks.Runner
{
	/// <summary>
	/// Runs every benchmark when the scene starts (in the Editor's Play mode or in a player), one case per frame, shows
	/// progress on screen and writes the CSV report.
	/// </summary>
	/// <remarks>
	/// Command-line arguments (players): <c>-benchmarkOutput &lt;path&gt;</c> (the CSV file; default: the persistent data
	/// path), <c>-benchmarkLabel &lt;text&gt;</c>, <c>-benchmarkQuick</c> (smaller sizes, fewer repetitions),
	/// <c>-benchmarkSweep</c> (the removal sweep, see <see cref="BenchmarkScope.RemovalSweep"/>) and
	/// <c>-benchmarkQuit</c> (quit when done, for scripted runs).
	/// </remarks>
	[DisallowMultipleComponent]
	public sealed class BenchmarkPlayer : MonoBehaviour
	{
		private string _status = "Starting…";
		private string _reportPath;
		private int _done;
		private int _total;

		private IEnumerator Start()
		{
			// Uncapped frames: the runner yields once per case, so a vsync wait would only slow the run down.
			QualitySettings.vSyncCount = 0;
			Application.targetFrameRate = -1;
			yield return null;

			var scope = HasArgument("-benchmarkSweep") ? BenchmarkScope.RemovalSweep
				: HasArgument("-benchmarkQuick") ? BenchmarkScope.Quick
				: BenchmarkScope.Full;
			var label = ArgumentValue("-benchmarkLabel") ?? BenchmarkReport.DescribeConfiguration();
			_reportPath = ArgumentValue("-benchmarkOutput") ?? DefaultPath();

			using (BenchmarkPriority.Raise())
			using (var runner = new BenchmarkRunner(new BenchmarkSettings(scope)))
			using (var report = new BenchmarkReport(_reportPath, label, runner))
			{
				_total = runner.CaseCount;
				for (var i = 0; i < runner.CaseCount; i++)
				{
					var benchmarkCase = runner.CaseAt(i);
					_status = Describe(benchmarkCase);
					yield return null;

					report.Write(runner.Run(i));
					_done = i + 1;
				}
			}

			_status = "Done.";
			Debug.Log($"[Collections Benchmarks] Wrote {_reportPath}");
			if (HasArgument("-benchmarkQuit"))
				Application.Quit();
		}

		private void OnGUI()
		{
			GUILayout.BeginArea(new Rect(16, 16, Screen.width - 32, Screen.height - 32));
			GUILayout.Label($"Collections Specialized benchmarks: {_done} / {_total}");
			GUILayout.Label(_status);
			GUILayout.Label($"Report: {_reportPath}");
			GUILayout.EndArea();
		}

		private static string Describe(in BenchmarkCase benchmarkCase) =>
			$"{BenchmarkRunner.StoreName(benchmarkCase)}, {(benchmarkCase.Value == BenchmarkValueKind.Value4 ? 4 : 64)} B, " +
			$"{benchmarkCase.Size.ToString("N0", CultureInfo.InvariantCulture)} elements, {BenchmarkRunner.OperationName(benchmarkCase)}";

		private static string DefaultPath() => Path.Combine(Application.persistentDataPath,
			$"collections-benchmarks-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.csv");

		private static bool HasArgument(string name) => Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0;

		private static string ArgumentValue(string name)
		{
			var arguments = Environment.GetCommandLineArgs();
			var index = Array.IndexOf(arguments, name);
			return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
		}
	}
}
