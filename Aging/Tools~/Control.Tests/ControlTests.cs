using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Dexc.Aging.Control.Tests
{
	/// <summary>
	/// What the tests compile against: the assemblies the Unity project built, with the test game of the EditMode tests
	/// (DexcDebugger.Tests.Aging). Run the EditMode tests once first, so that they are there.
	/// </summary>
	internal static class Fixture
	{
		public static string Repository
		{
			get
			{
				var folder = new DirectoryInfo(AppContext.BaseDirectory);
				while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Packages", "manifest.json")))
					folder = folder.Parent;
				return folder?.FullName ?? throw new InvalidOperationException("The Unity project was not found above the tests.");
			}
		}

		public static string ResponseFile(string folder)
		{
			var version = File.ReadAllLines(Path.Combine(Repository, "ProjectSettings", "ProjectVersion.txt"))[0].Split(':')[1].Trim();
			var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity", "Hub", "Editor", version, "Editor", "Data");
			var scripts = Path.Combine(Repository, "Library", "ScriptAssemblies");
			var references = new[]
			{
				Path.Combine(data, "NetStandard", "ref", "2.1.0", "netstandard.dll"),
				Path.Combine(data, "Managed", "UnityEngine", "UnityEngine.CoreModule.dll"),
				Path.Combine(scripts, "Dexc.Aging.dll"),
				Path.Combine(scripts, "Dexc.Runtime.dll"),
				Path.Combine(scripts, "Unity.InputSystem.dll"),
				Path.Combine(scripts, "DexcDebugger.Tests.Aging.dll"),
			};
			foreach (var reference in references)
			{
				if (!File.Exists(reference))
					Assert.Ignore("Not built yet: " + reference);
			}

			var path = Path.Combine(folder, "refs.rsp");
			File.WriteAllLines(path, references.Select(reference => "-r:\"" + reference + "\""));
			return path;
		}

		public const string Header = "using Dexc.Aging;\nusing DexcDebugger.Tests.Aging;\nusing UnityEngine;\n\n";

		public static readonly Dictionary<string, string> Definitions = new Dictionary<string, string>
		{
			["Common/StageIndex.cs"] = Header + "public sealed class StageIndex : IAgingValue<TestAgingContext, int>\n{\n\tpublic bool ChangesOverTime => false;\n\tpublic int Read(TestAgingContext context) => context.Stage;\n}\n",
			["Common/ExitDirection.cs"] = Header + "public sealed class ExitDirection : IAgingValue<TestAgingContext, Vector2>\n{\n\tpublic bool ChangesOverTime => true;\n\tpublic Vector2 Read(TestAgingContext context) => context.Exit.normalized;\n}\n",
			["Common/StageAdvanced.cs"] = Header + "public sealed class StageAdvanced\n{\n\tpublic StageAdvanced(StageIndex index) => Boundary = new AgingBoundary<TestAgingContext>(AgingChange<TestAgingContext>.Of(index, AgingDirection.Increase));\n\tpublic AgingBoundary<TestAgingContext> Boundary { get; }\n}\n",
			["Common/MoveToExit.cs"] = Header + "public sealed class MoveToExit\n{\n\tpublic MoveToExit(ExitDirection direction, StageAdvanced advanced) => Operation = new AgingOperation<TestAgingContext>(AgingReaction<TestAgingContext>.Reaches(advanced.Boundary), AgingInput<TestAgingContext>.LeftStick(direction));\n\tpublic AgingOperation<TestAgingContext> Operation { get; }\n}\n",
			["Common/StageRunning.cs"] = Header + "public sealed class StageRunning : IAgingScene<TestAgingContext>\n{\n\tprivate readonly MoveToExit m_MoveToExit;\n\tpublic StageRunning(MoveToExit moveToExit) => m_MoveToExit = moveToExit;\n\tpublic AgingSceneKind Kind => AgingSceneKind.RealTime;\n\tpublic AgingAction<TestAgingContext>[] Guaranteed => new[] { AgingAction<TestAgingContext>.Do(m_MoveToExit.Operation) };\n\tpublic bool IsActive(TestAgingContext context) => context.Running;\n\tpublic bool IsAccepting(TestAgingContext context) => context.Running;\n\tpublic int Variant(TestAgingContext context) => 0;\n}\n",
			["Common/ClearFirstStage.cs"] = Header + "public sealed class ClearFirstStage : IAgingFlow<TestAgingContext>\n{\n\tprivate readonly StageRunning m_Running;\n\tprivate readonly StageAdvanced m_Advanced;\n\tprivate readonly MoveToExit m_MoveToExit;\n\tpublic ClearFirstStage(StageRunning running, StageAdvanced advanced, MoveToExit moveToExit)\n\t{\n\t\tm_Running = running;\n\t\tm_Advanced = advanced;\n\t\tm_MoveToExit = moveToExit;\n\t}\n\tpublic AgingBoundary<TestAgingContext> Boundary => m_Advanced.Boundary;\n\tpublic AgingRule<TestAgingContext>[] Rules => new[] { AgingRule<TestAgingContext>.In(m_Running, AgingAction<TestAgingContext>.Do(m_MoveToExit.Operation)) };\n\tpublic AgingRule<TestAgingContext>[] Shortcut => null;\n\tpublic float LimitSeconds => 120f;\n\tpublic int LimitOperations => 0;\n\tpublic bool Requires(TestAgingContext context) => context.Stage == 0;\n}\n",
			["Common/ReachSecondStage.cs"] = Header + "public sealed class ReachSecondStage : IAgingGoal<TestAgingContext>\n{\n\tprivate readonly StageIndex m_Index;\n\tpublic ReachSecondStage(StageIndex index) => m_Index = index;\n\tpublic IAgingCondition<TestAgingContext>[] Invariants => new IAgingCondition<TestAgingContext>[0];\n\tpublic float LimitSeconds => 600f;\n\tpublic bool IsAchieved(TestAgingContext context) => m_Index.Read(context) >= 1;\n\tpublic float Progress(TestAgingContext context) => m_Index.Read(context);\n}\n",
			["Common/ReachSecondStageStrategy.cs"] = Header + "public sealed class ReachSecondStageStrategy\n{\n\tpublic ReachSecondStageStrategy(ReachSecondStage goal, ClearFirstStage flow) => Strategy = new AgingStrategy<TestAgingContext>(goal, 2, AgingRule<TestAgingContext>.When(new Always(), AgingAction<TestAgingContext>.Run(flow)));\n\tpublic AgingStrategy<TestAgingContext> Strategy { get; }\n\tprivate sealed class Always : IAgingCondition<TestAgingContext>\n\t{\n\t\tpublic bool Holds(TestAgingContext context) => true;\n\t}\n}\n",
			["Common/Standard.cs"] = Header + "public sealed class Standard\n{\n\tpublic AgingPolicy<TestAgingContext> Policy { get; } = new AgingPolicy<TestAgingContext>(null, null, null);\n}\n",
			["Common/Playthrough.cs"] = Header + "public sealed class Playthrough\n{\n\tpublic Playthrough(ReachSecondStageStrategy strategy, Standard standard) => Mission = new AgingMission<TestAgingContext>(AgingMissionKind.Playthrough, 3600f, null, new AgingMissionEntry<TestAgingContext>(strategy.Strategy, standard.Policy, AgingRequirement.Achieve, 1f));\n\tpublic AgingMission<TestAgingContext> Mission { get; }\n}\n",
		};
	}

	public sealed class CompilerTests
	{
		private string m_Folder;
		private string m_References;

		[SetUp]
		public void SetUp()
		{
			m_Folder = Path.Combine(Path.GetTempPath(), "dexc-aging-tests", Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(m_Folder);
			m_References = Fixture.ResponseFile(m_Folder);
		}

		[TearDown]
		public void TearDown() => Directory.Delete(m_Folder, true);

		private AgingBuild Build(Dictionary<string, string> texts)
		{
			var sources = new Dictionary<string, string>();
			foreach (var pair in texts)
			{
				var path = Path.Combine(m_Folder, pair.Key);
				Directory.CreateDirectory(Path.GetDirectoryName(path));
				File.WriteAllText(path, pair.Value);
				sources[pair.Key] = path;
			}

			return AgingCompiler.Build(sources, m_References);
		}

		private AgingBuild With(string path, string text) => Build(new Dictionary<string, string>(Fixture.Definitions) { [path] = text });

		[Test]
		public void TheEntryMakesEachDefinitionAfterTheOnesItTakes()
		{
			var build = Build(Fixture.Definitions);

			Assert.That(build.Ok, Is.True, string.Join("\n", build.Errors));
			var entry = build.Entry;
			Assert.That(entry.IndexOf("new global::StageIndex(", StringComparison.Ordinal), Is.LessThan(entry.IndexOf("new global::StageAdvanced(", StringComparison.Ordinal)));
			Assert.That(entry.IndexOf("new global::MoveToExit(", StringComparison.Ordinal), Is.LessThan(entry.IndexOf("new global::StageRunning(", StringComparison.Ordinal)));
			Assert.That(entry, Does.Contain(".Boundary, \"StageAdvanced\", \"Common/StageAdvanced.cs\");"));
			Assert.That(build.Find("ClearFirstStage").Kind, Is.EqualTo("Flow"));
			Assert.That(build.Find("MoveToExit").Kind, Is.EqualTo("Operation"));
		}

		[Test]
		public void TheDefinitionsOfTheSampleGameCompileIntoAnEntry()
		{
			var scripts = Path.Combine(Fixture.Repository, "Library", "ScriptAssemblies");
			var more = new[] { "DexcDebugger.Samples.StealthStageDemo.Gameplay.dll", "DexcDebugger.Samples.StealthStageDemo.Autopilot.dll", "Dexc.Autopilot.dll" };
			File.AppendAllLines(m_References, more.Select(name => "-r:\"" + Path.Combine(scripts, name) + "\""));
			var folder = Path.Combine(Fixture.Repository, "Assets", "Samples", "StealthStageDemo", "Aging~", "Common");
			var sources = AgingCompiler.Sources(new[] { folder }).ToDictionary(pair => "Common/" + pair.Key, pair => pair.Value);

			var build = AgingCompiler.Build(sources, m_References);

			Assert.That(build.Ok, Is.True, string.Join(Environment.NewLine, build.Errors));
			Assert.That(build.Units.Count(unit => unit.Kind != "Shared"), Is.EqualTo(17));
			Assert.That(build.Find("StealthRoute").Kind, Is.EqualTo("Shared"));
			Assert.That(build.Find("ClearTrainingYard").Dependencies, Does.Contain("StealthRoute"));
			Assert.That(build.Entry, Does.Contain("AgingSet<global::DexcDebugger.Samples.StealthStageDemo.Autopilot.StealthAgingContext>"));
		}

		[Test]
		public void WhatJudgesAResultAndAllItDependsOnNeedsAPerson()
		{
			var approved = Build(Fixture.Definitions).Approved();

			Assert.That(approved, Does.Contain("ReachSecondStage").And.Contain("StageAdvanced").And.Contain("StageIndex").And.Contain("Playthrough").And.Contain("Standard"));
			Assert.That(approved, Does.Not.Contain("ClearFirstStage").And.Not.Contain("StageRunning").And.Not.Contain("MoveToExit"));
		}

		[TestCase("public sealed class Bad : IAgingValue<TestAgingContext, int>\n{\n\tpublic bool ChangesOverTime => false;\n\tpublic int Read(TestAgingContext context) { context.Stage = 3; return 1; }\n}\n", "AGE001")]
		[TestCase("public sealed class Bad : IAgingValue<TestAgingContext, bool>\n{\n\tpublic bool ChangesOverTime => false;\n\tpublic bool Read(TestAgingContext context) => UnityEngine.InputSystem.Gamepad.current != null;\n}\n", "AGE002")]
		[TestCase("public sealed class Bad : IAgingValue<TestAgingContext, int>\n{\n\tpublic bool ChangesOverTime => false;\n\tpublic int Read(TestAgingContext context) { System.Threading.Thread.Sleep(1); return 1; }\n}\n", "AGE003")]
		[TestCase("public sealed class Bad : IAgingValue<TestAgingContext, bool>\n{\n\tpublic bool ChangesOverTime => false;\n\tpublic bool Read(TestAgingContext context) => System.IO.File.Exists(\"x\");\n}\n", "AGE004")]
		[TestCase("public sealed class Bad : IAgingValue<TestAgingContext, bool>\n{\n\tpublic bool ChangesOverTime => false;\n\tpublic bool Read(TestAgingContext context) => context.GetType() == typeof(int);\n}\n", "AGE005")]
		[TestCase("public sealed class Bad : IAgingValue<TestAgingContext, int>\n{\n\tprivate int m_Count;\n\tpublic bool ChangesOverTime => false;\n\tpublic int Read(TestAgingContext context) => m_Count;\n}\n", "AGE006")]
		[TestCase("public sealed class Bad : IAgingValue<TestAgingContext, int>\n{\n\tpublic bool ChangesOverTime => false;\n\tpublic int Read(TestAgingContext context) { System.Func<int> f = () => 1; return f(); }\n}\n", "AGE007")]
		[TestCase("public sealed class Bad : IAgingValue<TestAgingContext, int>\n{\n\tpublic bool ChangesOverTime => false;\n\tpublic int Read(TestAgingContext context) => 1;\n}\npublic sealed class Other : IAgingValue<TestAgingContext, int>\n{\n\tpublic bool ChangesOverTime => false;\n\tpublic int Read(TestAgingContext context) => 2;\n}\n", "AGE008")]
		public void WhatADefinitionMustNotDoIsACompileError(string body, string rule)
		{
			var build = With("Common/Bad.cs", Fixture.Header + body);

			Assert.That(build.Ok, Is.False);
			Assert.That(string.Join("\n", build.Errors), Does.Contain(rule));
		}

		[Test]
		public void ACommandMadeInARowMayHaveItsInputsSet()
		{
			var build = With("Common/Skip.cs", Fixture.Header
				+ "public sealed class Skip\n{\n\tpublic Skip() => Action = AgingAction<TestAgingContext>.Command(new TestSkipStageCommand());\n\tpublic AgingAction<TestAgingContext> Action { get; }\n}\n");

			// AgingAction is not the data type of a kind, so this is not a definition: the point is that the analyzer has no complaint about the command.
			Assert.That(string.Join("\n", build.Errors), Does.Not.Contain("AGE001").And.Not.Contain("AGE002"));
		}
	}

	/// <summary>A game that answers as the runner would, as far as the control side asks, and writes the record a test tells it to.</summary>
	internal sealed class FakeGame : IAgingGame
	{
		private readonly string m_Record;
		private int m_Sequence;
		private double m_Time;

		public FakeGame(string folder, string responseFile)
		{
			m_Record = Path.Combine(folder, ".state", "main", "aging");
			ResponseFile = responseFile;
		}

		public string Name => "main";
		public bool IsRunning { get; set; }
		public string ResponseFile { get; }
		public bool Answers = true;
		public int Starts;
		public int Stops;
		public int Loads;
		public JsonObject Assigned;
		public JsonObject Inquiry;
		public JsonArray Graph = new JsonArray();
		public readonly List<string> Sent = new List<string>();
		public readonly List<string> Answered = new List<string>();

		public JsonObject Send(string operation, byte[] payload)
		{
			if (!Answers)
				throw new IOException("no answer");
			Sent.Add(operation);
			var text = payload != null && !operation.StartsWith("load", StringComparison.Ordinal) ? Encoding.UTF8.GetString(payload) : null;
			if (operation == "aging:state")
			{
				return new JsonObject
				{
					["ok"] = true, ["session"] = "s" + Starts, ["loadCount"] = Loads, ["scene"] = "StageRunning",
					["goal"] = Assigned != null ? new JsonObject { ["strategy"] = (string)Assigned["strategy"] } : null, ["inquiry"] = Inquiry?.DeepClone(),
				};
			}

			if (operation == "load:ilruntime")
			{
				Loads++;
				Write("load", ("ok", true));
				return new JsonObject { ["loaded"] = true };
			}

			if (operation == "graph")
				return new JsonObject { ["definitions"] = Graph.DeepClone() };
			if (operation == "aging:assign")
			{
				Assigned = JsonNode.Parse(text).AsObject();
				Write("goal", ("phase", "start"), ("strategy", (string)Assigned["strategy"]), ("policy", (string)Assigned["policy"]), ("seed", (int)Assigned["seed"]));
				return new JsonObject { ["ok"] = true };
			}

			if (operation.StartsWith("aging:answer", StringComparison.Ordinal))
			{
				Answered.Add(operation + "=" + text);
				Inquiry = null;
				return new JsonObject { ["ok"] = true };
			}

			if (operation == "aging:directive")
			{
				if ((string)JsonNode.Parse(text)["action"] == "stop" && Assigned != null)
					End("stopped");
				return new JsonObject { ["ok"] = true };
			}

			return new JsonObject { ["ok"] = false, ["error"] = "unknown" };
		}

		public void Start(bool reset)
		{
			Starts++;
			IsRunning = true;
		}

		public void Stop()
		{
			Stops++;
			IsRunning = false;
			Assigned = null;
		}

		public void End(string result)
		{
			Write("goal", ("phase", "end"), ("strategy", (string)Assigned["strategy"]), ("policy", (string)Assigned["policy"]), ("result", result), ("unused", new JsonArray()));
			Assigned = null;
		}

		public void Write(string kind, params (string Name, JsonNode Value)[] fields)
		{
			Directory.CreateDirectory(m_Record);
			m_Time += 1;
			var entry = new JsonObject { ["seq"] = ++m_Sequence, ["time"] = m_Time, ["kind"] = kind };
			foreach (var field in fields)
				entry[field.Name] = field.Value;
			File.AppendAllText(Path.Combine(m_Record, "record-1.jsonl"), entry.ToJsonString() + "\n");
		}
	}

	internal sealed class FakeLight : IAgingLightAgent
	{
		public JsonObject Next = new JsonObject { ["choice"] = 0, ["danger"] = new JsonArray() };

		public Task<JsonObject> Select(string question, IReadOnlyList<string> options, JsonObject observed, byte[] screenshot) => Task.FromResult((JsonObject)Next.DeepClone());

		public Task<JsonObject> CompareScreen(JsonObject values, IReadOnlyList<string> operations, byte[] screenshot) => Task.FromResult(new JsonObject { ["match"] = "unknown" });
	}

	public sealed class ControlTests
	{
		private string m_Folder;
		private AgingFolders m_Folders;
		private AgingSettings m_Settings;
		private AgingStore m_Store;
		private FakeGame m_Game;
		private FakeLight m_Light;
		private AgingControl m_Control;
		private DateTime m_Now;

		[SetUp]
		public void SetUp()
		{
			m_Folder = Path.Combine(Path.GetTempPath(), "dexc-aging-tests", Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(m_Folder);
			m_Folders = new AgingFolders(m_Folder);
			foreach (var pair in Fixture.Definitions)
			{
				var path = Path.Combine(m_Folders.Root, pair.Key);
				Directory.CreateDirectory(Path.GetDirectoryName(path));
				File.WriteAllText(path, pair.Value);
			}

			m_Settings = new AgingSettings { Mission = "Playthrough", StateTimeoutSeconds = 10, VerifySeconds = 100, IdleCheckSeconds = 2 };
			m_Store = new AgingStore(m_Folders.Store);
			m_Game = new FakeGame(m_Folder, Fixture.ResponseFile(m_Folder));
			m_Game.Graph.Add(new JsonObject
			{
				["name"] = "Playthrough", ["kind"] = "Mission", ["path"] = "Common/Playthrough.cs", ["type"] = "Playthrough", ["shortcuts"] = new JsonArray(),
				["entries"] = new JsonArray(new JsonObject { ["strategy"] = "ReachSecondStageStrategy", ["policy"] = "Standard", ["requirement"] = "Achieve", ["limitScale"] = 1 }),
			});
			m_Game.Graph.Add(new JsonObject { ["name"] = "ClearFirstStage", ["kind"] = "Flow", ["path"] = "Common/ClearFirstStage.cs", ["start"] = "StageRunning", ["boundary"] = "StageAdvanced" });
			m_Light = new FakeLight();
			m_Now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
			m_Control = new AgingControl(m_Folders, m_Settings, m_Game, m_Store, m_Light, null, () => m_Now);
		}

		[TearDown]
		public void TearDown() => Directory.Delete(m_Folder, true);

		private void Tick(int times = 1)
		{
			for (var tick = 0; tick < times; tick++)
			{
				m_Now = m_Now.AddSeconds(1);
				m_Control.Tick();
			}
		}

		private void ApproveAll()
		{
			foreach (var path in new[] { "Common/Playthrough.cs", "Common/Standard.cs", "Common/ReachSecondStage.cs", "Common/StageAdvanced.cs", "Common/StageIndex.cs" })
				Assert.That((bool)m_Control.ApprovePath(path)["ok"], Is.True);
		}

		private JsonObject LastResult => m_Store.Journal("results").Last();

		[Test]
		public void AMissionNobodyApprovedDoesNotRun()
		{
			Tick(3);

			Assert.That(m_Game.Loads, Is.EqualTo(1));
			Assert.That(m_Game.Assigned, Is.Null);
			Assert.That(m_Store.Journal("notices").Last()["text"].ToString(), Does.Contain("approve"));
		}

		[Test]
		public void AnApprovedMissionRunsItsPairsAndRecordsEachResult()
		{
			ApproveAll();
			Tick(3);
			Assert.That((string)m_Game.Assigned?["strategy"], Is.EqualTo("ReachSecondStageStrategy"));

			m_Game.End("achieved");
			Tick(2);

			Assert.That((string)LastResult["category"], Is.EqualTo("achieved"));
			Assert.That((bool)LastResult["goal"]["achieved"], Is.True);
			Tick(2);
			Assert.That((int)m_Game.Assigned["seed"], Is.GreaterThan(1000), "The next round runs with another seed.");
		}

		[Test]
		public void AFailureOnTheWayStaysInTheResultOfARunThatReachedItsGoal()
		{
			ApproveAll();
			Tick(3);
			m_Game.Write("detect", ("item", "undefined-change"), ("value", "StageIndex"), ("key", "k"), ("scene", "StageRunning"));
			m_Game.End("achieved");
			Tick(2);

			Assert.That((string)LastResult["category"], Is.EqualTo("undetermined"));
			Assert.That(LastResult["product"]["candidates"].ToJsonString(), Does.Contain("undefined-change"));
			Assert.That(m_Store.Journal("candidates"), Has.Count.EqualTo(1));
		}

		[Test]
		public void AResultOnUnapprovedCriteriaIsNotCountedAsAchieved()
		{
			Assert.That((bool)m_Control.ApprovePath("Common/Playthrough.cs")["ok"], Is.True);
			Tick(3);
			m_Game.End("achieved");
			Tick(2);

			Assert.That((string)LastResult["category"], Is.EqualTo("unverified"));
			Assert.That((bool)LastResult["unapprovedCriteria"], Is.True);
		}

		[Test]
		public void ADetectionBecomesOneRequestHoweverOftenItComes()
		{
			Tick(2);
			for (var time = 0; time < 3; time++)
				m_Game.Write("detect", ("item", "flow-failures"), ("flow", "ClearFirstStage"), ("key", "k"), ("result", "Blocked"));
			Tick(2);

			var request = m_Control.View()["requests"].AsArray().Single();
			Assert.That((string)request["state"], Is.EqualTo(AgingRequest.Issued));
			Assert.That((int)request["count"], Is.EqualTo(3));
			Assert.That(request["allowed"].ToJsonString(), Does.Contain("Common/ClearFirstStage.cs"));
			Assert.That(request["depends"].ToJsonString(), Does.Contain("StageRunning").And.Contain("MoveToExit"));
		}

		private string Submission(string path, string text)
		{
			var folder = Path.Combine(m_Folder, "hand-in", Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, path)));
			File.WriteAllText(Path.Combine(folder, path), text);
			return folder;
		}

		private string RequestForFlow()
		{
			Tick(2);
			m_Game.Write("detect", ("item", "flow-failures"), ("flow", "ClearFirstStage"), ("key", "k"), ("result", "Blocked"));
			Tick(2);
			return (string)m_Control.View()["requests"].AsArray().Single()["id"];
		}

		[Test]
		public void ASubmissionThatChangesWhatTheRequestDoesNotAllowComesBack()
		{
			var id = RequestForFlow();

			var request = m_Control.SubmitAsHuman(id, Submission("Common/StageIndex.cs", Fixture.Definitions["Common/StageIndex.cs"].Replace("context.Stage", "context.Stage + 1")));

			Assert.That((string)request["state"], Is.EqualTo(AgingRequest.Issued));
			Assert.That((string)request["returned"], Does.Contain("does not allow"));
			Assert.That((int)request["retries"], Is.EqualTo(1));
		}

		[Test]
		public void ASubmissionThatDoesNotCompileComesBackWithTheErrors()
		{
			var id = RequestForFlow();

			var request = m_Control.SubmitAsHuman(id, Submission("Common/ClearFirstStage.cs", Fixture.Definitions["Common/ClearFirstStage.cs"].Replace("=> 120f", "=> System.IO.File.Exists(\"x\") ? 1f : 2f")));

			Assert.That((string)request["state"], Is.EqualTo(AgingRequest.Issued));
			Assert.That((string)request["returned"], Does.Contain("AGE004"));
		}

		[Test]
		public void AChangeOfMeansIsAdoptedOnceItWasSeenToWorkAndNotToWorkWrongly()
		{
			var id = RequestForFlow();
			var changed = Fixture.Definitions["Common/ClearFirstStage.cs"].Replace("=> 120f", "=> 90f");
			Assert.That((string)m_Control.SubmitAsHuman(id, Submission("Common/ClearFirstStage.cs", changed))["state"], Is.EqualTo(AgingRequest.WaitingVerification));
			Tick();
			Assert.That((string)m_Control.View()["requests"][0]["state"], Is.EqualTo(AgingRequest.Verifying));
			Assert.That(File.ReadAllText(Path.Combine(m_Folders.Common, "ClearFirstStage.cs")), Does.Contain("120f"), "Not adopted before it was verified.");

			m_Game.Write("flow", ("phase", "start"), ("name", "ClearFirstStage"));
			m_Game.Write("flow", ("phase", "end"), ("name", "ClearFirstStage"), ("result", "Success"));
			Tick();
			Assert.That((string)m_Control.View()["requests"][0]["state"], Is.EqualTo(AgingRequest.Verifying), "Success alone is not enough: it was not yet seen idle without its boundary.");

			m_Game.Write("scene", ("accepting", "StageRunning"));
			m_Game.Write("value", ("name", "Other"));
			m_Game.Write("value", ("name", "Other"));
			m_Game.Write("value", ("name", "Other"));
			Tick();

			var request = m_Control.View()["requests"][0];
			Assert.That((string)request["state"], Is.EqualTo(AgingRequest.Adopted), request["verification"]?.ToJsonString());
			Assert.That(File.ReadAllText(Path.Combine(m_Folders.Common, "ClearFirstStage.cs")), Does.Contain("90f"));
			Assert.That((bool)m_Store.Journal("adoptions").Single()["automatic"], Is.True);
		}

		[Test]
		public void ASubmissionThatFailsWhenItRunsIsRolledBack()
		{
			var id = RequestForFlow();
			m_Control.SubmitAsHuman(id, Submission("Common/ClearFirstStage.cs", Fixture.Definitions["Common/ClearFirstStage.cs"].Replace("=> 120f", "=> 90f")));
			Tick();
			var loads = m_Game.Loads;

			m_Game.Write("flow", ("phase", "end"), ("name", "ClearFirstStage"), ("result", "Blocked"));
			m_Game.Write("flow", ("phase", "end"), ("name", "ClearFirstStage"), ("result", "Blocked"));
			Tick(2);

			var request = m_Control.View()["requests"][0];
			Assert.That((string)request["state"], Is.EqualTo(AgingRequest.Issued));
			Assert.That((string)request["returned"], Does.Contain("failed"));
			Assert.That(m_Game.Loads, Is.GreaterThan(loads), "The adopted definitions were loaded again.");
			Assert.That(File.ReadAllText(Path.Combine(m_Folders.Common, "ClearFirstStage.cs")), Does.Contain("120f"));
		}

		[Test]
		public void AChangeToWhatJudgesAResultWaitsForAPerson()
		{
			Tick(2);
			m_Game.Write("detect", ("item", "undefined-change"), ("value", "StageIndex"), ("key", "k"));
			Tick(2);
			var id = (string)m_Control.View()["requests"].AsArray().Single()["id"];
			var boundary = Fixture.Header + "public sealed class StageChanged\n{\n\tpublic StageChanged(StageIndex index) => Boundary = new AgingBoundary<TestAgingContext>(AgingChange<TestAgingContext>.Of(index, AgingDirection.Change));\n\tpublic AgingBoundary<TestAgingContext> Boundary { get; }\n}\n";
			Assert.That((bool)m_Control.SubmitAsHuman(id, Submission("Common/StageChanged.cs", boundary))["needsApproval"], Is.True);
			Tick();
			m_Game.Write("boundary", ("name", "StageChanged"), ("attributed", true));
			Tick();

			Assert.That((string)m_Control.View()["requests"][0]["state"], Is.EqualTo(AgingRequest.WaitingApproval));
			Assert.That(m_Folders.LoadApprovals(), Does.Not.Contain("Common/StageChanged.cs"));

			m_Control.Approve(id, true);

			Assert.That((string)m_Control.View()["requests"][0]["state"], Is.EqualTo(AgingRequest.Approved));
			Assert.That(m_Folders.LoadApprovals(), Does.Contain("Common/StageChanged.cs"));
		}

		private void Ask(string type, string importance)
		{
			m_Game.Inquiry = new JsonObject { ["id"] = "1", ["type"] = type };
			m_Game.Write("inquiry", ("id", "1"), ("session", "s1"), ("type", type), ("importance", importance), ("question", "Which?"), ("options", new JsonArray("?Button:Start", "?Button:Buy")), ("key", "k"));
		}

		[Test]
		public void TheLightAgentAnswersWhichOperationToRun()
		{
			Tick(2);
			Ask("selection", "Low");
			Tick(2);

			Assert.That(m_Game.Answered.Single(), Is.EqualTo("aging:answer:1:agent=0"));
			Assert.That((string)m_Store.Journal("answers").Single()["answer"], Is.EqualTo("?Button:Start"));
		}

		[Test]
		public void AnAnswerTheLightAgentCallsRiskyGoesToAPerson()
		{
			m_Light.Next = new JsonObject { ["choice"] = 1, ["danger"] = new JsonArray(1) };
			Tick(2);
			Ask("selection", "Low");
			Tick(2);

			Assert.That(m_Game.Answered, Is.Empty);
			var waiting = m_Control.View()["inquiries"].AsArray().Single();
			Assert.That((string)waiting["reason"], Does.Contain("risky"));

			m_Control.AnswerAsHuman("1", "0");

			Assert.That(m_Game.Answered.Single(), Is.EqualTo("aging:answer:1:human=0"));
			Assert.That(m_Control.View()["inquiries"].AsArray(), Is.Empty);
		}

		private AgingWaitingLight Waiting()
		{
			var waiting = new AgingWaitingLight(m_Folders.LightShots(m_Game.Name));
			m_Control = new AgingControl(m_Folders, m_Settings, m_Game, m_Store, waiting, null, () => m_Now);
			return waiting;
		}

		[Test]
		public void ASessionThatWaitsTakesTheQuestionAndItsAnswerIsCarriedOut()
		{
			var waiting = Waiting();
			Tick(2);
			Ask("selection", "Low");
			Tick(2);

			Assert.That(m_Game.Answered, Is.Empty);
			var question = waiting.Next(TimeSpan.Zero, default).Result;
			Assert.That((string)question["kind"], Is.EqualTo("select"));
			Assert.That(question["options"].AsArray().Select(option => (string)option), Is.EqualTo(new[] { "?Button:Start", "?Button:Buy" }));
			Assert.That((string)question["instruction"], Is.Not.Empty);
			// Taking it did not take it away: a session that stopped here leaves it for the next one.
			Assert.That((string)waiting.Next(TimeSpan.Zero, default).Result["id"], Is.EqualTo((string)question["id"]));

			Assert.That(waiting.Answer((string)question["id"], new JsonObject { ["choice"] = 0, ["danger"] = new JsonArray() }), Is.True);
			Tick();

			Assert.That(m_Game.Answered.Single(), Is.EqualTo("aging:answer:1:agent=0"));
			Assert.That(waiting.Answer((string)question["id"], new JsonObject { ["choice"] = 1 }), Is.False);
			Assert.That(waiting.Next(TimeSpan.Zero, default).Result, Is.Null);
		}

		[Test]
		public void WhatASessionThatWaitsCallsRiskyGoesToAPerson()
		{
			var waiting = Waiting();
			Tick(2);
			Ask("selection", "Low");
			Tick(2);
			var id = (string)waiting.Next(TimeSpan.Zero, default).Result["id"];

			waiting.Answer(id, new JsonObject { ["choice"] = 1, ["danger"] = new JsonArray(1) });
			Tick();

			Assert.That(m_Game.Answered, Is.Empty);
			Assert.That((string)m_Control.View()["inquiries"].AsArray().Single()["reason"], Does.Contain("risky"));
		}

		[Test]
		public void WithNoSessionWaitingTheQuestionStaysOpenAndIsShown()
		{
			Waiting();
			Tick(2);
			Ask("selection", "Low");
			Tick(30);

			Assert.That(m_Game.Answered, Is.Empty);
			Assert.That(m_Control.View()["inquiries"].AsArray(), Is.Empty);
			Assert.That((string)m_Control.View()["light"].AsArray().Single()["question"], Is.EqualTo("Which?"));
		}

		[Test]
		public async Task TheDoorGivesQuestionsToTheLightAgentOnly()
		{
			var waiting = Waiting();
			await using var server = new AgingServer(m_Control, waiting, 0, Path.Combine(m_Folder, "no-pages"), m_Folder);
			await server.Start();
			using var client = new System.Net.Http.HttpClient { BaseAddress = new Uri(server.Url) };
			Tick(2);
			Ask("selection", "Low");
			Tick(2);

			System.Net.Http.HttpRequestMessage Post(string path, string token, string body = null)
			{
				var message = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, path);
				message.Headers.Add(AgingServer.TokenHeader, token);
				if (body != null)
					message.Content = new System.Net.Http.StringContent(body, System.Text.Encoding.UTF8, "application/json");
				return message;
			}

			Assert.That((await client.SendAsync(Post("api/aging/light/next?timeout=0", m_Control.HumanToken))).StatusCode, Is.EqualTo(System.Net.HttpStatusCode.Unauthorized));
			Assert.That((await client.SendAsync(Post("api/aging/answer", m_Control.LightToken, "{}"))).StatusCode, Is.EqualTo(System.Net.HttpStatusCode.Unauthorized));

			var taken = await client.SendAsync(Post("api/aging/light/next?timeout=0", m_Control.LightToken));
			var question = JsonNode.Parse(await taken.Content.ReadAsStringAsync());
			var answer = new JsonObject { ["id"] = (string)question["id"], ["answer"] = new JsonObject { ["choice"] = 0, ["danger"] = new JsonArray() } };
			var answered = await client.SendAsync(Post("api/aging/light/answer", m_Control.LightToken, answer.ToJsonString()));
			Assert.That((bool)JsonNode.Parse(await answered.Content.ReadAsStringAsync())["ok"], Is.True);
			Tick();

			Assert.That(m_Game.Answered.Single(), Is.EqualTo("aging:answer:1:agent=0"));
			Assert.That((await client.SendAsync(Post("api/aging/light/next?timeout=0", m_Control.LightToken))).StatusCode, Is.EqualTo(System.Net.HttpStatusCode.NoContent));
		}

		[Test]
		public void TheLightAgentsCredentialIsItsOwnRole()
		{
			Assert.That(m_Control.RoleOf(m_Control.LightToken), Is.EqualTo("light"));
			Assert.That(m_Control.LightToken, Is.Not.EqualTo(m_Control.HumanToken));
		}

		[Test]
		public void AnApprovalIsNeverAnsweredByAnAgent()
		{
			Tick(2);
			Ask("approval", "High");
			Tick(2);

			Assert.That(m_Game.Answered, Is.Empty);
			Assert.That(m_Control.View()["inquiries"].AsArray(), Has.Count.EqualTo(1));
		}

		[Test]
		public void AGameThatStopsAnsweringIsStoppedAndStartedAgain()
		{
			ApproveAll();
			Tick(3);
			m_Game.Answers = false;
			Tick(12);

			Assert.That(m_Game.Stops, Is.EqualTo(1));
			Assert.That((string)LastResult["category"], Is.EqualTo("definition-or-environment"));
			Assert.That(LastResult["recovery"]["actions"].AsArray(), Has.Count.EqualTo(1));

			m_Game.Answers = true;
			Tick(3);

			Assert.That(m_Game.Starts, Is.EqualTo(2));
			Assert.That(m_Game.Assigned, Is.Not.Null, "The mission goes on after the restart.");
		}

		[Test]
		public void WhatARoleMayNotDirectIsRefusedAndRecorded()
		{
			Tick(2);

			Assert.That((bool)m_Control.Directive("lead", new JsonObject { ["action"] = "pause" })["ok"], Is.False);
			Assert.That((bool)m_Control.Directive("lead", new JsonObject { ["action"] = "disable", ["name"] = "ClearFirstStage" })["ok"], Is.True);
			Assert.That((bool)m_Control.Directive("human", new JsonObject { ["action"] = "pause" })["ok"], Is.True);
			Assert.That((bool)m_Store.Journal("directives").First()["refused"], Is.True);
			Assert.That(m_Control.RoleOf(m_Control.HumanToken), Is.EqualTo("human"));
			Assert.That(m_Control.RoleOf("nobody"), Is.Null);
		}
	}
}
