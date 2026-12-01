using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace DexcDebugger.Samples.NavigationDemo
{
	/// <summary>Runs the demo in the Editor, and builds the Player that runs it.</summary>
	public static class DemoMenu
	{
		const string ScenePath = "Assets/Samples/NavigationDemo/NavigationDemo.unity";
		const string PlayerPath = "Logs/NavigationDemo/Player/NavigationDemo.exe";

		[MenuItem("Tools/Navigation Demo/Run")]
		public static void Run()
		{
			EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
			CompileWritten();
			DemoRun.Run("Logs/NavigationDemo", true);
		}

		[MenuItem("Tools/Navigation Demo/Build Player")]
		public static void Build()
		{
			CompileWritten();
			var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
			EditorSceneManager.SaveScene(scene, ScenePath);
			var before = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone);
			PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.IL2CPP);
			Directory.CreateDirectory(Path.GetDirectoryName(PlayerPath));
			var options = new BuildPlayerOptions
			{
				scenes = new[] { ScenePath },
				locationPathName = PlayerPath,
				target = BuildTarget.StandaloneWindows64,
				options = BuildOptions.None,

				// The interpreter, for the parts of the fight that are written as a definition.
				extraScriptingDefines = new[] { "DEXC_AUTOPILOT" },
			};
			var result = BuildPipeline.BuildPlayer(options);
			PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, before);
			File.WriteAllText("Logs/NavigationDemo/build.txt", result.summary.result + " errors=" + result.summary.totalErrors + " seconds=" + result.summary.totalTime.TotalSeconds);
			Debug.Log("Navigation Demo build: " + result.summary.result);
		}

		/// <summary>Compiles the parts of the fight that are written as a definition, with the compiler of the Editor.</summary>
		static void CompileWritten()
		{
			var output = Path.GetFullPath("Logs/NavigationDemo/FightWritten.dll");
			Directory.CreateDirectory(Path.GetDirectoryName(output));
			var contents = EditorApplication.applicationContentsPath;
			var scripts = Path.GetFullPath(Path.Combine("Library", "ScriptAssemblies"));
			var arguments = new[]
			{
				Path.Combine(contents, "DotNetSdkRoslyn", "csc.dll"),
				"-nologo",
				"-noconfig",
				"-nostdlib+",
				"-target:library",
				"-langversion:9.0",
				"-debug-",
				"-optimize+",
				"-out:" + output,
				"-r:" + Path.Combine(contents, "NetStandard", "ref", "2.1.0", "netstandard.dll"),
				"-r:" + Path.Combine(contents, "Managed", "UnityEngine", "UnityEngine.CoreModule.dll"),
				"-r:" + Path.Combine(scripts, "Dexc.Tactics.dll"),
				"-r:" + Path.Combine(scripts, "Dexc.Navigation.dll"),
				"-r:" + Path.Combine(scripts, "DexcDebugger.Samples.NavigationDemo.dll"),
				Path.GetFullPath("Assets/Samples/NavigationDemo/Editor/FightWritten.cs.txt"),
			};
			var start = new ProcessStartInfo(Path.Combine(contents, "NetCoreRuntime", "dotnet.exe"))
			{
				Arguments = string.Join(" ", arguments.Select(argument => '"' + argument + '"')),
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
			};
			using (var process = Process.Start(start))
			{
				var errors = process.StandardError.ReadToEndAsync();
				var text = process.StandardOutput.ReadToEnd();
				if (!process.WaitForExit(120_000))
				{
					process.Kill();
					throw new TimeoutException("The compiler did not finish.");
				}

				if (process.ExitCode != 0)
				{
					throw new InvalidOperationException("The written parts of the fight did not compile:" + Environment.NewLine + text + errors.Result);
				}
			}
		}
	}
}
