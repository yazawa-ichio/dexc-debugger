using System;
using System.Collections.Generic;
using System.Text;

namespace Dexc.Aging
{
	public sealed partial class AgingRunner<TContext>
	{
		/// <summary>A scene as the runner tells it: one written with conditions, one that is a UI root, or a dialog known only by its kind.</summary>
		internal sealed class SceneRef
		{
			public string Name;
			public IAgingScene<TContext> Code;
			public AgingUIScene<TContext> UI;
			public DebugDialogKind? Dialog;
			public AgingSceneKind Kind;
			public AgingAction<TContext>[] Guaranteed;

			/// <summary>The object rows name it by. Null for a dialog known only by its kind.</summary>
			public object Definition => (object)Code ?? UI;
		}

		private sealed class FlowInfo
		{
			public string Name;
			public IAgingFlow<TContext> Flow;
			public AgingBoundary<TContext> Boundary;
			public AgingRule<TContext>[] Rules;
			public AgingRule<TContext>[] Shortcut;
			public float LimitSeconds;
			public int LimitOperations;
		}

		private sealed class ElementInfo
		{
			public string Name;
			public IAgingElement<TContext> Rule;
			public AgingUIAction Action;
			public AgingReaction<TContext> Expects;
			public bool TakesEffectTwice;
		}

		private sealed class BoundaryState
		{
			public string Name;
			public AgingBoundary<TContext> Boundary;

			/// <summary>The tick it was last observed on.</summary>
			public long Tick = -1;

			public int Count;
		}

		/// <summary>One set of definitions with its declarations read, checked, and laid out for the runner to use.</summary>
		private sealed class Loaded
		{
			public readonly AgingSet<TContext> Set;
			public readonly List<AgingReader<TContext>> Readers = new List<AgingReader<TContext>>();
			public readonly Dictionary<object, AgingReader<TContext>> ReaderByValue = new Dictionary<object, AgingReader<TContext>>();
			public readonly List<SceneRef> Scenes = new List<SceneRef>();
			public readonly Dictionary<object, SceneRef> SceneByDefinition = new Dictionary<object, SceneRef>();
			public readonly Dictionary<DebugDialogKind, SceneRef> DialogScenes = new Dictionary<DebugDialogKind, SceneRef>();
			public readonly List<BoundaryState> Boundaries = new List<BoundaryState>();
			public readonly Dictionary<AgingBoundary<TContext>, BoundaryState> BoundaryByValue = new Dictionary<AgingBoundary<TContext>, BoundaryState>();
			public readonly List<ElementInfo> Elements = new List<ElementInfo>();
			public readonly Dictionary<IAgingElement<TContext>, ElementInfo> ElementByRule = new Dictionary<IAgingElement<TContext>, ElementInfo>();
			public readonly Dictionary<IAgingFlow<TContext>, FlowInfo> Flows = new Dictionary<IAgingFlow<TContext>, FlowInfo>();
			public readonly Dictionary<object, AgingResolveFlow<TContext>> ResolveByScene = new Dictionary<object, AgingResolveFlow<TContext>>();
			public readonly Dictionary<DebugDialogKind, AgingResolveFlow<TContext>> ResolveByDialog = new Dictionary<DebugDialogKind, AgingResolveFlow<TContext>>();
			public readonly List<AgingGuidance<TContext>> Guidances = new List<AgingGuidance<TContext>>();
			public readonly List<AgingRestriction<TContext>> Restrictions = new List<AgingRestriction<TContext>>();
			public readonly Dictionary<string, AgingDefinition> ByName = new Dictionary<string, AgingDefinition>();

