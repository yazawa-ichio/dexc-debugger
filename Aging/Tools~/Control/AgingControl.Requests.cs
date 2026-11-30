using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;

namespace Dexc.Aging.Control
{
	internal sealed partial class AgingControl
	{
		private sealed class Credential
		{
			public string Role;
			public string Request;
			public DateTime Expires;
		}

		private readonly List<AgingRequest> m_Requests = new List<AgingRequest>();
		private readonly Dictionary<string, Credential> m_Credentials = new Dictionary<string, Credential>();
		private readonly HashSet<string> m_DisabledNames = new HashSet<string>();
		private AgingRequest m_Working;
		private IAgingAgentRun m_AgentRun;
		private DateTime m_AgentDeadline;
		private AgingRequest m_Verifying;
		private AgingBuild m_Candidate;
		private List<JsonObject> m_VerifyRecords;
		private DateTime m_VerifyDeadline;
		private int m_RequestCount;

		/// <summary>The credential of the person at the page, made when the control side starts.</summary>
		public string HumanToken { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

		/// <summary>The address agents are told to reach the control side at.</summary>
		public string Url { get; set; }

		/// <summary>The credential of the light agent that waits. It can take questions and answer them, and nothing else.</summary>
		public string LightToken { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

		/// <summary>"human", "light", "lead" or "author" for a credential that is known and has not run out, or null.</summary>
		public string RoleOf(string token)
		{
			lock (m_Gate)
			{
				if (token == HumanToken)
					return "human";
				if (token == LightToken)
					return "light";
				return token != null && m_Credentials.TryGetValue(token, out var credential) && credential.Expires > m_Now() ? credential.Role : null;
			}
		}

		private void LoadRequests()
		{
			foreach (var item in m_Store.Read("requests", new JsonArray()).AsArray().OfType<JsonObject>())
			{
				var request = AgingRequest.FromJson(item);
				// An agent that was working when the control side stopped is gone with it: its request is issued again.
				if (request.State == AgingRequest.Assigned || request.State == AgingRequest.Verifying || request.State == AgingRequest.Submitted || request.State == AgingRequest.Checked)
					request.State = request.Files.Count > 0 ? AgingRequest.WaitingVerification : AgingRequest.Issued;
				m_Requests.Add(request);
				if (int.TryParse(request.Id?.TrimStart('r'), out var number))
					m_RequestCount = Math.Max(m_RequestCount, number);
			}
		}

		private void SaveRequests() => m_Store.Write("requests", new JsonArray(m_Requests.Select(request => (JsonNode)request.ToJson()).ToArray()));

		private void Move(AgingRequest request, string state)
		{
			request.State = state;
			request.StateSince = m_Now();
			m_Store.Append("request-log", new JsonObject { ["id"] = request.Id, ["state"] = state, ["returned"] = request.Returned });
			SaveRequests();
		}

		/// <summary>
		/// Makes a request from a detection, or adds the detection to the open request for the same thing. One thing has
		/// one open request at a time.
		/// </summary>
		/// <param name="target">What tells it apart from other requests of the item: a definition, or the key of the situation.</param>
		/// <param name="names">The definitions it may change.</param>
		private AgingRequest Request(string item, string role, string target, List<string> names, bool allowsNew, string text, string acceptance, JsonObject record)
		{
			var allowed = new List<string>();
			var depends = new HashSet<string>();
			foreach (var name in names ?? new List<string>())
			{
				var unit = m_Build?.Find(name);
				if (unit == null)
					continue;
				allowed.Add(unit.Path);
				depends.UnionWith(m_Build.Closure(name).Where(other => other != name));
			}

			var same = m_Requests.FirstOrDefault(open => open.IsOpen && open.Item == item && open.Build == Build
				&& (open.Text == text && string.Join("|", open.Allowed) == string.Join("|", allowed) && Mark(open) == target));
			if (same != null)
			{
				same.Count++;
				if (same.Evidence.Count < 5)
					same.Evidence.Add(record.DeepClone());
				SaveRequests();
				return same;
			}

			var request = new AgingRequest
			{
				Id = "r" + (++m_RequestCount), Item = item, Role = role, Build = Build, Text = text, Allowed = allowed, AllowsNew = allowsNew,
				Depends = depends.OrderBy(name => name, StringComparer.Ordinal).ToList(), Acceptance = acceptance, Created = m_Now(),
				Deadline = m_Now().AddSeconds(m_Settings.AgentTimeoutSeconds * (m_Settings.RequestRetries + 2) + m_Settings.VerifySeconds * (m_Settings.RequestRetries + 1)),
			};
			request.Evidence.Add(new JsonObject { ["target"] = target });
			request.Evidence.Add(record.DeepClone());
			m_Requests.Add(request);
			Move(request, AgingRequest.Issued);
			return request;
		}

		private static string Mark(AgingRequest request) => (string)(request.Evidence.Count > 0 ? request.Evidence[0]?["target"] : null);

		/// <summary>A request a person wrote in words. It goes to the lead agent.</summary>
		public JsonObject RequestFromHuman(string text)
		{
			lock (m_Gate)
			{
				var request = Request("human", "lead", text, null, true, text, "What the person asked for is done, as far as a run can show.", new JsonObject { ["by"] = "human" });
				return request.ToJson();
			}
		}

		private string Work(AgingRequest request) => Path.Combine(m_Store.Folder, "work", request.Id + "-" + request.Retries);

		private void AdvanceRequests()
		{
			AdvanceWorking();
			AdvanceVerifying();
			foreach (var request in m_Requests.Where(open => open.IsOpen && open.State != AgingRequest.WaitingApproval && m_Now() > open.Deadline).ToList())
			{
				if (request == m_Working)
				{
					m_AgentRun?.Kill();
					m_Working = null;
				}

				if (request == m_Verifying)
					Rollback();
				request.Returned = "The deadline passed.";
				Move(request, AgingRequest.Aborted);
				Notice("The request " + request.Id + " was given up: its deadline passed.");
			}

			if (m_Working == null)
			{
				var next = m_Requests.FirstOrDefault(request => request.State == AgingRequest.Issued && Command(request) != null);
				if (next != null)
					Launch(next);
			}

			if (m_Verifying == null && !m_Frozen)
			{
				var next = m_Requests.FirstOrDefault(request => request.State == AgingRequest.WaitingVerification);
				// Definitions are switched between flows only; the runner holds a new set until then, so asking now is safe.
				if (next != null && m_State != null)
					StartVerification(next);
			}
		}

		private string Command(AgingRequest request)
		{
			var command = request.Role == "lead" && !string.IsNullOrEmpty(m_Settings.LeadCommand) ? m_Settings.LeadCommand : m_Settings.AgentCommand;
			return string.IsNullOrEmpty(command) || m_Launcher == null ? null : command;
		}

		/// <summary>
		/// Starts an agent on a request: a work folder of its own with the request written out, the files it may change,
		/// the definitions those depend on to read, and a credential that runs out with the attempt.
		/// </summary>
		private void Launch(AgingRequest request)
		{
			var work = Work(request);
			if (Directory.Exists(work))
				Directory.Delete(work, true);
			var submit = Path.Combine(work, "submit");
			var context = Path.Combine(work, "context");
			Directory.CreateDirectory(submit);
			Directory.CreateDirectory(context);
			var adopted = m_Folders.Adopted(Build);
			foreach (var path in request.Allowed.Where(adopted.ContainsKey))
				Copy(adopted[path], Path.Combine(submit, path));
			foreach (var name in request.Depends)
			{
				var unit = m_Build?.Find(name);
				if (unit != null && adopted.TryGetValue(unit.Path, out var source))
					Copy(source, Path.Combine(context, unit.Path));
			}

			var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
			m_AgentDeadline = m_Now().AddSeconds(m_Settings.AgentTimeoutSeconds);
			m_Credentials[token] = new Credential { Role = request.Role, Request = request.Id, Expires = m_AgentDeadline };
			var file = Path.Combine(work, "request.md");
			File.WriteAllText(file, Describe(request));
			File.WriteAllText(Path.Combine(work, "request.json"), request.ToJson().ToJsonString());
			var skill = request.Role == "lead" ? "dexc-aging-lead" : "dexc-aging-author";
			var command = Command(request)
				.Replace("{request}", file).Replace("{folder}", work).Replace("{skill}", skill).Replace("{token}", token).Replace("{url}", Url ?? string.Empty);
			try
			{
				m_AgentRun = m_Launcher.Start(command, work);
			}
			catch (Exception exception) when (exception is InvalidOperationException || exception is System.ComponentModel.Win32Exception || exception is IOException)
			{
				Notice("The agent for " + request.Id + " could not be started: " + exception.Message);
				Return(request, "The agent could not be started: " + exception.Message);
				return;
			}

			m_Working = request;
			Move(request, AgingRequest.Assigned);
		}

		private static void Copy(string source, string target)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(target));
			File.Copy(source, target, true);
		}

