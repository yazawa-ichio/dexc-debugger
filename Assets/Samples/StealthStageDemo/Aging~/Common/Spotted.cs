using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

/// <summary>A guard saw the player. It comes from the guards, not from an operation.</summary>
public sealed class Spotted
{
	public Spotted(Detections detections) =>
		Boundary = new AgingBoundary<StealthAgingContext>(new[] { AgingChange<StealthAgingContext>.Of(detections, AgingDirection.Increase) }, null, true);

	public AgingBoundary<StealthAgingContext> Boundary { get; }
}