			/// <exception cref="InvalidOperationException">A declaration breaks a rule of the design.</exception>
			public Loaded(AgingSet<TContext> set, TContext context)
			{
				Set = set;
				foreach (var kind in (DebugDialogKind[])Enum.GetValues(typeof(DebugDialogKind)))
					DialogScenes[kind] = new SceneRef { Name = "Dialog:" + kind, Dialog = kind, Kind = AgingSceneKind.InputWait, Guaranteed = Array.Empty<AgingAction<TContext>>() };
				foreach (var definition in set.Definitions)
				{
					ByName[definition.Name] = definition;
					switch (definition.Kind)
					{
						case AgingKind.Value:
							var reader = AgingReader<TContext>.Create(definition);
							Readers.Add(reader);
							ReaderByValue[definition.Value] = reader;
							break;
						case AgingKind.Scene:
							var code = (IAgingScene<TContext>)definition.Value;
							AddScene(new SceneRef { Name = definition.Name, Code = code, Kind = code.Kind, Guaranteed = code.Guaranteed ?? Array.Empty<AgingAction<TContext>>() });
							break;
						case AgingKind.UIScene:
							AddScene(new SceneRef
							{
								Name = definition.Name,
								UI = (AgingUIScene<TContext>)definition.Value,
								Kind = AgingSceneKind.InputWait,
								Guaranteed = Array.Empty<AgingAction<TContext>>(),
							});
							break;
						case AgingKind.Boundary:
							var boundary = new BoundaryState { Name = definition.Name, Boundary = (AgingBoundary<TContext>)definition.Value };
							Boundaries.Add(boundary);
							BoundaryByValue[boundary.Boundary] = boundary;
							break;
						case AgingKind.Element:
							var rule = (IAgingElement<TContext>)definition.Value;
							var element = new ElementInfo { Name = definition.Name, Rule = rule, Action = rule.Action, Expects = rule.Expects, TakesEffectTwice = rule.TakesEffectTwice };
							Elements.Add(element);
							ElementByRule[rule] = element;
							break;
						case AgingKind.Flow:
							var flow = (IAgingFlow<TContext>)definition.Value;
							Flows[flow] = new FlowInfo
							{
								Name = definition.Name,
								Flow = flow,
								Boundary = flow.Boundary,
								Rules = flow.Rules,
								Shortcut = flow.Shortcut,
								LimitSeconds = flow.LimitSeconds,
								LimitOperations = flow.LimitOperations,
							};
							break;
						case AgingKind.ResolveFlow:
							var resolve = (AgingResolveFlow<TContext>)definition.Value;
							if (resolve.Dialog.HasValue)
							{
								if (ResolveByDialog.ContainsKey(resolve.Dialog.Value))
									throw new InvalidOperationException("Two resolve flows are for the dialog kind " + resolve.Dialog.Value + ": " + definition.Name);
								ResolveByDialog[resolve.Dialog.Value] = resolve;
							}
							else
							{
								if (ResolveByScene.ContainsKey(resolve.Scene))
									throw new InvalidOperationException("Two resolve flows are for one scene: " + definition.Name);
								ResolveByScene[resolve.Scene] = resolve;
							}

							break;
						case AgingKind.Guidance:
							Guidances.Add((AgingGuidance<TContext>)definition.Value);
							break;
						case AgingKind.Restriction:
							Restrictions.Add((AgingRestriction<TContext>)definition.Value);
							break;
					}
				}

				Check();
			}

			public string Name(object value) => value == null ? null : Set.Find(value)?.Name ?? value.ToString();

			private void AddScene(SceneRef scene)
			{
				if (scene.Code != null && scene.Kind != AgingSceneKind.NoInput && scene.Guaranteed.Length == 0)
					throw new InvalidOperationException("The scene " + scene.Name + " takes input and declares no operation that can always run.");
				Scenes.Add(scene);
				SceneByDefinition[scene.Definition] = scene;
			}

