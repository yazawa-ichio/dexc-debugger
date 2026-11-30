using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Dexc.Aging
{
	/// <summary>What the control side sends with aging:assign.</summary>
	[Serializable]
	internal sealed class AgingAssignRequest
	{
		/// <summary>The name of the strategy definition, which names the goal.</summary>
		public string strategy;

		public string policy;
		public int seed;
		public float limitScale = 1f;

		/// <summary>The names of the flows whose shortcut may be used.</summary>
		public string[] shortcuts;

		/// <summary>When no flow applies, the runner tries by itself what has not been tried.</summary>
		public bool explore;

		/// <summary>The transitions recorded for this build before, to find routes with.</summary>
		public AgingTransitionData[] transitions;
	}

	[Serializable]
	internal sealed class AgingDirectiveRequest
	{
		/// <summary>pause, resume, take, return, disable, enable, shortcuts-on, shortcuts-off, shot or stop.</summary>
		public string action;

		/// <summary>The definition, for disable and enable.</summary>
		public string name;
	}

	[Serializable]
	internal sealed class AgingTransitionData
	{
		public string keyBefore;
		public string sceneBefore;
		public string action;
		public string condition;
		public string result;
		public string keyAfter;
		public string sceneAfter;
		public string[] boundaries;
		public int count;
		public int failures;
	}

	public sealed partial class AgingRunner<TContext>
	{
		private sealed class Transition
		{
			public AgingTransitionData Data;
			public AgingAction<TContext> Action;
			public SceneRef From;
			public SceneRef To;
		}

		private sealed class Assignment
		{
			public AgingAssignRequest Request;
			public AgingStrategy<TContext> Strategy;
			public IAgingGoal<TContext> Goal;
			public AgingPolicy<TContext> Policy;
			public IAgingCondition<TContext>[] Invariants;
			public float LimitSeconds;
			public readonly HashSet<IAgingFlow<TContext>> Shortcuts = new HashSet<IAgingFlow<TContext>>();
			public readonly HashSet<IAgingCondition<TContext>> Broken = new HashSet<IAgingCondition<TContext>>();
			public readonly Dictionary<AgingExpectation<TContext>, int[]> Expectations = new Dictionary<AgingExpectation<TContext>, int[]>();
			public System.Random Random;
			public float Started;
			public float Best;
			public float BestTime;
			public int Inquiries;
		}

		private sealed class Choice
		{
			public string Label;
			public AgingAction<TContext> Action;
			public AgingUIElement Element;
		}

		private sealed class Inquiry
		{
			public string Id;
			public string Kind;
			public string Key;
			public Frame Frame;
			public bool Paused;
			public string Question;
			public AgingImportance Importance;
			public float Asked;
			public AgingAction<TContext> Approval;
			public readonly List<Choice> Choices = new List<Choice>();
		}

		private readonly List<Transition> m_Transitions = new List<Transition>();
		private readonly HashSet<string> m_Approved = new HashSet<string>();
		private Assignment m_Assignment;
		private Inquiry m_Inquiry;
		private Dictionary<string, object> m_Last;
		private int m_InquiryCount;

		// ---- the goal

		private IDictionary<string, object> Assign(AgingAssignRequest request)
		{
			if (m_Loaded == null)
				return Failure("No definitions are loaded.");
			if (!m_Loaded.ByName.TryGetValue(request.strategy ?? string.Empty, out var strategy) || strategy.Kind != AgingKind.Strategy)
				return Failure("No such strategy: " + request.strategy);
			if (!m_Loaded.ByName.TryGetValue(request.policy ?? string.Empty, out var policy) || policy.Kind != AgingKind.Policy)
				return Failure("No such policy: " + request.policy);
			EndAssignment("replaced", true);
			var assignment = new Assignment
			{
				Request = request,
				Strategy = (AgingStrategy<TContext>)strategy.Value,
				Policy = (AgingPolicy<TContext>)policy.Value,
				Random = new System.Random(request.seed),
				Started = m_Now,
				BestTime = m_Now,
				Best = float.NegativeInfinity,
			};
			assignment.Goal = assignment.Strategy.Goal;
			assignment.Invariants = assignment.Goal.Invariants ?? Array.Empty<IAgingCondition<TContext>>();
			assignment.LimitSeconds = assignment.Goal.LimitSeconds * (request.limitScale > 0f ? request.limitScale : 1f);
			foreach (var name in request.shortcuts ?? Array.Empty<string>())
			{
				if (m_Loaded.ByName.TryGetValue(name, out var flow) && flow.Kind == AgingKind.Flow)
					assignment.Shortcuts.Add((IAgingFlow<TContext>)flow.Value);
			}

			m_Context.Seed(request.seed);
			m_Context.Goal.Clear();
			var drawn = new Dictionary<string, object>();
			foreach (var setting in assignment.Policy.Values)
			{
				if (setting.Kind == AgingSetting.Type.Rate)
					continue;
				var value = setting.Value;
				if (setting.Kind == AgingSetting.Type.Spread)
					value = Mathf.Clamp(value + setting.Deviation * Gaussian(assignment.Random), setting.Parameter.Minimum, setting.Parameter.Maximum);
				m_Context.SetParameter(setting.Parameter, value);
				drawn[m_Loaded.Name(setting.Parameter)] = value;
			}

			foreach (var expectation in assignment.Policy.Expects)
				assignment.Expectations[expectation] = new int[2];
			ImportTransitions(request.transitions);
			m_Assignment = assignment;
			m_Recorder.Write("goal", "phase", "start", "strategy", request.strategy, "goal", m_Loaded.Name(assignment.Goal), "policy", request.policy, "seed", request.seed, "parameters", drawn);
			return new Dictionary<string, object> { ["ok"] = true };
		}

		private static float Gaussian(System.Random random)
		{
			var first = 1.0 - random.NextDouble();
			var second = 1.0 - random.NextDouble();
			return (float)(Math.Sqrt(-2.0 * Math.Log(first)) * Math.Sin(2.0 * Math.PI * second));
		}

		private void EndAssignment(string result, bool record)
		{
			var assignment = m_Assignment;
			if (assignment == null)
				return;
			m_Assignment = null;
			while (Top != null)
			{
				var frame = Top;
				m_Frames.RemoveAt(m_Frames.Count - 1);
				m_Recorder.Write("flow", "phase", "end", "name", frame.Name, "result", FlowResult.Blocked, "reason", "goal-ended");
			}

			m_Pending = null;
			m_Pad.Release();
			DropInquiry("goal-ended");
			SetOwner(Owner.None);
			m_Last = new Dictionary<string, object>
			{
				["strategy"] = assignment.Request.strategy,
				["policy"] = assignment.Request.policy,
				["seed"] = assignment.Request.seed,
				["result"] = result,
				["seconds"] = Math.Round(m_Now - assignment.Started, 2),
				["progress"] = assignment.Best,
				["unused"] = Unused(assignment),
			};
			if (record)
				m_Recorder.Write("goal", "phase", "end", "strategy", assignment.Request.strategy, "policy", assignment.Request.policy, "result", result, "seconds", m_Last["seconds"], "unused", m_Last["unused"]);
		}

		/// <summary>The parameters the policy sets that no definition read while it ran.</summary>
		private List<string> Unused(Assignment assignment)
		{
			var unused = new List<string>();
			foreach (var setting in assignment.Policy.Values)
			{
				if (m_Context.References(setting.Parameter) == 0)
					unused.Add(m_Loaded.Name(setting.Parameter));
			}

			return unused;
		}

		private void UpdateGoal()
		{
			var assignment = m_Assignment;
			if (assignment == null)
				return;
			if (assignment.Goal.IsAchieved(m_Context))
			{
				EndAssignment("achieved", true);
				return;
			}

			foreach (var invariant in assignment.Invariants)
			{
				if (invariant.Holds(m_Context))
					assignment.Broken.Remove(invariant);
				else if (assignment.Broken.Add(invariant))
					Detect("invariant", "condition", invariant.ToString());
			}

			if (assignment.LimitSeconds > 0f && m_Now - assignment.Started > assignment.LimitSeconds)
			{
				EndAssignment("limit", true);
				return;
			}

			var progress = assignment.Goal.Progress(m_Context);
			if (progress > assignment.Best)
			{
				assignment.Best = progress;
				assignment.BestTime = m_Now;
			}
			else if (m_Now - assignment.BestTime > Settings.StallSeconds)
			{
				assignment.BestTime = m_Now;
				Detect("stall", "progress", progress);
			}
		}

		/// <summary>Draws, for this pick, whether each "rate of success" parameter is meant to succeed.</summary>
		/// <returns>False when one was drawn to miss: a missing reaction is then the intended failure.</returns>
		private bool DrawRates()
		{
			if (m_Assignment == null)
				return true;
			var intended = true;
			foreach (var setting in m_Assignment.Policy.Values)
			{
				if (setting.Kind != AgingSetting.Type.Rate)
					continue;
				var succeeds = m_Assignment.Random.NextDouble() < setting.Value;
				m_Context.SetSuccess(setting.Parameter, succeeds);
				intended &= succeeds;
			}

			return intended;
		}

		/// <summary>Counts a run of an action the policy says should come off at a rate, and detects when it falls short.</summary>
		private void NoteExpectation(AgingAction<TContext> action, bool cameOff)
		{
			if (m_Assignment == null)
				return;
			foreach (var pair in m_Assignment.Expectations)
			{
				if (pair.Key.Action.Kind != action.Kind || pair.Key.Action.Target != action.Target)
					continue;
				pair.Value[0]++;
				if (cameOff)
					pair.Value[1]++;
				if (pair.Value[0] < Settings.ExpectationRuns)
					continue;
				var rate = pair.Value[1] / (float)pair.Value[0];
				if (rate < pair.Key.Rate)
					Detect("policy-deviation", "action", NameOf(action), "rate", rate, "expected", pair.Key.Rate, "runs", pair.Value[0]);
				pair.Value[0] = 0;
				pair.Value[1] = 0;
			}
		}

		// ---- questions

		/// <summary>Asks which of the operations that can be given here should run. The answer may only be one of them.</summary>
		private void AskSelection(string question)
		{
			var inquiry = new Inquiry { Kind = "selection" };
			foreach (var rule in m_Matched.Keys)
			{
				var action = AgingAction<TContext>.Do(rule);
				if (!IsForbidden(action))
					inquiry.Choices.Add(new Choice { Label = NameOf(action), Action = action });
			}

			foreach (var element in m_Undefined)
				inquiry.Choices.Add(new Choice { Label = "?" + element.Role + ":" + element.Text, Element = element });
			if (inquiry.Choices.Count > 0)
				Issue(inquiry, question, AgingImportance.Low, Owner.Agent);
		}

		private bool AskJudgment(AgingRule<TContext> rule, Frame frame)
		{
			var inquiry = new Inquiry { Kind = "judgment", Frame = frame };
			foreach (var option in rule.Options)
				inquiry.Choices.Add(new Choice { Label = option.Label, Action = option.Action });
			return Issue(inquiry, rule.Question, rule.Importance, rule.Importance == AgingImportance.High ? Owner.Human : Owner.Agent);
		}

		private bool AskApproval(AgingAction<TContext> action, Frame frame)
		{
			var inquiry = new Inquiry { Kind = "approval", Frame = frame, Approval = action };
			inquiry.Choices.Add(new Choice { Label = "approve", Action = action });
			inquiry.Choices.Add(new Choice { Label = "deny" });
			return Issue(inquiry, "Approve the operation " + NameOf(action) + "?", AgingImportance.High, Owner.Human);
		}

		private string ApprovalKey(AgingAction<TContext> action) => NameOf(action) + "\n" + m_Key;

		/// <returns>False when it was not asked: a real-time scene that cannot be paused waits for nobody.</returns>
		private bool Issue(Inquiry inquiry, string question, AgingImportance importance, Owner answerer)
		{
			var realTime = m_Status == SceneStatus.Known && m_Scene.Kind == AgingSceneKind.RealTime;
			if (realTime && Pause == null)
				return false;
			if (m_Assignment != null && ++m_Assignment.Inquiries > Settings.Inquiries)
			{
				EndAssignment("held-inquiry-limit", true);
				return false;
			}

			if (realTime)
			{
				Pause.Pause();
				inquiry.Paused = true;
			}

			m_Pad.Release();
			inquiry.Id = (++m_InquiryCount).ToString(CultureInfo.InvariantCulture);
			inquiry.Key = m_Key;
			inquiry.Question = question;
			inquiry.Importance = importance;
			inquiry.Asked = m_Now;
			m_Inquiry = inquiry;
			var options = new List<string>();
			foreach (var choice in inquiry.Choices)
				options.Add(choice.Label);
			m_Recorder.Write(
				"inquiry", "id", inquiry.Id, "session", m_Session, "type", inquiry.Kind, "question", question, "importance", importance, "options", options,
				"scene", m_Scene?.Name, "key", m_Key, "flow", Top?.Name, "goal", m_Assignment?.Request.strategy, "policy", m_Assignment?.Request.policy
			);
			Shot("inquiry");
			SetOwner(answerer);
			return true;
		}

		private void DropInquiry(string reason)
		{
			var inquiry = m_Inquiry;
			if (inquiry == null)
				return;
			m_Inquiry = null;
			if (inquiry.Paused)
				Pause?.Resume();
			m_Recorder.Write("answer", "id", inquiry.Id, "discarded", reason);
			SyncOwner();
		}

		/// <summary>
		/// Takes an answer. It is carried out only when it is for the question that is open, in this session, and what was
		/// observed when it was asked is still what is observed.
		/// </summary>
		private IDictionary<string, object> Reply(string id, string answer, string by)
		{
			var inquiry = m_Inquiry;
			if (inquiry == null || inquiry.Id != id)
			{
				m_Recorder.Write("answer", "id", id, "by", by, "discarded", "not-open");
				return Failure("The question " + id + " is not open.");
			}

			if (inquiry.Key != m_Key)
			{
				DropInquiry("stale");
				return Failure("The situation changed since the question " + id + " was asked.");
			}

			Choice chosen = null;
			if (int.TryParse(answer, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) && index >= 0 && index < inquiry.Choices.Count)
				chosen = inquiry.Choices[index];
			foreach (var choice in inquiry.Choices)
			{
				if (chosen == null && choice.Label == answer)
					chosen = choice;
			}

			if (chosen == null)
				return Failure("Not one of the options: " + answer);
			m_Inquiry = null;
			if (inquiry.Paused)
				Pause?.Resume();
			m_Recorder.Write("answer", "id", id, "by", by, "answer", chosen.Label);
			if (inquiry.Approval != null && chosen.Action != null)
				m_Approved.Add(ApprovalKey(inquiry.Approval));
			if (chosen.Element != null)
				GiveUndefined(chosen.Element, inquiry.Frame);
			else if (chosen.Action != null && inquiry.Approval == null)
			{
				if (chosen.Action.Kind == AgingAction<TContext>.Type.Flow && inquiry.Frame == null && m_Assignment != null)
					TryStart(chosen.Action);
				else
					Give(chosen.Action, null, inquiry.Frame ?? Top, true);
			}

			SyncOwner();
			return new Dictionary<string, object> { ["ok"] = true };
		}

		/// <summary>Presses an element no definition names. Nothing is expected of it: only whether the key changes is watched.</summary>
		private void GiveUndefined(AgingUIElement element, Frame frame)
		{
			var name = "?" + element.Role + ":" + element.Text;
			if (!GiveUI(AgingUIAction.Press, element, null))
			{
				m_Recorder.Write("operation", "name", name, "result", OperationResult.NotRunnable, "note", "no-position");
				return;
			}

			m_Pending = new Pending { Name = name, Frame = frame, Issued = m_Now, KeyBefore = m_Key, SceneBefore = m_Scene };
			m_LastIssue = m_Now;
			Write(m_Pending, OperationResult.Issued, "undefined");
		}

		// ---- what the control side calls

		public IDictionary<string, object> Handle(string operation, byte[] payload)
		{
			var text = payload != null ? new UTF8Encoding(false).GetString(payload) : null;
			var parts = operation.Split(':');
			switch (parts.Length > 1 ? parts[1] : string.Empty)
			{
				case "state":
					return State();
				case "assign":
					return Assign(JsonUtility.FromJson<AgingAssignRequest>(text));
				case "answer":
					if (parts.Length != 4)
						return Failure("An answer is aging:answer:<id>:<by> with the answer.");
					return Reply(parts[2], text, parts[3]);
				case "directive":
					return Direct(JsonUtility.FromJson<AgingDirectiveRequest>(text));
				case "transitions":
					var transitions = new List<object>();
					foreach (var transition in m_Transitions)
						transitions.Add(JsonUtility.ToJson(transition.Data));
					return new Dictionary<string, object> { ["ok"] = true, ["transitions"] = transitions };
				default:
					return Failure("Unknown operation: " + operation);
			}
		}

		private static IDictionary<string, object> Failure(string error) => new Dictionary<string, object> { ["ok"] = false, ["error"] = error };

		private IDictionary<string, object> Direct(AgingDirectiveRequest request)
		{
			m_Recorder.Write("directive", "action", request.action, "name", request.name);
			switch (request.action)
			{
				case "pause":
					m_Paused = true;
					m_Pad.Release();
					Pause?.Pause();
					break;
				case "resume":
					m_Paused = false;
					Pause?.Resume();
					break;
				case "take":
					m_Pad.Release();
					DropInquiry("taken");
					SetOwner(Owner.Human);
					break;
				case "return":
					// What happened while a person played is not known: everything is observed again from here.
					m_Owner = Owner.None;
					m_Pending = null;
					m_UIDirty = true;
					m_Recorder.Write("control", "from", Owner.Human, "to", Owner.None);
					SyncOwner();
					break;
				case "disable":
				case "enable":
					if (m_Loaded == null || !m_Loaded.ByName.TryGetValue(request.name ?? string.Empty, out var definition))
						return Failure("No such definition: " + request.name);
					if (request.action == "disable")
						m_Disabled.Add(definition.Value);
					else
						m_Disabled.Remove(definition.Value);
					m_UIDirty = true;
					break;
				case "shortcuts-on":
					m_ShortcutsOn = true;
					break;
				case "shortcuts-off":
					m_ShortcutsOn = false;
					break;
				case "shot":
					m_LastShot = float.MinValue;
					if (m_Loaded != null)
						Shot("requested");
					break;
				case "stop":
					EndAssignment("stopped", true);
					break;
				default:
					return Failure("Unknown directive: " + request.action);
			}

			return new Dictionary<string, object> { ["ok"] = true };
		}

		/// <summary>The rows of the strategy with whether each condition holds now, which shows why a flow is picked.</summary>
		private List<object> StrategyRows()
		{
			var rows = new List<object>();
			foreach (var rule in m_Assignment.Strategy.Rules)
			{
				bool? holds = null;
				try
				{
					holds = rule.Condition == null || rule.Condition.Holds(m_Context);
				}
				catch (Exception)
				{
					// Shown as unknown. The run itself meets the same failure where it is recorded.
				}

				rows.Add(new Dictionary<string, object>
				{
					["condition"] = rule.Condition?.ToString(), ["holds"] = holds, ["picks"] = rule.Action != null ? NameOf(rule.Action) : "asks: " + rule.Question,
				});
			}

			return rows;
		}

		private IDictionary<string, object> State()
		{
			var frames = new List<string>();
			foreach (var frame in m_Frames)
				frames.Add(frame.Name);
			var active = new List<string>();
			foreach (var scene in m_Active)
				active.Add(scene.Name);
			var state = new Dictionary<string, object>
			{
				["ok"] = true,
				["session"] = m_Session,
				["loadCount"] = m_LoadCount,
				["definitions"] = m_Loaded?.Set.Definitions.Count ?? 0,
				["failure"] = m_Failure,
				["tick"] = m_Tick,
				["status"] = m_Loaded != null ? m_Status.ToString() : null,
				["scene"] = m_Scene?.Name,
				["active"] = active,
				["key"] = m_Key,
				["owner"] = m_Owner.ToString(),
				["flows"] = frames,
				["operation"] = m_Pending?.Name,
				["holding"] = m_Pad.IsHolding,
				["paused"] = m_Paused,
				["busy"] = m_Busy,
				["detections"] = m_Detections,
				["record"] = m_Recorder.Folder,
				["last"] = m_Last,
			};
			var decisions = new List<object>();
			if (m_Inquiry != null)
			{
				var options = new List<string>();
				foreach (var choice in m_Inquiry.Choices)
					options.Add(choice.Label);
				state["inquiry"] = new Dictionary<string, object>
				{
					["id"] = m_Inquiry.Id, ["type"] = m_Inquiry.Kind, ["importance"] = m_Inquiry.Importance.ToString(), ["question"] = m_Inquiry.Question, ["options"] = options,
				};
				// A judgment of middle importance goes the way the questions of bots go: to a person, then to the agent.
				if (m_Inquiry.Kind == "judgment" && m_Inquiry.Importance == AgingImportance.Middle)
				{
					decisions.Add(new Dictionary<string, object>
					{
						["id"] = m_Inquiry.Id, ["question"] = m_Inquiry.Question, ["choices"] = options, ["machine"] = Top?.Name, ["state"] = m_Scene?.Name, ["elapsed"] = m_Now - m_Inquiry.Asked,
					});
				}
			}

			state["decisions"] = decisions;
			if (m_Assignment != null)
			{
				state["goal"] = new Dictionary<string, object>
				{
					["strategy"] = m_Assignment.Request.strategy,
					["policy"] = m_Assignment.Request.policy,
					["seconds"] = Math.Round(m_Now - m_Assignment.Started, 2),
					["progress"] = m_Assignment.Best,
					["inquiries"] = m_Assignment.Inquiries,
					["rules"] = StrategyRows(),
				};
			}

			return state;
		}

		/// <summary>What the control side needs of a definition to run missions and to show the structure.</summary>
		private void Describe(AgingDefinition definition, Dictionary<string, object> entry)
		{
			switch (definition.Kind)
			{
				case AgingKind.Strategy:
					entry["goal"] = m_Loaded.Name(((AgingStrategy<TContext>)definition.Value).Goal);
					break;
				case AgingKind.Flow:
					var flow = m_Loaded.Flows[(IAgingFlow<TContext>)definition.Value];
					entry["boundary"] = m_Loaded.Name(flow.Boundary);
					entry["start"] = m_Loaded.Name(flow.Rules[0].Scene);
					entry["shortcut"] = flow.Shortcut != null;
					break;
				case AgingKind.Policy:
					var parameters = new List<string>();
					foreach (var setting in ((AgingPolicy<TContext>)definition.Value).Values)
						parameters.Add(m_Loaded.Name(setting.Parameter));
					entry["parameters"] = parameters;
					break;
				case AgingKind.Mission:
					var mission = (AgingMission<TContext>)definition.Value;
					var entries = new List<object>();
					foreach (var pair in mission.Entries)
					{
						entries.Add(new Dictionary<string, object>
						{
							["strategy"] = m_Loaded.Name(pair.Strategy), ["policy"] = m_Loaded.Name(pair.Policy), ["requirement"] = pair.Requirement.ToString(), ["limitScale"] = pair.LimitScale,
						});
					}

					var shortcuts = new List<string>();
					foreach (var allowed in mission.Shortcuts)
						shortcuts.Add(m_Loaded.Name(allowed));
					entry["type"] = mission.Kind.ToString();
					entry["budgetSeconds"] = mission.BudgetSeconds;
					entry["entries"] = entries;
					entry["shortcuts"] = shortcuts;
					break;
			}
		}

		// ---- transitions and routes

		/// <summary>Keeps what an operation led to: the keys and the scenes before and after, and the boundaries seen with it.</summary>
		private void AddTransition(Pending pending, OperationResult result)
		{
			if (pending.Action == null || (pending.Action.Kind != AgingAction<TContext>.Type.Operation && pending.Action.Kind != AgingAction<TContext>.Type.Element))
				return;
			var after = m_Status == SceneStatus.Known ? m_Scene : null;
			Transition same = null;
			var split = false;
			foreach (var transition in m_Transitions)
			{
				if (transition.Data.keyBefore != pending.KeyBefore || transition.Data.action != pending.Name)
					continue;
				if (transition.Data.keyAfter == m_Key)
					same = transition;
				else if (result == OperationResult.Accepted && transition.Data.result == OperationResult.Accepted.ToString())
					split = true;
			}

			if (same == null)
			{
				same = new Transition
				{
					Action = pending.Action,
					From = pending.SceneBefore,
					To = after,
					Data = new AgingTransitionData { keyBefore = pending.KeyBefore, sceneBefore = pending.SceneBefore?.Name, action = pending.Name, keyAfter = m_Key, sceneAfter = after?.Name },
				};
				m_Transitions.Add(same);
				if (split && !MayVary(pending.Action))
					m_Recorder.Write("transition-split", "key", pending.KeyBefore, "action", pending.Name, "to", m_Key);
			}

			same.Data.condition = pending.Condition;
			same.Data.result = result.ToString();
			same.Data.boundaries = pending.Boundaries.ToArray();
			same.Data.count++;
			same.Data.failures = result == OperationResult.Accepted ? 0 : same.Data.failures + 1;
			m_Recorder.Write(
				"transition", "from", same.Data.keyBefore, "action", same.Data.action, "condition", same.Data.condition, "result", same.Data.result,
				"to", same.Data.keyAfter, "sceneFrom", same.Data.sceneBefore, "sceneTo", same.Data.sceneAfter, "boundaries", same.Data.boundaries
			);
		}

		private static bool MayVary(AgingAction<TContext> action) =>
			action.Kind == AgingAction<TContext>.Type.Operation && ((AgingOperation<TContext>)action.Target).MayVary;

		/// <summary>Takes transitions recorded before, as guesses to be tried again: the names are tied to the definitions of now.</summary>
		private void ImportTransitions(AgingTransitionData[] transitions)
		{
			foreach (var data in transitions ?? Array.Empty<AgingTransitionData>())
			{
				if (data.action == null || !m_Loaded.ByName.TryGetValue(data.action, out var definition))
					continue;
				AgingAction<TContext> action;
				if (definition.Kind == AgingKind.Operation)
					action = AgingAction<TContext>.Do((AgingOperation<TContext>)definition.Value);
				else if (definition.Kind == AgingKind.Element)
					action = AgingAction<TContext>.Do((IAgingElement<TContext>)definition.Value);
				else
					continue;
				if (m_Transitions.Exists(known => known.Data.keyBefore == data.keyBefore && known.Data.action == data.action && known.Data.keyAfter == data.keyAfter))
					continue;
				m_Transitions.Add(new Transition { Data = data, Action = action, From = FindScene(data.sceneBefore), To = FindScene(data.sceneAfter) });
			}
		}

		private SceneRef FindScene(string name)
		{
			foreach (var scene in m_Loaded.Scenes)
			{
				if (scene.Name == name)
					return scene;
			}

			return null;
		}

		/// <summary>
		/// The shortest way from one scene to another over recorded transitions that updated no data and did not keep
		/// failing. Null when there is none.
		/// </summary>
		private List<Transition> FindRoute(SceneRef from, SceneRef to)
		{
			if (from == null || to == null || from == to)
				return null;
			var previous = new Dictionary<SceneRef, Transition>();
			var queue = new Queue<SceneRef>();
			queue.Enqueue(from);
			while (queue.Count > 0)
			{
				var scene = queue.Dequeue();
				foreach (var transition in m_Transitions)
				{
					if (transition.From != scene || transition.To == null || transition.To == from || previous.ContainsKey(transition.To))
						continue;
					if (transition.Data.result != OperationResult.Accepted.ToString() || transition.Data.failures >= Settings.Repeats)
						continue;
					if (transition.Data.boundaries != null && transition.Data.boundaries.Length > 0)
						continue;
					if (m_Disabled.Contains(transition.Action.Target) || IsForbidden(transition.Action) || NeedsApproval(transition.Action))
						continue;
					previous[transition.To] = transition;
					if (transition.To == to)
					{
						var route = new List<Transition>();
						for (var step = to; step != from; step = previous[step].From)
							route.Insert(0, previous[step]);
						return route;
					}

					queue.Enqueue(transition.To);
				}
			}

			return null;
		}

		/// <summary>Gives the next operation of a route. When the game is not where the route expects, the route is found again.</summary>
		private void StepRoute(Frame frame, bool intended)
		{
			if (frame.RouteStep >= frame.Route.Count || frame.Route[frame.RouteStep].From != m_Scene)
			{
				var again = FindRoute(m_Scene, frame.RouteTarget);
				if (again == null)
				{
					EndFrame(FlowResult.Blocked, "no-route");
					return;
				}

				frame.Route = again;
				frame.RouteStep = 0;
			}

			var step = frame.Route[frame.RouteStep];
			if (!Give(step.Action, null, frame, intended))
			{
				step.Data.failures++;
				var again = FindRoute(m_Scene, frame.RouteTarget);
				if (again == null)
				{
					EndFrame(FlowResult.Blocked, "no-route");
					return;
				}

				frame.Route = again;
				frame.RouteStep = 0;
				return;
			}

			frame.RouteStep++;
		}
	}
}
