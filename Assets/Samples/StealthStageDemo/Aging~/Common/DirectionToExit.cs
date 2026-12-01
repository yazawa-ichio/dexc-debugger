using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

public sealed class DirectionToExit : IAgingValue<StealthAgingContext, Vector2>
{
	public bool ChangesOverTime => true;

	public Vector2 Read(StealthAgingContext context)
	{
		var exit = context.Game.ExitPosition;
		return StealthRoute.Toward(context, exit.x, exit.z);
	}
}
