using Dexc.Aging;
using Dexc.Navigation;
using Dexc.Tactics;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

/// <summary>
/// How a stage is got through unseen. Hidden: stay, and go to a place no guard sees when this one will be seen. Going:
/// walk to the exit. It begins to go when the way is clear, judged with care, and gives it up only when a guard does
/// see the way. The same plan serves every stage; where to walk and what the guards see are facts of the stage.
/// </summary>
public sealed class Sneak
{
	public Sneak()
	{
		var hidden = new TacticsStance<StealthAgingContext>("Hidden", new TacticsRule<StealthAgingContext>(new WillBeSeenHere(), TakeCover));
		var going = new TacticsStance<StealthAgingContext>("Going", new TacticsRule<StealthAgingContext>(null, GoToExit));
		hidden.Switches = new[] { new TacticsSwitch<StealthAgingContext>(new WayIsClear(), going) };
		going.Switches = new[] { new TacticsSwitch<StealthAgingContext>(new WayIsWatched(), hidden) };
		Plan = new TacticsPlan<StealthAgingContext>(null, null, hidden);
	}

	public GoToExit GoToExit { get; } = new GoToExit();

	public TakeCover TakeCover { get; } = new TakeCover();

	public TacticsPlan<StealthAgingContext> Plan { get; }
}