		/// <summary>
		/// The request as its agent reads it. One who writes a definition is told the detection and the target, not what
		/// the mission is for.
		/// </summary>
		private string Describe(AgingRequest request)
		{
			var text = new StringBuilder();
			text.Append("# Request ").Append(request.Id).Append("\n\n");
			text.Append(request.Text).Append("\n\n");
			text.Append("## Accepted when\n\n").Append(request.Acceptance).Append("\n\n");
			text.Append("## What you may change\n\n");
			text.Append("Write the files into the `submit` folder, at the same relative paths as under the Aging folder of the workspace (`Common/Name.cs`, or `Builds/").Append(Build).Append("/Name.cs`). ");
			text.Append("One file holds one definition. Only what is in `submit` when you end is taken.\n\n");
			foreach (var path in request.Allowed)
				text.Append("- `").Append(path).Append("` (already in `submit`, as adopted now)\n");
			text.Append(request.AllowsNew ? "- New files for new definitions.\n" : "- No new files.\n");
			text.Append("\nThe `context` folder holds the definitions these depend on, to read. Changes there are not taken.\n\n");
			if (request.Returned != null)
				text.Append("## Why the last attempt came back\n\n```\n").Append(request.Returned).Append("\n```\n\n");
			text.Append("## What was detected\n\n```json\n");
			foreach (var evidence in request.Evidence)
				text.Append(evidence?.ToJsonString()).Append('\n');
			text.Append("```\n\nThe record of the run and its screenshots are in `").Append(m_Reader.Folder).Append("`.\n");
			return text.ToString();
		}

