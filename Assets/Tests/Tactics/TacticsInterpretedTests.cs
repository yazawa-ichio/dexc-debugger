using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Dexc.Autopilot;
using Dexc.Tactics;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DexcDebugger.Tests.Tactics
{
	/// <summary>What the interpreted parts of the test read about the game.</summary>
	public sealed class TestFight
	{
		public bool Skilled = true;
		public bool StrikeLanded;
	}

	/// <summary>A plan whose parts exist only in the interpreter, the way an agent hands in a definition.</summary>
	public sealed class TacticsInterpretedTests
	{
		const string Source =
			@"
using System.Collections.Generic;
using Dexc.Navigation;
using Dexc.Tactics;
using DexcDebugger.Tests.Tactics;

namespace Written
{
	public sealed class Nearest : ITacticsChooser<TestFight>
	{
		public int Choose(TacticsView<TestFight> view, IReadOnlyList<TacticsSubject> subjects)
		{
			var best = -1;
			for (var i = 0; i < subjects.Count; i++)
			{
				if (best < 0 || (subjects[i].Position - view.Position).sqrMagnitude < (subjects[best].Position - view.Position).sqrMagnitude)
				{
					best = i;
				}
			}

			return best;
		}
	}

	public sealed class SubjectAttacks : ITacticsCondition<TestFight>
	{
		public bool Holds(TacticsView<TestFight> view) => view.Context.Skilled && view.SinceOfSubject(""Test.EnemyAttack"") < 0.5f;
	}

	public sealed class InReach : ITacticsCondition<TestFight>
	{
		public bool Holds(TacticsView<TestFight> view) => view.HasSubject && view.Distance < 1.5f;
	}

	public sealed class Strike : ITacticsAction<TestFight>
	{
		public bool CanBeCutShort => false;
		public float LimitSeconds => 1f;
		public bool IsDone(TacticsView<TestFight> view) => view.Context.StrikeLanded;
		public bool Moves(TacticsView<TestFight> view) => false;
		public MoveIntent Move(TacticsView<TestFight> view) => default;
	}

	public sealed class Dodge : ITacticsAction<TestFight>
	{
		public bool CanBeCutShort => false;
		public float LimitSeconds => 0f;
		public bool IsDone(TacticsView<TestFight> view) => view.ActionSeconds >= 0.3f;
		public bool Moves(TacticsView<TestFight> view) => true;
		public MoveIntent Move(TacticsView<TestFight> view) => MoveIntent.Around(view.Subject.Position, 4f, MoveStance.Retreat);
	}

	public static class Composition
	{
		public static TacticsPlan<TestFight> Build()
		{
			var press = new TacticsStance<TestFight>(
				""Press"",
				new TacticsRule<TestFight>(new InReach(), new Strike()),
				new TacticsRule<TestFight>(null, new TacticsMove<TestFight>(MoveStance.Approach, 1.2f))
			);
			return new TacticsPlan<TestFight>(new Nearest(), new[] { new TacticsRule<TestFight>(new SubjectAttacks(), new Dodge()) }, press);
		}
	}
}
";

		sealed class Lines : ITacticsRecord
		{
			public readonly List<string> All = new List<string>();

			public void Write(string kind, string name, string because) =>
				All.Add(kind + " " + name + (because != null ? " <- " + because : ""));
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
		public void PartsWrittenAsADefinition_RunInTheInterpreter_AndAreRecordedByTheirNames()
		{
			var backend = new ILRuntimeBackend(new TacticsILRuntimeSetup<TestFight>());
			using (var module = backend.Load(Compile("TacticsDefinitions", Source)))
			{
				Assert.IsEmpty(module.UnboundMembers);
				var plan = (TacticsPlan<TestFight>)module.Invoke("Written.Composition", "Build");
				var lines = new Lines();
				var fight = new TestFight();
				using (var brain = new TacticsBrain<TestFight>(plan, lines))
				{
					// Far away: the compiled moving part of the foundation, chosen by the interpreted stance.
					var intent = brain.Decide(fight, Vector3.zero, s_Far, 0.1f);
					Assert.IsTrue(intent.HasMove);
					Assert.AreEqual(Dexc.Navigation.MoveStance.Approach, intent.Move.Stance);

					// The interpreted reaction cuts in, and its interpreted action says how to move.
					brain.Note("Test.EnemyAttack", 7);
					intent = brain.Decide(fight, Vector3.zero, s_Far, 0.1f);
					Assert.IsTrue(intent.HasMove);
					Assert.AreEqual(Dexc.Navigation.MoveStance.Retreat, intent.Move.Stance);
					Assert.AreEqual(4f, intent.Move.Distance);

					// The dodge ends by the time in the view; in reach, the strike begins and holds the next reaction.
					brain.Decide(fight, Vector3.zero, s_Near, 0.4f);
					brain.Decide(fight, Vector3.zero, s_Near, 0.4f);
					brain.Note("Test.EnemyAttack", 7);
					brain.Decide(fight, Vector3.zero, s_Near, 0.1f);
					fight.StrikeLanded = true;
					brain.Decide(fight, Vector3.zero, s_Near, 0.1f);
				}

				CollectionAssert.AreEqual(
					new[]
					{
						"subject 7 <- Nearest",
						"action Move.Approach",
						"cut Move.Approach <- Dodge",
						"reaction Dodge <- SubjectAttacks",
						"done Dodge",
						"action Strike <- InReach",
						"held Dodge <- Strike",
						"done Strike",
						"reaction Dodge <- SubjectAttacks",
					},
					lines.All
				);
			}
		}

		// Compiles the source the way a definition is compiled: against the assemblies of the game, into a library.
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
				Path.Combine(scripts, "Dexc.Tactics.dll"),
				Path.Combine(scripts, "Dexc.Navigation.dll"),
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
