using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DexcDebugger.Tests.AgingPlay
{
	/// <summary>
	/// The sample game played by its Dexc Aging definitions, in Play Mode, with nobody at the controls: the input goes
	/// through the game's virtual gamepad, and the stage is cleared by what the definitions say.
	/// </summary>
	public sealed class StealthAgingPlayTests
	{
		private const string Definitions = "Assets/Samples/StealthStageDemo/Aging~/Common";

		// The control side writes this from the constructors. Here it is written by hand, in the same form.
		private const string Entry = @"
public static class AgingEntry
{
	public static void Declare(Dexc.Aging.AgingSet<DexcDebugger.Samples.StealthStageDemo.Autopilot.StealthAgingContext> set)
	{
		var clearedStages = new ClearedStages();
		set.Add(clearedStages, ""ClearedStages"", ""Common/ClearedStages.cs"");
		var detections = new Detections();
		set.Add(detections, ""Detections"", ""Common/Detections.cs"");
		var toSouthEdge = new DirectionToSouthEdge();
		set.Add(toSouthEdge, ""DirectionToSouthEdge"", ""Common/DirectionToSouthEdge.cs"");
		var toCorner = new DirectionToCorner();
		set.Add(toCorner, ""DirectionToCorner"", ""Common/DirectionToCorner.cs"");
		var toExit = new DirectionToExit();
		set.Add(toExit, ""DirectionToExit"", ""Common/DirectionToExit.cs"");
		var stageCleared = new StageCleared(clearedStages);
		set.Add(stageCleared.Boundary, ""StageCleared"", ""Common/StageCleared.cs"");
		var spotted = new Spotted(detections);
		set.Add(spotted.Boundary, ""Spotted"", ""Common/Spotted.cs"");
		var moveToSouthEdge = new MoveToSouthEdge(toSouthEdge);
		set.Add(moveToSouthEdge.Operation, ""MoveToSouthEdge"", ""Common/MoveToSouthEdge.cs"");
		var moveToCorner = new MoveToCorner(toCorner);
		set.Add(moveToCorner.Operation, ""MoveToCorner"", ""Common/MoveToCorner.cs"");
		var moveToExit = new MoveToExit(toExit, stageCleared);
		set.Add(moveToExit.Operation, ""MoveToExit"", ""Common/MoveToExit.cs"");
		var stageRunning = new StageRunning(moveToExit);
		set.Add(stageRunning, ""StageRunning"", ""Common/StageRunning.cs"");
		var stageBetween = new StageBetween();
		set.Add(stageBetween, ""StageBetween"", ""Common/StageBetween.cs"");
		var clearTrainingYard = new ClearTrainingYard(stageRunning, stageCleared, moveToSouthEdge, moveToCorner, moveToExit);
		set.Add(clearTrainingYard, ""ClearTrainingYard"", ""Common/ClearTrainingYard.cs"");
		var reachSecondStage = new ReachSecondStage(clearedStages);
		set.Add(reachSecondStage, ""ReachSecondStage"", ""Common/ReachSecondStage.cs"");
		var strategy = new ReachSecondStageStrategy(reachSecondStage, clearTrainingYard);
		set.Add(strategy.Strategy, ""ReachSecondStageStrategy"", ""Common/ReachSecondStageStrategy.cs"");
		var standard = new Standard();
		set.Add(standard.Policy, ""Standard"", ""Common/Standard.cs"");
		var playthrough = new Playthrough(strategy, standard);
		set.Add(playthrough.Mission, ""Playthrough"", ""Common/Playthrough.cs"");
	}
}
";

		private static byte[] Compile()
		{
			var folder = Path.GetFullPath(Path.Combine("Temp", "DexcAgingPlayTests"));
			Directory.CreateDirectory(folder);
			var entry = Path.Combine(folder, "AgingEntry.cs");
			File.WriteAllText(entry, Entry);
			var output = Path.Combine(folder, "StealthDefinitions.dll");
			var contents = EditorApplication.applicationContentsPath;
			var scripts = Path.GetFullPath(Path.Combine("Library", "ScriptAssemblies"));
			var references = new[]
			{
				Path.Combine(contents, "NetStandard", "ref", "2.1.0", "netstandard.dll"),
				Path.Combine(contents, "Managed", "UnityEngine", "UnityEngine.CoreModule.dll"),
				Path.Combine(scripts, "Dexc.Aging.dll"),
				Path.Combine(scripts, "Dexc.Runtime.dll"),
				Path.Combine(scripts, "Unity.InputSystem.dll"),
				Path.Combine(scripts, "DexcDebugger.Samples.StealthStageDemo.Gameplay.dll"),
				Path.Combine(scripts, "DexcDebugger.Samples.StealthStageDemo.Autopilot.dll"),
			};
			var sources = Directory.GetFiles(Path.GetFullPath(Definitions), "*.cs", SearchOption.AllDirectories).Append(entry);
			var arguments = new[] { Path.Combine(contents, "DotNetSdkRoslyn", "csc.dll"), "-nologo", "-noconfig", "-nostdlib+", "-target:library", "-langversion:9.0", "-debug-", "-out:" + output }
				.Concat(references.Select(reference => "-r:" + reference))
				.Concat(sources);
			var start = new ProcessStartInfo(Path.Combine(contents, "NetCoreRuntime", "dotnet.exe"))
			{
				Arguments = string.Join(" ", arguments.Select(argument => "\"" + argument + "\"")),
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
			};
			using (var process = Process.Start(start))
			{
				var errors = process.StandardError.ReadToEndAsync();
				var text = process.StandardOutput.ReadToEnd();
				process.WaitForExit();
				if (process.ExitCode != 0)
					throw new InvalidOperationException("The sample's definitions did not compile:\n" + text + errors.Result);
			}

			return File.ReadAllBytes(output);
		}

		[UnityTearDown]
		public IEnumerator TearDown()
		{
			var sampleScenes = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt)
				.Where(scene => scene.isLoaded && scene.path.StartsWith("Assets/Samples/StealthStageDemo/")).ToList();
			if (sampleScenes.Count > 0)
			{
				SceneManager.SetActiveScene(SceneManager.CreateScene("StealthAgingPlayTests-Cleanup"));
				foreach (var scene in sampleScenes)
					yield return SceneManager.UnloadSceneAsync(scene);
			}

			Time.timeScale = 1f;
		}

		[UnityTest]
		[Timeout(240000)]
		public IEnumerator TheGoalIsReachedWithNobodyAtTheControls()
		{
			var assembly = Compile();
			SceneManager.LoadScene("StealthStageDemo", LoadSceneMode.Single);
			for (var frame = 0; frame < 30 && StealthStageDemoController.Instance == null; frame++)
				yield return null;
			yield return null;
			var game = StealthStageDemoController.Instance;
			Assert.That(game, Is.Not.Null);
			Assert.That(game.CurrentStageNumber, Is.EqualTo(1));

			var autopilot = UnityEngine.Object.FindFirstObjectByType<StealthAutopilot>();
			Assert.That(autopilot, Is.Not.Null, "The sample puts its autopilot into every run in the Editor.");
			var runner = autopilot.StartAging();
			var loaded = runner.Load(assembly, "ilruntime");
			Assert.That(loaded["loaded"], Is.True, loaded.ContainsKey("error") ? loaded["error"].ToString() : null);
			var assigned = runner.Handle("aging:assign", Encoding.UTF8.GetBytes("{\"strategy\":\"ReachSecondStageStrategy\",\"policy\":\"Standard\",\"seed\":1}"));
			Assert.That(assigned["ok"], Is.True, assigned.ContainsKey("error") ? assigned["error"].ToString() : null);

			IDictionary<string, object> state = null;
			var started = Time.realtimeSinceStartup;
			while (Time.realtimeSinceStartup - started < 180f)
			{
				yield return null;
				state = runner.Handle("aging:state", null);
				if (state["last"] != null)
					break;
			}

			var summary = string.Join(", ", state.Select(pair => pair.Key + "=" + (pair.Value is IEnumerable<string> list ? string.Join(">", list) : pair.Value)));
			var pad = UnityEngine.InputSystem.Gamepad.current;
			var line = Environment.NewLine;
			summary += line + "player=" + game.PlayerPosition + " state=" + game.State + " stage=" + game.CurrentStageNumber + " detections=" + game.DetectionCount
				+ " current=" + (pad != null ? pad.name + " stick=" + pad.leftStick.ReadValue() : "none")
				+ " focused=" + Application.isFocused + " update=" + UnityEngine.InputSystem.InputSystem.settings.updateMode
				+ " devices=" + string.Join("|", UnityEngine.InputSystem.InputSystem.devices.Select(device => device.name))
				+ line + string.Join(line, runner.Recorder.Recent.Reverse().Take(25).Reverse());
			Assert.That(state["last"], Is.Not.Null, "The goal did not end. " + summary);
			var last = (IDictionary<string, object>)state["last"];
			Assert.That(last["result"], Is.EqualTo("achieved"), summary);
			Assert.That(game.CurrentStageNumber == 2 || game.State == StealthStageState.StageCleared, Is.True, "The game itself is past the first stage.");
		}
	}
}
