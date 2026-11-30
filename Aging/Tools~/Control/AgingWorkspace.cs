using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Dexc.Autopilot.Compiler;

namespace Dexc.Aging.Control
{
	/// <summary>How the light agent is reached.</summary>
	internal sealed class AgingLightSettings
	{
		public const string Wait = "wait";
		public const string Api = "api";
		public const string Off = "off";

		/// <summary>
		/// "wait": a session the operator keeps running takes the questions (light wait, light answer). "api": a model
		/// is called directly, for a quicker answer. "off": no light agent, and its questions go to a person.
		/// </summary>
		public string Mode { get; set; } = Wait;

		/// <summary>For "api". Another address for the model API, such as a gateway. Empty for the default.</summary>
		public string BaseUrl { get; set; }

		/// <summary>For "api". It is there to answer quickly, so the default is the quickest model.</summary>
		public string Model { get; set; } = "claude-haiku-5-5";

		/// <summary>For "api". The environment variable that holds the key. The key itself is never in a file.</summary>
		public string KeyVariable { get; set; } = "ANTHROPIC_API_KEY";

		public int MaxTokens { get; set; } = 1024;

		/// <summary>Whether it may pick operations no definition names. One it calls risky goes to a person either way.</summary>
		public bool MayPickUndefined { get; set; } = true;
	}

	/// <summary>Aging/aging.json: what the operator sets. The values the design left to be found by running are here.</summary>
	internal sealed class AgingSettings
	{
		/// <summary>The mission definition to run. It runs only once a person approved it.</summary>
		public string Mission { get; set; }

		/// <summary>A strategy to run while no mission is approved, to stay alive until one is. Optional.</summary>
		public string Idle { get; set; }

		public string IdlePolicy { get; set; }

		/// <summary>
		/// The command that starts a coding agent for one request. {request} is the file of the request, {folder} its work
		/// folder, {skill} the skill to use, {token} its credential and {url} the address of the control side.
		/// </summary>
		public string AgentCommand { get; set; }

		/// <summary>The command for the lead agent. The author command is used when it is empty.</summary>
		public string LeadCommand { get; set; }

		public double AgentTimeoutSeconds { get; set; } = 1800;
		public AgingLightSettings Light { get; set; } = new AgingLightSettings();
		public double PollSeconds { get; set; } = 1;

		/// <summary>How long the game may give no answer before it is taken as stopped and started again.</summary>
		public double StateTimeoutSeconds { get; set; } = 30;

		public int RequestRetries { get; set; } = 2;

		/// <summary>How many times the same question may be asked before the goal is put on hold.</summary>
		public int SameQuestionLimit { get; set; } = 5;

		/// <summary>How many times the same answer to the same question makes a request to take it into a definition.</summary>
		public int SameAnswerAdopt { get; set; } = 3;

		/// <summary>How long a submitted definition may wait to be met again before it stays unverified.</summary>
		public double VerifySeconds { get; set; } = 900;

		/// <summary>How long the runner must have waited in the first scene of a flow, giving nothing, without its boundary being seen.</summary>
		public double IdleCheckSeconds { get; set; } = 3;

		public int Restarts { get; set; } = 5;

		/// <summary>How many times a mission is repeated with another seed. Zero for until it is stopped.</summary>
		public int Repeats { get; set; }

		public bool Headless { get; set; }
	}

	/// <summary>Where Dexc Aging keeps things in a workspace.</summary>
	internal sealed class AgingFolders
	{
		private static readonly JsonSerializerOptions s_Json = new JsonSerializerOptions
		{
			WriteIndented = true,
			PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
			DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
		};

		public AgingFolders(string workspace) => Workspace = Path.GetFullPath(workspace);

		public string Workspace { get; }
		public string Root => Path.Combine(Workspace, "Aging");

		/// <summary>The adopted definitions all builds share. In Git.</summary>
		public string Common => Path.Combine(Root, "Common");

		/// <summary>The adopted definitions of one build, which replace the shared ones at the same path. In Git.</summary>
		public string Own(string build) => Path.Combine(Root, "Builds", build);

		/// <summary>The definitions a person approved, by relative path. In Git.</summary>
		public string Approvals => Path.Combine(Root, "approvals.json");

		public string SettingsFile => Path.Combine(Root, "aging.json");

		/// <summary>What the control side keeps across restarts. Not in Git.</summary>
		public string Store => Path.Combine(Root, "store");

		/// <summary>Where the runner of a build writes its record and screenshots. Not in Git.</summary>
		public string Record(string build) => Path.Combine(Workspace, ".state", build, "aging");

		public string EvalLog(string build) => Path.Combine(Workspace, ".state", build, "eval.jsonl");

		public string Skills => Path.Combine(Root, "Skills");

		/// <summary>Where a running control side says how its light agent reaches it. Not in Git.</summary>
		public string LightDoor(string build) => Path.Combine(Store, "light-" + build + ".json");

		/// <summary>The screenshots of the questions that wait for the light agent. Not in Git.</summary>
		public string LightShots(string build) => Path.Combine(Store, "light-" + build);

		public AgingSettings LoadSettings() =>
			File.Exists(SettingsFile) ? JsonSerializer.Deserialize<AgingSettings>(File.ReadAllText(SettingsFile), s_Json) : new AgingSettings();

		public void SaveSettings(AgingSettings settings)
		{
			Directory.CreateDirectory(Root);
			File.WriteAllText(SettingsFile, JsonSerializer.Serialize(settings, s_Json));
		}

		public HashSet<string> LoadApprovals()
		{
			if (!File.Exists(Approvals))
				return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(Approvals), s_Json) ?? new List<string>();
			return new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
		}

