using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Dexc.Aging.Control
{
	/// <summary>
	/// The check of the skills agents are started with. It can tell that what a skill names exists: that a feature the
	/// base skills call usable is in this library, and that the types, members, files and commands the project's skill
	/// lists are there. Whether a skill explains them rightly is for the operator to read.
	/// </summary>
	internal static class AgingSkills
	{
		/// <summary>What this version of the library does. The base skills name features by these, as usable or as not there yet.</summary>
		public static readonly HashSet<string> Features = new HashSet<string>
		{
			"definitions", "static-check", "entry-generation", "missions", "policies", "requests", "submission", "verification", "approval",
			"directives", "light-agent", "light-agent-waiting", "screen-check", "ui-scenes", "dialog-resolve", "shortcuts-by-command", "routes", "exploration",
			"notices", "editor-play-mode", "recovery", "observe-request",
		};

		public const string BaseFile = "features.json";
		public const string ProjectFolder = "dexc-aging-project";
		public const string FactsFile = "facts.json";

		/// <returns>What is wrong, one line each. Empty when the skills pass, or when no agent is set up to use them.</returns>
		public static List<string> Check(AgingFolders folders, string responseFile)
		{
			var failures = new List<string>();
			var settings = folders.LoadSettings();
			if (string.IsNullOrEmpty(settings.AgentCommand) && string.IsNullOrEmpty(settings.LeadCommand))
				return failures;
			var features = Path.Combine(folders.Skills, BaseFile);
			if (!File.Exists(features))
			{
				failures.Add("The base skills are not in " + folders.Skills + ". Copy them from the library and make the project's skill.");
				return failures;
			}

			try
			{
				foreach (var feature in JsonNode.Parse(File.ReadAllText(features))?["available"] as JsonArray ?? new JsonArray())
				{
					if (!Features.Contains((string)feature))
						failures.Add("The base skills call the feature " + (string)feature + " usable, and this library does not have it.");
				}

				var facts = Path.Combine(folders.Skills, ProjectFolder, FactsFile);
				if (!File.Exists(facts))
					failures.Add("The project's skill has no " + FactsFile + " in " + Path.GetDirectoryName(facts) + ".");
				else
					CheckFacts(JsonNode.Parse(File.ReadAllText(facts)), folders, responseFile, failures);
			}
			catch (JsonException exception)
			{
				failures.Add("A skill file is not JSON: " + exception.Message);
			}

			return failures;
		}

		private static void CheckFacts(JsonNode facts, AgingFolders folders, string responseFile, List<string> failures)
		{
			var references = File.Exists(responseFile)
				? File.ReadAllLines(responseFile).Where(line => line.StartsWith("-r:", StringComparison.Ordinal))
					.Select(line => (MetadataReference)MetadataReference.CreateFromFile(line.Substring(3).Trim('"'))).ToList()
				: new List<MetadataReference>();
			var compilation = CSharpCompilation.Create("Facts", null, references);
			foreach (var item in facts?["types"] as JsonArray ?? new JsonArray())
			{
				var name = (string)item["name"];
				var type = compilation.GetTypeByMetadataName(name ?? string.Empty);
				if (type == null)
				{
					failures.Add("The project's skill names the type " + name + ", which the build does not have.");
					continue;
				}

				foreach (var member in item["members"] as JsonArray ?? new JsonArray())
				{
					if (type.GetMembers((string)member).Length == 0)
						failures.Add("The project's skill names " + name + "." + (string)member + ", which the build does not have.");
				}
			}

			foreach (var file in facts?["files"] as JsonArray ?? new JsonArray())
			{
				var path = Path.Combine(folders.Workspace, (string)file);
				if (!File.Exists(path) && !Directory.Exists(path))
					failures.Add("The project's skill names the file " + (string)file + ", which is not there.");
			}

			foreach (var command in facts?["commands"] as JsonArray ?? new JsonArray())
			{
				if (!OnPath((string)command))
					failures.Add("The project's skill names the command " + (string)command + ", which is not on the path.");
			}
		}

		private static bool OnPath(string command)
		{
			var extensions = OperatingSystem.IsWindows() ? new[] { ".exe", ".cmd", ".bat", string.Empty } : new[] { string.Empty };
			foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
			{
				foreach (var extension in extensions)
				{
					if (folder.Length > 0 && File.Exists(Path.Combine(folder, command + extension)))
						return true;
				}
			}

			return false;
		}
	}
}
