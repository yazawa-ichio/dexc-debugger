using Dexc.Aging;
using DexcDebugger.Samples.StealthStageDemo;
using DexcDebugger.Samples.StealthStageDemo.Autopilot;
using UnityEngine;

/// <summary>How many stages are behind the player. It goes up the moment a stage is cleared, before the next one is built.</summary>
public sealed class ClearedStages : IAgingValue<StealthAgingContext, int>
{
	public bool ChangesOverTime => false;

	public int Read(StealthAgingContext context)
	{
		var game = context.Game;
		var cleared = game.State == StealthStageState.StageCleared || game.State == StealthStageState.AllStagesComplete;
		return game.CurrentStageNumber - 1 + (cleared ? 1 : 0);
	}
}