			private void Check()
			{
				var owner = new Dictionary<AgingOperation<TContext>, object>();
				foreach (var flow in Flows.Values)
				{
					if (flow.Boundary == null || !BoundaryByValue.ContainsKey(flow.Boundary))
						throw new InvalidOperationException("The flow " + flow.Name + " names a boundary that is not a definition.");
					if (flow.Rules == null || flow.Rules.Length == 0 || flow.Rules[0].Scene == null)
						throw new InvalidOperationException("The flow " + flow.Name + " needs rows, and a scene on the first.");
					CheckRows(flow.Name, flow.Rules, owner);
					if (flow.Shortcut != null)
						CheckRows(flow.Name, flow.Shortcut, owner);
					foreach (var rule in flow.Rules)
					{
						if (rule.Action == null || rule.Action.Kind != AgingAction<TContext>.Type.Flow)
							continue;
						if (!Flows.TryGetValue((IAgingFlow<TContext>)rule.Action.Target, out var child))
							throw new InvalidOperationException("The flow " + flow.Name + " runs a flow that is not a definition.");
						foreach (var row in child.Rules)
						{
							if (row.Scene != null && Array.FindIndex(flow.Rules, own => own.Scene == row.Scene) < 0)
								throw new InvalidOperationException("The child flow " + child.Name + " passes a scene its parent " + flow.Name + " does not.");
						}
					}
				}

				foreach (var resolve in ResolveByScene)
				{
					if (!SceneByDefinition.ContainsKey(resolve.Key))
						throw new InvalidOperationException("The resolve flow " + Name(resolve.Value) + " is for a scene that is not a definition.");
					CheckRows(Name(resolve.Value), resolve.Value.Rules, owner);
				}
			}

			private void CheckRows(string name, AgingRule<TContext>[] rules, Dictionary<AgingOperation<TContext>, object> owner)
			{
				foreach (var rule in rules)
				{
					if (rule.Scene != null && !SceneByDefinition.ContainsKey(rule.Scene))
						throw new InvalidOperationException(name + " has a row for a scene that is not a definition.");
					if (rule.Action == null || rule.Action.Kind != AgingAction<TContext>.Type.Operation || rule.Scene == null)
						continue;
					var operation = (AgingOperation<TContext>)rule.Action.Target;
					if (owner.TryGetValue(operation, out var scene) && scene != rule.Scene)
						throw new InvalidOperationException("The operation " + Name(operation) + " is in rows of two scenes. It belongs to one.");
					owner[operation] = rule.Scene;
				}
			}
		}

		private enum SceneStatus
		{
			/// <summary>One scene takes input and is ready.</summary>
			Known,

			/// <summary>No scene takes input.</summary>
			Unknown,

			/// <summary>Two or more scenes take input.</summary>
			Duplicate,

			/// <summary>One scene takes input, and an operation it says can always run cannot yet.</summary>
			NotReady,
		}

		private readonly AgingUIList m_UI = new AgingUIList();
		private readonly Dictionary<IAgingElement<TContext>, AgingUIElement> m_Matched = new Dictionary<IAgingElement<TContext>, AgingUIElement>();
		private readonly List<AgingUIElement> m_Undefined = new List<AgingUIElement>();
		private readonly List<SceneRef> m_Active = new List<SceneRef>();
		private readonly List<SceneRef> m_AcceptingAll = new List<SceneRef>();
		private readonly List<string> m_KeyParts = new List<string>();
		private readonly StringBuilder m_KeyBuilder = new StringBuilder();
		private readonly HashSet<object> m_Disabled = new HashSet<object>();
		private const float ShotIntervalSeconds = 60f;

		private readonly HashSet<string> m_SeenKeys = new HashSet<string>();
		private bool m_Notified;
		private bool m_UIDirty = true;
		private bool m_DialogNoticed;
		private int m_Busy;
		private float m_UITime = float.MinValue;
		private SceneStatus m_Status = SceneStatus.Unknown;
		private SceneRef m_Scene;
		private string m_Key = string.Empty;
		private float m_KeySince;
		private float m_SceneSince;
		private bool m_SituationChanged;

		/// <summary>The scene that takes input. Null unless exactly one does.</summary>
		internal SceneRef Scene => m_Scene;

		/// <summary>The structure key of what is observed: the scenes and what can be done in them.</summary>
		internal string Key => m_Key;

		private void Observe()
		{
			foreach (var reader in m_Loaded.Readers)
			{
				reader.Read(m_Context);
				if (reader.Changed && !reader.ChangesOverTime)
					m_Recorder.Write("value", "name", reader.Definition.Name, "value", reader.Text);
			}

			if (m_UIDirty || (!m_Notified && m_Now - m_UITime >= Settings.UIInterval))
				CollectUI();
			TellScene();
			var key = BuildKey();
			m_SituationChanged = key != m_Key;
			if (m_SituationChanged)
			{
				m_Key = key;
				m_KeySince = m_Now;
				// The first sight of a situation is kept as a picture, to be checked against what was read.
				if (m_SeenKeys.Add(key))
					Shot("first-sight");
			}
			else if (m_Now - m_LastShot >= ShotIntervalSeconds)
				Shot("interval");
		}

