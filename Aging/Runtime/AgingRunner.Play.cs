using System;
using System.Collections.Generic;

namespace Dexc.Aging
{
	public sealed partial class AgingRunner<TContext>
	{
		/// <summary>Who may give an operation. One at a time.</summary>
		internal enum Owner
		{
			None,
			Flow,
			Resolve,
			Agent,
			Human,
			Explore,
		}

		internal enum FlowResult
		{
			Success,

			/// <summary>Its scenes ended and the boundary was not seen, or what it needs to go on no longer holds.</summary>
			NotReached,

			/// <summary>A limit was reached, no row applied, or its first scene could not be reached.</summary>
			Blocked,

			/// <summary>The boundary could not be tied to its own operation, or the result of an operation stayed open.</summary>
			Indeterminate,
		}

		internal enum OperationResult
		{
			Issued,
			Accepted,
			Processing,
			NoReaction,
			NotRunnable,
			Indeterminate,
		}

		/// <summary>One flow that is running: a flow of the definitions, a resolve flow for an interruption, or a route between scenes.</summary>
		private sealed class Frame
		{
			public string Name;
			public FlowInfo Flow;
			public AgingResolveFlow<TContext> Resolve;
			public SceneRef ResolveScene;
			public List<Transition> Route;
			public int RouteStep;
			public SceneRef RouteTarget;
			public AgingRule<TContext>[] Rules;
			public bool UsesShortcut;
			public float Started;
			public float LimitSeconds;
			public int LimitOperations;
			public int Operations;
			public float LastIssued = float.MinValue;
			public bool BoundarySeen;
			public bool BoundaryAttributed;
			public Pending Suspended;
			public readonly AgingVariables Variables = new AgingVariables();

			public bool IsResolve => Resolve != null;
		}

		/// <summary>An operation that was given and whose result is not known yet.</summary>
		private sealed class Pending
		{
			public string Name;
			public AgingAction<TContext> Action;
			public AgingReaction<TContext> Expects;
			public Frame Frame;
			public float Issued;
			public string KeyBefore;
			public SceneRef SceneBefore;
			public string Condition;
			public bool Held;
			public bool Intended = true;
			public bool Processing;

			/// <summary>It was open when its flow was interrupted. It is not given again; if it stays open the flow ends undecided.</summary>
			public bool Resumed;

			public bool ReactionSeen;
			public AgingCommandCall Call;
			public IAgingCondition<TContext> Until;
			public float Seconds;
			public readonly List<string> Boundaries = new List<string>();
		}

		private readonly List<Frame> m_Frames = new List<Frame>();
		private readonly Dictionary<string, int> m_NoReactions = new Dictionary<string, int>();
		private readonly Dictionary<string, float> m_Detected = new Dictionary<string, float>();
		private readonly Dictionary<string, int> m_Tries = new Dictionary<string, int>();
		private Pending m_Pending;
		private Owner m_Owner = Owner.None;
		private bool m_Paused;
		private bool m_ShortcutsOn = true;
		private bool m_Touched;
		private float m_LastPick = float.MinValue;
		private float m_LastIssue = float.MinValue;
		private float m_LastShot = float.MinValue;
		private int m_Detections;
		private int m_Shots;

		/// <summary>For a test: gives a UI operation in place of the pointer. Returns whether it could.</summary>
		internal Func<AgingUIAction, AgingUIElement, string, bool> TestGive { get; set; }

		private Frame Top => m_Frames.Count > 0 ? m_Frames[m_Frames.Count - 1] : null;

		internal Owner Control => m_Owner;

		private void SetOwner(Owner owner)
		{
			if (owner == m_Owner)
				return;
			m_Recorder.Write("control", "from", m_Owner, "to", owner);
			m_Owner = owner;
		}

		private void SyncOwner()
		{
			if (m_Owner == Owner.Human || m_Inquiry != null)
				return;
			var top = Top;
			SetOwner(top == null ? Owner.None : top.IsResolve ? Owner.Resolve : Owner.Flow);
		}

		// ---- the result of the operation that was given

