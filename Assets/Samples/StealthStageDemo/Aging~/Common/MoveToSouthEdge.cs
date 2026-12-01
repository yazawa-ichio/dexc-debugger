using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

public sealed class MoveToSouthEdge
{
	public MoveToSouthEdge(DirectionToSouthEdge direction) =>
		Operation = new AgingOperation<StealthAgingContext>(AgingReaction<StealthAgingContext>.Nothing(), AgingInput<StealthAgingContext>.LeftStick(direction));

	public AgingOperation<StealthAgingContext> Operation { get; }
}
