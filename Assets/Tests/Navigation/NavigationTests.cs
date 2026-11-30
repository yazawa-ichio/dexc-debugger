using System.Collections.Generic;
using Dexc.Navigation;
using NUnit.Framework;
using UnityEngine;

namespace DexcDebugger.Tests.Navigation
{
	public sealed class NavigationTests
	{
		// Far from anything a scene that happens to be open may hold.
		static readonly Vector3 s_Origin = new Vector3(1024f, 0f, 1024f);

		readonly List<GameObject> m_Objects = new List<GameObject>();

		[TearDown]
		public void TearDown()
		{
			foreach (var item in m_Objects)
			{
				Object.DestroyImmediate(item);
			}

			m_Objects.Clear();
			Physics.SyncTransforms();
		}

		[Test]
		public void Map_TellsFreeFromSolid_AndLeavesTriggersOut()
		{
			Box(new Vector3(2f, 1f, 2f), new Vector3(2f, 2f, 2f));
			Box(new Vector3(6f, 1f, 2f), new Vector3(2f, 2f, 2f)).GetComponent<BoxCollider>().isTrigger = true;
			var map = Collect(new Bounds(s_Origin + new Vector3(4f, 1f, 2f), new Vector3(8f, 2f, 4f)));

			Assert.AreEqual(VoxelState.Solid, map.StateAt(s_Origin + new Vector3(2.25f, 1.25f, 2.25f)));
			Assert.AreEqual(VoxelState.Free, map.StateAt(s_Origin + new Vector3(4.25f, 1.25f, 2.25f)));
			Assert.AreEqual(VoxelState.Free, map.StateAt(s_Origin + new Vector3(6.25f, 1.25f, 2.25f)));
			Assert.AreEqual(VoxelState.Unknown, map.StateAt(s_Origin + new Vector3(4.25f, 5.25f, 2.25f)));
		}

		[Test]
		public void Map_FindsASurfaceWithoutThicknessOnACellBoundary()
		{
			var wall = new GameObject("Sheet");
			m_Objects.Add(wall);
			var mesh = new Mesh
			{
				vertices = new[] { new Vector3(0f, 0f, 0f), new Vector3(0f, 2f, 0f), new Vector3(0f, 2f, 4f), new Vector3(0f, 0f, 4f) },
				triangles = new[] { 0, 1, 2, 0, 2, 3 },
			};
			wall.transform.position = s_Origin + new Vector3(4f, 0f, 0f);
			wall.AddComponent<MeshCollider>().sharedMesh = mesh;
			var map = Collect(new Bounds(s_Origin + new Vector3(4f, 1f, 2f), new Vector3(4f, 2f, 4f)));

			Assert.AreEqual(VoxelState.Solid, map.StateAt(s_Origin + new Vector3(3.75f, 1.25f, 2.25f)));
			Assert.AreEqual(VoxelState.Solid, map.StateAt(s_Origin + new Vector3(4.25f, 1.25f, 2.25f)));
			Assert.AreEqual(VoxelState.Free, map.StateAt(s_Origin + new Vector3(3.25f, 1.25f, 2.25f)));
		}

		[Test]
		public void Map_CollectedInSmallSteps_MakesTheSameQueries()
		{
			Box(new Vector3(3f, 1f, 3f), new Vector3(1.3f, 2f, 2.7f));
			var region = new Bounds(s_Origin + new Vector3(4f, 1f, 4f), new Vector3(8f, 2f, 8f));
			var whole = Collect(region);
			var stepped = new VoxelMap(Settings());
			var budget = new WorkBudget(0.0);
			stepped.Request(region, stepped.Depth);
			var calls = 0;
			while (!stepped.Step(budget))
			{
				calls++;
				Assert.Less(calls, 100000, "The collection does not come to an end.");
			}

			Assert.Greater(calls, 1);
			Assert.AreEqual(whole.QueryCount, stepped.QueryCount);
			Assert.AreEqual(VoxelState.Solid, stepped.StateAt(s_Origin + new Vector3(3.25f, 1.25f, 3.25f)));
		}

		[Test]
		public void Budget_PastItsTotalTime_RunsToTheEndInOneCall()
		{
			Box(new Vector3(3f, 1f, 3f), new Vector3(1.3f, 2f, 2.7f));
			var map = new VoxelMap(Settings());
			map.Request(new Bounds(s_Origin + new Vector3(4f, 1f, 4f), new Vector3(8f, 2f, 8f)), map.Depth);
			var budget = new WorkBudget(0.0, 0.0);

			Assert.IsTrue(map.Step(budget));
			Assert.AreEqual(1, budget.Slices);
		}

