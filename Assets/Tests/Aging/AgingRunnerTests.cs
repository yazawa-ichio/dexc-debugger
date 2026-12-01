using System.Collections.Generic;
using System.Linq;
using System.Text;
using Dexc;
using Dexc.Aging;
using Dexc.Autopilot;
using NUnit.Framework;
using UnityEngine;

namespace DexcDebugger.Tests.Aging
{
	/// <summary>The runner playing the small game of the test definitions: observing, running a flow, being interrupted, asking.</summary>
	public sealed class AgingRunnerTests
	{
		/// <summary>The UI of the game, told the way a game tells it.</summary>
		private sealed class UI : IAgingUISource
		{
			public bool Shop;
			public bool Error;
			public bool Title;
			public readonly object ErrorRoot = new object();
			public readonly object TitleRoot = new object();
			public readonly TestShopRoot ShopRoot = new TestShopRoot();

			public void Collect(AgingUIList list)
			{
				if (Title)
				{
					list.Root(TitleRoot);
					list.Add(AgingUIRole.Button, "Start", null, true, "OnStart", null);
				}

				if (Shop)
				{
					list.Root(ShopRoot);
					list.Add(AgingUIRole.Button, "Buy", null, true, "OnBuy", null);
					list.Add(AgingUIRole.Button, "Close", null, true, "OnClose", null);
				}

				if (Error)
				{
					list.Dialog(ErrorRoot, DebugDialogKind.Error);
					list.Add(AgingUIRole.Button, "Retry", null, true, "OnRetry", null);
				}
			}
		}

		private byte[] m_Assembly;
		private TestAgingContext m_Context;
		private AgingRunner<TestAgingContext> m_Runner;
		private UI m_UI;
		private float m_Time;
		private readonly List<string> m_Given = new List<string>();

		[OneTimeSetUp]
		public void Compile() => m_Assembly = AgingTestCompiler.Compile("Definitions", AgingTestDefinitions.Source);

		[SetUp]
		public void SetUp()
		{
			m_Time = 0f;
			m_Given.Clear();
			m_Context = new TestAgingContext { GuardDistance = 10f, Exit = new Vector2(3f, 0f) };
			m_UI = new UI();
			m_Runner = new AgingRunner<TestAgingContext>(m_Context, null, new ILRuntimeBackend(new AgingILRuntimeSetup<TestAgingContext>()))
			{
				UISource = m_UI,
				TestTime = 0f,
				TestGive = (action, element, value) =>
				{
					m_Given.Add(action + ":" + element.Text);
					return true;
				},
			};
			var result = m_Runner.Load(m_Assembly, "ilruntime");
			Assert.That(result["loaded"], Is.True, result.ContainsKey("error") ? result["error"].ToString() : null);
		}

		[TearDown]
		public void TearDown() => m_Runner.Dispose();

		private void Step(int ticks = 1)
		{
			for (var tick = 0; tick < ticks; tick++)
			{
				m_Time += 0.1f;
				m_Runner.TestTime = m_Time;
				m_Runner.Tick();
			}
		}

		private IDictionary<string, object> Send(string operation, string payload = null) =>
			m_Runner.Handle(operation, payload != null ? Encoding.UTF8.GetBytes(payload) : null);

		private void Assign()
		{
			var reply = Send("aging:assign", "{\"strategy\":\"ReachSecondStageStrategy\",\"policy\":\"Standard\",\"seed\":7}");
			Assert.That(reply["ok"], Is.True, reply.ContainsKey("error") ? reply["error"].ToString() : null);
		}

		private string[] Records(string kind) => m_Runner.Recorder.Recent.Where(line => line.Contains("\"kind\":\"" + kind + "\"")).ToArray();

		private string Dump => string.Join("\n", m_Runner.Recorder.Recent);

		[Test]
		public void TheSceneAndABoundaryAreRecordedAsTheGameChanges()
		{
			m_Context.Running = true;
			Step(2);
			m_Context.Stage = 1;
			Step();

			Assert.That(m_Runner.Scene.Name, Is.EqualTo("StageRunning"));
			Assert.That(Records("scene").Last(), Does.Contain("\"accepting\":\"StageRunning\""));
			Assert.That(Records("boundary").Single(), Does.Contain("\"name\":\"StageAdvanced\""));
			Assert.That(Records("detect"), Is.Empty, Dump);
		}

		[Test]
		public void AChangeNoBoundaryExplainsIsDetected()
		{
			m_Context.Running = true;
			Step(2);
			m_Context.Stage = -1;
			Step();

			Assert.That(Records("detect").Single(), Does.Contain("\"item\":\"undefined-change\"").And.Contain("\"value\":\"StageIndex\""));
		}

		[Test]
		public void AnAssignedGoalRunsItsFlowUntilTheBoundary()
		{
			m_Context.Running = true;
			Assign();
			Step(6);

			Assert.That(Send("aging:state")["flows"], Is.EqualTo(new[] { "ClearFirstStage" }), Dump);
			Assert.That(m_Runner.Pad.State.leftStick, Is.EqualTo(new Vector2(1f, 0f)), Dump);
			m_Context.Exit = new Vector2(0f, -2f);
			Step();
			Assert.That(m_Runner.Pad.State.leftStick, Is.EqualTo(new Vector2(0f, -1f)));

			m_Context.Stage = 1;
			Step(2);

			Assert.That(Records("flow").Last(), Does.Contain("\"result\":\"Success\""), Dump);
			Assert.That(m_Runner.Pad.State.leftStick, Is.EqualTo(Vector2.zero));
			var last = (IDictionary<string, object>)Send("aging:state")["last"];
			Assert.That(last["result"], Is.EqualTo("achieved"), Dump);
		}

