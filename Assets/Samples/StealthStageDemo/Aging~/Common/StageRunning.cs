using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

/// <summary>The player walks the stage. Moving is always possible in it.</summary>
public sealed class StageRunning : IAgingScene<StealthAgingContext>
{
	private readonly MoveToExit m_MoveToExit;

	public StageRunning(MoveToExit moveToExit) => m_MoveToExit = moveToExit;

	public AgingSceneKind Kind => AgingSceneKind.RealTime;

	public AgingAction<StealthAgingContext>[] Guaranteed => new[] { AgingAction<StealthAgingContext>.Do(m_MoveToExit.Operation) };

	public bool IsActive(StealthAgingContext context) => context.Game.State == StealthStageState.Running;

	public bool IsAccepting(StealthAgingContext context) => context.Game.State == StealthStageState.Running;

	public int Variant(StealthAgingContext context) => context.Game.CurrentStageNumber;
}
