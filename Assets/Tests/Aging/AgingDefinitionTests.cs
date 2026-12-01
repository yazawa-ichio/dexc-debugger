using System.Linq;
using Dexc.Aging;
using Dexc.Autopilot;
using NUnit.Framework;
using UnityEngine;

namespace DexcDebugger.Tests.Aging
{
	/// <summary>
	/// Definitions are classes that exist only in the interpreter. These tests load some and call them from compiled code
	/// through the interfaces, which is what the whole design rests on.
	/// </summary>
	public sealed class AgingDefinitionTests
	{
		private const string Broken = @"
using Dexc.Aging;
using DexcDebugger.Tests.Aging;

public static class AgingEntry
{
	public static void Declare(AgingSet<TestAgingContext> set)
	{
		set.Add(new AgingVariable(0), ""Counter"", ""Common/Counter.cs"");
		set.Add(new AgingVariable(1), ""Counter"", ""Common/Other.cs"");
	}
}
";

		private byte[] m_Assembly;
		private TestAgingContext m_Context;
		private AgingRunner<TestAgingContext> m_Runner;

		[OneTimeSetUp]
		public void Compile() => m_Assembly = AgingTestCompiler.Compile("Definitions", AgingTestDefinitions.Source);

		[SetUp]
		public void SetUp()
		{
			m_Context = new TestAgingContext();
			m_Runner = new AgingRunner<TestAgingContext>(m_Context, null, new ILRuntimeBackend(new AgingILRuntimeSetup<TestAgingContext>()));
			var result = m_Runner.Load(m_Assembly, "ilruntime");
			Assert.That(result["loaded"], Is.True, result.ContainsKey("error") ? result["error"].ToString() : null);
		}

		[TearDown]
		public void TearDown() => m_Runner.Dispose();

		private T Find<T>(string name)
			where T : class => (T)m_Runner.Set.Definitions.Single(definition => definition.Name == name).Value;

		[Test]
		public void TheEntryDeclaresEveryDefinitionWithItsKind()
		{
			var kinds = m_Runner.Set.Definitions.ToDictionary(definition => definition.Name, definition => definition.Kind);

			Assert.That(kinds["StageIndex"], Is.EqualTo(AgingKind.Value));
			Assert.That(kinds["StageAdvanced"], Is.EqualTo(AgingKind.Boundary));
			Assert.That(kinds["MoveToExit"], Is.EqualTo(AgingKind.Operation));
			Assert.That(kinds["StageRunning"], Is.EqualTo(AgingKind.Scene));
			Assert.That(kinds["ClearFirstStage"], Is.EqualTo(AgingKind.Flow));
			Assert.That(kinds["ReachSecondStage"], Is.EqualTo(AgingKind.Goal));
		}

		[Test]
		public void AValueReadsTheGame()
		{
			m_Context.Stage = 3;
			m_Context.Exit = new Vector2(0f, 2f);

			Assert.That(Find<IAgingValue<TestAgingContext, int>>("StageIndex").Read(m_Context), Is.EqualTo(3));
			Assert.That(Find<IAgingValue<TestAgingContext, int>>("StageIndex").ChangesOverTime, Is.False);
			Assert.That(Find<IAgingValue<TestAgingContext, Vector2>>("ExitDirection").Read(m_Context), Is.EqualTo(new Vector2(0f, 1f)));
			Assert.That(Find<IAgingValue<TestAgingContext, Vector2>>("ExitDirection").ChangesOverTime, Is.True);
		}

		[Test]
		public void ASceneTellsItsStateAndItsOperations()
		{
			var scene = Find<IAgingScene<TestAgingContext>>("StageRunning");

			Assert.That(scene.Kind, Is.EqualTo(AgingSceneKind.RealTime));
			Assert.That(scene.IsActive(m_Context), Is.False);
			m_Context.Running = true;
			Assert.That(scene.IsActive(m_Context), Is.True);
			Assert.That(scene.IsAccepting(m_Context), Is.True);
			Assert.That(scene.Guaranteed.Single().Target, Is.SameAs(Find<AgingOperation<TestAgingContext>>("MoveToExit")));
		}

		[Test]
		public void ADefinitionReachedThroughAnotherIsTheSameObject()
		{
			var flow = Find<IAgingFlow<TestAgingContext>>("ClearFirstStage");
			var rules = flow.Rules;

			Assert.That(rules[0].Scene, Is.SameAs(Find<IAgingScene<TestAgingContext>>("StageRunning")));
			Assert.That(rules[1].Scene, Is.SameAs(rules[0].Scene));
			Assert.That(flow.Boundary, Is.SameAs(Find<AgingBoundary<TestAgingContext>>("StageAdvanced")));
			Assert.That(m_Runner.Set.Find(rules[1].Action.Target).Name, Is.EqualTo("MoveToExit"));
			Assert.That(m_Runner.Set.Find(rules[0].Scene).Name, Is.EqualTo("StageRunning"));
			Assert.That(flow.Boundary.Completes.Single().Value, Is.SameAs(Find<IAgingValue<TestAgingContext, int>>("StageIndex")));
		}

		[Test]
		public void AFlowGivesItsRowsAndTheirConditions()
		{
			var flow = Find<IAgingFlow<TestAgingContext>>("ClearFirstStage");
			var rules = flow.Rules;

			Assert.That(flow.Requires(m_Context), Is.True);
			Assert.That(flow.LimitSeconds, Is.EqualTo(120f));
			Assert.That(rules, Has.Length.EqualTo(2));
			m_Context.GuardDistance = 1f;
			Assert.That(rules[0].Condition.Holds(m_Context), Is.True);
			m_Context.GuardDistance = 5f;
			Assert.That(rules[0].Condition.Holds(m_Context), Is.False);
			Assert.That(rules[0].Condition.ToString(), Does.EndWith("GuardIsClose"));
			Assert.That(rules[1].Condition, Is.Null);
			Assert.That(((AgingCommandCall)flow.Shortcut.Single().Action.Target).Command, Is.InstanceOf<TestSkipStageCommand>());
		}

		[Test]
		public void AGoalGivesItsInvariants()
		{
			var goal = Find<IAgingGoal<TestAgingContext>>("ReachSecondStage");

			Assert.That(goal.IsAchieved(m_Context), Is.False);
			m_Context.Stage = 1;
			Assert.That(goal.IsAchieved(m_Context), Is.True);
			Assert.That(goal.Progress(m_Context), Is.EqualTo(1f));
			Assert.That(goal.Invariants.Single().Holds(m_Context), Is.True);
		}

		[Test]
		public void TheStepLimitIsCountedForEachCall()
		{
			var busy = Find<IAgingValue<TestAgingContext, int>>("Busy");

			// Far more instructions in all than one call may run.
			for (var call = 0; call < 40; call++)
				Assert.That(busy.Read(m_Context), Is.EqualTo(250000));
		}

		[Test]
		public void ASetWhoseEntryFailsLeavesTheOneInUse()
		{
			var inUse = m_Runner.Set;

			var result = m_Runner.Load(AgingTestCompiler.Compile("Broken", Broken), "ilruntime");

			Assert.That(result["loaded"], Is.False);
			Assert.That(result["error"].ToString(), Does.Contain("Counter"));
			Assert.That(m_Runner.Set, Is.SameAs(inUse));
			Assert.That(Find<IAgingValue<TestAgingContext, int>>("StageIndex").Read(m_Context), Is.EqualTo(0));
		}
	}
}
