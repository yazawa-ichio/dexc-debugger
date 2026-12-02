using Dexc.Aging;
using Dexc.Navigation;
using Dexc.Tactics;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

/// <summary>The two walks of the plan as operations of the game: both put the stick where the plan wants it.</summary>
public sealed class SneakMoves
{
	public SneakMoves(SneakStick stick, StageCleared cleared)
	{
		ToExit = new AgingOperation<StealthAgingContext>(AgingReaction<StealthAgingContext>.Reaches(cleared.Boundary), AgingInput<StealthAgingContext>.LeftStick(stick));
		ToCover = new AgingOperation<StealthAgingContext>(AgingReaction<StealthAgingContext>.Nothing(), AgingInput<StealthAgingContext>.LeftStick(stick));
	}

	public AgingOperation<StealthAgingContext> ToExit { get; }

	public AgingOperation<StealthAgingContext> ToCover { get; }
}