		private void AdvanceWorking()
		{
			var request = m_Working;
			if (request == null)
				return;
			if (!m_AgentRun.IsDone)
			{
				if (m_Now() <= m_AgentDeadline)
					return;
				m_AgentRun.Kill();
				m_Working = null;
				Return(request, "The agent did not end in " + m_Settings.AgentTimeoutSeconds + " seconds and was stopped.");
				return;
			}

			m_Working = null;
			Submit(request, Path.Combine(Work(request), "submit"));
		}

		/// <summary>A submission a person hands in, in place of an agent's.</summary>
		public JsonObject SubmitAsHuman(string id, string folder)
		{
			lock (m_Gate)
			{
				var request = m_Requests.FirstOrDefault(open => open.Id == id && open.State == AgingRequest.Issued);
				if (request == null)
					return new JsonObject { ["ok"] = false, ["error"] = "No request " + id + " is waiting for a submission." };
				if (!Directory.Exists(folder))
					return new JsonObject { ["ok"] = false, ["error"] = "No such folder: " + folder };
				var submit = Path.Combine(Work(request), "submit");
				if (Directory.Exists(submit))
					Directory.Delete(submit, true);
				foreach (var pair in AgingCompiler.Sources(new[] { folder }))
					Copy(pair.Value, Path.Combine(submit, pair.Key));
				Submit(request, submit);
				return request.ToJson();
			}
		}

		/// <summary>
		/// The static check of a submission: it changes only what the request allows, and with it the definitions compile
		/// and pass the analyzer. Then it is sorted: a change that touches what judges a result needs a person.
		/// </summary>
		private void Submit(AgingRequest request, string folder)
		{
			var files = AgingCompiler.Sources(new[] { folder });
			if (files.Count == 0)
			{
				Return(request, "Nothing was submitted: the submit folder holds no .cs file.");
				return;
			}

			Move(request, AgingRequest.Submitted);
			var adopted = m_Folders.Adopted(Build);
			var texts = adopted.ToDictionary(pair => pair.Key, pair => File.ReadAllText(pair.Value), StringComparer.OrdinalIgnoreCase);
			var changed = new List<string>();
			foreach (var pair in files)
			{
				var text = File.ReadAllText(pair.Value);
				if (texts.TryGetValue(pair.Key, out var known) && known == text)
					continue;
				var isNew = !texts.ContainsKey(pair.Key);
				var inRange = pair.Key.StartsWith("Common/", StringComparison.OrdinalIgnoreCase) || pair.Key.StartsWith("Builds/" + Build + "/", StringComparison.OrdinalIgnoreCase);
				if (!inRange || !(isNew ? request.AllowsNew : request.Allowed.Contains(pair.Key, StringComparer.OrdinalIgnoreCase)))
				{
					Return(request, "The submission changes " + pair.Key + ", which this request does not allow.");
					return;
				}

				texts[pair.Key] = text;
				changed.Add(pair.Key);
			}

			if (changed.Count == 0)
			{
				Return(request, "The submission changes nothing.");
				return;
			}

			var build = AgingCompiler.Build(texts, References());
			if (!build.Ok)
			{
				Return(request, "The definitions do not compile with the submission:\n" + string.Join("\n", build.Errors.Take(30)));
				return;
			}

			request.Files = changed;
			request.Changed = build.Units.Where(unit => changed.Contains(unit.Path, StringComparer.OrdinalIgnoreCase)).Select(unit => unit.Name).ToList();
			request.NeedsApproval = request.Changed.Any(build.Approved().Contains);
			request.Returned = null;
			Move(request, AgingRequest.Checked);
			Move(request, AgingRequest.WaitingVerification);
		}

