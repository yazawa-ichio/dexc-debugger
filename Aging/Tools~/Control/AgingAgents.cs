using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace Dexc.Aging.Control
{
	/// <summary>One coding agent started for one request. It writes into its work folder and ends; nothing waits on it listening.</summary>
	internal interface IAgingAgentRun
	{
		bool IsDone { get; }
		int ExitCode { get; }
		void Kill();
	}

	/// <summary>Starts coding agents by the command the operator set. The library depends on no particular agent product.</summary>
	internal interface IAgingAgentLauncher
	{
		/// <param name="command">The command line, with its placeholders filled in.</param>
		/// <param name="folder">The work folder, which is also where it starts.</param>
		IAgingAgentRun Start(string command, string folder);
	}

	internal sealed class AgingProcessLauncher : IAgingAgentLauncher
	{
		public IAgingAgentRun Start(string command, string folder)
		{
			var windows = OperatingSystem.IsWindows();
			var start = new ProcessStartInfo(windows ? "cmd.exe" : "/bin/sh")
			{
				WorkingDirectory = folder,
				UseShellExecute = false,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				CreateNoWindow = true,
			};
			start.ArgumentList.Add(windows ? "/c" : "-c");
			start.ArgumentList.Add(command);
			var process = Process.Start(start);
			var log = new StreamWriter(Path.Combine(folder, "agent.log"), false) { AutoFlush = true };
			process.OutputDataReceived += (_, line) => Write(log, line.Data);
			process.ErrorDataReceived += (_, line) => Write(log, line.Data);
			process.BeginOutputReadLine();
			process.BeginErrorReadLine();
			return new Run(process, log);
		}

		private static void Write(StreamWriter log, string line)
		{
			if (line == null)
				return;
			lock (log)
				log.WriteLine(line);
		}

		private sealed class Run : IAgingAgentRun
		{
			private readonly Process m_Process;
			private readonly StreamWriter m_Log;

			public Run(Process process, StreamWriter log)
			{
				m_Process = process;
				m_Log = log;
			}

			public bool IsDone => m_Process.HasExited;
			public int ExitCode => m_Process.HasExited ? m_Process.ExitCode : -1;

			public void Kill()
			{
				try
				{
					if (!m_Process.HasExited)
						m_Process.Kill(true);
				}
				catch (InvalidOperationException)
				{
					// It ended between the check and the kill.
				}

				lock (m_Log)
					m_Log.Flush();
			}
		}
	}

	/// <summary>
	/// A request: work to add or change definitions. The control side moves it through its states; the agent only leaves
	/// files in the work folder.
	/// </summary>
	internal sealed class AgingRequest
	{
		public const string Issued = "issued";
		public const string Assigned = "assigned";
		public const string Submitted = "submitted";
		public const string Checked = "checked";
		public const string WaitingVerification = "waiting-verification";
		public const string Verifying = "verifying";
		public const string WaitingApproval = "waiting-approval";
		public const string Adopted = "adopted";
		public const string Approved = "approved";
		public const string Held = "held";
		public const string Aborted = "aborted";

		public string Id;

		/// <summary>The detection it came from, or "human" for one a person wrote.</summary>
		public string Item;

		/// <summary>"author" for a definition, "lead" for what the lead agent decides.</summary>
		public string Role = "author";

		public string State = Issued;
		public string Build;
		public string Text;

		/// <summary>The detection records it came from, as evidence. Detections of the same thing are merged into one request.</summary>
		public JsonArray Evidence = new JsonArray();

		/// <summary>The files it may change, relative to the Aging folder.</summary>
		public List<string> Allowed = new List<string>();

		/// <summary>Whether it may add files that are not there yet.</summary>
		public bool AllowsNew;

		public List<string> Depends = new List<string>();
		public string Acceptance;
		public int Retries;
		public int Count = 1;
		public DateTime Created;
		public DateTime Deadline;
		public DateTime StateSince;

		/// <summary>Why it came back, for the next attempt to read.</summary>
		public string Returned;

		/// <summary>The files of the submission, relative to the Aging folder.</summary>
		public List<string> Files = new List<string>();

		/// <summary>The definitions the submission changes or adds.</summary>
		public List<string> Changed = new List<string>();

		public bool NeedsApproval;
		public JsonObject Verification;

		public bool IsOpen => State != Adopted && State != Approved && State != Held && State != Aborted;

		public JsonObject ToJson() => new JsonObject
		{
			["id"] = Id, ["item"] = Item, ["role"] = Role, ["state"] = State, ["build"] = Build, ["text"] = Text,
			["evidence"] = Evidence.DeepClone(), ["allowed"] = Array(Allowed), ["allowsNew"] = AllowsNew, ["depends"] = Array(Depends),
			["acceptance"] = Acceptance, ["retries"] = Retries, ["count"] = Count, ["created"] = Created.ToString("o"),
			["deadline"] = Deadline.ToString("o"), ["stateSince"] = StateSince.ToString("o"), ["returned"] = Returned,
			["submitted"] = Array(Files), ["changed"] = Array(Changed), ["needsApproval"] = NeedsApproval, ["verification"] = Verification?.DeepClone(),
		};

		public static AgingRequest FromJson(JsonObject json) => new AgingRequest
		{
			Id = (string)json["id"], Item = (string)json["item"], Role = (string)json["role"] ?? "author", State = (string)json["state"],
			Build = (string)json["build"], Text = (string)json["text"], Evidence = json["evidence"] as JsonArray is { } evidence ? (JsonArray)evidence.DeepClone() : new JsonArray(),
			Allowed = List(json["allowed"]), AllowsNew = (bool?)json["allowsNew"] ?? false, Depends = List(json["depends"]), Acceptance = (string)json["acceptance"],
			Retries = (int?)json["retries"] ?? 0, Count = (int?)json["count"] ?? 1, Created = Date(json["created"]), Deadline = Date(json["deadline"]),
			StateSince = Date(json["stateSince"]), Returned = (string)json["returned"], Files = List(json["submitted"]), Changed = List(json["changed"]),
			NeedsApproval = (bool?)json["needsApproval"] ?? false, Verification = json["verification"] is JsonObject verification ? (JsonObject)verification.DeepClone() : null,
		};

		private static JsonArray Array(IEnumerable<string> items) => new JsonArray(items.Select(item => (JsonNode)item).ToArray());

		private static List<string> List(JsonNode node) => node is JsonArray array ? array.Select(item => (string)item).ToList() : new List<string>();

		private static DateTime Date(JsonNode node) =>
			node != null && DateTime.TryParse((string)node, null, System.Globalization.DateTimeStyles.RoundtripKind, out var date) ? date : DateTime.MinValue;
	}

	/// <summary>
	/// Judges a submission by what the runner recorded since it was loaded. A definition passes only once it was seen to
	/// hold where it should and not to hold where it should not; until both are seen it stays unverified.
	/// </summary>
	internal static class AgingVerifier
	{
		public const string Passed = "passed";
		public const string Failed = "failed";
		public const string Pending = "pending";

		/// <param name="records">The records since the submission was loaded, in order.</param>
		/// <param name="graph">The definitions as the runner reported them, for the boundary and first scene of a flow.</param>
		public static JsonObject Judge(AgingBuild build, IEnumerable<string> changed, IReadOnlyList<JsonObject> records, JsonArray graph, int repeats, double idleSeconds)
		{
			var units = new JsonObject();
			var overall = Passed;
			foreach (var name in changed)
			{
				var unit = build.Find(name);
				if (unit == null || unit.Kind == "Shared")
					continue;
				var judged = Judge(unit, records, graph, repeats, idleSeconds);
				units[name] = judged;
				var result = (string)judged["result"];
				if (result == Failed)
					overall = Failed;
				else if (result == Pending && overall != Failed)
					overall = Pending;
			}

			foreach (var record in records.Where(record => Kind(record) == "violation"))
			{
				var flow = (string)record["flow"];
				if (flow != null && changed.Contains(flow) || (string)record["what"] == "changed-while-reading" && changed.Contains((string)record["value"]))
					overall = Failed;
			}

			return new JsonObject { ["result"] = overall, ["units"] = units };
		}

		private static string Kind(JsonObject record) => (string)record["kind"];

		private static JsonObject Judge(AgingUnit unit, IReadOnlyList<JsonObject> records, JsonArray graph, int repeats, double idleSeconds)
		{
			bool positive;
			var negative = true;
			var failed = false;
			string note = null;
			switch (unit.Kind)
			{
				case "Flow":
				case "ResolveFlow":
					var ends = records.Where(record => Kind(record) == "flow" && (string)record["phase"] == "end" && (string)record["name"] == unit.Name).ToList();
					positive = ends.Any(record => (string)record["result"] == "Success");
					failed = !positive && ends.Count >= repeats;
					if (unit.Kind == "Flow")
					{
						var entry = graph?.OfType<JsonObject>().FirstOrDefault(item => (string)item["name"] == unit.Name);
						negative = IdleWithoutBoundary(records, (string)entry?["start"], (string)entry?["boundary"], unit.Name, idleSeconds);
						if (!negative)
							note = "Not yet seen waiting in its first scene, giving nothing, without its boundary.";
					}

					break;
				case "Scene":
				case "UIScene":
					positive = records.Any(record => Kind(record) == "scene" && (string)record["accepting"] == unit.Name);
					failed = records.Any(record => Kind(record) == "detect" && (string)record["item"] == "duplicate-scene" && Lists(record["scenes"], unit.Name));
					var checkedScreen = records.Any(record => Kind(record) == "screen" && (string)record["scene"] == unit.Name && (string)record["match"] == "match");
					note = checkedScreen ? null : "No independent evidence: no screen check agreed while it took input.";
					break;
				case "Boundary":
					var seen = records.Where(record => Kind(record) == "boundary" && (string)record["name"] == unit.Name).ToList();
					positive = seen.Any(record => (bool?)record["attributed"] == true);
					negative = positive;
					note = "No independent evidence beyond the values it is declared on.";
					break;
				case "Value":
					positive = records.Any(record => Kind(record) == "value" && (string)record["name"] == unit.Name)
						|| records.Any(record => Kind(record) == "boundary");
					note = "No independent evidence: the value was not compared with another source.";
					break;
				case "Element":
				case "Operation":
					var given = records.Where(record => Kind(record) == "operation" && (string)record["name"] == unit.Name).ToList();
					positive = given.Any(record => (string)record["result"] == "Accepted");
					failed = records.Any(record => Kind(record) == "detect" && (string)record["item"] == "no-reaction" && (string)record["operation"] == unit.Name);
					break;
				case "Strategy":
					positive = records.Any(record => Kind(record) == "goal" && (string)record["phase"] == "start" && (string)record["strategy"] == unit.Name)
						&& records.Any(record => Kind(record) == "flow" && (string)record["phase"] == "start");
					failed = records.Any(record => Kind(record) == "detect" && (string)record["item"] == "no-flow" && (string)record["strategy"] == unit.Name);
					break;
				case "Policy":
					var ended = records.LastOrDefault(record => Kind(record) == "goal" && (string)record["phase"] == "end" && (string)record["policy"] == unit.Name);
					positive = ended != null && (ended["unused"] as JsonArray)?.Count == 0;
					if (ended != null && !positive)
						note = "A parameter it sets was never read: " + ended["unused"]?.ToJsonString();
					break;
				default:
					// Goals, missions, parameters, variables, guidances and restrictions: what a run can show of them is that they loaded and were used.
					positive = records.Any(record => Kind(record) == "load" && (bool?)record["ok"] == true);
					note = "Judged by loading only.";
					break;
			}

			var result = failed ? Failed : positive && negative ? Passed : Pending;
			return new JsonObject { ["kind"] = unit.Kind, ["result"] = result, ["holds"] = positive, ["doesNotHoldWrongly"] = negative, ["note"] = note };
		}

		private static bool Lists(JsonNode node, string name) => node is JsonArray array && array.Any(item => (string)item == name);

		/// <summary>
		/// Whether, for some stretch of the given length, the first scene of the flow took input, no flow of that name ran,
		/// and its boundary was not seen. Without it, a boundary that is seen by itself would pass as the flow's doing.
		/// </summary>
		private static bool IdleWithoutBoundary(IReadOnlyList<JsonObject> records, string scene, string boundary, string flow, double seconds)
		{
			if (scene == null)
				return false;
			var inScene = false;
			var running = false;
			double since = double.NaN;
			foreach (var record in records)
			{
				var time = (double?)record["time"] ?? 0;
				if (!double.IsNaN(since) && time - since >= seconds)
					return true;
				switch (Kind(record))
				{
					case "scene":
						inScene = (string)record["accepting"] == scene;
						break;
					case "flow" when (string)record["name"] == flow:
						running = (string)record["phase"] == "start";
						break;
					case "boundary" when (string)record["name"] == boundary:
						since = double.NaN;
						continue;
				}

				if (inScene && !running)
					since = double.IsNaN(since) ? time : since;
				else
					since = double.NaN;
			}

			return false;
		}
	}
}