		/// <summary>Lists the UI and finds the element of each rule. Done when the UI changed and before picking, not every frame.</summary>
		private void CollectUI()
		{
			m_UIDirty = false;
			m_UITime = m_Now;
			m_UI.Clear();
			if (UISource != null)
				UISource.Collect(m_UI);
			else
				AgingUIAccess.Scan(m_UI);
			m_Matched.Clear();
			m_Undefined.Clear();
			foreach (var element in m_UI.Elements)
			{
				if (!element.IsEnabled)
					continue;
				var matched = false;
				foreach (var rule in m_Loaded.Elements)
				{
					if (m_Disabled.Contains(rule.Rule) || m_Matched.ContainsKey(rule.Rule) || !rule.Rule.Matches(m_Context, element))
						continue;
					m_Matched[rule.Rule] = element;
					matched = true;
				}

				if (!matched)
					m_Undefined.Add(element);
			}
		}

		private void TellScene()
		{
			var front = m_UI.Roots.Count > 0 ? m_UI.Roots[m_UI.Roots.Count - 1] : null;
			var frontDialog = front != null && m_UI.Dialogs.TryGetValue(m_UI.Roots.Count - 1, out var kind) ? kind : (DebugDialogKind?)null;
			m_Active.Clear();
			m_AcceptingAll.Clear();
			var notReady = false;
			// The frontmost UI root the game reports takes the input when it is a dialog or has a scene of its own,
			// whatever the scenes written with conditions say. They need not know every screen that may cover them.
			var frontTaken = frontDialog.HasValue;
			foreach (var scene in m_Loaded.Scenes)
				frontTaken |= scene.UI != null && front != null && !m_Disabled.Contains(scene.UI) && scene.UI.Root.IsInstanceOfType(front);
			foreach (var scene in m_Loaded.Scenes)
			{
				if (m_Disabled.Contains(scene.Definition))
					continue;
				bool active;
				bool accepting;
				if (scene.UI != null)
				{
					active = false;
					foreach (var root in m_UI.Roots)
						active |= scene.UI.Root.IsInstanceOfType(root);
					accepting = front != null && scene.UI.Root.IsInstanceOfType(front);
					scene.Dialog = accepting ? frontDialog : null;
				}
				else
				{
					active = scene.Code.IsActive(m_Context);
					accepting = !frontTaken && scene.Code.IsAccepting(m_Context);
				}

				if (active || accepting)
					m_Active.Add(scene);
				if (!accepting)
					continue;
				if (!CanAllRun(scene.Guaranteed))
				{
					notReady = true;
					continue;
				}

				m_AcceptingAll.Add(scene);
			}

			if (m_AcceptingAll.Count == 0 && frontDialog.HasValue && !notReady)
			{
				var dialog = m_Loaded.DialogScenes[frontDialog.Value];
				m_Active.Add(dialog);
				m_AcceptingAll.Add(dialog);
			}

			var status = m_AcceptingAll.Count == 1 ? SceneStatus.Known
				: m_AcceptingAll.Count > 1 ? SceneStatus.Duplicate
				: notReady ? SceneStatus.NotReady
				: SceneStatus.Unknown;
			var now = status == SceneStatus.Known ? m_AcceptingAll[0] : null;
			if (now == m_Scene && status == m_Status)
				return;
			m_Scene = now;
			m_Status = status;
			m_SceneSince = m_Now;
			var names = new List<string>();
			foreach (var scene in m_Active)
				names.Add(scene.Name);
			m_Recorder.Write("scene", "status", status, "accepting", now?.Name, "active", names);
		}

		private bool CanAllRun(AgingAction<TContext>[] actions)
		{
			foreach (var action in actions)
			{
				if (!CanRun(action))
					return false;
			}

			return true;
		}