		[Test]
		public void Pathfinder_GoesThroughTheGap_AndReportsWhatItCannotReach()
		{
			// Walls all round, a wall across with one gap, and a closed box beyond it.
			Box(new Vector3(8f, 2f, 0.25f), new Vector3(16f, 4f, 0.5f));
			Box(new Vector3(8f, 2f, 7.75f), new Vector3(16f, 4f, 0.5f));
			Box(new Vector3(0.25f, 2f, 4f), new Vector3(0.5f, 4f, 8f));
			Box(new Vector3(15.75f, 2f, 4f), new Vector3(0.5f, 4f, 8f));
			Box(new Vector3(8f, 2f, 2.5f), new Vector3(1f, 4f, 5f));
			Box(new Vector3(8f, 2f, 7.5f), new Vector3(1f, 4f, 2f));
			Box(new Vector3(12f, 2f, 1f), new Vector3(3f, 4f, 0.5f));
			Box(new Vector3(12f, 2f, 4f), new Vector3(3f, 4f, 0.5f));
			Box(new Vector3(10.5f, 2f, 2.5f), new Vector3(0.5f, 4f, 3.5f));
			Box(new Vector3(13.5f, 2f, 2.5f), new Vector3(0.5f, 4f, 3.5f));
			var map = Collect(new Bounds(s_Origin + new Vector3(8f, 1f, 4f), new Vector3(15.9f, 1.9f, 7.9f)));
			var finder = new VoxelPathfinder(map);
			var from = s_Origin + new Vector3(2.25f, 1.25f, 2.25f);

			var rule = new OneLayerRule();
			finder.Begin(from, s_Origin + new Vector3(14.25f, 1.25f, 6.25f), rule);
			Assert.IsTrue(finder.Continue(null));
			Assert.AreEqual(VoxelPathStatus.Found, finder.Result.Status);
			var crossedAtGap = false;
			foreach (var point in finder.Result.Points)
			{
				if (Mathf.Abs(point.x - s_Origin.x - 8f) < 0.5f)
				{
					crossedAtGap |= point.z - s_Origin.z > 5f && point.z - s_Origin.z < 6.5f;
					Assert.AreEqual(VoxelState.Free, map.StateAt(point));
				}
			}

			Assert.IsTrue(crossedAtGap);

			finder.Begin(from, s_Origin + new Vector3(12.25f, 1.25f, 2.75f), rule);
			finder.Continue(null);
			Assert.AreEqual(VoxelPathStatus.NoRoute, finder.Result.Status);
		}

		[Test]
		public void Pathfinder_TowardsWhatIsNotCollected_EndsAtTheEdgeOfTheMap()
		{
			var map = Collect(new Bounds(s_Origin + new Vector3(4f, 1f, 4f), new Vector3(7.9f, 1.9f, 7.9f)));
			var finder = new VoxelPathfinder(map);
			var budget = new WorkBudget(0.0);
			finder.Begin(s_Origin + new Vector3(1.25f, 1.25f, 4.25f), s_Origin + new Vector3(40.25f, 1.25f, 4.25f), new OneLayerRule());
			var calls = 1;
			while (!finder.Continue(budget))
			{
				calls++;
				Assert.Less(calls, 100000, "The search does not come to an end.");
			}

			Assert.Greater(calls, 1);
			Assert.AreEqual(VoxelPathStatus.Partial, finder.Result.Status);
			var last = finder.Result.Points[finder.Result.Points.Count - 1];
			Assert.Greater(last.x - s_Origin.x, 6.5f);
		}

		[Test]
		public void Pathfinder_AfterTheMapGrewDuringASearch_UsesWhatWasCollectedSince()
		{
			// Collected at both ends, not in the middle. The search has looked at the edge of the middle when the
			// middle is collected, and looks at it again before it ends.
			var map = Collect(new Bounds(s_Origin + new Vector3(4f, 1f, 4f), new Vector3(7.9f, 1.9f, 7.9f)));
			map.Request(new Bounds(s_Origin + new Vector3(20f, 1f, 4f), new Vector3(7.9f, 1.9f, 7.9f)), map.Depth);
			map.Step(new WorkBudget(double.PositiveInfinity));
			var finder = new VoxelPathfinder(map);
			var rule = new OneLayerRule();
			var from = s_Origin + new Vector3(5.25f, 1.25f, 4.25f);
			var to = s_Origin + new Vector3(20.25f, 1.25f, 4.25f);
			var budget = new WorkBudget(0.0);
			finder.Begin(from, to, rule);
			Assert.IsFalse(finder.Continue(budget));
			Assert.IsFalse(finder.Continue(budget));
			map.Request(new Bounds(s_Origin + new Vector3(12f, 1f, 4f), new Vector3(7.9f, 1.9f, 7.9f)), map.Depth);
			map.Step(new WorkBudget(double.PositiveInfinity));
			var calls = 0;
			while (!finder.Continue(budget))
			{
				calls++;
				Assert.Less(calls, 100000, "The search does not come to an end.");
			}

			finder.Begin(from, to, rule);
			finder.Continue(null);

			// Straight across the middle. What the first search kept about the middle would lead round it.
			Assert.AreEqual(VoxelPathStatus.Found, finder.Result.Status);
			Assert.AreEqual(15f, finder.Result.Length, 0.01f);
		}

