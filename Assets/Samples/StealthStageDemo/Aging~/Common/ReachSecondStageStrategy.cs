using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

public sealed class ReachSecondStageStrategy
{
	public ReachSecondStageStrategy(ReachSecondStage goal, ClearTrainingYard clearTrainingYard) =>
		Strategy = new AgingStrategy<StealthAgingContext>(goal, 10, AgingRule<StealthAgingContext>.When(new Always(), AgingAction<StealthAgingContext>.Run(clearTrainingYard)));

	public AgingStrategy<StealthAgingContext> Strategy { get; }

	private sealed class Always : IAgingCondition<StealthAgingContext>
	{
		public bool Holds(StealthAgingContext context) => true;
	}
}