		private List<MetadataReference> References() =>
			File.ReadAllLines(m_Game.ResponseFile)
				.Where(line => line.StartsWith("-r:", StringComparison.Ordinal))
				.Select(line => (MetadataReference)MetadataReference.CreateFromFile(line.Substring(3).Trim('"')))
				.ToList();

		private Dictionary<string, string> WithSubmission(AgingRequest request)
		{
			var texts = m_Folders.Adopted(Build).ToDictionary(pair => pair.Key, pair => File.ReadAllText(pair.Value), StringComparer.OrdinalIgnoreCase);
			var submit = Path.Combine(Work(request), "submit");
			foreach (var path in request.Files)
				texts[path] = File.ReadAllText(Path.Combine(submit, path));
			return texts;
		}

		/// <summary>Loads the submission into the game beside the set in use, which the runner replaces at a safe point.</summary>
		private void StartVerification(AgingRequest request)
		{
			var build = AgingCompiler.Build(WithSubmission(request), References());
			if (!build.Ok)
			{
				// What it depends on was adopted in another form while it waited: it is judged against the definitions of now.
				Return(request, "The definitions it depends on changed, and it no longer compiles:\n" + string.Join("\n", build.Errors.Take(30)));
				return;
			}

			if (!Load(build, out var error))
			{
				m_Loaded = false;
				Return(request, "The runner refused the declarations: " + error);
				return;
			}

			m_Verifying = request;
			m_Candidate = build;
			m_VerifyRecords = new List<JsonObject>();
			m_VerifyDeadline = m_Now().AddSeconds(m_Settings.VerifySeconds);
			Move(request, AgingRequest.Verifying);
		}

		private void AdvanceVerifying()
		{
			var request = m_Verifying;
			if (request == null)
				return;
			var judged = AgingVerifier.Judge(m_Candidate, request.Changed, m_VerifyRecords, m_Graph, 2, m_Settings.IdleCheckSeconds);
			request.Verification = judged;
			switch ((string)judged["result"])
			{
				case AgingVerifier.Passed:
					Adopt(request);
					break;
				case AgingVerifier.Failed:
					Rollback();
					Return(request, "It failed when it ran:\n" + judged.ToJsonString());
					break;
				default:
					if (m_Now() <= m_VerifyDeadline)
						return;
					// Not met again in time is not a pass. It stays unverified and is not used to judge.
					Rollback();
					Move(request, AgingRequest.Held);
					Notice("The request " + request.Id + " could not be verified in time and stays unverified.");
					break;
			}
		}

		/// <summary>Goes back to the adopted definitions. What goes back is the definitions, not the state of the game.</summary>
		private void Rollback()
		{
			m_Verifying = null;
			m_Candidate = null;
			m_VerifyRecords = null;
			m_Loaded = false;
		}

		private void Return(AgingRequest request, string reason)
		{
			request.Returned = reason;
			request.Retries++;
			if (request.Retries > m_Settings.RequestRetries)
			{
				Move(request, AgingRequest.Aborted);
				Notice("The request " + request.Id + " was given up after " + request.Retries + " attempts: " + reason.Split('\n')[0]);
				return;
			}

			Move(request, AgingRequest.Issued);
		}

