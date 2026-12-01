using Dexc.Aging;
using Dexc.Autopilot;
using ILRuntimeDomain = ILRuntime.Runtime.Enviorment.AppDomain;

namespace Dexc.Tactics
{
	/// <summary>
	/// What the context of Dexc Aging implements so that definitions can use a plan of Dexc Tactics. The application
	/// keeps the brain and makes it decide, every frame or as often as the fight needs, from its own code.
	/// </summary>
	public interface ITacticsHost<TContext>
	{
		/// <summary>The brain that runs the plan. The first call for a plan makes it.</summary>
		TacticsBrain<TContext> Fight(TacticsPlan<TContext> plan);
	}

	/// <summary>
	/// The condition of a row of a flow of Dexc Aging: it holds while the plan is doing the action. A flow lists one row
	/// for each action that needs an operation of the game, and Dexc Aging gives that operation, with its constraints,
	/// its interruptions and its record. A row holds as long as the action runs, so an operation that must be given
	/// once declares the reaction it expects.
	/// </summary>
	public sealed class TacticsDoes<TContext> : IAgingCondition<TContext>
		where TContext : AgingContext<TContext>, ITacticsHost<TContext>
	{
		readonly TacticsPlan<TContext> m_Plan;
		readonly ITacticsAction<TContext> m_Action;

		public TacticsDoes(TacticsPlan<TContext> plan, ITacticsAction<TContext> action)
		{
			m_Plan = plan;
			m_Action = action;
		}

		public bool Holds(TContext context) => context.Fight(m_Plan).Action == m_Action;

		// The record of Dexc Aging names a row by this.
		public override string ToString() => "Tactics " + TacticsBrain<TContext>.NameOf(m_Action);
	}

	/// <summary>
	/// A value of Dexc Aging that reads what the last decision of a plan chose and why. Dexc Aging records a value when
	/// it sees it changed, so with this among the definitions the choices inside the plan are in the record of Dexc
	/// Aging. It is read once a tick of the runner: when several decisions that chose something fall between two ticks,
	/// the record has the last of them. Dexc Aging reports a change of a value that no boundary declares.
	/// </summary>
	public sealed class TacticsChoice<TContext> : IAgingValue<TContext, string>
		where TContext : AgingContext<TContext>, ITacticsHost<TContext>
	{
		readonly TacticsPlan<TContext> m_Plan;

		public TacticsChoice(TacticsPlan<TContext> plan) => m_Plan = plan;

		public bool ChangesOverTime => false;

		public string Read(TContext context) => context.Fight(m_Plan).LastChoice;
	}

	/// <summary>
	/// Prepares the interpreter for definitions of Dexc Aging that hold parts of Dexc Tactics. Give it to
	/// <see cref="ILRuntimeBackend"/> in place of the setup of Dexc Aging alone.
	/// </summary>
	public sealed class TacticsAgingILRuntimeSetup<TContext> : IILRuntimeSetup
		where TContext : AgingContext<TContext>
	{
		public void Prepare(ILRuntimeDomain domain)
		{
			new AgingILRuntimeSetup<TContext>().Prepare(domain);
			new TacticsILRuntimeSetup<TContext>().Prepare(domain);
		}
	}
}
