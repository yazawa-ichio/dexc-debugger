using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Dexc;
using Dexc.Navigation;
using Dexc.Tactics;
using UnityEngine;
#if UNITY_EDITOR || DEXC_AUTOPILOT
using Dexc.Autopilot;
#endif

namespace DexcDebugger.Samples.NavigationDemo
{
	/// <summary>What the parts of the demo fight read about the game. Public, so that parts written as a definition see it.</summary>
	public sealed class DemoFightState
	{
		public bool Reacts;
		public float Health = 1f;
	}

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

		sealed class TheOpponent : ITacticsChooser<DemoFightState>
		{
			public int Choose(TacticsView<DemoFightState> view, IReadOnlyList<TacticsSubject> subjects) => subjects.Count > 0 ? 0 : -1;
		}

		sealed class NoticeIsAboutItsNumber : ITacticsNoticeSubject
		{
			public bool TryGetSubject<T>(T notice, out int subject)
			{
				subject = notice is int id ? id : 0;
				return notice is int;
			}
		}

		sealed class OpponentWindsUpNearby : ITacticsCondition<DemoFightState>
		{
			public bool Holds(TacticsView<DemoFightState> view) => view.Context.Reacts && view.SinceOfSubject(WindUp) < 0.6f && view.Distance < 3.4f;
		}

		sealed class InReach : ITacticsCondition<DemoFightState>
		{
			public bool Holds(TacticsView<DemoFightState> view) => view.HasSubject && view.Distance < 1.7f;
		}

		sealed class Hurt : ITacticsCondition<DemoFightState>
		{
			public bool Holds(TacticsView<DemoFightState> view) => view.Context.Health < 0.35f;
		}

		sealed class Recovered : ITacticsCondition<DemoFightState>
		{
			public bool Holds(TacticsView<DemoFightState> view) => view.Context.Health > 0.7f;
		}

		// A swing that cannot be taken back once begun.
		sealed class Strike : ITacticsAction<DemoFightState>
		{
			public const float Seconds = 0.4f;

			public bool CanBeCutShort => false;

			public float LimitSeconds => 0f;

			public bool IsDone(TacticsView<DemoFightState> view) => view.ActionSeconds >= Seconds;

			public bool Moves(TacticsView<DemoFightState> view) => false;

			public MoveIntent Move(TacticsView<DemoFightState> view) => default;
		}

		// Backing out of reach until the attack that was announced is over.
		sealed class Dodge : ITacticsAction<DemoFightState>
		{
			public bool CanBeCutShort => false;

			public float LimitSeconds => 0f;

			public bool IsDone(TacticsView<DemoFightState> view) => view.SinceOfSubject(WindUp) >= 0.6f;

			public bool Moves(TacticsView<DemoFightState> view) => true;

			public MoveIntent Move(TacticsView<DemoFightState> view) => MoveIntent.Around(view.Subject.Position, 3.8f, MoveStance.Retreat);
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

		public static void Measure(StringBuilder report, string outputFolder)
		{
			report.AppendLine();
			report.AppendLine("a fight by a plan of Dexc Tactics, against an opponent that winds up 0.5 s before it hits");
			report.AppendLine("  parts compiled into the application");
			Play(report, "the plan reacts to the wind-up", Compose(), true);
			Play(report, "the same plan, policy: does not react", Compose(), false);
			MeasureWritten(report, outputFolder);
		}

		static TacticsPlan<DemoFightState> Compose()
		{
			var press = new TacticsStance<DemoFightState>(
				"Press",
				new TacticsRule<DemoFightState>(new InReach(), new Strike()),
				new TacticsRule<DemoFightState>(null, new TacticsMove<DemoFightState>(MoveStance.Approach, 1.3f))
			);
			var recover = new TacticsStance<DemoFightState>("Recover", new TacticsRule<DemoFightState>(null, new TacticsMove<DemoFightState>(MoveStance.Keep, 5f)));
			press.Switches = new[] { new TacticsSwitch<DemoFightState>(new Hurt(), recover) };
			recover.Switches = new[] { new TacticsSwitch<DemoFightState>(new Recovered(), press) };
			return new TacticsPlan<DemoFightState>(new TheOpponent(), new[] { new TacticsRule<DemoFightState>(new OpponentWindsUpNearby(), new Dodge()) }, press);
		}

