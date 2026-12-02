using Dexc.Aging;
using Dexc.Navigation;
using Dexc.Tactics;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

/// <summary>The plan chose something else. It comes from the plan, not from an operation.</summary>
public sealed class SneakChose
{
	public SneakChose(Sneak sneak)
	{
		Choice = new TacticsChoice<StealthAgingContext>(sneak.Plan);
		Boundary = new AgingBoundary<StealthAgingContext>(new[] { AgingChange<StealthAgingContext>.Of(Choice, AgingDirection.Change) }, null, true);
	}

	public TacticsChoice<StealthAgingContext> Choice { get; }

	public AgingBoundary<StealthAgingContext> Boundary { get; }
}
