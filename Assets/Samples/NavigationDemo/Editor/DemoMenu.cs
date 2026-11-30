using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;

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
			DemoRun.Run("Logs/NavigationDemo", true);
		}

		[MenuItem("Tools/Navigation Demo/Build Player")]
		public static void Build()
		{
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
			};
			var result = BuildPipeline.BuildPlayer(options);
			PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, before);
			File.WriteAllText("Logs/NavigationDemo/build.txt", result.summary.result + " errors=" + result.summary.totalErrors + " seconds=" + result.summary.totalTime.TotalSeconds);
			Debug.Log("Navigation Demo build: " + result.summary.result);
		}
	}
}