		// The same parts and composition, written as a definition and run in the interpreter.
		static void MeasureWritten(StringBuilder report, string outputFolder)
		{
			report.AppendLine("  parts written as a definition, run in the interpreter (ILRuntime)");
#if UNITY_EDITOR || DEXC_AUTOPILOT
			var path = outputFolder + "/FightWritten.dll";
			if (!File.Exists(path))
			{
				path = Path.GetDirectoryName(Path.GetFullPath(outputFolder)) + "/FightWritten.dll";
			}

			if (!File.Exists(path))
			{
				report.AppendLine("    not run: FightWritten.dll was not found. The menu of the demo compiles it.");
				return;
			}

			var backend = new ILRuntimeBackend(new TacticsILRuntimeSetup<DemoFightState>());
			var load = Stopwatch.StartNew();
			using (var module = backend.Load(File.ReadAllBytes(path)))
			{
				var first = (TacticsPlan<DemoFightState>)module.Invoke("Written.Composition", "Build");
				load.Stop();
				report.AppendLine(Line("    loaded and composed in {0:F1} ms, host members not found: {1}", load.Elapsed.TotalMilliseconds, module.UnboundMembers.Count));
				Play(report, "the plan reacts to the wind-up", first, true);
				Play(report, "the same plan, policy: does not react", (TacticsPlan<DemoFightState>)module.Invoke("Written.Composition", "Build"), false);
			}
#else
			report.AppendLine("    not run: this build has no interpreter (DEXC_AUTOPILOT is not defined).");
#endif
		}

		static void Play(StringBuilder report, string name, TacticsPlan<DemoFightState> plan, bool reacts)
		{
			var counts = new Counts();
			var fight = new DemoFightState { Reacts = reacts };
			var ability = new MoveAbility();
			var mover = new NearMover(ability);
			var walker = new DemoWalker(ability, 5f, s_Start);
			var subjects = new List<TacticsSubject> { new TacticsSubject { Id = OpponentId, Position = s_Opponent } };
			var opponentHealth = 1f;
			var windUpAt = -1f;
			var windUps = 0;
			var hitsTaken = 0;
			var strikesLanded = 0;
			var frames = 0;
			var lowest = 1f;
			var now = 0f;
			var missed = 0;
			var ticks = 0L;
			var slowest = 0L;
			var times = new List<long>(60 * 90);
			var collections = System.GC.CollectionCount(0);
			using (var brain = new TacticsBrain<DemoFightState>(plan, counts))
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

					var before = Stopwatch.GetTimestamp();
					var intent = brain.Decide(fight, walker.Position + Vector3.up * 0.5f, subjects, DeltaTime);
					var took = Stopwatch.GetTimestamp() - before;
					ticks += took;
					times.Add(took);
					slowest = System.Math.Max(slowest, took);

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
			counts.ByLine.TryGetValue("action Strike <- InReach", out var strikesBegun);
			report.AppendLine(
				Line(
					"    {0}: result={1} seconds={2:F1} windUps={3} hitsTaken={4} lowestHealth={5:F2} strikesBegun={6} strikesLanded={7} dodges={8} dodgesHeldByAStrike={9} timesRecovering={10} falls={11} travelled={12:F1}",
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
			times.Sort();
			report.AppendLine(
				Line(
					"      decisions={0} meanMicroseconds={1:F2} medianMicroseconds={4:F2} percentile99Microseconds={5:F2} slowestMicroseconds={2:F1} collections={3}",
					frames,
					ticks * 1e6 / Stopwatch.Frequency / System.Math.Max(1, frames),
					slowest * 1e6 / Stopwatch.Frequency,
					System.GC.CollectionCount(0) - collections,
					times[times.Count / 2] * 1e6 / Stopwatch.Frequency,
					times[times.Count * 99 / 100] * 1e6 / Stopwatch.Frequency
				)
			);
			if (reacts && dodges == 0 && held == 0)
			{
				report.AppendLine("      NO NOTICE WAS ACTED ON: the notices of Dexc did not arrive, or the plan never saw them.");
			}

			report.AppendLine("      first choices: " + string.Join("; ", counts.First));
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