		private void NoteBoundary(BoundaryState state, bool attributed)
		{
			m_Pending?.Boundaries.Add(state.Name);
			foreach (var frame in m_Frames)
			{
				if (frame.Flow == null || frame.Flow.Boundary != state.Boundary)
					continue;
				frame.BoundarySeen = true;
				frame.BoundaryAttributed |= attributed && frame == Top;
			}
		}

		/// <summary>
		/// A boundary is taken as brought about by the running flow when it is seen between one of the flow's operations
		/// and that operation's result, or just after. One that happens by itself is never taken so.
		/// </summary>
		private bool IsAttributed(BoundaryState state)
		{
			var top = Top;
			if (state.Boundary.IsAutonomous || top == null || top.Flow == null || top.Flow.Boundary != state.Boundary)
				return false;
			return (m_Pending != null && m_Pending.Frame == top) || m_Now - top.LastIssued <= Settings.ReactionSeconds;
		}

		private void UpdatePending()
		{
			var pending = m_Pending;
			if (pending == null)
				return;
			var waited = m_Now - pending.Issued;
			if (pending.Until != null)
			{
				if (pending.Until.Holds(m_Context) || waited >= pending.Seconds)
					Settle(OperationResult.Accepted);
				return;
			}

			if (pending.Call != null)
			{
				if (pending.Call.IsDone)
					Settle(pending.Call.Succeeded ? OperationResult.Accepted : OperationResult.NoReaction, pending.Call.Failure);
				return;
			}

			var seen = IsReactionSeen(pending);
			if (pending.Held)
			{
				// Kept until another operation is picked. Only the first sight of its reaction is recorded.
				if (seen && !pending.ReactionSeen)
				{
					pending.ReactionSeen = true;
					Write(pending, OperationResult.Accepted, null);
				}

				return;
			}

			if (seen)
			{
				Settle(OperationResult.Accepted);
				return;
			}

			if (waited < Settings.ReactionSeconds)
				return;
			var busy = m_Busy > 0 || (m_Status == SceneStatus.Known && m_Scene.Kind == AgingSceneKind.NoInput);
			if (busy && !m_DialogNoticed && waited < Settings.ProcessingSeconds)
			{
				if (!pending.Processing)
				{
					pending.Processing = true;
					Write(pending, OperationResult.Processing, null);
				}

				return;
			}

			if (pending.Resumed)
			{
				Settle(OperationResult.Indeterminate);
				if (Top != null && Top == pending.Frame)
					EndFrame(FlowResult.Indeterminate, "operation-open");
				return;
			}

			Settle(OperationResult.NoReaction);
		}

		private bool IsReactionSeen(Pending pending)
		{
			if (pending.Expects == null)
				return m_Key != pending.KeyBefore;
			switch (pending.Expects.Kind)
			{
				case AgingReaction<TContext>.Type.SceneChanges:
					return m_Status == SceneStatus.Known && m_Scene != pending.SceneBefore;
				case AgingReaction<TContext>.Type.Changes:
					return m_Loaded.ReaderByValue.TryGetValue(pending.Expects.Change.Value, out var reader) && reader.Matches(pending.Expects.Change.Direction);
				case AgingReaction<TContext>.Type.Reaches:
					return m_Loaded.BoundaryByValue.TryGetValue(pending.Expects.Boundary, out var state) && state.Tick == m_Tick;
				default:
					return true;
			}
		}

		private void Write(Pending pending, OperationResult result, string note) =>
			m_Recorder.Write(
				"operation", "name", pending.Name, "result", result, "flow", pending.Frame?.Name, "condition", pending.Condition,
				"scene", pending.SceneBefore?.Name, "intended", pending.Intended, "shortcut", pending.Call != null, "note", note
			);

