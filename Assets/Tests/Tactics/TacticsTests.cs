using System.Collections.Generic;
using Dexc;
using Dexc.Navigation;
using Dexc.Tactics;
using NUnit.Framework;
using UnityEngine;

namespace DexcDebugger.Tests.Tactics
{
	public sealed class TacticsTests
	{
		const string Attack = "Test.EnemyAttack";

		// What the test stands in for the game with.
		sealed class Fight
		{
			public float Health = 1f;
			public bool Skilled = true;
			public bool StrikeLanded;
		}

		sealed class Nearest : ITacticsChooser<Fight>
		{
			public int Choose(TacticsView<Fight> view, IReadOnlyList<TacticsSubject> subjects)
			{
				var best = -1;
				for (var i = 0; i < subjects.Count; i++)
				{
					if (
						best < 0
						|| (subjects[i].Position - view.Position).sqrMagnitude < (subjects[best].Position - view.Position).sqrMagnitude
					)
					{
						best = i;
					}
				}

				return best;
			}
		}

		sealed class SubjectAttacks : ITacticsCondition<Fight>
		{
			public bool Holds(TacticsView<Fight> view) => view.Context.Skilled && view.SinceOfSubject(Attack) < 0.5f;
		}

		sealed class InReach : ITacticsCondition<Fight>
		{
			public bool Holds(TacticsView<Fight> view) => view.HasSubject && view.Distance < 1.5f;
		}

		sealed class Hurt : ITacticsCondition<Fight>
		{
			public bool Holds(TacticsView<Fight> view) => view.Context.Health < 0.3f;
		}

		sealed class Recovered : ITacticsCondition<Fight>
		{
			public bool Holds(TacticsView<Fight> view) => view.Context.Health > 0.8f;
		}

		// Cannot be cut short, and is over once the strike has landed.
		sealed class Strike : ITacticsAction<Fight>
		{
			public bool CanBeCutShort => false;

			public float LimitSeconds => 1f;

			public bool IsDone(TacticsView<Fight> view) => view.Context.StrikeLanded;

			public bool Moves(TacticsView<Fight> view) => false;

			public MoveIntent Move(TacticsView<Fight> view) => default;
		}

		sealed class Dodge : ITacticsAction<Fight>
		{
			public bool CanBeCutShort => false;

			public float LimitSeconds => 0f;

			public bool IsDone(TacticsView<Fight> view) => view.ActionSeconds >= 0.3f;

			public bool Moves(TacticsView<Fight> view) => true;

			public MoveIntent Move(TacticsView<Fight> view) => MoveIntent.Around(view.Subject.Position, 4f, MoveStance.Retreat);
		}

		sealed class Subjects : ITacticsNoticeSubject
		{
			public bool TryGetSubject<T>(T notice, out int subject)
			{
				subject = notice is int id ? id : 0;
				return notice is int;
			}
		}

		sealed class Lines : ITacticsRecord
		{
			public readonly List<string> All = new List<string>();

			public void Write(string kind, string name, string because) =>
				All.Add(kind + " " + name + (because != null ? " <- " + because : ""));
		}

		static TacticsPlan<Fight> Plan(out Strike strike, out Dodge dodge)
		{
			strike = new Strike();
			dodge = new Dodge();
			var press = new TacticsStance<Fight>(
				"Press",
				new TacticsRule<Fight>(new InReach(), strike),
				new TacticsRule<Fight>(null, new TacticsMove<Fight>(MoveStance.Approach, 1.2f))
			);
			var recover = new TacticsStance<Fight>("Recover", new TacticsRule<Fight>(null, new TacticsMove<Fight>(MoveStance.Keep, 6f)));
			press.Switches = new[] { new TacticsSwitch<Fight>(new Hurt(), recover) };
			recover.Switches = new[] { new TacticsSwitch<Fight>(new Recovered(), press) };
			return new TacticsPlan<Fight>(new Nearest(), new[] { new TacticsRule<Fight>(new SubjectAttacks(), dodge) }, press);
		}

		static readonly TacticsSubject[] s_Far =
		{
			new TacticsSubject { Id = 7, Position = new Vector3(5f, 0f, 0f) },
		};
		static readonly TacticsSubject[] s_Near =
		{
			new TacticsSubject { Id = 7, Position = new Vector3(1f, 0f, 0f) },
		};

		[Test]
		public void AReaction_ComesBeforeTheStance_AndCutsIntoWhatMayBeCutShort()
		{
			var lines = new Lines();
			var fight = new Fight();
			using (var brain = new TacticsBrain<Fight>(Plan(out _, out var dodge), lines))
			{
				// Far away: the stance moves closer, and that goes to the mover alongside.
				var intent = brain.Decide(fight, Vector3.zero, s_Far, 0.1f);
				Assert.IsInstanceOf<TacticsMove<Fight>>(intent.Action);
				Assert.IsTrue(intent.Began);
				Assert.IsTrue(intent.HasMove);
				Assert.AreEqual(MoveStance.Approach, intent.Move.Stance);

				// The subject starts an attack. Moving may be cut short, so the reaction takes over at once.
				brain.Note(Attack, 7);
				intent = brain.Decide(fight, Vector3.zero, s_Far, 0.1f);
				Assert.AreSame(dodge, intent.Action);
				Assert.AreEqual(MoveStance.Retreat, intent.Move.Stance);

				// Only one action runs: the dodge goes on although the stance would move closer.
				intent = brain.Decide(fight, Vector3.zero, s_Far, 0.1f);
				Assert.AreSame(dodge, intent.Action);
				Assert.IsFalse(intent.Began);
			}

			CollectionAssert.AreEqual(
				new[] { "subject 7 <- Nearest", "action Move.Approach", "cut Move.Approach <- Dodge", "reaction Dodge <- SubjectAttacks" },
				lines.All
			);
		}

