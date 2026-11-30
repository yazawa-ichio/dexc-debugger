using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

public sealed class ReachSecondStage : IAgingGoal<StealthAgingContext>
{
	private readonly ClearedStages m_Cleared;

	public ReachSecondStage(ClearedStages cleared) => m_Cleared = cleared;

	public IAgingCondition<StealthAgingContext>[] Invariants => new IAgingCondition<StealthAgingContext>[0];

	public float LimitSeconds => 300f;

	public bool IsAchieved(StealthAgingContext context) => m_Cleared.Read(context) >= 1;

	public float Progress(StealthAgingContext context) => m_Cleared.Read(context) + Mathf.Clamp01(1f - context.Game.DistanceToExit / 20f);
}