		/// <summary>
		/// Writes the submission into the adopted definitions and records when. A change of means is adopted without a
		/// person; one that touches what judges a result is in use from here but its results are marked until it is approved.
		/// </summary>
		private void Adopt(AgingRequest request)
		{
			var submit = Path.Combine(Work(request), "submit");
			var backup = Path.Combine(m_Store.Folder, "backup", request.Id);
			foreach (var path in request.Files)
			{
				var target = Path.Combine(m_Folders.Root, path);
				if (File.Exists(target))
					Copy(target, Path.Combine(backup, path));
				Copy(Path.Combine(submit, path), target);
			}

			m_Build = m_Candidate;
			m_Verifying = null;
			m_Candidate = null;
			m_VerifyRecords = null;
			m_Loaded = true;
			m_Store.Append("adoptions", new JsonObject
			{
				["id"] = request.Id, ["build"] = Build, ["files"] = Strings(request.Files), ["definitions"] = Strings(request.Changed),
				["automatic"] = !request.NeedsApproval, ["verification"] = request.Verification?.DeepClone(),
			});
			Move(request, request.NeedsApproval ? AgingRequest.WaitingApproval : AgingRequest.Adopted);
			if (request.NeedsApproval)
				Notice("The request " + request.Id + " changes what judges a result and waits for approval: " + string.Join(", ", request.Changed));
		}

		/// <summary>A person approves or turns down a change that touches what judges a result.</summary>
		public JsonObject Approve(string id, bool approve)
		{
			lock (m_Gate)
			{
				var request = m_Requests.FirstOrDefault(waiting => waiting.Id == id && waiting.State == AgingRequest.WaitingApproval);
				if (request == null)
					return new JsonObject { ["ok"] = false, ["error"] = "No request " + id + " waits for approval." };
				if (approve)
				{
					var approvals = m_Folders.LoadApprovals();
					approvals.UnionWith(request.Files);
					m_Folders.SaveApprovals(approvals);
					Move(request, AgingRequest.Approved);
				}
				else
				{
					var backup = Path.Combine(m_Store.Folder, "backup", request.Id);
					foreach (var path in request.Files)
					{
						var target = Path.Combine(m_Folders.Root, path);
						if (File.Exists(Path.Combine(backup, path)))
							Copy(Path.Combine(backup, path), target);
						else if (File.Exists(target))
							File.Delete(target);
					}

					m_Loaded = false;
					request.Returned = "A person turned it down.";
					Move(request, AgingRequest.Aborted);
				}

				m_Store.Append("approvals-log", new JsonObject { ["id"] = id, ["approved"] = approve, ["files"] = Strings(request.Files) });
				return request.ToJson();
			}
		}

		/// <summary>A person approves a definition that is already among the adopted ones, such as the first mission and goal.</summary>
		public JsonObject ApprovePath(string path)
		{
			lock (m_Gate)
			{
				if (!m_Folders.Adopted(Build).ContainsKey(path))
					return new JsonObject { ["ok"] = false, ["error"] = "No such adopted definition: " + path };
				var approvals = m_Folders.LoadApprovals();
				approvals.Add(path);
				m_Folders.SaveApprovals(approvals);
				m_MissionNoticed = false;
				m_Store.Append("approvals-log", new JsonObject { ["path"] = path, ["approved"] = true });
				return new JsonObject { ["ok"] = true };
			}
		}

		/// <summary>A person says whether a candidate is a defect of the product, after the lead agent looked at the game's code.</summary>
		public JsonObject Certify(int index, string state)
		{
			lock (m_Gate)
			{
				m_Store.Append("certifications", new JsonObject { ["candidate"] = index, ["state"] = state });
				return new JsonObject { ["ok"] = true };
			}
		}

		// ---- directives

		private static readonly HashSet<string> s_LeadDirectives = new HashSet<string> { "disable", "enable", "shortcuts-on", "shortcuts-off", "hold", "unhold", "shot" };

