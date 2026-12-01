using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

public sealed class Standard
{
	public AgingPolicy<StealthAgingContext> Policy { get; } = new AgingPolicy<StealthAgingContext>(null, null, null);
}
