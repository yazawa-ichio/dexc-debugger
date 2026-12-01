using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

/// <summary>
/// Gets through the first stage unseen: down to the south edge, along it to the east corner, there until the guard turns
/// west, then up the east edge to the exit.
/// </summary>
public sealed class ClearTrainingYard : IAgingFlow<StealthAgingContext>
{
	private readonly StageRunning m_Running;
	private readonly StageCleared m_Cleared;
	private readonly MoveToSouthEdge m_MoveToSouthEdge;
	private readonly MoveToCorner m_MoveToCorner;
	private readonly MoveToExit m_MoveToExit;

	public ClearTrainingYard(StageRunning running, StageCleared cleared, MoveToSouthEdge moveToSouthEdge, MoveToCorner moveToCorner, MoveToExit moveToExit)
	{
		m_Running = running;
		m_Cleared = cleared;
		m_MoveToSouthEdge = moveToSouthEdge;
		m_MoveToCorner = moveToCorner;
		m_MoveToExit = moveToExit;
	}

	public AgingBoundary<StealthAgingContext> Boundary => m_Cleared.Boundary;

	public AgingRule<StealthAgingContext>[] Rules => new[]
	{
		AgingRule<StealthAgingContext>.In(m_Running, new GuardComesAtTheCorner(), AgingAction<StealthAgingContext>.Wait(new GuardHeadsWest(), 20f)),
		AgingRule<StealthAgingContext>.In(m_Running, new OnTheEastEdge(), AgingAction<StealthAgingContext>.Do(m_MoveToExit.Operation)),
		AgingRule<StealthAgingContext>.In(m_Running, new OnTheSouthEdge(), AgingAction<StealthAgingContext>.Do(m_MoveToCorner.Operation)),
		AgingRule<StealthAgingContext>.In(m_Running, AgingAction<StealthAgingContext>.Do(m_MoveToSouthEdge.Operation)),
	};

	public AgingRule<StealthAgingContext>[] Shortcut => null;

	public float LimitSeconds => 90f;

	public int LimitOperations => 0;

	public bool Requires(StealthAgingContext context) => context.Game.CurrentStageNumber == 1 && context.Game.State == StealthStageState.Running;

	private sealed class GuardComesAtTheCorner : IAgingCondition<StealthAgingContext>
	{
		public bool Holds(StealthAgingContext context) =>
			StealthRoute.DistanceTo(context, StealthRoute.EastEdge, StealthRoute.SouthEdge) < 0.35f && context.Game.Guards[0].PatrolIndex != StealthRoute.HeadingWest;
	}

	private sealed class GuardHeadsWest : IAgingCondition<StealthAgingContext>
	{
		public bool Holds(StealthAgingContext context) => context.Game.Guards[0].PatrolIndex == StealthRoute.HeadingWest;
	}

	private sealed class OnTheEastEdge : IAgingCondition<StealthAgingContext>
	{
		public bool Holds(StealthAgingContext context)
		{
			// Once it has left the south edge on the east side it keeps on to the exit, which lies a little to the west of the edge.
			var position = context.Game.PlayerPosition;
			if (position.z > -5.6f)
				return position.x > 5f;
			return position.x > 7.6f && context.Game.Guards[0].PatrolIndex == StealthRoute.HeadingWest;
		}
	}

	private sealed class OnTheSouthEdge : IAgingCondition<StealthAgingContext>
	{
		public bool Holds(StealthAgingContext context) => context.Game.PlayerPosition.z < -5.7f;
	}
}
