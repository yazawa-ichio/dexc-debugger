using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

public sealed class DirectionToCorner : IAgingValue<StealthAgingContext, Vector2>
{
	public bool ChangesOverTime => true;

	public Vector2 Read(StealthAgingContext context) => StealthRoute.Toward(context, StealthRoute.EastEdge, StealthRoute.SouthEdge);
}