		[Test]
		public void ARowIsSkippedWhileItsConditionDoesNotHold()
		{
			m_Context.Running = true;
			m_Context.GuardDistance = 1f;
			Assign();
			Step(6);

			Assert.That(m_Runner.Pad.State.leftStick, Is.EqualTo(Vector2.zero), Dump);
			Assert.That(Records("operation").First(), Does.Contain("Wait:").And.Contain("GuardIsClose"));

			m_Context.GuardDistance = 10f;
			Step(6);

			Assert.That(m_Runner.Pad.State.leftStick, Is.EqualTo(new Vector2(1f, 0f)), Dump);
		}

		[Test]
		public void ADialogOfAKindInterruptsAndItsResolveFlowGetsControl()
		{
			m_Context.Running = true;
			Assign();
			Step(6);
			Assert.That(m_Runner.Pad.IsHolding, Is.True, Dump);

			m_UI.Error = true;
			DebugNotice.Notify(DebugNotice.Dialog, DebugDialogKind.Error);
			Step(8);

			Assert.That(Records("interrupt").Single(), Does.Contain("\"scene\":\"Dialog:Error\"").And.Contain("\"by\":\"CloseErrorDialog\""), Dump);
			Assert.That(m_Given, Is.EqualTo(new[] { "Press:Retry" }), Dump);
			Assert.That(m_Runner.Pad.IsHolding, Is.False);
			Assert.That(m_Runner.Control, Is.EqualTo(AgingRunner<TestAgingContext>.Owner.Resolve));

			m_UI.Error = false;
			DebugNotice.Notify(DebugNotice.UI, "Test");
			Step(6);

			Assert.That(Records("reevaluate").Single(), Does.Contain("\"outcome\":\"continues\""), Dump);
			Assert.That(m_Runner.Control, Is.EqualTo(AgingRunner<TestAgingContext>.Owner.Flow));
			Assert.That(m_Runner.Pad.State.leftStick, Is.EqualTo(new Vector2(1f, 0f)), Dump);
			Assert.That(m_Given, Has.Count.EqualTo(1));
		}

		[Test]
		public void AForbiddenOperationIsNeverGiven()
		{
			m_Context.Running = true;
			Assign();
			Step(6);

			m_UI.Shop = true;
			DebugNotice.Notify(DebugNotice.UI, "Test");
			Step(8);

			Assert.That(Records("scene").Last(), Does.Contain("\"accepting\":\"Shop\""), Dump);
			Assert.That(m_Given, Is.EqualTo(new[] { "Press:Close" }), Dump);
			Assert.That(Dump, Does.Contain("\"note\":\"forbidden\""));
		}

		[Test]
		public void AnUnknownSceneAsksWhichOperationToRunAndTakesOnlyAListedAnswer()
		{
			m_UI.Title = true;
			DebugNotice.Notify(DebugNotice.UI, "Test");
			Step(6);

			Assert.That(Records("detect").Single(), Does.Contain("\"item\":\"unknown-scene\""), Dump);
			var inquiry = (IDictionary<string, object>)Send("aging:state")["inquiry"];
			Assert.That(inquiry["type"], Is.EqualTo("selection"));
			Assert.That(Records("inquiry").Single(), Does.Contain("?Button:Start"));

			Assert.That(Send("aging:answer:" + inquiry["id"] + ":agent", "Quit")["ok"], Is.False);
			Assert.That(m_Given, Is.Empty);
			Assert.That(Send("aging:answer:" + inquiry["id"] + ":agent", "0")["ok"], Is.True);
			Assert.That(m_Given, Is.EqualTo(new[] { "Press:Start" }));
		}

		[Test]
		public void AnAnswerToAQuestionWhoseSituationChangedIsDiscarded()
		{
			m_UI.Title = true;
			DebugNotice.Notify(DebugNotice.UI, "Test");
			Step(6);
			var inquiry = (IDictionary<string, object>)Send("aging:state")["inquiry"];

			m_UI.Title = false;
			m_Context.Running = true;
			DebugNotice.Notify(DebugNotice.UI, "Test");
			Step(2);

			Assert.That(Send("aging:answer:" + inquiry["id"] + ":agent", "0")["ok"], Is.False);
			Assert.That(m_Given, Is.Empty);
			Assert.That(Records("answer").Last(), Does.Contain("\"discarded\""));
		}

		[Test]
		public void ADisabledDefinitionIsLeftOut()
		{
			Assert.That(Send("aging:directive", "{\"action\":\"disable\",\"name\":\"StageRunning\"}")["ok"], Is.True);
			m_Context.Running = true;
			Step(3);

			Assert.That(m_Runner.Scene, Is.Null);

			Send("aging:directive", "{\"action\":\"enable\",\"name\":\"StageRunning\"}");
			Step(2);

			Assert.That(m_Runner.Scene.Name, Is.EqualTo("StageRunning"));
		}
	}
}