		[Test]
		public void AReaction_IsHeld_WhileWhatRunsMayNotBeCutShort()
		{
			var lines = new Lines();
			var fight = new Fight();
			using (var brain = new TacticsBrain<Fight>(Plan(out var strike, out var dodge), lines))
			{
				Assert.AreSame(strike, brain.Decide(fight, Vector3.zero, s_Near, 0.1f).Action);
				brain.Note(Attack, 7);
				Assert.AreSame(strike, brain.Decide(fight, Vector3.zero, s_Near, 0.1f).Action);
				Assert.AreSame(strike, brain.Decide(fight, Vector3.zero, s_Near, 0.1f).Action);

				// The strike lands, and the reaction that was waiting begins in the same decision.
				fight.StrikeLanded = true;
				Assert.AreSame(dodge, brain.Decide(fight, Vector3.zero, s_Near, 0.1f).Action);
				Assert.AreEqual("Press: done Strike; Press: reaction Dodge <- SubjectAttacks", brain.LastChoice);
			}

			CollectionAssert.AreEqual(
				new[]
				{
					"subject 7 <- Nearest",
					"action Strike <- InReach",
					"held Dodge <- Strike",
					"done Strike",
					"reaction Dodge <- SubjectAttacks",
				},
				lines.All
			);
		}

		[Test]
		public void AnAction_PastItsLimit_IsEndedAsWithoutEffect_AndTheStanceChangesByItsCondition()
		{
			var lines = new Lines();
			var fight = new Fight();
			using (var brain = new TacticsBrain<Fight>(Plan(out var strike, out _), lines))
			{
				Assert.AreSame(strike, brain.Decide(fight, Vector3.zero, s_Near, 0.1f).Action);

				// The strike never lands. Past its limit it is given up, and since health dropped the stance changes.
				fight.Health = 0.2f;
				var intent = brain.Decide(fight, Vector3.zero, s_Near, 1.1f);
				Assert.AreEqual("Recover", brain.Stance.Name);
				Assert.AreEqual(MoveStance.Keep, intent.Move.Stance);

				fight.Health = 0.9f;
				brain.Decide(fight, Vector3.zero, s_Far, 0.1f);
				Assert.AreEqual("Press", brain.Stance.Name);
			}

			CollectionAssert.AreEqual(
				new[]
				{
					"subject 7 <- Nearest",
					"action Strike <- InReach",
					"no-effect Strike",
					"stance Recover <- Hurt",
					"action Move.Keep",
					"stance Press <- Recovered",
					"cut Move.Keep <- Move.Approach",
					"action Move.Approach",
				},
				lines.All
			);
		}

		[Test]
		public void TheSameFacts_AndTheSamePolicy_LeadToTheSameChoices_AndAnotherPolicyToOthers()
		{
			Assert.AreEqual(Play(true), Play(true));
			Assert.AreNotEqual(Play(true), Play(false));
			StringAssert.Contains("reaction Dodge", Play(true));
			StringAssert.DoesNotContain("Dodge", Play(false));
		}

		static string Play(bool skilled)
		{
			var lines = new Lines();
			var fight = new Fight { Skilled = skilled };
			using (var brain = new TacticsBrain<Fight>(Plan(out _, out _), lines))
			{
				for (var step = 0; step < 60; step++)
				{
					if (step % 20 == 10)
					{
						brain.Note(Attack, 7);
					}

					fight.StrikeLanded = step % 7 == 3;
					brain.Decide(fight, Vector3.zero, step < 30 ? s_Far : s_Near, 0.05f);
				}
			}

			return string.Join("\n", lines.All);
		}

		[Test]
		public void WhatTheGameTells_ThroughTheNoticesOfDexc_ReachesTheView_UntilTheBrainIsDisposed()
		{
			var fight = new Fight();
			var brain = new TacticsBrain<Fight>(Plan(out _, out var dodge));
			brain.Listen(Attack, new Subjects());
			brain.Decide(fight, Vector3.zero, s_Far, 0.1f);

			// About another subject: not a reason to react to this one.
			DebugNotice.Notify(Attack, 8);
			Assert.AreNotSame(dodge, brain.Decide(fight, Vector3.zero, s_Far, 0.1f).Action);

			DebugNotice.Notify(Attack, 7);
			Assert.AreSame(dodge, brain.Decide(fight, Vector3.zero, s_Far, 0.1f).Action);

			brain.Dispose();
			var other = new TacticsBrain<Fight>(Plan(out _, out var otherDodge));
			other.Decide(fight, Vector3.zero, s_Far, 0.1f);
			DebugNotice.Notify(Attack, 7);
			Assert.AreNotSame(otherDodge, other.Decide(fight, Vector3.zero, s_Far, 0.1f).Action);
			other.Dispose();
		}
	}
}
