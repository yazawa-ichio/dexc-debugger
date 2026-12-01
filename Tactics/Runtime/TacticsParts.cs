using System.Collections.Generic;
using Dexc.Navigation;
using UnityEngine;

namespace Dexc.Tactics
{
	/// <summary>Something a decision is about: an enemy, an ally, a thing to pick up. The application lists them.</summary>
	public struct TacticsSubject
	{
		/// <summary>The application's own number for it. It ties notices and records to the subject.</summary>
		public int Id;

		public Vector3 Position;
	}

	/// <summary>
	/// Says whether something holds, from what a <see cref="TacticsView{TContext}"/> shows. A part: it keeps nothing
	/// between calls. Its class name is how it is recorded.
	/// </summary>
	public interface ITacticsCondition<TContext>
	{
		bool Holds(TacticsView<TContext> view);
	}

	/// <summary>
	/// One thing to do, with a beginning and an end. A part: it keeps nothing between calls; how long it has run is in
	/// the view. What the game does for it is the application's business. Its class name is how it is recorded.
	/// </summary>
	public interface ITacticsAction<TContext>
	{
		/// <summary>Whether something else may take its place before it is done.</summary>
		bool CanBeCutShort { get; }

		/// <summary>The time by which it should be done. Past it, it is ended and recorded as without effect. Zero for none.</summary>
		float LimitSeconds { get; }

		/// <summary>Whether what it was for has happened.</summary>
		bool IsDone(TacticsView<TContext> view);

		/// <summary>Whether it moves while it runs.</summary>
		bool Moves(TacticsView<TContext> view);

		/// <summary>How to move. Asked only when <see cref="Moves"/> said so.</summary>
		MoveIntent Move(TacticsView<TContext> view);
	}

	/// <summary>Picks which subject the decisions are about. Part of what is composed, not of the foundation.</summary>
	public interface ITacticsChooser<TContext>
	{
		/// <summary>The place of the chosen subject in the list, or a negative number for none.</summary>
		int Choose(TacticsView<TContext> view, IReadOnlyList<TacticsSubject> subjects);
	}

	/// <summary>Tells which subject a notice from the game is about. The game alone knows what its notices carry.</summary>
	public interface ITacticsNoticeSubject
	{
		bool TryGetSubject<T>(T notice, out int subject);
	}

	/// <summary>Takes down what was chosen and why.</summary>
	public interface ITacticsRecord
	{
		/// <param name="kind">"subject", "stance", "action", "reaction", "held", "done", "no-effect" or "cut".</param>
		/// <param name="name">What it is about: a stance, the class of an action, the number of a subject.</param>
		/// <param name="because">The class of the condition that held, or null.</param>
		void Write(string kind, string name, string because);
	}

	/// <summary>One row: when the condition holds, do the action.</summary>
	public sealed class TacticsRule<TContext>
	{
		/// <param name="condition">Null for a row that always holds.</param>
		public TacticsRule(ITacticsCondition<TContext> condition, ITacticsAction<TContext> action)
		{
			Condition = condition;
			Action = action;
		}

		public ITacticsCondition<TContext> Condition { get; }

		public ITacticsAction<TContext> Action { get; }
	}

	/// <summary>One way out of a stance: when the condition holds, change to the other stance.</summary>
	public sealed class TacticsSwitch<TContext>
	{
		public TacticsSwitch(ITacticsCondition<TContext> condition, TacticsStance<TContext> to)
		{
			Condition = condition;
			To = to;
		}

		public ITacticsCondition<TContext> Condition { get; }

		public TacticsStance<TContext> To { get; }
	}

	/// <summary>
	/// A broad way of behaving that excludes the others: pressing, backing off to recover. It holds the rows that are
	/// tried in order while it lasts, and the ways out of it.
	/// </summary>
	public sealed class TacticsStance<TContext>
	{
		public TacticsStance(string name, params TacticsRule<TContext>[] rules)
		{
			Name = name;
			Rules = rules;
		}

		public string Name { get; }

		public TacticsRule<TContext>[] Rules { get; }

		/// <summary>Set after the stances exist, since two stances may lead to each other.</summary>
		public TacticsSwitch<TContext>[] Switches { get; set; } = new TacticsSwitch<TContext>[0];
	}

	/// <summary>What is composed for one kind of fight: who to face, what cuts in, and the stances.</summary>
	public sealed class TacticsPlan<TContext>
	{
		/// <param name="chooser">Null to face no subject.</param>
		/// <param name="reactions">Rows tried before everything else, in order. They cut into what is going on.</param>
		public TacticsPlan(ITacticsChooser<TContext> chooser, TacticsRule<TContext>[] reactions, TacticsStance<TContext> start)
		{
			Chooser = chooser;
			Reactions = reactions ?? new TacticsRule<TContext>[0];
			Start = start;
		}

		public ITacticsChooser<TContext> Chooser { get; }

		public TacticsRule<TContext>[] Reactions { get; }

		public TacticsStance<TContext> Start { get; }
	}

	/// <summary>What was decided for now.</summary>
	public struct TacticsIntent<TContext>
	{
		/// <summary>What to do, or null for nothing.</summary>
		public ITacticsAction<TContext> Action;

		/// <summary>Whether the action began with this decision.</summary>
		public bool Began;

		public bool HasMove;

		/// <summary>How to move, for the near-range mover of Dexc Navigation. Valid when <see cref="HasMove"/>.</summary>
		public MoveIntent Move;
	}

	/// <summary>Moving in relation to the subject, until something else takes its place. A part every plan may use.</summary>
	public sealed class TacticsMove<TContext> : ITacticsAction<TContext>
	{
		readonly MoveStance m_Stance;
		readonly float m_Distance;

		public TacticsMove(MoveStance stance, float distance)
		{
			m_Stance = stance;
			m_Distance = distance;
		}

		public bool CanBeCutShort => true;

		public float LimitSeconds => 0f;

		public bool IsDone(TacticsView<TContext> view) => !view.HasSubject;

		public bool Moves(TacticsView<TContext> view) => view.HasSubject;

		public MoveIntent Move(TacticsView<TContext> view) => MoveIntent.Around(view.Subject.Position, m_Distance, m_Stance);

		public override string ToString() => "Move." + m_Stance;
	}
}