		/// <summary>Closes the operation that was given with its result, and keeps what it led to as a transition.</summary>
		private void Settle(OperationResult result, string note = null)
		{
			var pending = m_Pending;
			m_Pending = null;
			if (pending.Held)
				m_Pad.Release();
			if (!(pending.Held && pending.ReactionSeen && result == OperationResult.Accepted))
				Write(pending, result, note);
			AddTransition(pending, result);
			var streak = pending.KeyBefore + "\n" + pending.Name;
			if (result == OperationResult.NoReaction && !pending.Intended)
				m_Recorder.Write("intended-failure", "name", pending.Name);
			else if (result == OperationResult.NoReaction && !MayFail(pending.Action))
			{
				m_NoReactions.TryGetValue(streak, out var count);
				m_NoReactions[streak] = ++count;
				if (count >= Settings.Repeats)
				{
					m_NoReactions.Remove(streak);
					if (Detect("no-reaction", "operation", pending.Name))
						AskSelection("The operation " + pending.Name + " brought no reaction. Which operation should run here?");
				}
			}
			else if (result == OperationResult.Accepted)
				m_NoReactions.Remove(streak);
			if (pending.Intended && (result == OperationResult.Accepted || result == OperationResult.NoReaction))
				NoteExpectation(pending.Action, result == OperationResult.Accepted);
		}

		// ---- flows

		private void UpdateFrames()
		{
			var top = Top;
			if (top == null)
				return;
			if (top.Route != null)
			{
				if (m_Status == SceneStatus.Known && m_Scene == top.RouteTarget && m_Pending == null)
					EndFrame(FlowResult.Success, null);
				else if (m_Now - top.Started > top.LimitSeconds)
					EndFrame(FlowResult.Blocked, "limit");
				return;
			}

			if (top.IsResolve)
			{
				var left = m_Status != SceneStatus.Known || m_Scene != top.ResolveScene;
				if (left && m_Pending == null && m_Status != SceneStatus.NotReady)
					EndFrame(FlowResult.Success, null);
				else if (top.LimitSeconds > 0f && m_Now - top.Started > top.LimitSeconds)
					EndFrame(FlowResult.Blocked, "limit");
				return;
			}

			if (top.BoundarySeen && (m_Pending == null || m_Pending.Held))
				EndFrame(top.BoundaryAttributed ? FlowResult.Success : FlowResult.Indeterminate, null);
			else if (top.LimitSeconds > 0f && m_Now - top.Started > top.LimitSeconds)
				EndFrame(FlowResult.Blocked, "limit-seconds");
			else if (top.LimitOperations > 0 && top.Operations > top.LimitOperations)
				EndFrame(FlowResult.Blocked, "limit-operations");
			else if (top.Operations > 0 && m_Pending == null && m_Status == SceneStatus.Known && !IsAnySceneActive(top))
				EndFrame(FlowResult.NotReached, "scenes-ended");
		}

		private bool IsAnySceneActive(Frame frame)
		{
			foreach (var rule in frame.Rules)
			{
				if (rule.Scene != null && m_Loaded.SceneByDefinition.TryGetValue(rule.Scene, out var scene) && m_Active.Contains(scene))
					return true;
			}

			return false;
		}

		private bool Covers(Frame frame, SceneRef scene)
		{
			if (frame.IsResolve)
				return frame.ResolveScene == scene;
			if (frame.Route != null)
				return true;
			if (scene.Definition == null)
				return false;
			foreach (var rule in frame.Rules)
			{
				if (rule.Scene == scene.Definition)
					return true;
			}

			return false;
		}

		private void PushFlow(FlowInfo info)
		{
			var frame = new Frame
			{
				Name = info.Name,
				Flow = info,
				Started = m_Now,
				LimitSeconds = info.LimitSeconds * (m_Assignment?.Request.limitScale ?? 1f),
				LimitOperations = info.LimitOperations,
			};
			frame.UsesShortcut = info.Shortcut != null && m_ShortcutsOn && m_Assignment != null && m_Assignment.Shortcuts.Contains(info.Flow);
			frame.Rules = frame.UsesShortcut ? info.Shortcut : info.Rules;
			Push(frame, "flow");
			if (m_Status == SceneStatus.Known && !Covers(frame, m_Scene))
			{
				var start = m_Loaded.SceneByDefinition[info.Rules[0].Scene];
				var route = FindRoute(m_Scene, start);
				if (route != null)
					Push(new Frame { Name = "MoveTo:" + start.Name, Route = route, RouteTarget = start, Started = m_Now, LimitSeconds = Settings.WaitingSeconds * route.Count, Rules = Array.Empty<AgingRule<TContext>>() }, "route");
			}
		}

