using Dexc.Aging;
using Dexc.Navigation;
using Dexc.Tactics;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

/// <summary>Where the plan wants the stick.</summary>
public sealed class SneakStick : IAgingValue<StealthAgingContext, Vector2>
{
	public bool ChangesOverTime => true;

	public Vector2 Read(StealthAgingContext context) => context.Stick;
}
