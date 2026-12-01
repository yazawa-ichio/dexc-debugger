using System;

namespace Dexc.Aging
{
	/// <summary>
	/// A scene of the UI that is one of the UI roots the game reports. It is active while a root of the type is shown, and
	/// takes input while that root is the frontmost. Nothing is computed for it.
	/// </summary>
	public sealed class AgingUIScene<TContext>
	{
		private AgingUIScene(Type root) => Root = root;

		internal Type Root { get; }

		public static AgingUIScene<TContext> Of<TRoot>()
			where TRoot : class => new AgingUIScene<TContext>(typeof(TRoot));
	}

	/// <summary>An operation of the game: the inputs a person would give on the gamepad for it.</summary>
	public sealed class AgingOperation<TContext>
	{
		public AgingOperation(AgingReaction<TContext> expects, params AgingInput<TContext>[] inputs)
			: this(expects, null, false, false, inputs) { }

		/// <param name="canRun">Null when it can always run.</param>
		/// <param name="takesEffectTwice">Running it again could take effect twice, as in spending or buying.</param>
		/// <param name="mayVary">The same input may lead to different results, as in a draw.</param>
		public AgingOperation(
			AgingReaction<TContext> expects,
			IAgingCondition<TContext> canRun,
			bool takesEffectTwice,
			bool mayVary,
			params AgingInput<TContext>[] inputs
		)
		{
			if (inputs == null || inputs.Length == 0)
				throw new ArgumentException("An operation needs an input.", nameof(inputs));
			Expects = expects ?? throw new ArgumentNullException(nameof(expects));
			CanRun = canRun;
			TakesEffectTwice = takesEffectTwice;
			MayVary = mayVary;
			Inputs = inputs;
		}

		internal AgingReaction<TContext> Expects { get; }
		internal IAgingCondition<TContext> CanRun { get; }
		internal bool TakesEffectTwice { get; }
		internal bool MayVary { get; }
		internal AgingInput<TContext>[] Inputs { get; }
	}

	/// <summary>An update of data the control program can see by itself, which ends a flow.</summary>
	public sealed class AgingBoundary<TContext>
	{
		public AgingBoundary(params AgingChange<TContext>[] completes)
			: this(completes, null, false) { }

		/// <param name="completes">The changes that count as one completion.</param>
		/// <param name="accompanies">Changes that come with it and are not unexplained. Null for none.</param>
		/// <param name="isAutonomous">It happens by itself, as in natural recovery, not from an operation.</param>
		public AgingBoundary(AgingChange<TContext>[] completes, AgingChange<TContext>[] accompanies, bool isAutonomous)
		{
			if (completes == null || completes.Length == 0)
				throw new ArgumentException("A boundary needs a change that completes it.", nameof(completes));
			Completes = completes;
			Accompanies = accompanies ?? Array.Empty<AgingChange<TContext>>();
			IsAutonomous = isAutonomous;
		}

		internal AgingChange<TContext>[] Completes { get; }
		internal AgingChange<TContext>[] Accompanies { get; }
		internal bool IsAutonomous { get; }
	}

	/// <summary>Gets out of a scene that interrupted. Its boundary is the end of the scene.</summary>
	public sealed class AgingResolveFlow<TContext>
	{
		public AgingResolveFlow(IAgingScene<TContext> scene, float limitSeconds, params AgingRule<TContext>[] rules)
			: this((object)scene, limitSeconds, rules) { }

		public AgingResolveFlow(AgingUIScene<TContext> scene, float limitSeconds, params AgingRule<TContext>[] rules)
			: this((object)scene, limitSeconds, rules) { }

		/// <summary>
		/// For every dialog of a kind the game reports that has no flow of its own. The rows have no scene: use
		/// <see cref="AgingRule{TContext}.When"/>.
		/// </summary>
		public AgingResolveFlow(DebugDialogKind dialog, float limitSeconds, params AgingRule<TContext>[] rules)
			: this(null, limitSeconds, rules, false) => Dialog = dialog;

		private AgingResolveFlow(object scene, float limitSeconds, AgingRule<TContext>[] rules)
			: this(scene ?? throw new ArgumentNullException(nameof(scene)), limitSeconds, rules, false) { }

		private AgingResolveFlow(object scene, float limitSeconds, AgingRule<TContext>[] rules, bool unused)
		{
			if (rules == null || rules.Length == 0)
				throw new ArgumentException("A flow needs rows.", nameof(rules));
			Scene = scene;
			LimitSeconds = limitSeconds;
			Rules = rules;
		}

		/// <summary>An <see cref="IAgingScene{TContext}"/> or an <see cref="AgingUIScene{TContext}"/>. Null when it is for a kind of dialog.</summary>
		internal object Scene { get; }

