using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

/// <summary>The pause after a stage ended, cleared or spotted. The game goes on by itself; nothing can be done in it.</summary>
public sealed class StageBetween : IAgingScene<StealthAgingContext>
{
	public AgingSceneKind Kind => AgingSceneKind.NoInput;

	public AgingAction<StealthAgingContext>[] Guaranteed => new AgingAction<StealthAgingContext>[0];

	public bool IsActive(StealthAgingContext context) => context.Game.State != StealthStageState.Running;

	public bool IsAccepting(StealthAgingContext context) => context.Game.State != StealthStageState.Running;

	public int Variant(StealthAgingContext context) => (int)context.Game.State;
}