		private void Push(Frame frame, string kind)
		{
			m_Frames.Add(frame);
			m_Context.Flow = frame.Variables;
			m_Recorder.Write("flow", "phase", "start", "name", frame.Name, "type", kind, "shortcut", frame.UsesShortcut, "depth", m_Frames.Count, "scene", m_Scene?.Name);
			SyncOwner();
		}

		private void EndFrame(FlowResult result, string reason)
		{
			var frame = Top;
			m_Frames.RemoveAt(m_Frames.Count - 1);
			if (m_Pending != null && m_Pending.Frame == frame)
			{
				if (m_Pending.Held)
					Settle(OperationResult.Accepted, "ended-with-flow");
				else
					Settle(OperationResult.Indeterminate, "flow-ended");
			}

			m_Pad.Release();
			m_Recorder.Write("flow", "phase", "end", "name", frame.Name, "result", result, "reason", reason, "seconds", Math.Round(m_Now - frame.Started, 2), "operations", frame.Operations);
			Shot("flow-end");
			m_Context.Flow = Top != null ? Top.Variables : new AgingVariables();
			if (frame.Flow != null)
				NoteFlowResult(frame, result);
			else if (frame.IsResolve && result != FlowResult.Success)
				Detect("flow-failures", "flow", frame.Name, "result", result);
			else if (frame.Route != null && result != FlowResult.Success && Top != null && Top.Flow != null)
			{
				// The first scene of the flow could not be reached.
				EndFrame(FlowResult.Blocked, "no-route");
				return;
			}

			var below = Top;
			if (frame.IsResolve && below != null && below.Flow != null)
				Reevaluate(below);
			SyncOwner();
		}

		private void NoteFlowResult(Frame frame, FlowResult result)
		{
			var flow = frame.Flow.Flow;
			m_Context.SetSeconds(flow, 0f);
			if (result == FlowResult.Success)
			{
				m_Context.SetFailures(flow, 0);
				NoteExpectation(AgingAction<TContext>.Run(flow), true);
				return;
			}

			var failures = m_Context.Failures(flow) + 1;
			m_Context.SetFailures(flow, failures);
			var action = AgingAction<TContext>.Run(flow);
			NoteExpectation(action, false);
			if (MayFail(action) || failures < Settings.Repeats)
				return;
			Detect(result == FlowResult.Indeterminate ? "indeterminate" : "flow-failures", "flow", frame.Name, "result", result, "count", failures);
		}

		/// <summary>After an interruption, whether the flow it interrupted can go on.</summary>
		private void Reevaluate(Frame frame)
		{
			var suspended = frame.Suspended;
			frame.Suspended = null;
			if (frame.BoundarySeen)
			{
				var own = suspended != null && suspended.Expects != null && suspended.Expects.Kind == AgingReaction<TContext>.Type.Reaches && suspended.Expects.Boundary == frame.Flow.Boundary;
				m_Recorder.Write("reevaluate", "flow", frame.Name, "outcome", "boundary-seen", "own", own);
				EndFrame(own ? FlowResult.Success : FlowResult.Indeterminate, "boundary-during-interruption");
				return;
			}

			if (!IsAnySceneActive(frame) && m_Status == SceneStatus.Known)
			{
				m_Recorder.Write("reevaluate", "flow", frame.Name, "outcome", "scenes-ended");
				EndFrame(FlowResult.NotReached, "scenes-ended-during-interruption");
				return;
			}

			if (!frame.UsesShortcut && frame.Operations == 0 && !frame.Flow.Flow.Requires(m_Context))
			{
				m_Recorder.Write("reevaluate", "flow", frame.Name, "outcome", "requirement-lost");
				EndFrame(FlowResult.NotReached, "requirement-lost");
				return;
			}

			if (suspended != null)
			{
				// Not given again: it is waited for from here, and the flow ends undecided if it stays open.
				suspended.Resumed = true;
				suspended.Issued = m_Now;
				m_Pending = suspended;
			}

			m_Recorder.Write("reevaluate", "flow", frame.Name, "outcome", "continues", "open", suspended?.Name);
		}

