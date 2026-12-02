using Dexc.Aging;
using Dexc.Navigation;
using Dexc.Tactics;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

/// <summary>Gets through the stage the player is in, whichever it is: the plan says what to do, and the rows give the operation for it.</summary>
public sealed class SneakThroughStage : IAgingFlow<StealthAgingContext>
{
	private readonly StageRunning m_Running;
	private readonly StageCleared m_Cleared;
	private readonly Sneak m_Sneak;
	private readonly SneakMoves m_Moves;

	public SneakThroughStage(StageRunning running, StageCleared cleared, Sneak sneak, SneakMoves moves)
	{
		m_Running = running;
		m_Cleared = cleared;
		m_Sneak = sneak;
		m_Moves = moves;
	}

	public AgingBoundary<StealthAgingContext> Boundary => m_Cleared.Boundary;

	public AgingRule<StealthAgingContext>[] Rules => new[]
	{
		AgingRule<StealthAgingContext>.In(m_Running, new TacticsDoes<StealthAgingContext>(m_Sneak.Plan, m_Sneak.GoToExit), AgingAction<StealthAgingContext>.Do(m_Moves.ToExit)),
		AgingRule<StealthAgingContext>.In(m_Running, new TacticsDoes<StealthAgingContext>(m_Sneak.Plan, m_Sneak.TakeCover), AgingAction<StealthAgingContext>.Do(m_Moves.ToCover)),
		AgingRule<StealthAgingContext>.In(m_Running, AgingAction<StealthAgingContext>.Wait(new PlanActs(m_Sneak), 30f)),
	};

	public AgingRule<StealthAgingContext>[] Shortcut => null;

	public float LimitSeconds => 90f;

	public int LimitOperations => 0;

	public bool Requires(StealthAgingContext context) => context.Game.State == StealthStageState.Running;

	private sealed class PlanActs : IAgingCondition<StealthAgingContext>
	{
		private readonly Sneak m_Sneak;

		public PlanActs(Sneak sneak) => m_Sneak = sneak;

		public bool Holds(StealthAgingContext context) => context.Fight(m_Sneak.Plan).Action != null;
	}
}
