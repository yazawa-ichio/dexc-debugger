using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

public sealed class Detections : IAgingValue<StealthAgingContext, int>
{
	public bool ChangesOverTime => false;

	public int Read(StealthAgingContext context) => context.Game.DetectionCount;
}
