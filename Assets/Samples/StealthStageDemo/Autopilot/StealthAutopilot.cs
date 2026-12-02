using System;
using System.Collections.Generic;
using Dexc.Aging;
using Dexc.Autopilot;
using Dexc.Tactics;
using UnityEngine;

[assembly: AutopilotKeepAssembly("DexcDebugger.Samples.StealthStageDemo.Gameplay")]

namespace DexcDebugger.Samples.StealthStageDemo.Autopilot
{
	/// <summary>What a bot sees and does each step. Everything it touches in the game it reaches through typed code.</summary>
	public sealed class StealthContext : AutopilotContext
	{
		internal Vector2 MoveValue;
		internal bool RetryValue;

		public StealthStageDemoController Game => StealthStageDemoController.Instance;

		public void Move(Vector2 value) => MoveValue = value;

		public void Stop() => MoveValue = Vector2.zero;

		public void PressRetry() => RetryValue = true;
	}

	/// <summary>The game as the definitions of Dexc Aging see it. They read the game through it and change nothing.</summary>
	public sealed class StealthAgingContext : AgingContext<StealthAgingContext>, ITacticsHost<StealthAgingContext>
	{
		private TacticsPlan<StealthAgingContext> m_Plan;
		private TacticsBrain<StealthAgingContext> m_Brain;

		public StealthStageDemoController Game => StealthStageDemoController.Instance;

		/// <summary>What is known about the stage: the facts parts of Dexc Tactics read, and the way to a place.</summary>
		public StealthScout Scout { get; } = new StealthScout();

		/// <summary>Where the plan wants the stick now. Zero while it wants to stay.</summary>
		public Vector2 Stick { get; private set; }

		public TacticsBrain<StealthAgingContext> Fight(TacticsPlan<StealthAgingContext> plan)
		{
			// Definitions that are loaded again bring a new plan, whose parts are new objects.
			if (m_Plan != plan)
			{
				m_Brain?.Dispose();
				m_Brain = new TacticsBrain<StealthAgingContext>(plan);
				m_Plan = plan;
			}

			return m_Brain;
		}

		/// <summary>Once a frame, before Dexc Aging looks at the game: the scout looks, the plan decides, and the move becomes a direction.</summary>
		internal void Advance(float seconds)
		{
			Stick = Vector2.zero;
			// Definitions that hold no plan ask for no brain, and the scout has nothing to look for.
			if (m_Brain == null)
				return;
			Scout.Observe(Game);
			if (Game.State != StealthStageState.Running)
			{
				m_Brain.Release();
				return;
			}

			var intent = m_Brain.Decide(this, Game.PlayerPosition, null, seconds);
			if (intent.HasMove)
				Stick = Scout.Steer(intent.Move, seconds);
		}
	}

	/// <summary>
	/// Puts the autopilot into the game: its virtual pad, its bots and the door tools reach them through. Started with
	/// -dexc-aging-directory, the pad is driven by Dexc Aging in place of a bot: the server takes one host.
	/// </summary>
	public sealed class StealthAutopilot : MonoBehaviour
	{
		private const string BotEntry = "StealthBot.Entry";

		private readonly StealthContext m_Context = new StealthContext();
		private StealthAutopilotGamepad m_Gamepad;
		private AutopilotRunner<StealthContext> m_Runner;
		private AutopilotServer m_Server;
		private readonly StealthAgingContext m_AgingContext = new StealthAgingContext();
		private AgingRunner<StealthAgingContext> m_Aging;
		private StealthStageState m_LastState;
		private int m_StagesCleared;

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void Boot()
		{
			var host = new GameObject("StealthAutopilot");
			DontDestroyOnLoad(host);
			host.AddComponent<StealthAutopilot>();
		}

		private void Awake()
		{
			m_Gamepad = StealthAutopilotGamepad.Create();
			m_Runner = new AutopilotRunner<StealthContext>(m_Context, BotEntry, CreateBackends());
			m_Runner.StatusRequested += AddGameStatus;
			if (AutopilotServer.ReadArgument("-dexc-aging-directory") != null)
				StartAging();
			m_Server = AutopilotServer.TryStart(m_Aging != null ? (IAutopilotHost)m_Aging : m_Runner);
			if (m_Server != null)
				m_Aging?.Attach(m_Server);
		}

		/// <summary>What the autopilot knows about the stage while Dexc Aging plays.</summary>
		public StealthScout Scout => m_AgingContext.Scout;

		/// <summary>Hands the pad to Dexc Aging. From here no bot runs.</summary>
		public AgingRunner<StealthAgingContext> StartAging()
		{
			if (m_Aging == null)
				m_Aging = new AgingRunner<StealthAgingContext>(m_AgingContext, m_Gamepad, new ILRuntimeBackend(new TacticsAgingILRuntimeSetup<StealthAgingContext>()));
			return m_Aging;
		}

		private void OnDestroy()
		{
			m_Server?.Dispose();
			m_Aging?.Dispose();
			m_Runner.Unload();
		}

		private static IAutopilotBackend[] CreateBackends()
		{
			var backends = new List<IAutopilotBackend>
			{
				new ILRuntimeBackend(delegates =>
				{
					delegates.RegisterFunctionDelegate<StealthContext, bool>();
					delegates.RegisterMethodDelegate<StealthContext>();
				}),
			};
#if UNITY_EDITOR || ENABLE_RUNTIME_PIPELINE_DEV || ENABLE_RUNTIME_PIPELINE
			backends.Add(new PipelineBackend(OpenTypes));
#endif
			return backends.ToArray();
		}

		/// <summary>The game's own types, whose private members interpreted code may reach.</summary>
		private static IEnumerable<Type> OpenTypes()
		{
			foreach (var type in typeof(StealthStageDemoController).Assembly.GetTypes())
			{
				if (!type.IsGenericTypeDefinition && type.Name.IndexOf('<') < 0)
					yield return type;
			}
		}

		private void Update()
		{
			m_Server?.Pump();
			var game = StealthStageDemoController.Instance;
			if (game == null)
				return;
			if (m_Aging != null)
			{
				m_AgingContext.Advance(Time.deltaTime);
				m_Aging.Tick();
				return;
			}

			if (game.State != m_LastState)
			{
				if (game.State == StealthStageState.StageCleared || game.State == StealthStageState.AllStagesComplete)
					m_StagesCleared++;
				m_Runner.Write("game " + game.State + " stage " + game.CurrentStageNumber);
				m_LastState = game.State;
			}

			m_Context.RetryValue = false;
			if (m_Runner.Tick())
				m_Gamepad.Write(m_Context.MoveValue, m_Context.RetryValue);
			else
				m_Gamepad.Write(Vector2.zero, false);
		}

		private void AddGameStatus(IDictionary<string, object> status)
		{
			var game = StealthStageDemoController.Instance;
			status["stagesCleared"] = m_StagesCleared;
			if (game == null)
				return;
			status["stage"] = game.CurrentStageNumber;
			status["state"] = game.State.ToString();
			status["detections"] = game.DetectionCount;
			status["player"] = game.PlayerPosition.ToString();
			status["distanceToExit"] = game.DistanceToExit;
		}
	}
}