		/// <summary>
		/// An interruption: a known scene the running flow has no rows for takes input. The flow loses control, what it
		/// held is let go, and the resolve flow of the scene gets control.
		/// </summary>
		private void CheckInterruption()
		{
			var top = Top;
			if (top == null || m_Status != SceneStatus.Known || m_Inquiry != null || Covers(top, m_Scene))
				return;
			if (m_Scene.Kind == AgingSceneKind.NoInput)
			{
				// Nobody can do anything in it, so there is nothing to resolve: what was held is let go, and it is waited out.
				if (m_Pending != null && m_Pending.Held)
					Settle(OperationResult.Accepted, "scene-left");
				return;
			}

			var resolve = FindResolve(m_Scene);
			if (resolve == null)
			{
				if (Detect("unknown-scene", "reason", "no-resolve-flow", "flow", top.Name))
					AskSelection("The scene " + m_Scene.Name + " has no resolve flow. Which operation should run here?");
				return;
			}

			if (m_Frames.Count >= Settings.Depth)
			{
				EndFrame(FlowResult.Blocked, "depth");
				return;
			}

			m_Pad.Release();
			if (m_Pending != null)
			{
				if (m_Pending.Held)
					Settle(OperationResult.Accepted, "interrupted");
				else if (m_Pending.Frame == top)
				{
					top.Suspended = m_Pending;
					m_Pending = null;
				}
			}

			m_DialogNoticed = false;
			m_Recorder.Write("interrupt", "scene", m_Scene.Name, "flow", top.Name, "by", m_Loaded.Name(resolve));
			PushResolve(resolve, m_Scene);
		}

		private void PushResolve(AgingResolveFlow<TContext> resolve, SceneRef scene) =>
			Push(new Frame { Name = m_Loaded.Name(resolve), Resolve = resolve, ResolveScene = scene, Rules = resolve.Rules, Started = m_Now, LimitSeconds = resolve.LimitSeconds }, "resolve");

		private AgingResolveFlow<TContext> FindResolve(SceneRef scene)
		{
			if (scene.Definition != null && m_Loaded.ResolveByScene.TryGetValue(scene.Definition, out var own) && !m_Disabled.Contains(own))
				return own;
			return scene.Dialog.HasValue && m_Loaded.ResolveByDialog.TryGetValue(scene.Dialog.Value, out var byKind) && !m_Disabled.Contains(byKind) ? byKind : null;
		}

		// ---- picking

		private bool IsTimeToPick()
		{
			if (m_Paused || m_Inquiry != null || (m_Pending != null && !m_Pending.Held))
				return false;
			var waited = m_Now - m_SceneSince;
			switch (m_Status)
			{
				case SceneStatus.Unknown:
					if (m_Now - m_KeySince >= Settings.StableSeconds && Detect("unknown-scene", "reason", "none-accepting"))
						AskSelection("No known scene takes input. Which operation should run here?");
					return false;
				case SceneStatus.Duplicate:
					var names = new List<string>();
					foreach (var scene in m_AcceptingAll)
						names.Add(scene.Name);
					Detect("duplicate-scene", "scenes", names);
					return false;
				case SceneStatus.NotReady:
					if (waited > Settings.WaitingSeconds)
						Detect("not-ready", "reason", "guaranteed-operation-cannot-run");
					return false;
			}

			switch (m_Scene.Kind)
			{
				case AgingSceneKind.NoInput:
					if (waited > Settings.WaitingSeconds && m_Busy == 0)
						Detect("not-ready", "reason", "scene-does-not-end", "scene", m_Scene.Name);
					return false;
				case AgingSceneKind.InputWait:
					if (m_Now - m_KeySince < Math.Max(Settings.StableSeconds, m_Context.Number(AgingCommon.ReactionDelay)))
						return false;
					break;
				default:
					if (!m_SituationChanged && m_Now - m_LastPick < Settings.RealTimeInterval)
						return false;
					break;
			}

			return m_Now - m_LastIssue >= m_Context.Number(AgingCommon.InputInterval);
		}

