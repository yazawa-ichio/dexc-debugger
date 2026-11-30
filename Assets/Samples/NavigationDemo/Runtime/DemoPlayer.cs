using System;
using UnityEngine;

namespace DexcDebugger.Samples.NavigationDemo
{
	/// <summary>Runs the demo in a Player started with -navigation-demo followed by a folder, then quits.</summary>
	public static class DemoPlayer
	{
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		static void Start()
		{
			if (Application.isEditor)
			{
				return;
			}

			var arguments = Environment.GetCommandLineArgs();
			var index = Array.IndexOf(arguments, "-navigation-demo");
			if (index < 0 || index + 1 >= arguments.Length)
			{
				return;
			}

			DemoRun.Run(arguments[index + 1], false);
			Application.Quit();
		}
	}
}
