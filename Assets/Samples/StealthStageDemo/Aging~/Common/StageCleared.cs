using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

/// <summary>A stage was cleared: the count of stages behind the player went up.</summary>
public sealed class StageCleared
{
	public StageCleared(ClearedStages cleared) =>
		Boundary = new AgingBoundary<StealthAgingContext>(AgingChange<StealthAgingContext>.Of(cleared, AgingDirection.Increase));

	public AgingBoundary<StealthAgingContext> Boundary { get; }
}