		private void Pick()
		{
			if (m_Scene.Kind == AgingSceneKind.InputWait && m_UITime != m_Now)
			{
				// The elements are listed again right before picking, so that the target is what is on the screen now.
				CollectUI();
				TellScene();
				var key = BuildKey();
				if (key != m_Key || m_Status != SceneStatus.Known)
				{
					m_Key = key;
					m_KeySince = m_Now;
					return;
				}
			}

			m_LastPick = m_Now;
			var intended = DrawRates();
			var top = Top;
			if (top == null)
			{
				if (m_Assignment != null)
					PickFlow();
				return;
			}

			if (top.Flow != null)
				m_Context.SetSeconds(top.Flow.Flow, m_Now - top.Started);
			if (top.Route != null)
			{
				StepRoute(top, intended);
				return;
			}

			foreach (var rule in top.Rules)
			{
				if (rule.Scene != null && rule.Scene != m_Scene.Definition)
					continue;
				if (rule.Condition != null && !rule.Condition.Holds(m_Context))
					continue;
				if (rule.Action == null)
				{
					if (AskJudgment(rule, top))
						return;
					continue;
				}

				var action = Constrain(rule.Action, top, out var stop);
				if (stop)
					return;
				if (action == null)
					continue;
				if (Give(action, rule.Condition, top, intended))
					return;
			}

			if (top.IsResolve)
			{
				if (Detect("no-reaction", "reason", "no-row", "flow", top.Name))
					AskSelection("The resolve flow " + top.Name + " has no row that applies. Which operation should run here?");
			}
			else if (m_Pending == null || !m_Pending.Held)
				EndFrame(FlowResult.Blocked, "no-row");
		}

		/// <summary>The strategy of the goal picks the next flow: the first row whose condition holds and whose flow can start.</summary>
		private void PickFlow()
		{
			foreach (var rule in m_Assignment.Strategy.Rules)
			{
				if (rule.Condition != null && !rule.Condition.Holds(m_Context))
					continue;
				if (rule.Action == null)
				{
					if (AskJudgment(rule, null))
						return;
					continue;
				}

				if (TryStart(rule.Action))
					return;
			}

			if (m_Assignment.Request.explore && Explore())
				return;
			if (Detect("no-flow", "strategy", m_Assignment.Request.strategy) && m_Assignment.Request.explore)
				AskSelection("No flow applies and nothing is left to try. Which operation should run here?");
		}

		private bool TryStart(AgingAction<TContext> action)
		{
			if (action.Kind != AgingAction<TContext>.Type.Flow || !m_Loaded.Flows.TryGetValue((IAgingFlow<TContext>)action.Target, out var info))
				return false;
			if (m_Disabled.Contains(info.Flow) || m_Context.Failures(info.Flow) > m_Assignment.Strategy.Retries || !info.Flow.Requires(m_Context))
				return false;
			PushFlow(info);
			return true;
		}

		/// <summary>
		/// Applies the constraints in their order: forbidden, needs approval, then guidance.
		/// </summary>
		/// <param name="stop">Picking stops for now: a person is being asked to approve.</param>
		/// <returns>The action to give, which a guidance may have replaced. Null when it must not be given.</returns>
		private AgingAction<TContext> Constrain(AgingAction<TContext> action, Frame frame, out bool stop)
		{
			stop = false;
			foreach (var restriction in m_Loaded.Restrictions)
			{
				if (m_Disabled.Contains(restriction) || !Contains(restriction.Covers, action))
					continue;
				if (restriction.Kind == AgingRestrictionKind.Forbidden)
				{
					m_Recorder.Write("operation", "name", NameOf(action), "result", OperationResult.NotRunnable, "note", "forbidden", "flow", frame?.Name);
					return null;
				}

				if (m_Approved.Contains(ApprovalKey(action)))
					continue;
				stop = AskApproval(action, frame);
				return null;
			}

			foreach (var guidance in m_Loaded.Guidances)
			{
				if (m_Disabled.Contains(guidance) || !guidance.IsActive.Holds(m_Context) || Contains(guidance.Accepts, action))
					continue;
				foreach (var accepted in guidance.Accepts)
				{
					if (!CanRun(accepted) || IsForbidden(accepted))
						continue;
					m_Recorder.Write("guided", "from", NameOf(action), "to", NameOf(accepted), "guidance", m_Loaded.Name(guidance));
					return accepted;
				}

				return null;
			}

			return action;
		}

