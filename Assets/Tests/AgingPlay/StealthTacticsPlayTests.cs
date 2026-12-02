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
	/// The sample game cleared to its end, in Play Mode, with nobody at the controls and no way through a stage written
	/// down: the ways come from Dexc Navigation, when to walk and when to hide from a plan of Dexc Tactics, and the input
	/// goes through Dexc Aging and the game's virtual gamepad.
	/// </summary>
	public sealed class StealthTacticsPlayTests
	{
		private const string Definitions = "Assets/Samples/StealthStageDemo/Aging~";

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
		var toExit = new DirectionToExit();
		set.Add(toExit, ""DirectionToExit"", ""Common/DirectionToExit.cs"");
		var stageCleared = new StageCleared(clearedStages);
		set.Add(stageCleared.Boundary, ""StageCleared"", ""Common/StageCleared.cs"");
		var spotted = new Spotted(detections);
		set.Add(spotted.Boundary, ""Spotted"", ""Common/Spotted.cs"");
		var moveToExit = new MoveToExit(toExit, stageCleared);
		set.Add(moveToExit.Operation, ""MoveToExit"", ""Common/MoveToExit.cs"");
		var stageRunning = new StageRunning(moveToExit);
		set.Add(stageRunning, ""StageRunning"", ""Common/StageRunning.cs"");
		var stageBetween = new StageBetween();
		set.Add(stageBetween, ""StageBetween"", ""Common/StageBetween.cs"");
		var sneak = new Sneak();
		var sneakStick = new SneakStick();
		set.Add(sneakStick, ""SneakStick"", ""Tactics/SneakStick.cs"");
		var sneakChose = new SneakChose(sneak);
		set.Add(sneakChose.Choice, ""SneakChoice"", ""Tactics/SneakChose.cs"");
		set.Add(sneakChose.Boundary, ""SneakChose"", ""Tactics/SneakChose.cs"");
		var sneakMoves = new SneakMoves(sneakStick, stageCleared);
		set.Add(sneakMoves.ToExit, ""SneakToExit"", ""Tactics/SneakMoves.cs"");
		set.Add(sneakMoves.ToCover, ""SneakToCover"", ""Tactics/SneakMoves.cs"");
		var sneakThroughStage = new SneakThroughStage(stageRunning, stageCleared, sneak, sneakMoves);
		set.Add(sneakThroughStage, ""SneakThroughStage"", ""Tactics/SneakThroughStage.cs"");
		var clearEveryStage = new ClearEveryStage(clearedStages);
		set.Add(clearEveryStage, ""ClearEveryStage"", ""Tactics/ClearEveryStage.cs"");
		var strategy = new ClearEveryStageStrategy(clearEveryStage, sneakThroughStage);
		set.Add(strategy.Strategy, ""ClearEveryStageStrategy"", ""Tactics/ClearEveryStageStrategy.cs"");
		var standard = new Standard();
		set.Add(standard.Policy, ""Standard"", ""Common/Standard.cs"");
	}
}
";

		private static byte[] Compile()
		{
			var folder = Path.GetFullPath(Path.Combine("Temp", "DexcTacticsPlayTests"));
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
				Path.Combine(scripts, "Dexc.Navigation.dll"),
				Path.Combine(scripts, "Dexc.Tactics.dll"),
				Path.Combine(scripts, "Dexc.Tactics.Aging.dll"),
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
				SceneManager.SetActiveScene(SceneManager.CreateScene("StealthTacticsPlayTests-Cleanup"));
				foreach (var scene in sampleScenes)
					yield return SceneManager.UnloadSceneAsync(scene);
			}

			Time.timeScale = 1f;
		}

		[UnityTest]
		[Timeout(300000)]
		public IEnumerator EveryStageIsClearedWithNoWayWrittenDown()
		{
			var assembly = Compile();
			// What a boot screen chose earlier stays in the game's configuration. A run that cannot be lost proves nothing.
			StealthDemoConfig.Invincible = false;
			StealthDemoConfig.GuardCount = 3;
			StealthDemoConfig.StartStage = StealthStartStage.Stage1;
			StealthDemoConfig.TimeScale = 1f;
			SceneManager.LoadScene("StealthStageDemo", LoadSceneMode.Single);
			for (var frame = 0; frame < 30 && StealthStageDemoController.Instance == null; frame++)
				yield return null;
			yield return null;
			var game = StealthStageDemoController.Instance;
			Assert.That(game, Is.Not.Null);
			Assert.That(game.CurrentStageNumber, Is.EqualTo(1));
			Assert.That(game.Guards.Count, Is.EqualTo(1), "The first stage has its one guard.");

			var autopilot = UnityEngine.Object.FindFirstObjectByType<StealthAutopilot>();
			Assert.That(autopilot, Is.Not.Null, "The sample puts its autopilot into every run in the Editor.");
			var runner = autopilot.StartAging();
			var loaded = runner.Load(assembly, "ilruntime");
			Assert.That(loaded["loaded"], Is.True, loaded.ContainsKey("error") ? loaded["error"].ToString() : null);
			// The autopilot outlives a scene, so another test may have used this runner: its last result and its record are not of this run.
			var before = runner.Handle("aging:state", null)["last"];
			var recorded = runner.Recorder.Recent.Count();
			var assigned = runner.Handle("aging:assign", Encoding.UTF8.GetBytes("{\"strategy\":\"ClearEveryStageStrategy\",\"policy\":\"Standard\",\"seed\":1}"));
			Assert.That(assigned["ok"], Is.True, assigned.ContainsKey("error") ? assigned["error"].ToString() : null);

			var notes = new List<string>();
			IDictionary<string, object> state = null;
			var started = Time.realtimeSinceStartup;
			var stageStarted = started;
			var stage = game.CurrentStageNumber;
			var gameState = game.State;
			var detections = 0;
			var frames = 0;
			var longestFrame = 0f;
			while (Time.realtimeSinceStartup - started < 240f)
			{
				yield return null;
				frames++;
				longestFrame = Mathf.Max(longestFrame, Time.unscaledDeltaTime);
				if (game.State != gameState)
				{
					gameState = game.State;
					var now = Time.realtimeSinceStartup;
					if (gameState == StealthStageState.Detected)
						notes.Add("stage " + stage + " seen at " + (now - stageStarted).ToString("F1") + " s, player " + game.PlayerPosition);
					else if (gameState != StealthStageState.Running)
					{
						notes.Add("stage " + stage + " cleared in " + (now - stageStarted).ToString("F1") + " s, seen " + (game.DetectionCount - detections) + " times, guards " + game.Guards.Count + ", hidden places " + autopilot.Scout.CoverCount + ", stage known after " + autopilot.Scout.ReadySeconds.ToString("F2") + " s");
						detections = game.DetectionCount;
					}
					else
					{
						stage = game.CurrentStageNumber;
						stageStarted = now;
					}
				}

				state = runner.Handle("aging:state", null);
				if (state["last"] != null && state["last"] != before)
					break;
				if (frames % 120 == 0 && notes.Count < 60)
					notes.Add("  " + (Time.realtimeSinceStartup - stageStarted).ToString("F1") + " s " + autopilot.Scout.Describe());
				if (Time.realtimeSinceStartup - stageStarted > 100f)
					break;
			}

			var seconds = Time.realtimeSinceStartup - started;
			var line = Environment.NewLine;
			var record = runner.Recorder.Recent.Skip(recorded).ToList();
			var summary = string.Join(line, notes)
				+ line + "total " + seconds.ToString("F1") + " s, frames " + frames + ", longest frame " + (longestFrame * 1000f).ToString("F1") + " ms, longest look of the scout " + autopilot.Scout.LongestMilliseconds.ToString("F2") + " ms"
				+ line + "game state " + game.State + ", stage " + game.CurrentStageNumber + ", seen " + game.DetectionCount + " times, invincible " + StealthDemoConfig.Invincible
				+ line + "record lines " + record.Count + ", detections of Dexc Aging " + record.Count(text => text.Contains("\"kind\":\"detect\""))
				+ line + "aging " + string.Join(", ", state.Select(pair => pair.Key + "=" + (pair.Value is IEnumerable<string> list ? string.Join(">", list) : pair.Value)));
			var folder = Path.GetFullPath(Path.Combine("Logs", "StealthTactics"));
			Directory.CreateDirectory(folder);
			var stamp = DateTime.Now.ToString("HHmmss");
			File.WriteAllText(Path.Combine(folder, "summary-" + stamp + ".txt"), summary + line);
			File.WriteAllLines(Path.Combine(folder, "record-" + stamp + ".jsonl"), record);

			Assert.That(state["last"], Is.Not.Null.And.Not.SameAs(before), "The goal did not end. " + summary);
			var last = (IDictionary<string, object>)state["last"];
			Assert.That(last["result"], Is.EqualTo("achieved"), summary);
			Assert.That(game.State, Is.EqualTo(StealthStageState.AllStagesComplete), "The game itself shows every stage cleared. " + summary);
			Assert.That(StealthDemoConfig.Invincible, Is.False);
			Assert.That(game.DetectionCount, Is.EqualTo(0), "No guard saw the player. " + summary);
			UnityEngine.Debug.Log("StealthTacticsPlayTests" + line + summary);
		}
	}
}
