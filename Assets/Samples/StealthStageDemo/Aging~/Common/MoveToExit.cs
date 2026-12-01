using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

public sealed class MoveToExit
{
	public MoveToExit(DirectionToExit direction, StageCleared cleared) =>
		Operation = new AgingOperation<StealthAgingContext>(AgingReaction<StealthAgingContext>.Reaches(cleared.Boundary), AgingInput<StealthAgingContext>.LeftStick(direction));

	public AgingOperation<StealthAgingContext> Operation { get; }
}
