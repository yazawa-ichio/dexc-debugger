using System;
using System.Collections.Generic;
using Dexc.Autopilot;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Dexc.Aging
{
	/// <summary>
	/// Plays the game by the definitions loaded into it. The game makes one, attaches it to the server the game opened,
	/// and calls <see cref="Tick"/> every frame.
	///
	/// Each tick it reads the state values, tells the scene, looks at what the last operation brought about, and, when it
	/// is time to pick, takes the first row of the running flow whose condition holds. Everything that touches the game
	/// (input, pause, commands) happens here and nowhere in a definition.
	///
	/// A new set of definitions is loaded beside the one in use and replaces it at a safe point, once its declarations
	/// were read and checked. A set that fails leaves the one in use running.
	/// </summary>
	public sealed partial class AgingRunner<TContext> : IAutopilotHost, IAutopilotOperations, IDisposable
		where TContext : AgingContext<TContext>
	{
		private const string EntryType = "AgingEntry";
		private const string EntryMethod = "Declare";

		/// <summary>The times and counts the runner goes by. The control side may replace them when it assigns.</summary>
		internal sealed class Limits
		{
			/// <summary>How long the structure key must stay the same before an input-wait scene is taken as ready.</summary>
			public float StableSeconds = 0.3f;

			/// <summary>How long an expected reaction is waited for.</summary>
			public float ReactionSeconds = 3f;

			/// <summary>How long an operation may stay in progress, such as during a load.</summary>
			public float ProcessingSeconds = 60f;

			/// <summary>How often an operation is picked in a real-time scene.</summary>
			public float RealTimeInterval = 0.25f;

			/// <summary>How long a scene may give no moment to pick before it is detected.</summary>
			public float WaitingSeconds = 30f;

			/// <summary>How often the UI is listed while the game sends no notice of its changes.</summary>
			public float UIInterval = 0.5f;

			/// <summary>How long the progress of a goal may stand still before it is detected.</summary>
			public float StallSeconds = 120f;

			/// <summary>How many times in a row the same thing must fail before it is detected.</summary>
			public int Repeats = 2;

			/// <summary>How deep flows, child flows and interruptions may stack.</summary>
			public int Depth = 8;

			/// <summary>How many questions one goal may ask before it is put on hold.</summary>
			public int Inquiries = 50;

			/// <summary>How many runs an expected rate of a policy is judged over.</summary>
			public int ExpectationRuns = 20;
		}

		private readonly TContext m_Context;
		private readonly IAutopilotBackend[] m_Backends;
		private readonly AgingPad<TContext> m_Pad;
		private readonly AgingPointer m_Pointer = new AgingPointer();
		private readonly AgingRecorder m_Recorder;
		private readonly Listener m_Listener;
		private readonly string m_Session = Guid.NewGuid().ToString("N");
		private IAutopilotModule m_Module;
		private IAutopilotModule m_NextModule;
		private Loaded m_Next;
		private Loaded m_Loaded;
		private int m_LoadCount;
		private string m_Failure;
		private long m_Tick;
		private float m_Now;

		/// <param name="gamepad">The virtual device the game added to the Input System. The runner writes its state.</param>
		public AgingRunner(TContext context, Gamepad gamepad, params IAutopilotBackend[] backends)
		{
			m_Context = context ?? throw new ArgumentNullException(nameof(context));
			m_Backends = backends ?? Array.Empty<IAutopilotBackend>();
			m_Pad = new AgingPad<TContext>(gamepad);
			m_Recorder = new AgingRecorder(AutopilotServer.ReadArgument("-dexc-aging-directory"));
			// With no definitions yet, as for a new game, it still observes: every scene is unknown, and that is what gets the first ones written.
			m_Loaded = new Loaded(new AgingSet<TContext>(), m_Context);
			m_Listener = new Listener(this);
			foreach (var category in Listener.Categories)
				DebugNotice.AddListener(category, m_Listener);
		}

		public IAgingPause Pause { get; set; }

		public IAgingUISource UISource { get; set; }

		/// <summary>The definitions in use. Null until a set was loaded.</summary>
		internal AgingSet<TContext> Set => m_LoadCount > 0 ? m_Loaded.Set : null;

		internal Limits Settings { get; } = new Limits();

		internal AgingRecorder Recorder => m_Recorder;

		internal AgingPad<TContext> Pad => m_Pad;

		internal AgingPointer Pointer => m_Pointer;

		/// <summary>The time the runner goes by. A test sets it; otherwise it is the real time since startup.</summary>
		internal float? TestTime { get; set; }

		/// <summary>Adds the operations the control side calls to the server the game opened.</summary>
		public void Attach(AutopilotServer server) => (server ?? throw new ArgumentNullException(nameof(server))).AddOperations("aging", this);

		public IAutopilotBackend FindBackend(string name)
		{
			foreach (var backend in m_Backends)
			{
				if (backend.Name == name)
					return backend;
			}

			return null;
		}

		public IDictionary<string, object> Load(byte[] assembly, string backend)
		{
			var result = new Dictionary<string, object>();
			IAutopilotModule module = null;
			try
			{
				module = FindBackend(backend).Load(assembly);
				if (module.UnboundMembers.Count > 0)
					result["missing"] = module.UnboundMembers;
				var set = new AgingSet<TContext>();
				module.Invoke(EntryType, EntryMethod, set);
				var loaded = new Loaded(set, m_Context);
				m_NextModule?.Dispose();
				m_NextModule = module;
				m_Next = loaded;
				m_Failure = null;
				result["loaded"] = true;
				result["definitions"] = set.Definitions.Count;
				if (IsSafeToSwap)
					Swap();
			}
			catch (Exception exception)
			{
				module?.Dispose();
				m_Failure = exception.GetType().Name + ": " + exception.Message;
				m_Recorder.Write("load", "ok", false, "error", m_Failure);
				result["loaded"] = false;
				result["error"] = exception.ToString();
			}

			return result;
		}

		/// <summary>Between flows, with no operation whose result is still open.</summary>
		private bool IsSafeToSwap => m_Frames.Count == 0 && m_Pending == null;

		private void Swap()
		{
			var assigned = m_Assignment;
			EndAssignment("definitions-changed", false);
			DropInquiry("definitions-changed");
			m_Module?.Dispose();
			m_Module = m_NextModule;
			m_Loaded = m_Next;
			m_NextModule = null;
			m_Next = null;
			m_LoadCount++;
			var known = new List<AgingTransitionData>();
			foreach (var transition in m_Transitions)
				known.Add(transition.Data);
			m_Transitions.Clear();
			ImportTransitions(known.ToArray());
			m_KeySince = m_Now;
			m_Recorder.Write("load", "ok", true, "definitions", m_Loaded.Set.Definitions.Count, "count", m_LoadCount);
			if (assigned != null)
				Assign(assigned.Request);
		}

		public IDictionary<string, object> Status() => State();

		public IDictionary<string, object> Graph()
		{
			var definitions = new List<object>();
			if (m_Loaded != null)
			{
				foreach (var definition in m_Loaded.Set.Definitions)
				{
					var entry = new Dictionary<string, object>
					{
						["name"] = definition.Name,
						["kind"] = definition.Kind.ToString(),
						["path"] = definition.Path,
						["disabled"] = m_Disabled.Contains(definition.Value),
					};
					Describe(definition, entry);
					definitions.Add(entry);
				}
			}

			return new Dictionary<string, object> { ["definitions"] = definitions };
		}

		public IDictionary<string, object> Answer(string id, string answer, string by) => Reply(id, answer, by);

		/// <summary>
		/// Call once every frame. A definition that throws ends the flow that was running and is recorded; the run goes on.
		/// </summary>
		public void Tick()
		{
			m_Now = TestTime ?? Time.realtimeSinceStartup;
			m_Tick++;
			m_Pointer.Update();
			if (m_Next != null && IsSafeToSwap)
				Swap();
			if (m_Loaded == null)
				return;
			try
			{
				Observe();
				ObserveBoundaries();
				if (m_Owner != Owner.Human)
				{
					UpdatePending();
					UpdateFrames();
					UpdateGoal();
					CheckInterruption();
					if (IsTimeToPick())
						Pick();
				}

				m_Pad.Update(m_Context);
				Monitor();
			}
			catch (Exception exception)
			{
				m_Recorder.Write("violation", "what", "exception", "error", exception.GetType().Name + ": " + exception.Message, "flow", Top?.Name);
				m_Pad.Release();
				m_Pending = null;
				if (Top != null)
					EndFrame(FlowResult.Blocked, "exception");
			}
		}

		public void Dispose()
		{
			foreach (var category in Listener.Categories)
				DebugNotice.RemoveListener(category, m_Listener);
			m_Pad.Release();
			m_Pointer.Dispose();
			m_Module?.Dispose();
			m_NextModule?.Dispose();
			m_Module = null;
			m_NextModule = null;
			m_Loaded = null;
			m_Next = null;
			m_Recorder.Dispose();
		}

		/// <summary>Hears what the game tells, and leaves it for the next tick to act on.</summary>
		private sealed class Listener : IDebugNoticeListener
		{
			public static readonly string[] Categories =
			{
				DebugNotice.Dialog, DebugNotice.Scene, DebugNotice.UI, DebugNotice.BusyBegan, DebugNotice.BusyEnded,
			};

			private readonly AgingRunner<TContext> m_Runner;

			public Listener(AgingRunner<TContext> runner) => m_Runner = runner;

			public void OnNotice<T>(string category, T notice)
			{
				// The value is the game's own; the record takes its text.
				var name = notice?.ToString();
				switch (category)
				{
					case DebugNotice.Dialog:
						m_Runner.m_Notified = true;
						m_Runner.m_UIDirty = true;
						m_Runner.m_DialogNoticed = true;
						m_Runner.m_Recorder.Write("notice", "what", "dialog", "dialog", name);
						break;
					case DebugNotice.Scene:
						m_Runner.m_UIDirty = true;
						m_Runner.m_Recorder.Write("notice", "what", "scene", "name", name);
						break;
					case DebugNotice.UI:
						m_Runner.m_Notified = true;
						m_Runner.m_UIDirty = true;
						break;
					case DebugNotice.BusyBegan:
						m_Runner.m_Busy++;
						m_Runner.m_Recorder.Write("notice", "what", "busy", "name", name);
						break;
					case DebugNotice.BusyEnded:
						if (m_Runner.m_Busy > 0)
							m_Runner.m_Busy--;
						m_Runner.m_Recorder.Write("notice", "what", "idle", "name", name);
						break;
				}
			}
		}
	}
}
