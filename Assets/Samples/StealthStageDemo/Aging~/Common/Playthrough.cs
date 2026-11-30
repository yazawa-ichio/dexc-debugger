using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

public sealed class Playthrough
{
	public Playthrough(ReachSecondStageStrategy strategy, Standard standard) =>
		Mission = new AgingMission<StealthAgingContext>(
			AgingMissionKind.Playthrough,
			3600f,
			null,
			new AgingMissionEntry<StealthAgingContext>(strategy.Strategy, standard.Policy, AgingRequirement.Achieve, 1f));

	public AgingMission<StealthAgingContext> Mission { get; }
}
