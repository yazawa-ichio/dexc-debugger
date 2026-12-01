using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Dexc.Aging;
using Dexc.Autopilot;
using Dexc.Tactics;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DexcDebugger.Tests.Tactics
{
	/// <summary>The game of this test, as the definitions of Dexc Aging see it. It keeps the brain of the fight.</summary>
	public sealed class TestBattleContext : AgingContext<TestBattleContext>, ITacticsHost<TestBattleContext>
	{
		public bool Fighting;
		public bool Skilled = true;
		public bool StrikeLanded;
		public int Wins;

		TacticsPlan<TestBattleContext> m_Plan;

		public TacticsBrain<TestBattleContext> Brain { get; private set; }

		public TacticsBrain<TestBattleContext> Fight(TacticsPlan<TestBattleContext> plan)
		{
			// Definitions that are loaded again bring a new plan, whose parts are new objects.
			if (m_Plan != plan)
			{
				Brain?.Dispose();
				Brain = new TacticsBrain<TestBattleContext>(plan);
				m_Plan = plan;
			}

			return Brain;
		}
	}

	/// <summary>
	/// A fight composed with Dexc Tactics, written as definitions of Dexc Aging and run by its runner: the flow gives the
	/// operation of the action the plan chose, and the choices are in the record.
	/// </summary>
	public sealed class TacticsAgingTests
	{
		const string Source =
			@"
using System.Collections.Generic;
using Dexc.Aging;
using Dexc.Navigation;
using Dexc.Tactics;
using DexcDebugger.Tests.Tactics;
using UnityEngine.InputSystem.LowLevel;

public sealed class TheOnlyOne : ITacticsChooser<TestBattleContext>
{
	public int Choose(TacticsView<TestBattleContext> view, IReadOnlyList<TacticsSubject> subjects) => subjects.Count > 0 ? 0 : -1;
}

public sealed class SubjectAttacks : ITacticsCondition<TestBattleContext>
{
	public bool Holds(TacticsView<TestBattleContext> view) => view.Context.Skilled && view.SinceOfSubject(""Test.EnemyAttack"") < 0.5f;
}

public sealed class InReach : ITacticsCondition<TestBattleContext>
{
	public bool Holds(TacticsView<TestBattleContext> view) => view.HasSubject && view.Distance < 1.5f;
}

public sealed class Strike : ITacticsAction<TestBattleContext>
{
	public bool CanBeCutShort => false;
	public float LimitSeconds => 2f;
	public bool IsDone(TacticsView<TestBattleContext> view) => view.Context.StrikeLanded;
	public bool Moves(TacticsView<TestBattleContext> view) => false;
	public MoveIntent Move(TacticsView<TestBattleContext> view) => default;
}

public sealed class Dodge : ITacticsAction<TestBattleContext>
{
	public bool CanBeCutShort => false;
	public float LimitSeconds => 0f;
	public bool IsDone(TacticsView<TestBattleContext> view) => view.ActionSeconds >= 0.6f;
	public bool Moves(TacticsView<TestBattleContext> view) => false;
	public MoveIntent Move(TacticsView<TestBattleContext> view) => default;
}

public sealed class BattlePlan
{
	public readonly Strike Strike = new Strike();
	public readonly Dodge Dodge = new Dodge();
	public readonly TacticsPlan<TestBattleContext> Plan;

	public BattlePlan()
	{
		var press = new TacticsStance<TestBattleContext>(""Press"", new TacticsRule<TestBattleContext>(new InReach(), Strike));
		Plan = new TacticsPlan<TestBattleContext>(new TheOnlyOne(), new[] { new TacticsRule<TestBattleContext>(new SubjectAttacks(), Dodge) }, press);
	}
}

public sealed class WinCount : IAgingValue<TestBattleContext, int>
{
	public bool ChangesOverTime => false;
	public int Read(TestBattleContext context) => context.Wins;
}

public sealed class Battle : IAgingScene<TestBattleContext>
{
	private readonly AgingOperation<TestBattleContext> m_Strike;

	public Battle(AgingOperation<TestBattleContext> strike) => m_Strike = strike;

	public AgingSceneKind Kind => AgingSceneKind.RealTime;
	public AgingAction<TestBattleContext>[] Guaranteed => new[] { AgingAction<TestBattleContext>.Do(m_Strike) };
	public bool IsActive(TestBattleContext context) => context.Fighting;
	public bool IsAccepting(TestBattleContext context) => context.Fighting;
	public int Variant(TestBattleContext context) => 0;
}

public sealed class WinBattle : IAgingFlow<TestBattleContext>
{
	private readonly AgingRule<TestBattleContext>[] m_Rules;

	public WinBattle(Battle battle, BattlePlan plan, AgingBoundary<TestBattleContext> won, AgingOperation<TestBattleContext> strike, AgingOperation<TestBattleContext> dodge)
	{
		Boundary = won;
		m_Rules = new[]
		{
			AgingRule<TestBattleContext>.In(battle, new TacticsDoes<TestBattleContext>(plan.Plan, plan.Dodge), AgingAction<TestBattleContext>.Do(dodge)),
			AgingRule<TestBattleContext>.In(battle, new TacticsDoes<TestBattleContext>(plan.Plan, plan.Strike), AgingAction<TestBattleContext>.Do(strike)),
		};
	}

	public AgingBoundary<TestBattleContext> Boundary { get; }
	public AgingRule<TestBattleContext>[] Rules => m_Rules;
	public AgingRule<TestBattleContext>[] Shortcut => null;
	public float LimitSeconds => 120f;
	public int LimitOperations => 0;
	public bool Requires(TestBattleContext context) => true;
}

public sealed class WinOnce : IAgingGoal<TestBattleContext>
{
	public IAgingCondition<TestBattleContext>[] Invariants => new IAgingCondition<TestBattleContext>[0];
	public float LimitSeconds => 600f;
	public bool IsAchieved(TestBattleContext context) => context.Wins >= 1;
	public float Progress(TestBattleContext context) => context.Wins;
}

public sealed class Always : IAgingCondition<TestBattleContext>
{
	public bool Holds(TestBattleContext context) => true;
}

public static class AgingEntry
{
	public static void Declare(AgingSet<TestBattleContext> set)
	{
		var plan = new BattlePlan();
		var choice = new TacticsChoice<TestBattleContext>(plan.Plan);
		set.Add(choice, ""BattleChoice"", ""Battle/BattleChoice.cs"");
		// The plan chooses by itself, so the change of its choice is declared as a boundary that happens by itself.
		set.Add(new AgingBoundary<TestBattleContext>(new[] { AgingChange<TestBattleContext>.Of(choice, AgingDirection.Change) }, null, true), ""BattleChose"", ""Battle/BattleChose.cs"");
		var wins = new WinCount();
		set.Add(wins, ""WinCount"", ""Battle/WinCount.cs"");
		var won = new AgingBoundary<TestBattleContext>(AgingChange<TestBattleContext>.Of(wins, AgingDirection.Increase));
		set.Add(won, ""BattleWon"", ""Battle/BattleWon.cs"");
		var strike = new AgingOperation<TestBattleContext>(AgingReaction<TestBattleContext>.Nothing(), AgingInput<TestBattleContext>.Press(GamepadButton.West));
		set.Add(strike, ""StrikeButton"", ""Battle/StrikeButton.cs"");
		var dodge = new AgingOperation<TestBattleContext>(AgingReaction<TestBattleContext>.Nothing(), AgingInput<TestBattleContext>.Press(GamepadButton.East));
		set.Add(dodge, ""DodgeButton"", ""Battle/DodgeButton.cs"");
		var battle = new Battle(strike);
		set.Add(battle, ""Battle"", ""Battle/Battle.cs"");
		var flow = new WinBattle(battle, plan, won, strike, dodge);
		set.Add(flow, ""WinBattle"", ""Battle/WinBattle.cs"");
		var goal = new WinOnce();
		set.Add(goal, ""WinOnce"", ""Battle/WinOnce.cs"");
		set.Add(new AgingStrategy<TestBattleContext>(goal, 2, AgingRule<TestBattleContext>.When(new Always(), AgingAction<TestBattleContext>.Run(flow))), ""WinOnceStrategy"", ""Battle/WinOnceStrategy.cs"");
		set.Add(new AgingPolicy<TestBattleContext>(null, null, null), ""Standard"", ""Battle/Standard.cs"");
	}
}
";

		static readonly TacticsSubject[] s_Near =
		{
			new TacticsSubject { Id = 7, Position = new Vector3(1f, 0f, 0f) },
		};

		TestBattleContext m_Context;
		AgingRunner<TestBattleContext> m_Runner;
		float m_Time;

		void Step(int ticks = 1)
		{
			for (var tick = 0; tick < ticks; tick++)
			{
				m_Time += 0.1f;

				// The application's own code makes the brain decide; the runner then picks by what it decided.
				m_Context.Brain?.Decide(m_Context, Vector3.zero, s_Near, 0.1f);
				m_Runner.TestTime = m_Time;
				m_Runner.Tick();
			}
		}

		string[] Records(string kind) => m_Runner.Recorder.Recent.Where(line => line.Contains("\"kind\":\"" + kind + "\"")).ToArray();

		string Dump => string.Join("\n", m_Runner.Recorder.Recent);

		[Test]
		public void AFlowGivesTheOperationOfTheActionThePlanChose_AndTheChoicesAreInTheRecord()
		{
			m_Context = new TestBattleContext { Fighting = true };
			m_Runner = new AgingRunner<TestBattleContext>(
				m_Context,
				null,
				new ILRuntimeBackend(new TacticsAgingILRuntimeSetup<TestBattleContext>())
			)
			{
				TestTime = 0f,
			};
			try
			{
				var loaded = m_Runner.Load(Compile("TacticsAgingDefinitions", Source), "ilruntime");
				Assert.That(loaded["loaded"], Is.True, loaded.ContainsKey("error") ? loaded["error"].ToString() : null);
				var reply = m_Runner.Handle(
					"aging:assign",
					Encoding.UTF8.GetBytes("{\"strategy\":\"WinOnceStrategy\",\"policy\":\"Standard\",\"seed\":7}")
				);
				Assert.That(reply["ok"], Is.True, reply.ContainsKey("error") ? reply["error"].ToString() : null);

				// In reach: the plan strikes, and the flow gives the strike button by the row of that action.
				Step(8);
				Assert.That(
					Records("value")
						.Any(line =>
							line.Contains("BattleChoice")
							&& line.Contains("Press: subject 7 <- TheOnlyOne; Press: action Strike <- InReach")
						),
					Dump
				);
				Assert.That(
					Records("operation").Any(line => line.Contains("\"name\":\"StrikeButton\"") && line.Contains("Tactics Strike")),
					Dump
				);
				Assert.That(Records("operation").Any(line => line.Contains("DodgeButton")), Is.False, Dump);

				// The opponent attacks during the strike: the reaction is held, and that is in the record too.
				m_Context.Brain.Note("Test.EnemyAttack", 7);
				Step(2);
				Assert.That(Records("value").Any(line => line.Contains("Press: held Dodge <- Strike")), Dump);

				// The strike lands. The plan dodges, and the flow gives the dodge button.
				m_Context.StrikeLanded = true;
				Step(4);
				Assert.That(
					Records("value").Any(line => line.Contains("Press: done Strike; Press: reaction Dodge <- SubjectAttacks")),
					Dump
				);
				Assert.That(
					Records("operation").Any(line => line.Contains("\"name\":\"DodgeButton\"") && line.Contains("Tactics Dodge")),
					Dump
				);

				// The fight is won: the boundary of the flow is seen, as for any flow.
				m_Context.Wins = 1;
				Step(3);
				Assert.That(Records("detect"), Is.Empty, Dump);
				Assert.That(Records("flow").Last(), Does.Contain("\"result\":\"Success\""), Dump);
			}
			finally
			{
				m_Runner.Dispose();
				m_Context.Brain?.Dispose();
			}
		}

		static byte[] Compile(string name, string source)
		{
			var folder = Path.GetFullPath(Path.Combine("Temp", "DexcTacticsTests"));
			Directory.CreateDirectory(folder);
			var sourcePath = Path.Combine(folder, name + ".cs");
			var output = Path.Combine(folder, name + ".dll");
			File.WriteAllText(sourcePath, source);
			var contents = EditorApplication.applicationContentsPath;
			var scripts = Path.GetFullPath(Path.Combine("Library", "ScriptAssemblies"));
			var references = new[]
			{
				Path.Combine(contents, "NetStandard", "ref", "2.1.0", "netstandard.dll"),
				Path.Combine(contents, "Managed", "UnityEngine", "UnityEngine.CoreModule.dll"),
				Path.Combine(scripts, "Dexc.Aging.dll"),
				Path.Combine(scripts, "Dexc.Runtime.dll"),
				Path.Combine(scripts, "Dexc.Tactics.dll"),
				Path.Combine(scripts, "Dexc.Tactics.Aging.dll"),
				Path.Combine(scripts, "Dexc.Navigation.dll"),
				Path.Combine(scripts, "Unity.InputSystem.dll"),
				Path.Combine(scripts, "DexcDebugger.Tests.Tactics.dll"),
			};
			var arguments = new[]
			{
				Path.Combine(contents, "DotNetSdkRoslyn", "csc.dll"),
				"-nologo",
				"-noconfig",
				"-nostdlib+",
				"-target:library",
				"-langversion:9.0",
				"-debug-",
				"-optimize-",
				"-out:" + output,
			}
				.Concat(references.Select(reference => "-r:" + reference))
				.Append(sourcePath);
			var start = new ProcessStartInfo(Path.Combine(contents, "NetCoreRuntime", "dotnet.exe"))
			{
				Arguments = string.Join(" ", arguments.Select(argument => "\"" + argument + "\"")),
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
			};
			using (var process = Process.Start(start))
			{
				var errors = process.StandardError.ReadToEndAsync();
				var text = process.StandardOutput.ReadToEnd();
				if (!process.WaitForExit(120_000))
				{
					process.Kill();
					throw new TimeoutException("The compiler did not finish.");
				}

				if (process.ExitCode != 0)
				{
					throw new InvalidOperationException("The definitions did not compile:\n" + text + errors.Result);
				}
			}

			return File.ReadAllBytes(output);
		}
	}
}