		/// <summary>The kind of dialog it is for. Null when it is for a scene.</summary>
		internal DebugDialogKind? Dialog { get; private set; }

		internal float LimitSeconds { get; }
		internal AgingRule<TContext>[] Rules { get; }
	}

	/// <summary>The part of a goal an agent may change: which flow to run when.</summary>
	public sealed class AgingStrategy<TContext>
	{
		/// <param name="retries">How many times a flow that did not reach its boundary is tried again.</param>
		public AgingStrategy(IAgingGoal<TContext> goal, int retries, params AgingRule<TContext>[] rules)
		{
			if (rules == null || rules.Length == 0)
				throw new ArgumentException("A strategy needs rows.", nameof(rules));
			Goal = goal ?? throw new ArgumentNullException(nameof(goal));
			Retries = retries;
			Rules = rules;
		}

		internal IAgingGoal<TContext> Goal { get; }
		internal int Retries { get; }
		internal AgingRule<TContext>[] Rules { get; }
	}

	/// <summary>A value of the way of playing that definitions read and a policy sets.</summary>
	public sealed class AgingParameter
	{
		public AgingParameter(AgingParameterType type, float initial, float minimum, float maximum, string meaning)
		{
			Type = type;
			Initial = initial;
			Minimum = minimum;
			Maximum = maximum;
			Meaning = meaning ?? throw new ArgumentNullException(nameof(meaning));
		}

		internal AgingParameterType Type { get; }

		/// <summary>The value while no policy sets it.</summary>
		internal float Initial { get; }

		internal float Minimum { get; }
		internal float Maximum { get; }
		internal string Meaning { get; }
	}

	/// <summary>A way of playing: values for parameters, and what may and should come of them.</summary>
	public sealed class AgingPolicy<TContext>
	{
		/// <param name="mayFail">Operations and flows that may fail under this policy, such as being hit. Null for none.</param>
		/// <param name="expects">Null for none.</param>
		public AgingPolicy(AgingSetting[] values, AgingAction<TContext>[] mayFail, AgingExpectation<TContext>[] expects)
		{
			Values = values ?? Array.Empty<AgingSetting>();
			MayFail = mayFail ?? Array.Empty<AgingAction<TContext>>();
			Expects = expects ?? Array.Empty<AgingExpectation<TContext>>();
		}

		internal AgingSetting[] Values { get; }
		internal AgingAction<TContext>[] MayFail { get; }
		internal AgingExpectation<TContext>[] Expects { get; }
	}

	/// <summary>What a run is for, and the goal and policy pairs it is made of.</summary>
	public sealed class AgingMission<TContext>
	{
		/// <param name="shortcuts">The flows whose shortcut may be used. Null for none.</param>
		public AgingMission(AgingMissionKind kind, float budgetSeconds, IAgingFlow<TContext>[] shortcuts, params AgingMissionEntry<TContext>[] entries)
		{
			if (entries == null || entries.Length == 0)
				throw new ArgumentException("A mission needs a goal and policy pair.", nameof(entries));
			Kind = kind;
			BudgetSeconds = budgetSeconds;
			Shortcuts = shortcuts ?? Array.Empty<IAgingFlow<TContext>>();
			Entries = entries;
		}

		internal AgingMissionKind Kind { get; }
		internal float BudgetSeconds { get; }
		internal IAgingFlow<TContext>[] Shortcuts { get; }
		internal AgingMissionEntry<TContext>[] Entries { get; }
	}

	/// <summary>A value definitions keep between calls. The runner holds it, in the scope it is read and written through.</summary>
	public sealed class AgingVariable
	{
		public AgingVariable(int initial) => Initial = initial;

		internal int Initial { get; }
	}

	/// <summary>A state in which the game takes only some operations, as in a tutorial.</summary>
	public sealed class AgingGuidance<TContext>
	{
		public AgingGuidance(IAgingCondition<TContext> isActive, params AgingAction<TContext>[] accepts)
		{
			if (accepts == null || accepts.Length == 0)
				throw new ArgumentException("A guidance needs the operations it accepts.", nameof(accepts));
			IsActive = isActive ?? throw new ArgumentNullException(nameof(isActive));
			Accepts = accepts;
		}

		internal IAgingCondition<TContext> IsActive { get; }
		internal AgingAction<TContext>[] Accepts { get; }
	}

	/// <summary>Operations that must not run, or that run only after a person approves.</summary>
	public sealed class AgingRestriction<TContext>
	{
		public AgingRestriction(AgingRestrictionKind kind, params AgingAction<TContext>[] covers)
		{
			if (covers == null || covers.Length == 0)
				throw new ArgumentException("A restriction needs the operations it covers.", nameof(covers));
			Kind = kind;
			Covers = covers;
		}

		internal AgingRestrictionKind Kind { get; }
		internal AgingAction<TContext>[] Covers { get; }
	}
}
