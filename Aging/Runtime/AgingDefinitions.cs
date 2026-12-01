namespace Dexc.Aging
{
	/// <summary>A value read from the game. Reading it changes nothing.</summary>
	public interface IAgingValue<TContext, T>
	{
		/// <summary>It changes with time alone, as a position or a timer does.</summary>
		bool ChangesOverTime { get; }

		T Read(TContext context);
	}

	/// <summary>A unit in which an input means one thing: a menu, a battle, a dialog.</summary>
	public interface IAgingScene<TContext>
	{
		AgingSceneKind Kind { get; }

		/// <summary>Operations that can always run in the scene. Empty for a scene that takes no input.</summary>
		AgingAction<TContext>[] Guaranteed { get; }

		bool IsActive(TContext context);

		bool IsAccepting(TContext context);

		/// <summary>A value that splits the structure key within the scene. Zero when it needs no split.</summary>
		int Variant(TContext context);
	}

	/// <summary>Tells which listed UI element an operation is for.</summary>
	public interface IAgingElement<TContext>
	{
		AgingUIAction Action { get; }

		AgingReaction<TContext> Expects { get; }

		/// <summary>Running it again could take effect twice, as in spending or buying.</summary>
		bool TakesEffectTwice { get; }

		bool Matches(TContext context, AgingUIElement element);

		/// <summary>The text to enter or the item to select. Null for a press.</summary>
		string Value(TContext context);
	}

	/// <summary>The condition of one row. Its class name is how the row is recorded.</summary>
	public interface IAgingCondition<TContext>
	{
		bool Holds(TContext context);
	}

	/// <summary>Picks operations by the situation until its boundary is reached.</summary>
	public interface IAgingFlow<TContext>
	{
		AgingBoundary<TContext> Boundary { get; }

		/// <summary>Rows for each scene it passes, in the order they are tried. The first row's scene is where it starts.</summary>
		AgingRule<TContext>[] Rules { get; }

		/// <summary>Rows that reach the same boundary by a shortcut. Null when it has none.</summary>
		AgingRule<TContext>[] Shortcut { get; }

		float LimitSeconds { get; }

		/// <summary>Zero for no limit.</summary>
		int LimitOperations { get; }

		bool Requires(TContext context);
	}

	/// <summary>The part of a goal a person approves: what reaching it means.</summary>
	public interface IAgingGoal<TContext>
	{
		IAgingCondition<TContext>[] Invariants { get; }

		float LimitSeconds { get; }

		bool IsAchieved(TContext context);

		/// <summary>A number that grows as the goal gets closer. The goal stalls while it does not grow.</summary>
		float Progress(TContext context);
	}
}
