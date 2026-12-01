using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Dexc;
using Dexc.Navigation;
using Dexc.Tactics;
using UnityEngine;

namespace DexcDebugger.Samples.NavigationDemo
{
	/// <summary>
	/// A fight against one opponent that winds up before every attack, played by a plan of Dexc Tactics. The opponent
	/// tells of its wind-up through the notices of Dexc; the plan reacts to that, or does not, by the policy. Moving
	/// goes through the near-range mover of Dexc Navigation. Everything about this fight, the opponent, the strike and
	/// the dodge, is the application's.
	/// </summary>
	public static class DemoFight
	{
		public const string WindUp = "NavigationDemo.WindUp";

		const float DeltaTime = 1f / 60f;
		const int OpponentId = 1;

		static readonly Vector3 s_Opponent = new Vector3(0f, 0f, 40f);
		static readonly Vector3 s_Start = new Vector3(-5f, 0f, 36f);

		/// <summary>What the parts read about the game.</summary>
		sealed class Fight
		{
			public bool Reacts;
			public float Health = 1f;
		}

		sealed class TheOpponent : ITacticsChooser<Fight>
		{
			public int Choose(TacticsView<Fight> view, IReadOnlyList<TacticsSubject> subjects) => subjects.Count > 0 ? 0 : -1;
		}

		sealed class NoticeIsAboutItsNumber : ITacticsNoticeSubject
		{
			public bool TryGetSubject<T>(T notice, out int subject)
			{
				subject = notice is int id ? id : 0;
				return notice is int;
			}
		}

		sealed class OpponentWindsUpNearby : ITacticsCondition<Fight>
		{
			public bool Holds(TacticsView<Fight> view) => view.Context.Reacts && view.SinceOfSubject(WindUp) < 0.6f && view.Distance < 3.4f;
		}

		sealed class InReach : ITacticsCondition<Fight>
		{
			public bool Holds(TacticsView<Fight> view) => view.HasSubject && view.Distance < 1.7f;
		}

		sealed class Hurt : ITacticsCondition<Fight>
		{
			public bool Holds(TacticsView<Fight> view) => view.Context.Health < 0.35f;
		}

		sealed class Recovered : ITacticsCondition<Fight>
		{
			public bool Holds(TacticsView<Fight> view) => view.Context.Health > 0.7f;
		}

		// A swing that cannot be taken back once begun.
		sealed class Strike : ITacticsAction<Fight>
		{
			public const float Seconds = 0.4f;

			public bool CanBeCutShort => false;

			public float LimitSeconds => 0f;

			public bool IsDone(TacticsView<Fight> view) => view.ActionSeconds >= Seconds;

			public bool Moves(TacticsView<Fight> view) => false;

			public MoveIntent Move(TacticsView<Fight> view) => default;
		}

		// Backing out of reach until the attack that was announced is over.
		sealed class Dodge : ITacticsAction<Fight>
		{
			public bool CanBeCutShort => false;

			public float LimitSeconds => 0f;

			public bool IsDone(TacticsView<Fight> view) => view.SinceOfSubject(WindUp) >= 0.6f;

			public bool Moves(TacticsView<Fight> view) => true;

			public MoveIntent Move(TacticsView<Fight> view) => MoveIntent.Around(view.Subject.Position, 3.8f, MoveStance.Retreat);
		}

		sealed class Counts : ITacticsRecord
		{
			public readonly Dictionary<string, int> ByLine = new Dictionary<string, int>();
			public readonly List<string> First = new List<string>();

			public void Write(string kind, string name, string because)
			{
				var line = kind + " " + name + (because != null ? " <- " + because : "");
				ByLine.TryGetValue(line, out var count);
				ByLine[line] = count + 1;
				if (First.Count < 14)
				{
					First.Add(line);
				}
			}
		}

		public static void Measure(StringBuilder report)
		{
			report.AppendLine();
			report.AppendLine("a fight by a plan of Dexc Tactics, against an opponent that winds up 0.5 s before it hits");
			Play(report, "the plan reacts to the wind-up", true);
			Play(report, "the same plan, policy: does not react", false);
		}

