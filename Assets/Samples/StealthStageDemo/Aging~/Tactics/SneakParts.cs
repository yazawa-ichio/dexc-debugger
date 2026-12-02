using Dexc.Aging;
using Dexc.Navigation;
using Dexc.Tactics;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

/// <summary>The walk from here to the exit can be begun: no guard sees it, judged with care.</summary>
public sealed class WayIsClear : ITacticsCondition<StealthAgingContext>
{
	public bool Holds(TacticsView<StealthAgingContext> view) => view.Context.Scout.WayIsClear;
}

/// <summary>A guard sees the walk to the exit that is under way.</summary>
public sealed class WayIsWatched : ITacticsCondition<StealthAgingContext>
{
	public bool Holds(TacticsView<StealthAgingContext> view) => view.Context.Scout.WayIsWatched;
}

/// <summary>A guard will come to see the place the player is at.</summary>
public sealed class WillBeSeenHere : ITacticsCondition<StealthAgingContext>
{
	public bool Holds(TacticsView<StealthAgingContext> view) => view.Context.Scout.WillBeSeenHere;
}

/// <summary>Walks to the exit.</summary>
public sealed class GoToExit : ITacticsAction<StealthAgingContext>
{
	public bool CanBeCutShort => true;

	public float LimitSeconds => 0f;

	public bool IsDone(TacticsView<StealthAgingContext> view) => false;

	public bool Moves(TacticsView<StealthAgingContext> view) => true;

	public MoveIntent Move(TacticsView<StealthAgingContext> view) => MoveIntent.Toward(view.Context.Scout.RouteTo(view.Context.Scout.Exit));
}

/// <summary>Walks to the nearest place no guard ever sees. With no such place in reach it stays where it is.</summary>
public sealed class TakeCover : ITacticsAction<StealthAgingContext>
{
	public bool CanBeCutShort => true;

	public float LimitSeconds => 0f;

	public bool IsDone(TacticsView<StealthAgingContext> view) => !view.Context.Scout.WillBeSeenHere;

	public bool Moves(TacticsView<StealthAgingContext> view) => view.Context.Scout.HasCover;

	public MoveIntent Move(TacticsView<StealthAgingContext> view) => MoveIntent.Toward(view.Context.Scout.RouteTo(view.Context.Scout.Cover));
}