		private bool IsForbidden(AgingAction<TContext> action)
		{
			foreach (var restriction in m_Loaded.Restrictions)
			{
				if (restriction.Kind == AgingRestrictionKind.Forbidden && !m_Disabled.Contains(restriction) && Contains(restriction.Covers, action))
					return true;
			}

			return false;
		}

		private static bool Contains(AgingAction<TContext>[] actions, AgingAction<TContext> action)
		{
			foreach (var other in actions)
			{
				if (other.Kind == action.Kind && other.Target == action.Target)
					return true;
			}

			return false;
		}

		private bool MayFail(AgingAction<TContext> action) => m_Assignment != null && Contains(m_Assignment.Policy.MayFail, action);

		private string NameOf(AgingAction<TContext> action)
		{
			switch (action.Kind)
			{
				case AgingAction<TContext>.Type.Command:
					return "Command:" + ((AgingCommandCall)action.Target).Command.GetType().Name;
				case AgingAction<TContext>.Type.Wait:
					return "Wait:" + action.Target;
				default:
					return m_Loaded.Name(action.Target);
			}
		}

		/// <summary>Gives the action to the game. Checks once more, right before, that it can still run on what is there now.</summary>
		/// <returns>False when it could not be given, so that the next row is tried.</returns>
		private bool Give(AgingAction<TContext> action, IAgingCondition<TContext> condition, Frame frame, bool intended)
		{
			var name = NameOf(action);
			if (action.Kind == AgingAction<TContext>.Type.Flow)
			{
				if (!m_Loaded.Flows.TryGetValue((IAgingFlow<TContext>)action.Target, out var child) || m_Frames.Count >= Settings.Depth)
					return false;
				PushFlow(child);
				return true;
			}

			if (m_Pending != null && m_Pending.Held)
			{
				if (m_Pending.Action.Kind == action.Kind && m_Pending.Action.Target == action.Target)
					return true;
				Settle(OperationResult.Accepted, "replaced");
			}

			if (!CanRun(action))
			{
				m_Recorder.Write("operation", "name", name, "result", OperationResult.NotRunnable, "flow", frame?.Name, "condition", condition?.ToString());
				return false;
			}

			var pending = new Pending
			{
				Name = name,
				Action = action,
				Frame = frame,
				Issued = m_Now,
				KeyBefore = m_Key,
				SceneBefore = m_Scene,
				Condition = condition?.ToString(),
				Intended = intended,
			};
			switch (action.Kind)
			{
				case AgingAction<TContext>.Type.Operation:
					var operation = (AgingOperation<TContext>)action.Target;
					pending.Expects = operation.Expects;
					foreach (var input in operation.Inputs)
						pending.Held |= input.IsHeld;
					m_Pad.Start(operation, m_Context);
					break;
				case AgingAction<TContext>.Type.Element:
					var rule = m_Loaded.ElementByRule[(IAgingElement<TContext>)action.Target];
					pending.Expects = rule.Expects;
					if (!GiveUI(rule.Action, m_Matched[rule.Rule], rule.Action == AgingUIAction.Press ? null : rule.Rule.Value(m_Context)))
					{
						m_Recorder.Write("operation", "name", name, "result", OperationResult.NotRunnable, "note", "no-position", "flow", frame?.Name);
						return false;
					}

					break;
				case AgingAction<TContext>.Type.Command:
					if (frame == null || !frame.UsesShortcut)
					{
						m_Recorder.Write("operation", "name", name, "result", OperationResult.NotRunnable, "note", "command-outside-shortcut", "flow", frame?.Name);
						return false;
					}

					pending.Call = (AgingCommandCall)action.Target;
					m_Touched = true;
					pending.Call.Start();
					break;
				case AgingAction<TContext>.Type.Wait:
					pending.Until = (IAgingCondition<TContext>)action.Target;
					pending.Seconds = action.Seconds;
					break;
			}

			m_Pending = pending;
			m_LastIssue = m_Now;
			if (frame != null)
			{
				frame.Operations++;
				frame.LastIssued = m_Now;
			}

			Count(m_Tries, m_Key + "\n" + name);
			Write(pending, OperationResult.Issued, null);
			return true;
		}