		static void Play(StringBuilder report, string name, bool reacts)
		{
			var strike = new Strike();
			var press = new TacticsStance<Fight>(
				"Press",
				new TacticsRule<Fight>(new InReach(), strike),
				new TacticsRule<Fight>(null, new TacticsMove<Fight>(MoveStance.Approach, 1.3f))
			);
			var recover = new TacticsStance<Fight>("Recover", new TacticsRule<Fight>(null, new TacticsMove<Fight>(MoveStance.Keep, 5f)));
			press.Switches = new[] { new TacticsSwitch<Fight>(new Hurt(), recover) };
			recover.Switches = new[] { new TacticsSwitch<Fight>(new Recovered(), press) };
			var plan = new TacticsPlan<Fight>(new TheOpponent(), new[] { new TacticsRule<Fight>(new OpponentWindsUpNearby(), new Dodge()) }, press);

			var counts = new Counts();
			var fight = new Fight { Reacts = reacts };
			var ability = new MoveAbility();
			var mover = new NearMover(ability);
			var walker = new DemoWalker(ability, 5f, s_Start);
			var subjects = new List<TacticsSubject> { new TacticsSubject { Id = OpponentId, Position = s_Opponent } };
			var opponentHealth = 1f;
			var windUpAt = -1f;
			var windUps = 0;
			var hitsTaken = 0;
			var strikesLanded = 0;
			var strikesBegun = 0;
			var frames = 0;
			var lowest = 1f;
			var now = 0f;
			var missed = 0;
			using (var brain = new TacticsBrain<Fight>(plan, counts))
			{
				brain.Listen(WindUp, new NoticeIsAboutItsNumber());
				for (; frames < 60 * 90 && opponentHealth > 0f && fight.Health > 0f; frames++)
				{
					now = frames * DeltaTime;

					// The opponent: winds up every two seconds, and hits half a second later whatever is within its reach.
					if (frames % 120 == 60)
					{
						windUpAt = now;
						windUps++;
						DebugNotice.Notify(WindUp, OpponentId);
					}

					if (windUpAt >= 0f && now - windUpAt >= 0.5f)
					{
						windUpAt = -1f;
						if (Flat(walker.Position - s_Opponent).magnitude < 2.6f)
						{
							hitsTaken++;
							fight.Health -= 0.25f;
						}
					}

					fight.Health = Mathf.Min(1f, fight.Health + 0.04f * DeltaTime);
					lowest = Mathf.Min(lowest, fight.Health);

					var intent = brain.Decide(fight, walker.Position + Vector3.up * 0.5f, subjects, DeltaTime);
					if (intent.Action == strike && intent.Began)
					{
						strikesBegun++;
					}

					var decision = default(MoveDecision);
					if (intent.HasMove)
					{
						decision = mover.Decide(walker.Position, intent.Move, DeltaTime);
					}

					walker.Step(decision, DeltaTime);

					// A strike that ended: the record says so. It lands when the opponent is in reach at that moment.
					counts.ByLine.TryGetValue("done Strike", out var done);
					if (done > strikesLanded + missed)
					{
						if (Flat(walker.Position - s_Opponent).magnitude < 1.9f)
						{
							strikesLanded++;
							opponentHealth -= 0.04f;
						}
						else
						{
							missed++;
						}
					}
				}
			}

			counts.ByLine.TryGetValue("reaction Dodge <- OpponentWindsUpNearby", out var dodges);
			counts.ByLine.TryGetValue("held Dodge <- Strike", out var held);
			counts.ByLine.TryGetValue("stance Recover <- Hurt", out var recovers);
			report.AppendLine(
				Line(
					"  {0}: result={1} seconds={2:F1} windUps={3} hitsTaken={4} lowestHealth={5:F2} strikesBegun={6} strikesLanded={7} dodges={8} dodgesHeldByAStrike={9} timesRecovering={10} falls={11} travelled={12:F1}",
					name,
					opponentHealth <= 0f ? "opponent down" : fight.Health <= 0f ? "walker down" : "time up",
					frames * DeltaTime,
					windUps,
					hitsTaken,
					lowest,
					strikesBegun,
					strikesLanded,
					dodges,
					held,
					recovers,
					walker.Falls,
					walker.Travelled
				)
			);
			if (reacts && dodges == 0 && held == 0)
			{
				report.AppendLine("    NO NOTICE WAS ACTED ON: the notices of Dexc did not arrive, or the plan never saw them.");
			}

			report.AppendLine("    first choices: " + string.Join("; ", counts.First));
		}

		static Vector3 Flat(Vector3 vector)
		{
			vector.y = 0f;
			return vector;
		}

		static string Line(string format, params object[] arguments)
		{
			return string.Format(CultureInfo.InvariantCulture, format, arguments);
		}
	}
}
