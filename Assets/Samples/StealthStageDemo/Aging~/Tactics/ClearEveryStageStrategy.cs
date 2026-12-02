using Dexc.Aging;
using Dexc.Navigation;
using Dexc.Tactics;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

public sealed class ClearEveryStageStrategy
{
	public ClearEveryStageStrategy(ClearEveryStage goal, SneakThroughStage sneakThroughStage) =>
		Strategy = new AgingStrategy<StealthAgingContext>(goal, 10, AgingRule<StealthAgingContext>.When(new Always(), AgingAction<StealthAgingContext>.Run(sneakThroughStage)));

	public AgingStrategy<StealthAgingContext> Strategy { get; }

	private sealed class Always : IAgingCondition<StealthAgingContext>
	{
		public bool Holds(StealthAgingContext context) => true;
	}
}