		[Test]
		public void RouteGraph_TakesTheShorterWay_AlongTheCurve()
		{
			var graph = new RouteGraph();
			var a = graph.AddPoint(new Vector3(0f, 0f, 0f));
			var b = graph.AddPoint(new Vector3(10f, 0f, 0f));
			var c = graph.AddPoint(new Vector3(10f, 0f, 10f));
			var d = graph.AddPoint(new Vector3(0f, 0f, 30f));
			graph.AddLink(a, b);
			graph.AddLink(b, c, new Vector3(13f, 0f, 5f));
			graph.AddLink(a, d);
			graph.AddLink(d, c);

			var route = graph.Find(a, c, out var length);

			Assert.AreEqual(new Vector3(10f, 0f, 0f), route[1]);
			Assert.Greater(length, 20f);
			Assert.Less(length, 25f);
			Assert.AreEqual(c, graph.Nearest(new Vector3(9f, 0f, 11f)));
		}

		[Test]
		public void NearMover_GoesRoundAPole_AndDoesNotWalkOffAnEdge()
		{
			Box(new Vector3(8f, -0.5f, 4f), new Vector3(16f, 1f, 8f));
			Box(new Vector3(4f, 1f, 4f), new Vector3(0.3f, 2f, 0.3f));
			Physics.SyncTransforms();
			var ability = new MoveAbility();
			var mover = new NearMover(ability);

			// The pole is straight ahead: the decision must not be the wanted direction itself.
			var decision = mover.Decide(s_Origin + new Vector3(3.2f, 0f, 4f), MoveIntent.Toward(s_Origin + new Vector3(8f, 0f, 4f)), 0.02f);
			Assert.AreEqual(NearMover.Walk, decision.Kind);
			Assert.Greater(decision.Direction.x, 0f);
			Assert.Greater(Mathf.Abs(decision.Direction.z), 0.3f);

			// The ground ends at x = 16, far deeper than the deepest drop.
			decision = mover.Decide(s_Origin + new Vector3(15.7f, 0f, 4f), MoveIntent.Toward(s_Origin + new Vector3(20f, 0f, 4f)), 0.02f);
			Assert.LessOrEqual(decision.Direction.x, 0.01f);
		}

		[Test]
		public void NearMover_KeepsItsDistanceFromASubject()
		{
			Box(new Vector3(8f, -0.5f, 4f), new Vector3(16f, 1f, 8f));
			Physics.SyncTransforms();
			var mover = new NearMover(new MoveAbility());
			var subject = s_Origin + new Vector3(8f, 0f, 4f);

			var far = mover.Decide(s_Origin + new Vector3(2f, 0f, 4f), MoveIntent.Around(subject, 3f, MoveStance.Keep), 0.02f);
			var near = mover.Decide(s_Origin + new Vector3(7f, 0f, 4f), MoveIntent.Around(subject, 3f, MoveStance.Keep), 0.02f);
			var right = mover.Decide(s_Origin + new Vector3(5f, 0f, 4f), MoveIntent.Around(subject, 3f, MoveStance.Keep), 0.02f);

			Assert.Greater(far.Direction.x, 0.5f);
			Assert.Less(near.Direction.x, -0.5f);
			Assert.AreEqual(Vector3.zero, right.Direction);
		}

		// Keeps a route in the layer of cells the test starts in, so that it cannot go over a wall.
		sealed class OneLayerRule : IVoxelRule
		{
			public bool CanPass(VoxelMap map, Vector3Int cell)
			{
				return cell.y == 2 && map.StateAt(cell, map.Depth) == VoxelState.Free;
			}
		}

		static NavigationSettings Settings()
		{
			return new NavigationSettings { BaseSize = 8f, Depth = 4 };
		}

		VoxelMap Collect(Bounds region)
		{
			Physics.SyncTransforms();
			var map = new VoxelMap(Settings());
			map.Request(region, map.Depth);
			map.Step(new WorkBudget(double.PositiveInfinity));
			return map;
		}

		GameObject Box(Vector3 position, Vector3 size)
		{
			var box = new GameObject("Box");
			m_Objects.Add(box);
			box.transform.position = s_Origin + position;
			box.transform.localScale = size;
			box.AddComponent<BoxCollider>();
			return box;
		}
	}
}
