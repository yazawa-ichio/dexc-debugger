using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

/// <summary>The way through the training yard that stays out of the guard's sight: along the south edge, then up the east edge.</summary>
public static class StealthRoute
{
	public const float SouthEdge = -6f;
	public const float EastEdge = 8f;
	public const int HeadingWest = 3;

	public static Vector2 Toward(StealthAgingContext context, float x, float z)
	{
		var position = context.Game.PlayerPosition;
		return new Vector2(x - position.x, z - position.z).normalized;
	}

	public static float DistanceTo(StealthAgingContext context, float x, float z)
	{
		var position = context.Game.PlayerPosition;
		return new Vector2(x - position.x, z - position.z).magnitude;
	}
}
