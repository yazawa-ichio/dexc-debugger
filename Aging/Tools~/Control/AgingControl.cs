using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace Dexc.Aging.Control
{
	/// <summary>
	/// The control side for one build: everything that waits on something outside the game. It keeps the game running
	/// and loaded, gives it the goal and policy pairs of the approved mission, reads its record, routes its questions,
	/// turns its detections into requests for agents, and checks, verifies and adopts what they submit.
	///
	/// It is driven by <see cref="Tick"/>, which never blocks on an agent: answers and submissions are picked up when
	/// they are there.
	/// </summary>
	internal sealed partial class AgingControl
	{
		/// <summary>What happened while one goal and policy pair ran, from which its result is written.</summary>
		private sealed class Run
		{
			public string Strategy;
			public string Policy;
			public int Seed;
			public int Index = -1;
			public bool JudgmentHeld;
			public bool Held;
			public bool Shortcut;
			public List<string> Detections = new List<string>();
			public List<string> Candidates = new List<string>();
			public List<string> Means = new List<string>();
			public List<string> Recoveries = new List<string>();
			public int Asked;
		}

		private static readonly HashSet<string> s_JudgmentHolds = new HashSet<string> { "undefined-change", "indeterminate", "screen-mismatch", "transition-split" };
		private static readonly HashSet<string> s_Stops = new HashSet<string> { "duplicate-scene", "no-flow" };
		private static readonly HashSet<string> s_Candidates = new HashSet<string> { "undefined-change", "flow-failures", "screen-mismatch", "invariant", "policy-deviation" };

		private readonly AgingFolders m_Folders;
		private readonly AgingSettings m_Settings;
		private readonly IAgingGame m_Game;
		private readonly AgingStore m_Store;
		private readonly IAgingLightAgent m_Light;
		private readonly IAgingAgentLauncher m_Launcher;
		private readonly Func<DateTime> m_Now;
		private readonly AgingRecordReader m_Reader;
		private readonly Queue<JsonObject> m_Recent = new Queue<JsonObject>();
		private readonly List<JsonObject> m_HumanInquiries = new List<JsonObject>();
		private readonly Dictionary<string, int> m_Asked = new Dictionary<string, int>();
		private readonly object m_Gate = new object();
		private string m_Session;
		private bool m_Loaded;
		private bool m_NeedsReset;
		private bool m_Frozen;
		private DateTime m_LastAnswer;
		private int m_Restarts;
		private string m_Halted;
		private JsonObject m_State;
		private JsonArray m_Graph = new JsonArray();
		private AgingBuild m_Build;
		private Run m_Run;
		private Run m_Assigned;
		private JsonObject m_LastValues;
		private bool m_SkillsChecked;
		private bool m_MissionNoticed;
		private Task<JsonObject> m_LightTask;
		private JsonObject m_LightInquiry;
		private Task<JsonObject> m_ScreenTask;
		private JsonObject m_ScreenShot;
		private DateTime m_LastScreen;

		public AgingControl(
			AgingFolders folders,
			AgingSettings settings,
			IAgingGame game,
			AgingStore store,
			IAgingLightAgent light,
			IAgingAgentLauncher launcher,
			Func<DateTime> now
		)
		{
			m_Folders = folders;
			m_Settings = settings;
			m_Game = game;
			m_Store = store;
			m_Light = light;
			m_Launcher = launcher;
			m_Now = now;
			m_Reader = new AgingRecordReader(folders.Record(game.Name));
			// What was recorded before this control side started is not acted on again.
			m_Reader.Next();
			m_LastAnswer = now();
			LoadRequests();
		}

		public string Build => m_Game.Name;

		/// <summary>Why it stopped going on by itself, for a person to see. Null while it runs.</summary>
		public string Halted => m_Halted;

		/// <summary>One pass. Call it at the interval of the settings.</summary>
		public void Tick()
		{
			lock (m_Gate)
			{
				if (m_Halted != null)
				{
					PollState();
					return;
				}

				if (!EnsureGame() || !PollState())
					return;
				EnsureLoaded();
				foreach (var record in m_Reader.Next())
					Take(record);
				PollLight();
				PollScreen();
				AdvanceRequests();
				AdvanceMission();
			}
		}

		// ---- the game

		private bool EnsureGame()
		{
			if (m_Game.IsRunning)
				return true;
			if (m_Restarts > m_Settings.Restarts)
			{
				Halt("The game was started " + m_Restarts + " times and does not stay up.");
				return false;
			}

			m_Restarts++;
			m_Loaded = false;
			m_Session = null;
			try
			{
				m_Game.Start(m_NeedsReset);
				m_NeedsReset = false;
				m_LastAnswer = m_Now();
				return true;
			}
			catch (InvalidOperationException exception)
			{
				Notice("The game did not start: " + exception.Message);
				return false;
			}
		}

		private JsonObject Send(string operation, byte[] payload = null)
		{
			try
			{
				return m_Game.Send(operation, payload);
			}
			catch (Exception exception) when (exception is IOException || exception is SocketException || exception is JsonException || exception is InvalidOperationException)
			{
				return null;
			}
		}

		private static byte[] Bytes(JsonNode node) => Encoding.UTF8.GetBytes(node.ToJsonString());

		/// <summary>Asks the game for its state. A game that gives none for too long is taken as stopped and started again.</summary>
		private bool PollState()
		{
			var state = Send("aging:state");
			if (state != null && (bool?)state["ok"] == true)
			{
				m_State = state;
				m_LastAnswer = m_Now();
				var session = (string)state["session"];
				if (session != m_Session)
				{
					// Another run of the game: nothing that was going on is assumed to be going on still.
					m_Session = session;
					m_Loaded = (int?)state["loadCount"] > 0 && m_Build != null;
					m_HumanInquiries.Clear();
					m_LightTask = null;
				}

				return true;
			}

			if ((m_Now() - m_LastAnswer).TotalSeconds < m_Settings.StateTimeoutSeconds)
				return false;
			Recover("The game gave no answer for " + m_Settings.StateTimeoutSeconds + " seconds.");
			return false;
		}

		/// <summary>Keeps what evidence there is, stops the game, and lets the next tick start it again.</summary>
		private void Recover(string reason)
		{
			var evidence = new JsonArray(m_Recent.Reverse().Take(20).Reverse().Select(record => (JsonNode)record.DeepClone()).ToArray());
			m_Store.Append("recoveries", new JsonObject { ["build"] = Build, ["reason"] = reason, ["last"] = evidence, ["goal"] = m_Run?.Strategy });
			Notice(reason + " It is stopped and started again.");
			if (m_Run != null)
			{
				m_Run.Recoveries.Add(reason);
				m_Run.Means.Add("no-answer");
				FinishRun("interrupted");
			}

			try
			{
				m_Game.Stop();
			}
			catch (Exception exception) when (exception is InvalidOperationException || exception is IOException)
			{
				Notice("The game could not be stopped: " + exception.Message);
			}

			m_State = null;
			m_Session = null;
			m_Loaded = false;
			m_Assigned = null;
			m_LastAnswer = m_Now();
		}

		private void EnsureLoaded()
		{
			if (m_Loaded || m_Verifying != null)
				return;
			var sources = m_Folders.Adopted(Build);
			if (sources.Count == 0)
			{
				// A new game: nothing is loaded, every scene is unknown, and the answers to that are what gets the first definitions written.
				m_Build = new AgingBuild();
				m_Loaded = true;
				return;
			}

			var build = AgingCompiler.Build(sources, m_Game.ResponseFile);
			if (!build.Ok)
			{
				Halt("The adopted definitions do not compile:\n" + string.Join("\n", build.Errors.Take(20)));
				return;
			}

			if (!Load(build, out var error))
			{
				Halt("The adopted definitions do not load: " + error);
				return;
			}

			m_Build = build;
			m_Loaded = true;
		}

		private bool Load(AgingBuild build, out string error)
		{
			var reply = Send("load:ilruntime", build.Assembly);
			error = reply == null ? "The game did not answer." : (string)reply["error"];
			if (reply == null || (bool?)reply["loaded"] != true)
				return false;
			m_Graph = Send("graph")?["definitions"] is JsonArray definitions ? (JsonArray)definitions.DeepClone() : new JsonArray();
			return true;
		}

		private void Halt(string reason)
		{
			if (m_Halted != null)
				return;
			m_Halted = reason;
			Notice("Stopped: " + reason);
		}

		/// <summary>Lets it go on after a person dealt with why it stopped.</summary>
		public void Continue()
		{
			lock (m_Gate)
			{
				m_Halted = null;
				m_Restarts = 0;
				m_Loaded = false;
			}
		}

		private void Notice(string text) => m_Store.Append("notices", new JsonObject { ["build"] = Build, ["text"] = text });

		// ---- the record

		private void Take(JsonObject record)
		{
			m_Recent.Enqueue(record);
			while (m_Recent.Count > 300)
				m_Recent.Dequeue();
			m_VerifyRecords?.Add(record);
			switch ((string)record["kind"])
			{
				case "goal":
					if ((string)record["phase"] == "start")
					{
						m_Run = m_Assigned ?? new Run();
						m_Run.Strategy = (string)record["strategy"];
						m_Run.Policy = (string)record["policy"];
						m_Run.Seed = (int?)record["seed"] ?? 0;
						m_Assigned = null;
					}
					else if (m_Run != null)
						FinishRun((string)record["result"]);
					break;
				case "detect":
					m_LastValues = record["values"] as JsonObject;
					OnDetect(record);
					break;
				case "inquiry":
					OnInquiry(record);
					break;
				case "operation":
					if (m_Run != null && (bool?)record["shortcut"] == true)
						m_Run.Shortcut = true;
					break;
				case "transition":
					KeepTransition(record);
					break;
				case "transition-split":
					OnDetect(new JsonObject { ["item"] = "transition-split", ["key"] = (string)record["key"], ["operation"] = (string)record["action"], ["scene"] = (string)m_State?["scene"] });
					break;
				case "shot":
					OnShot(record);
					break;
				case "violation":
					m_Run?.Means.Add("violation:" + (string)record["what"]);
					break;
			}
		}

		private void KeepTransition(JsonObject record)
		{
			var name = "transitions-" + Build;
			var all = m_Store.Read(name, new JsonArray()).AsArray();
			var data = new JsonObject
			{
				["keyBefore"] = (string)record["from"], ["sceneBefore"] = (string)record["sceneFrom"], ["action"] = (string)record["action"], ["condition"] = (string)record["condition"],
				["result"] = (string)record["result"], ["keyAfter"] = (string)record["to"], ["sceneAfter"] = (string)record["sceneTo"],
				["boundaries"] = record["boundaries"]?.DeepClone() ?? new JsonArray(), ["count"] = 1, ["failures"] = (string)record["result"] == "Accepted" ? 0 : 1,
			};
			var same = all.OfType<JsonObject>().FirstOrDefault(known =>
				(string)known["keyBefore"] == (string)data["keyBefore"] && (string)known["action"] == (string)data["action"] && (string)known["keyAfter"] == (string)data["keyAfter"]);
			if (same != null)
			{
				data["count"] = ((int?)same["count"] ?? 0) + 1;
				data["failures"] = (string)record["result"] == "Accepted" ? 0 : ((int?)same["failures"] ?? 0) + 1;
				all.Remove(same);
			}

			all.Add(data);
			m_Store.Write(name, all);
		}

		// ---- the mission

		private JsonObject FindMission()
		{
			if (string.IsNullOrEmpty(m_Settings.Mission))
				return null;
			var mission = m_Graph.OfType<JsonObject>().FirstOrDefault(entry => (string)entry["name"] == m_Settings.Mission && (string)entry["kind"] == "Mission");
			if (mission != null && m_Folders.LoadApprovals().Contains((string)mission["path"]))
				return mission;
			if (!m_MissionNoticed)
			{
				m_MissionNoticed = true;
				Notice(mission == null ? "The mission " + m_Settings.Mission + " is not among the definitions." : "The mission " + m_Settings.Mission + " waits for a person to approve it.");
			}

			return null;
		}

		private void AdvanceMission()
		{
			if (m_State == null || m_State["goal"] != null || m_Run != null || m_Assigned != null || !m_Loaded)
				return;
			var mission = FindMission();
			if (mission == null)
			{
				// With no approved mission the game is left to itself, or kept alive by the strategy set for that.
				if (!string.IsNullOrEmpty(m_Settings.Idle) && !string.IsNullOrEmpty(m_Settings.IdlePolicy) && m_Graph.OfType<JsonObject>().Any(entry => (string)entry["name"] == m_Settings.Idle))
					Assign(new Run { Strategy = m_Settings.Idle, Policy = m_Settings.IdlePolicy, Seed = Environment.TickCount }, 1f, new JsonArray(), false);
				return;
			}

			if (!m_SkillsChecked)
			{
				m_SkillsChecked = true;
				var failures = AgingSkills.Check(m_Folders, m_Game.ResponseFile);
				if (failures.Count > 0)
				{
					Halt("The skills do not match the library or the game:\n" + string.Join("\n", failures));
					return;
				}
			}

			var entries = mission["entries"].AsArray();
			var progress = m_Store.Read("progress-" + Build, new JsonObject()).AsObject();
			if ((string)progress["mission"] != m_Settings.Mission)
				progress = new JsonObject { ["mission"] = m_Settings.Mission, ["round"] = 0, ["done"] = new JsonArray(), ["held"] = new JsonArray() };
			var done = progress["done"].AsArray().Select(item => (int)item).ToHashSet();
			var held = progress["held"].AsArray().Select(item => (int)item).ToHashSet();
			var next = Enumerable.Range(0, entries.Count).Where(index => !done.Contains(index) && !held.Contains(index)).Cast<int?>().FirstOrDefault();
			if (next == null)
			{
				if (held.Count >= entries.Count)
				{
					Halt("Every goal of the mission is on hold.");
					return;
				}

				var round = ((int?)progress["round"] ?? 0) + 1;
				m_Store.Append("missions", new JsonObject { ["build"] = Build, ["mission"] = m_Settings.Mission, ["round"] = round - 1, ["held"] = held.Count });
				if (m_Settings.Repeats > 0 && round >= m_Settings.Repeats)
				{
					Halt("The mission ran " + round + " times, as set.");
					return;
				}

				// Again with another seed, so that what "any of these" picks changes.
				progress["round"] = round;
				progress["done"] = new JsonArray();
				m_Store.Write("progress-" + Build, progress);
				return;
			}

			m_Store.Write("progress-" + Build, progress);
			var entry = entries[next.Value].AsObject();
			m_Frozen = (string)mission["type"] == "Verification";
			var run = new Run { Strategy = (string)entry["strategy"], Policy = (string)entry["policy"], Seed = ((int?)progress["round"] ?? 0) * 1000 + next.Value + 1, Index = next.Value };
			Assign(run, Number(entry["limitScale"], 1f), mission["shortcuts"] as JsonArray ?? new JsonArray(), (string)mission["type"] == "Exploration");
		}

		private void Assign(Run run, float limitScale, JsonArray shortcuts, bool explore)
		{
			var request = new JsonObject
			{
				["strategy"] = run.Strategy, ["policy"] = run.Policy, ["seed"] = run.Seed, ["limitScale"] = limitScale, ["shortcuts"] = shortcuts.DeepClone(), ["explore"] = explore,
				["transitions"] = m_Store.Read("transitions-" + Build, new JsonArray()).DeepClone(),
			};
			var reply = Send("aging:assign", Bytes(request));
			if (reply != null && (bool?)reply["ok"] == true)
				m_Assigned = run;
			else if (reply != null)
				Notice("The pair " + run.Strategy + " and " + run.Policy + " could not be assigned: " + (string)reply["error"]);
		}

		/// <summary>
		/// Writes the result of a pair. The four things recorded stand by themselves: whether the goal was reached, what
		/// was found about the product, what was wrong with the definitions or the environment, and what recovery there was.
		/// A failure that happened stays in the result whatever came after it.
		/// </summary>
		private void FinishRun(string result)
		{
			var run = m_Run;
			m_Run = null;
			var approvals = m_Folders.LoadApprovals();
			var unapproved = m_Build != null && m_Build.Units.Any(unit => m_Build.Approved().Contains(unit.Name) && !approvals.Contains(unit.Path));
			var snippet = SnippetRan();
			string category;
			if (run.Held || result == "held-inquiry-limit")
				category = "held";
			else if (run.Candidates.Count > 0)
				category = "undetermined";
			else if (result == "achieved")
				category = run.JudgmentHeld || run.Shortcut || snippet || unapproved || m_DisabledNames.Count > 0 ? "unverified" : "achieved";
			else if (result == "definitions-changed" || result == "replaced")
				category = "unverified";
			else
				category = run.Means.Count > 0 ? "definition-or-environment" : "not-achieved";
			var entry = new JsonObject
			{
				["build"] = Build, ["mission"] = run.Index >= 0 ? m_Settings.Mission : null, ["strategy"] = run.Strategy, ["policy"] = run.Policy, ["seed"] = run.Seed,
				["category"] = category,
				["goal"] = new JsonObject { ["achieved"] = result == "achieved", ["end"] = result },
				["product"] = new JsonObject { ["candidates"] = Strings(run.Candidates) },
				["means"] = new JsonObject { ["faults"] = Strings(run.Means), ["detections"] = Strings(run.Detections) },
				["recovery"] = new JsonObject { ["actions"] = Strings(run.Recoveries), ["asked"] = run.Asked },
				["shortcut"] = run.Shortcut, ["snippet"] = snippet, ["unapprovedCriteria"] = unapproved, ["disabled"] = Strings(m_DisabledNames),
			};
			m_Store.Append("results", entry);
			if (run.Index < 0)
				return;
			var progress = m_Store.Read("progress-" + Build, new JsonObject()).AsObject();
			if ((string)progress["mission"] != m_Settings.Mission)
				return;
			var list = category == "held" ? "held" : "done";
			if (!progress[list].AsArray().Any(item => (int)item == run.Index))
				progress[list].AsArray().Add(run.Index);
			m_Store.Write("progress-" + Build, progress);
		}

		/// <summary>A number of JSON as a float, whether it was written as a whole number or not.</summary>
		private static float Number(JsonNode node, float fallback) =>
			node != null && float.TryParse(node.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : fallback;

		private static JsonArray Strings(IEnumerable<string> items) => new JsonArray(items.Select(item => (JsonNode)item).ToArray());

		/// <summary>Whether a snippet was run in the game by ws eval since the last result: what came out then is not verified.</summary>
		private bool SnippetRan()
		{
			var path = m_Folders.EvalLog(Build);
			if (!File.Exists(path))
				return false;
			var stamp = File.GetLastWriteTimeUtc(path);
			var ran = stamp > m_SnippetSeen;
			m_SnippetSeen = stamp;
			return ran;
		}

		private DateTime m_SnippetSeen = DateTime.UtcNow;

		// ---- detections

		private void OnDetect(JsonObject record)
		{
			var item = (string)record["item"];
			if (m_Run != null)
			{
				m_Run.Detections.Add(item);
				m_Run.JudgmentHeld |= s_JudgmentHolds.Contains(item);
				if (s_Candidates.Contains(item))
					m_Run.Candidates.Add(item);
				else if (item != "not-ready")
					m_Run.Means.Add(item);
				if (s_Stops.Contains(item))
				{
					// It cannot go on: the goal is put on hold and the others are tried.
					m_Run.Held = true;
					Send("aging:directive", Bytes(new JsonObject { ["action"] = "stop" }));
				}
			}

			if (s_Candidates.Contains(item))
				m_Store.Append("candidates", new JsonObject { ["build"] = Build, ["item"] = item, ["state"] = "undetermined", ["evidence"] = record.DeepClone() });
			RequestFor(item, record);
		}

		private void RequestFor(string item, JsonObject record)
		{
			var scene = (string)record["scene"];
			var flow = (string)record["flow"];
			var operation = (string)record["operation"];
			switch (item)
			{
				case "unknown-scene":
					Request(item, "author", (string)record["key"], null, true,
						"A situation no scene of the definitions covers takes input. Define the scene, the operations of its UI elements that matter, and a resolve flow that leaves it. "
						+ "If it is a kind of dialog the game reports, a resolve flow for that kind may be enough.",
						"The scene is told when the situation is met again, and its resolve flow ends with the scene gone.", record);
					break;
				case "duplicate-scene":
					Request(item, "author", null, (record["scenes"] as JsonArray)?.Select(name => (string)name).ToList(), false,
						"Two or more scenes take input at once. Change their conditions so that exactly one does.", "They are never told as taking input together.", record);
					break;
				case "no-reaction":
					Request(item, "author", operation ?? flow, Names(operation, flow), true,
						"An operation was given and what it declares to expect did not come, more than once in the same situation. Correct what it expects, when it can run, or which element it is for.",
						"The operation is accepted when it is given again.", record);
					break;
				case "undefined-change":
					Request(item, "author", (string)record["value"], null, true,
						"A state value changed and no boundary explains it. Define the boundary this change belongs to, or add it to the boundary it accompanies.",
						"The change is explained when it is seen again.", record);
					break;
				case "flow-failures":
				case "indeterminate":
					Request(item, "author", flow, Names(flow), true,
						"A flow keeps ending without its boundary. Correct its rows, what it requires, or the boundary it names.", "The flow ends in success when it runs again.", record);
					break;
				case "no-flow":
				case "stall":
					Request(item, "lead", (string)record["strategy"] ?? (string)record["goal"], Names((string)record["strategy"] ?? (string)record["goal"]), true,
						"The strategy of the goal picks no flow, or the goal does not get closer. Change the strategy, or ask for the flow that is missing.",
						"A flow is picked and the progress of the goal grows.", record);
					break;
				case "policy-deviation":
					Request(item, "author", (string)record["action"], Names((string)record["action"]), false,
						"A result the policy says should come off at a rate comes off less often. Correct the operation, or report it as a defect of the game.",
						"The rate the policy declares is met over the runs it is judged on.", record);
					break;
				case "screen-mismatch":
				case "transition-split":
					Request(item, "author", scene, Names(scene), true,
						"What is read from the game and what is on the screen differ, or the same operation in the same situation leads to different places. Add what tells the cases apart.",
						"The screen agrees with the values, and the operation leads to one place for one key.", record);
					break;
			}
		}

		private static List<string> Names(params string[] names) => names.Where(name => !string.IsNullOrEmpty(name)).ToList();

		// ---- questions

		private void OnInquiry(JsonObject record)
		{
			var type = (string)record["type"];
			var importance = (string)record["importance"];
			if (m_Run != null)
				m_Run.Asked++;
			var mark = type + "\n" + (string)record["question"] + "\n" + (string)record["key"];
			m_Asked.TryGetValue(mark, out var asked);
			m_Asked[mark] = ++asked;
			if (asked > m_Settings.SameQuestionLimit)
			{
				// The same question again and again changes nothing: the goal is put on hold.
				if (m_Run != null)
					m_Run.Held = true;
				Send("aging:directive", Bytes(new JsonObject { ["action"] = "stop" }));
				Notice("The same question was asked " + asked + " times: " + (string)record["question"]);
				return;
			}

			var light = type == "selection" || (type == "judgment" && importance == "Low");
			if (!light)
			{
				// Middle judgments go the way the questions of bots go, through the dashboard. The rest wait for a person here.
				if (!(type == "judgment" && importance == "Middle"))
					ToHuman(record, null);
				return;
			}

			if (m_Light == null)
			{
				ToHuman(record, "There is no light agent.");
				return;
			}

			var options = record["options"].AsArray().Select(option => (string)option).ToList();
			var observed = new JsonObject { ["scene"] = (string)record["scene"], ["flow"] = (string)record["flow"], ["values"] = m_LastValues?.DeepClone() };
			m_LightInquiry = record;
			m_LightTask = m_Light.Select((string)record["question"], options, observed, LatestShot());
		}

		private byte[] LatestShot()
		{
			var folder = m_Reader.Folder;
			if (!Directory.Exists(folder))
				return null;
			var latest = Directory.GetFiles(folder, "shot-*.png").OrderBy(path => File.GetLastWriteTimeUtc(path)).LastOrDefault();
			try
			{
				return latest != null ? File.ReadAllBytes(latest) : null;
			}
			catch (IOException)
			{
				return null;
			}
		}

		private void PollLight()
		{
			if (m_LightTask == null || !m_LightTask.IsCompleted)
				return;
			var task = m_LightTask;
			var inquiry = m_LightInquiry;
			m_LightTask = null;
			m_LightInquiry = null;
			if (task.IsFaulted)
			{
				ToHuman(inquiry, "The light agent failed: " + task.Exception.GetBaseException().Message);
				return;
			}

			var answer = task.Result;
			var options = inquiry["options"].AsArray();
			var choice = answer["choice"] is JsonValue value && value.TryGetValue<int>(out var index) ? index : -1;
			if (choice < 0 || choice >= options.Count)
			{
				ToHuman(inquiry, (bool?)answer["refused"] == true ? "The light agent's request was declined." : "The light agent could not tell.");
				return;
			}

			var risky = answer["danger"] is JsonArray danger && danger.Any(item => item is JsonValue number && number.TryGetValue<int>(out var listed) && listed == choice);
			var undefined = ((string)options[choice]).StartsWith("?", StringComparison.Ordinal);
			if (risky || (undefined && !m_Settings.Light.MayPickUndefined))
			{
				ToHuman(inquiry, risky ? "The light agent picked " + (string)options[choice] + " and says it may be risky." : "Picking an operation no definition names is left to a person.");
				return;
			}

			Answer((string)inquiry["id"], choice.ToString(), "agent", inquiry, (string)answer["reason"]);
		}

		private void ToHuman(JsonObject inquiry, string reason)
		{
			var waiting = (JsonObject)inquiry.DeepClone();
			waiting["reason"] = reason;
			m_HumanInquiries.Add(waiting);
			Notice("A question waits for a person: " + (string)inquiry["question"]);
		}

		private bool Answer(string id, string answer, string by, JsonObject inquiry, string reason)
		{
			var reply = Send("aging:answer:" + id + ":" + by, Encoding.UTF8.GetBytes(answer));
			var ok = reply != null && (bool?)reply["ok"] == true;
			var options = inquiry?["options"] as JsonArray;
			var label = options != null && int.TryParse(answer, out var index) && index >= 0 && index < options.Count ? (string)options[index] : answer;
			m_Store.Append("answers", new JsonObject
			{
				["build"] = Build, ["id"] = id, ["type"] = (string)inquiry?["type"], ["question"] = (string)inquiry?["question"], ["key"] = (string)inquiry?["key"],
				["answer"] = label, ["by"] = by, ["reason"] = reason, ["accepted"] = ok,
			});
			if (!ok || inquiry == null)
				return ok;
			// The same answer to the same question, several times: it belongs in a definition, so that it is not asked again.
			var same = m_Store.Journal("answers").Count(entry =>
				(string)entry["question"] == (string)inquiry["question"] && (string)entry["key"] == (string)inquiry["key"] && (string)entry["answer"] == label && (bool?)entry["accepted"] == true);
			if (same == m_Settings.SameAnswerAdopt)
			{
				var judgment = (string)inquiry["type"] == "judgment";
				Request("same-answer", judgment ? "lead" : "author", (string)inquiry["question"] + "\n" + (string)inquiry["key"], Names((string)inquiry["flow"]), true,
					judgment
						? "The same judgment got the same answer several times. Propose a parameter of the policy for it, so that the answer is a setting a person approves."
						: "The same question got the same answer several times. Put the answer into the definitions as a row, so that it is not asked again.",
					"The question is not asked when the situation is met again.", inquiry);
			}

			return ok;
		}

		/// <summary>An answer a person gives through the control side's own page.</summary>
		public JsonObject AnswerAsHuman(string id, string answer)
		{
			lock (m_Gate)
			{
				var inquiry = m_HumanInquiries.FirstOrDefault(waiting => (string)waiting["id"] == id);
				var ok = Answer(id, answer, "human", inquiry, null);
				if (ok && inquiry != null)
					m_HumanInquiries.Remove(inquiry);
				return new JsonObject { ["ok"] = ok };
			}
		}

		// ---- the screen

		private void OnShot(JsonObject record)
		{
			if (m_Light == null || m_ScreenTask != null || (m_Now() - m_LastScreen).TotalSeconds < 20)
				return;
			var path = Path.Combine(m_Reader.Folder, (string)record["file"] ?? string.Empty);
			if (!File.Exists(path))
				return;
			byte[] image;
			try
			{
				image = File.ReadAllBytes(path);
			}
			catch (IOException)
			{
				return;
			}

			m_LastScreen = m_Now();
			m_ScreenShot = record;
			var operations = ((string)record["key"] ?? string.Empty).Split('>').Skip(1).ToList();
			m_ScreenTask = m_Light.CompareScreen(record["values"] as JsonObject, operations, image);
		}

		private void PollScreen()
		{
			if (m_ScreenTask == null || !m_ScreenTask.IsCompleted)
				return;
			var task = m_ScreenTask;
			var shot = m_ScreenShot;
			m_ScreenTask = null;
			m_ScreenShot = null;
			if (task.IsFaulted)
				return;
			var match = (string)task.Result["match"] ?? "unknown";
			var screen = new JsonObject
			{
				["kind"] = "screen", ["time"] = (double?)shot["time"] ?? 0, ["scene"] = (string)shot["scene"], ["key"] = (string)shot["key"], ["file"] = (string)shot["file"],
				["match"] = match, ["where"] = (string)task.Result["where"],
			};
			m_Store.Append("screens", (JsonObject)screen.DeepClone());
			m_VerifyRecords?.Add(screen);
			// "Cannot tell" is not a pass: it leaves the situation unverified and nothing else.
			if (match == "mismatch")
				OnDetect(new JsonObject { ["item"] = "screen-mismatch", ["scene"] = (string)shot["scene"], ["key"] = (string)shot["key"], ["where"] = (string)task.Result["where"], ["file"] = (string)shot["file"] });
		}
	}
}