		private bool GiveUI(AgingUIAction action, AgingUIElement element, string value)
		{
			if (TestGive != null)
				return TestGive(action, element, value);
			if (!AgingUIAccess.TryScreenPoint(element.Target, out var point))
				return false;
			m_Pointer.Press(point);
			switch (action)
			{
				case AgingUIAction.Enter:
					// The characters do not go through the Input System: the field does not read them from a device.
					m_Recorder.Write("text-entry", "text", value);
					return AgingUIAccess.Enter(element.Target, value);
				case AgingUIAction.Select:
					m_Recorder.Write("text-entry", "item", value);
					return AgingUIAccess.Select(element.Target, value);
				default:
					return true;
			}
		}

		private static void Count(Dictionary<string, int> counts, string key)
		{
			counts.TryGetValue(key, out var count);
			counts[key] = count + 1;
		}

		/// <summary>The runner itself tries what the definitions say can be done here and has been tried least.</summary>
		private bool Explore()
		{
			AgingAction<TContext> best = null;
			var fewest = int.MaxValue;
			foreach (var rule in m_Matched.Keys)
			{
				var action = AgingAction<TContext>.Do(rule);
				if (IsForbidden(action) || NeedsApproval(action))
					continue;
				m_Tries.TryGetValue(m_Key + "\n" + NameOf(action), out var tries);
				if (tries >= fewest)
					continue;
				fewest = tries;
				best = action;
			}

			if (best == null || fewest > 0)
				return false;
			SetOwner(Owner.Explore);
			return Give(best, null, null, true);
		}

		private bool NeedsApproval(AgingAction<TContext> action)
		{
			foreach (var restriction in m_Loaded.Restrictions)
			{
				if (restriction.Kind == AgingRestrictionKind.NeedsApproval && Contains(restriction.Covers, action))
					return true;
			}

			return false;
		}

		// ---- detections and evidence

		/// <summary>Records that the next step cannot be decided, or that something is not as expected, with what was observed.</summary>
		/// <returns>False when the same was detected for the same key a moment ago and is not recorded again.</returns>
		private bool Detect(string item, params object[] pairs)
		{
			var mark = item + "\n" + m_Key;
			if (m_Detected.TryGetValue(mark, out var last) && m_Now - last < Settings.WaitingSeconds)
				return false;
			m_Detected[mark] = m_Now;
			m_Detections++;
			var values = new Dictionary<string, object>();
			foreach (var reader in m_Loaded.Readers)
				values[reader.Definition.Name] = reader.Text;
			var elements = new List<object>();
			foreach (var element in m_UI.Elements)
				elements.Add(new Dictionary<string, object> { ["role"] = element.Role, ["text"] = element.Text, ["value"] = element.Value, ["enabled"] = element.IsEnabled, ["event"] = element.EventName });
			var all = new List<object>
			{
				"item", item, "key", m_Key, "scene", m_Scene?.Name, "status", m_Status, "flow", Top?.Name,
				"goal", m_Assignment?.Request.strategy, "policy", m_Assignment?.Request.policy, "values", values, "elements", elements,
			};
			all.AddRange(pairs);
			m_Recorder.Write("detect", all.ToArray());
			Shot("detect");
			return true;
		}

		/// <summary>Takes a screenshot into the folder of the record, with the values read at that moment beside it.</summary>
		private void Shot(string reason)
		{
			if (m_Recorder.Folder == null || UnityEngine.Application.isBatchMode || m_Now - m_LastShot < 1f)
				return;
			m_LastShot = m_Now;
			var file = "shot-" + (++m_Shots).ToString("D5") + ".png";
			UnityEngine.ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(m_Recorder.Folder, file));
			var values = new Dictionary<string, object>();
			foreach (var reader in m_Loaded.Readers)
				values[reader.Definition.Name] = reader.Text;
			m_Recorder.Write("shot", "file", file, "reason", reason, "key", m_Key, "scene", m_Scene?.Name, "values", values);
		}
	}
}