		public void SaveApprovals(IEnumerable<string> approvals)
		{
			Directory.CreateDirectory(Root);
			File.WriteAllText(Approvals, JsonSerializer.Serialize(approvals.OrderBy(path => path, StringComparer.Ordinal).ToList(), s_Json));
		}

		/// <summary>The adopted sources of a build: the shared ones, then its own over them.</summary>
		public SortedDictionary<string, string> Adopted(string build)
		{
			var files = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (var pair in AgingCompiler.Sources(new[] { Common }))
				files["Common/" + pair.Key] = pair.Value;
			foreach (var pair in AgingCompiler.Sources(new[] { Own(build) }))
				files["Builds/" + build + "/" + pair.Key] = pair.Value;
			return files;
		}
	}

	/// <summary>
	/// What the control side keeps: requests, results, the stage of each definition, what was adopted and when, and the
	/// transitions of each build. One JSON file each, written whole, so a restart loses nothing but the write in flight.
	/// </summary>
	internal sealed class AgingStore
	{
		private readonly string m_Folder;
		private readonly object m_Gate = new object();

		public AgingStore(string folder)
		{
			m_Folder = folder;
			Directory.CreateDirectory(folder);
		}

		public string Folder => m_Folder;

		public JsonNode Read(string name, JsonNode fallback)
		{
			lock (m_Gate)
			{
				var path = Path.Combine(m_Folder, name + ".json");
				return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) ?? fallback : fallback;
			}
		}

		public void Write(string name, JsonNode value)
		{
			lock (m_Gate)
			{
				var path = Path.Combine(m_Folder, name + ".json");
				var temporary = path + ".tmp";
				File.WriteAllText(temporary, value.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
				File.Move(temporary, path, true);
			}
		}

		/// <summary>Adds one line to a journal that only grows, such as the results and the adoptions.</summary>
		public void Append(string name, JsonObject entry)
		{
			lock (m_Gate)
			{
				entry["at"] = DateTime.UtcNow.ToString("o");
				File.AppendAllLines(Path.Combine(m_Folder, name + ".jsonl"), new[] { entry.ToJsonString() });
			}
		}

		public List<JsonObject> Journal(string name)
		{
			lock (m_Gate)
			{
				var path = Path.Combine(m_Folder, name + ".jsonl");
				if (!File.Exists(path))
					return new List<JsonObject>();
				return File.ReadAllLines(path).Where(line => line.Length > 0).Select(line => JsonNode.Parse(line).AsObject()).ToList();
			}
		}
	}

	/// <summary>The game as the control side reaches it. The real one is a build of the workspace; a test gives its own.</summary>
	internal interface IAgingGame
	{
		string Name { get; }
		bool IsRunning { get; }

		/// <summary>The references definitions compile against.</summary>
		string ResponseFile { get; }

		/// <exception cref="IOException">The game did not answer.</exception>
		JsonObject Send(string operation, byte[] payload);

		/// <param name="reset">Starts from the initial state of the game.</param>
		void Start(bool reset);

		void Stop();
	}

	internal sealed class AgingWorkspaceGame : IAgingGame
	{
		private readonly Workspace m_Workspace;
		private readonly WorkspacePlayer m_Player;
		private readonly AgingFolders m_Folders;
		private readonly AgingSettings m_Settings;

		public AgingWorkspaceGame(Workspace workspace, string build, AgingFolders folders, AgingSettings settings)
		{
			m_Workspace = workspace;
			m_Player = new WorkspacePlayer(workspace, build);
			m_Folders = folders;
			m_Settings = settings;
			Name = build;
		}

		public string Name { get; }
		public bool IsRunning => m_Player.IsRunning;
		public string ResponseFile => m_Player.ResponseFile;

		public JsonObject Send(string operation, byte[] payload) => m_Player.Send(operation, payload);

		public void Start(bool reset)
		{
			var more = new List<string> { "-dexc-aging-directory", m_Folders.Record(Name) };
			if (reset)
				more.Add("-dexc-aging-reset");
			m_Player.Start(m_Settings.Headless, null, more);
		}

		public void Stop() => m_Player.Stop();
	}

	/// <summary>Reads the record files of a runner as they grow, each line once.</summary>
	internal sealed class AgingRecordReader
	{
		private readonly string m_Folder;
		private readonly Dictionary<string, long> m_Offsets = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

		public AgingRecordReader(string folder) => m_Folder = folder;

		public string Folder => m_Folder;

		/// <summary>The lines written since the last call, in the order they were written.</summary>
		public List<JsonObject> Next()
		{
			var lines = new List<JsonObject>();
			if (!Directory.Exists(m_Folder))
				return lines;
			foreach (var path in Directory.GetFiles(m_Folder, "record-*.jsonl").OrderBy(path => path, StringComparer.Ordinal))
			{
				m_Offsets.TryGetValue(path, out var offset);
				using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
				if (stream.Length <= offset)
					continue;
				stream.Seek(offset, SeekOrigin.Begin);
				using var reader = new StreamReader(stream);
				var text = reader.ReadToEnd();
				// A line still being written has no end yet: it is read next time.
				var end = text.LastIndexOf('\n');
				if (end < 0)
					continue;
				m_Offsets[path] = offset + System.Text.Encoding.UTF8.GetByteCount(text.Substring(0, end + 1));
				foreach (var line in text.Substring(0, end).Split('\n'))
				{
					if (line.Trim().Length == 0)
						continue;
					var entry = JsonNode.Parse(line).AsObject();
					entry["file"] = Path.GetFileName(path);
					lines.Add(entry);
				}
			}

			return lines;
		}
	}
}