		/// <summary>
		/// Changes how the run goes on without rewriting a definition. What a role may do is decided by its credential and
		/// recorded with it.
		/// </summary>
		public JsonObject Directive(string role, JsonObject request)
		{
			lock (m_Gate)
			{
				var action = (string)request["action"];
				if (role != "human" && !(role == "lead" && s_LeadDirectives.Contains(action)))
				{
					m_Store.Append("directives", new JsonObject { ["role"] = role, ["action"] = action, ["refused"] = true });
					return new JsonObject { ["ok"] = false, ["error"] = "The role " + role + " may not give the directive " + action + "." };
				}

				m_Store.Append("directives", new JsonObject { ["role"] = role, ["action"] = action, ["name"] = (string)request["name"], ["index"] = request["index"]?.DeepClone() });
				switch (action)
				{
					case "hold":
					case "unhold":
						var progress = m_Store.Read("progress-" + Build, new JsonObject { ["mission"] = m_Settings.Mission, ["round"] = 0, ["done"] = new JsonArray(), ["held"] = new JsonArray() }).AsObject();
						var index = (int?)request["index"] ?? -1;
						var held = progress["held"].AsArray();
						var listed = held.FirstOrDefault(item => (int)item == index);
						if (action == "hold" && listed == null)
							held.Add(index);
						else if (action == "unhold" && listed != null)
							held.Remove(listed);
						m_Store.Write("progress-" + Build, progress);
						if (action == "hold" && m_Run != null && m_Run.Index == index)
						{
							m_Run.Held = true;
							Send("aging:directive", Bytes(new JsonObject { ["action"] = "stop" }));
						}

						return new JsonObject { ["ok"] = true };
					case "continue":
						m_Halted = null;
						m_Restarts = 0;
						m_Loaded = false;
						return new JsonObject { ["ok"] = true };
					case "disable":
						m_DisabledNames.Add((string)request["name"]);
						break;
					case "enable":
						m_DisabledNames.Remove((string)request["name"]);
						break;
				}

				var reply = Send("aging:directive", Bytes(new JsonObject { ["action"] = action, ["name"] = (string)request["name"] }));
				return reply ?? new JsonObject { ["ok"] = false, ["error"] = "The game did not answer." };
			}
		}

		/// <summary>An agent asks for one more observation for its request: a screenshot the next time there is something to see.</summary>
		public JsonObject Observe(string token)
		{
			lock (m_Gate)
			{
				if (token == null || !m_Credentials.TryGetValue(token, out var credential) || credential.Expires <= m_Now())
					return new JsonObject { ["ok"] = false, ["error"] = "The credential is not known or ran out." };
				m_Store.Append("directives", new JsonObject { ["role"] = credential.Role, ["action"] = "shot", ["request"] = credential.Request });
				return Send("aging:directive", Bytes(new JsonObject { ["action"] = "shot" })) ?? new JsonObject { ["ok"] = false, ["error"] = "The game did not answer." };
			}
		}

		// ---- what is shown

		/// <summary>Everything the page shows, as one object.</summary>
		public JsonObject View()
		{
			lock (m_Gate)
			{
				var approvals = m_Folders.LoadApprovals();
				var approved = m_Build?.Approved() ?? new HashSet<string>();
				var waiting = m_Build == null
					? new JsonArray()
					: Strings(m_Build.Units.Where(unit => approved.Contains(unit.Name) && !approvals.Contains(unit.Path)).Select(unit => unit.Path));
				return new JsonObject
				{
					["build"] = Build,
					["halted"] = m_Halted,
					["mission"] = m_Settings.Mission,
					["progress"] = m_Store.Read("progress-" + Build, new JsonObject()).DeepClone(),
					["running"] = m_Run != null ? new JsonObject { ["strategy"] = m_Run.Strategy, ["policy"] = m_Run.Policy, ["seed"] = m_Run.Seed, ["index"] = m_Run.Index } : null,
					["state"] = m_State?.DeepClone(),
					["definitions"] = m_Graph.DeepClone(),
					["results"] = Tail("results", 100),
					["requests"] = new JsonArray(m_Requests.Select(request => (JsonNode)request.ToJson()).ToArray()),
					["inquiries"] = new JsonArray(m_HumanInquiries.Select(inquiry => inquiry.DeepClone()).ToArray()),
					["light"] = (m_Light as AgingWaitingLight)?.Open(),
					["waitingApproval"] = waiting,
					["adoptions"] = Tail("adoptions", 50),
					["candidates"] = Tail("candidates", 50),
					["notices"] = Tail("notices", 50),
					["answers"] = Tail("answers", 50),
					["transitions"] = m_Store.Read("transitions-" + Build, new JsonArray()).DeepClone(),
					["records"] = new JsonArray(m_Recent.Reverse().Take(120).Reverse().Select(record => record.DeepClone()).ToArray()),
					["disabled"] = Strings(m_DisabledNames),
				};
			}
		}

		private JsonArray Tail(string journal, int count)
		{
			var entries = m_Store.Journal(journal);
			return new JsonArray(entries.Skip(Math.Max(0, entries.Count - count)).Select(entry => (JsonNode)entry).ToArray());
		}
	}
}