		/// <summary>Whether the action could be carried out now, by what is observed.</summary>
		private bool CanRun(AgingAction<TContext> action)
		{
			switch (action.Kind)
			{
				case AgingAction<TContext>.Type.Operation:
					var canRun = ((AgingOperation<TContext>)action.Target).CanRun;
					return canRun == null || canRun.Holds(m_Context);
				case AgingAction<TContext>.Type.Element:
					return m_Matched.ContainsKey((IAgingElement<TContext>)action.Target);
				default:
					return true;
			}
		}

		/// <summary>
		/// The key of exploration: the scene that takes input and its variant, the active scenes, the guidances in force,
		/// and the kinds of operation that can run. Values of the game are not in it.
		/// </summary>
		private string BuildKey()
		{
			m_KeyBuilder.Clear();
			m_KeyBuilder.Append(m_Status == SceneStatus.Known ? m_Scene.Name : m_Status.ToString());
			if (m_Scene?.Code != null)
				m_KeyBuilder.Append('#').Append(m_Scene.Code.Variant(m_Context));
			m_KeyParts.Clear();
			foreach (var scene in m_Active)
				m_KeyParts.Add(scene.Name);
			AppendSorted('|');
			foreach (var guidance in m_Loaded.Guidances)
			{
				if (!m_Disabled.Contains(guidance) && guidance.IsActive.Holds(m_Context))
					m_KeyParts.Add(m_Loaded.Name(guidance));
			}

			AppendSorted('!');
			foreach (var rule in m_Matched.Keys)
				m_KeyParts.Add(m_Loaded.ElementByRule[rule].Name);
			foreach (var element in m_Undefined)
				m_KeyParts.Add("?" + element.Role + ":" + element.Text);
			AppendSorted('>');
			return m_KeyBuilder.ToString();
		}

		private void AppendSorted(char separator)
		{
			m_KeyParts.Sort(StringComparer.Ordinal);
			foreach (var part in m_KeyParts)
				m_KeyBuilder.Append(separator).Append(part);
			m_KeyParts.Clear();
		}

		/// <summary>
		/// A boundary is observed on the tick all the changes that complete it are seen. A change of a value that belongs
		/// to no boundary observed on the tick is recorded as undefined.
		/// </summary>
		private void ObserveBoundaries()
		{
			foreach (var state in m_Loaded.Boundaries)
			{
				var observed = true;
				foreach (var change in state.Boundary.Completes)
					observed &= m_Loaded.ReaderByValue.TryGetValue(change.Value, out var reader) && reader.Matches(change.Direction);
				if (!observed)
					continue;
				state.Tick = m_Tick;
				state.Count++;
				var attributed = IsAttributed(state);
				m_Recorder.Write("boundary", "name", state.Name, "count", state.Count, "attributed", attributed, "flow", Top?.Name, "operation", m_Pending?.Name);
				NoteBoundary(state, attributed);
			}

			foreach (var reader in m_Loaded.Readers)
			{
				if (!reader.Changed || reader.ChangesOverTime || IsExplained(reader))
					continue;
				Detect("undefined-change", "value", reader.Definition.Name, "to", reader.Text, "operation", m_Pending?.Name);
			}
		}

		private bool IsExplained(AgingReader<TContext> reader)
		{
			foreach (var state in m_Loaded.Boundaries)
			{
				if (state.Tick != m_Tick)
					continue;
				foreach (var change in state.Boundary.Completes)
				{
					if (change.Value == reader.Definition.Value)
						return true;
				}

				foreach (var change in state.Boundary.Accompanies)
				{
					if (change.Value == reader.Definition.Value)
						return true;
				}
			}

			return false;
		}

		/// <summary>
		/// After the computations of the tick: a value that does not change with time must read as it did at the start of
		/// the tick. If not, a definition changed the game while it was only allowed to read it.
		/// </summary>
		private void Monitor()
		{
			if (m_Touched)
			{
				// A command of the debug menu ran on this tick. It is allowed to write.
				m_Touched = false;
				return;
			}

			foreach (var reader in m_Loaded.Readers)
			{
				if (!reader.ChangesOverTime && reader.Differs(m_Context))
					m_Recorder.Write("violation", "what", "changed-while-reading", "value", reader.Definition.Name, "flow", Top?.Name);
			}
		}
	}
}
