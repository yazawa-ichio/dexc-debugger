using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DexcDebugger.Verification
{
	/// <summary>
	/// Builds the Player that the remote verification drives from outside.
	///
	/// A development build with ENABLE_RUNTIME_PIPELINE_DEV, because the Pipeline package compiles its runtime server only
	/// into a build that defines that symbol, and the symbol only into one that defines ENABLE_PROFILER - which a
	/// development build does. Mono rather than IL2CPP: what is being checked here is that a tool outside the process can
	/// reach the game, and the IL2CPP and stripping question already has its own verification.
	/// </summary>
	public static class DexcRemotePlayerBuildDriver
	{
		const string PipelineSymbol = "ENABLE_RUNTIME_PIPELINE_DEV";

		// Where the Pipeline package keeps its runtime settings. Its own type for them is not public, so the file is
		// written as the package writes it: the fields by name, as JSON.
		const string PipelineSettingsPath = "ProjectSettings/Packages/com.unity.pipeline/RuntimePipelineConfig.json";

		public static void BuildRemotePlayer()
		{
			var target = NamedBuildTarget.Standalone;
			// The Pipeline package boots its own driver in a Player from its runtime settings and the symbol. Whatever the
			// project had is put back afterwards: a build for a check should not leave a game with a port open on it.
			var settingsBackup = File.Exists(PipelineSettingsPath) ? File.ReadAllText(PipelineSettingsPath) : null;
			var defines = PlayerSettings.GetScriptingDefineSymbols(target);
			var wasDevelopment = EditorUserBuildSettings.development;
			const string temporaryScene = "Assets/DexcRemotePlayerTemporary.unity";
			var outputPath = Environment.GetEnvironmentVariable("DEXC_I19_BUILD_PATH");
			var reportPath = Environment.GetEnvironmentVariable("DEXC_I19_BUILD_REPORT");
			if (string.IsNullOrEmpty(outputPath))
				throw new InvalidOperationException("DEXC_I19_BUILD_PATH is required.");
			if (string.IsNullOrEmpty(reportPath))
				throw new InvalidOperationException("DEXC_I19_BUILD_REPORT is required.");

			var record = new BuildRecord { OutputPath = outputPath };
			try
			{
				Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath)));
				Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath)));
				Directory.CreateDirectory(Path.GetDirectoryName(PipelineSettingsPath));
				File.WriteAllText(PipelineSettingsPath, JsonUtility.ToJson(new PipelineSettings { autoStart = true, port = 0 }, true));
				PlayerSettings.SetScriptingDefineSymbols(target, defines + ";" + PipelineSymbol);
				EditorUserBuildSettings.development = true;
				PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.Mono2x);
				PlayerSettings.SetManagedStrippingLevel(target, ManagedStrippingLevel.Disabled);
				AssetDatabase.SaveAssets();
				// One empty scene of its own, rather than whatever Build Settings holds. A Player needs at least one scene,
				// and the project's own scenes start a Dexc session - which is the one thing this build has to arrive
				// without, since what it checks is that a session can be started from outside. The fixture puts itself in
				// through RuntimeInitializeOnLoadMethod and needs nothing from the scene.
				var empty = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
				EditorSceneManager.SaveScene(empty, temporaryScene);
				var scenes = new[] { temporaryScene };
				var report = BuildPipeline
					.BuildPlayer(
						new BuildPlayerOptions
						{
							scenes = scenes,
							locationPathName = outputPath,
							target = BuildTarget.StandaloneWindows64,
							options = BuildOptions.Development,
						}
					)
					.summary;
				record = new BuildRecord
				{
					Succeeded = report.result == BuildResult.Succeeded,
					Result = report.result.ToString(),
					TotalSize = report.totalSize,
					OutputPath = outputPath,
					Backend = PlayerSettings.GetScriptingBackend(target).ToString(),
					Stripping = PlayerSettings.GetManagedStrippingLevel(target).ToString(),
					SceneCount = scenes.Length,
				};
			}
			catch (Exception exception)
			{
				record.Succeeded = false;
				record.Result = exception.GetType().Name;
				record.Message = exception.Message;
				Debug.LogException(exception);
			}
			finally
			{
				AssetDatabase.DeleteAsset(temporaryScene);
				EditorUserBuildSettings.development = wasDevelopment;
				PlayerSettings.SetScriptingDefineSymbols(target, defines);
				if (settingsBackup != null)
					File.WriteAllText(PipelineSettingsPath, settingsBackup);
				else
					File.Delete(PipelineSettingsPath);
				File.WriteAllText(reportPath, JsonUtility.ToJson(record, true));
			}
			EditorApplication.Exit(record.Succeeded ? 0 : 1);
		}

		/// <summary>The fields of the package's runtime settings this build sets. The rest keep the package's defaults.</summary>
		[Serializable]
		private struct PipelineSettings
		{
			public int port;
			public bool autoStart;
		}

		[Serializable]
		private struct BuildRecord
		{
			public bool Succeeded;
			public string Result;
			public ulong TotalSize;
			public string OutputPath;
			public string Backend;
			public string Stripping;
			public int SceneCount;
			public string Message;
		}
	}
}
