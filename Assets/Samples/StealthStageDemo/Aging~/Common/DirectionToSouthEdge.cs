using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

public sealed class DirectionToSouthEdge : IAgingValue<StealthAgingContext, Vector2>
{
	public bool ChangesOverTime => true;

	public Vector2 Read(StealthAgingContext context) => StealthRoute.Toward(context, -7f, StealthRoute.SouthEdge);
}
