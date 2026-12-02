using System.Collections.Generic;
using Dexc.Navigation;
using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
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

			finder.Begin(from, s_Origin + new Vector3(14.25f, 1.25f, 6.25f));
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

			finder.Begin(from, s_Origin + new Vector3(12.25f, 1.25f, 2.75f));
			finder.Continue(null);
			Assert.AreEqual(VoxelPathStatus.NoRoute, finder.Result.Status);
		}

		[Test]
		public void Pathfinder_TowardsWhatIsNotCollected_EndsAtTheEdgeOfTheMap()
		{
			var map = Collect(new Bounds(s_Origin + new Vector3(4f, 1f, 4f), new Vector3(7.9f, 1.9f, 7.9f)));
			var finder = new VoxelPathfinder(map);
			var budget = new WorkBudget(0.0);
			finder.Begin(s_Origin + new Vector3(1.25f, 1.25f, 4.25f), s_Origin + new Vector3(40.25f, 1.25f, 4.25f));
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
			var from = s_Origin + new Vector3(5.25f, 1.25f, 4.25f);
			var to = s_Origin + new Vector3(20.25f, 1.25f, 4.25f);
			var budget = new WorkBudget(0.0);
			finder.Begin(from, to);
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

			finder.Begin(from, to);
			finder.Continue(null);

			// Straight across the middle. What the first search kept about the middle would lead round it.
			Assert.AreEqual(VoxelPathStatus.Found, finder.Result.Status);
			Assert.AreEqual(15f, finder.Result.Length, 0.01f);
		}

		[Test]
		public void Pathfinder_GoesAcrossCorners_ButNotPastTheCornerOfABox()
		{
			var region = new Bounds(s_Origin + new Vector3(4f, 1f, 4f), new Vector3(7.9f, 1.9f, 7.9f));
			var from = s_Origin + new Vector3(1.25f, 1.25f, 1.25f);
			var to = s_Origin + new Vector3(6.25f, 1.25f, 6.25f);

			var open = Collect(region);
			var finder = new VoxelPathfinder(open);
			finder.Begin(from, to);
			finder.Continue(null);
			Assert.AreEqual(VoxelPathStatus.Found, finder.Result.Status);
			Assert.AreEqual((to - from).magnitude, finder.Result.Length, 0.01f);

			// A box on the straight line. The route goes round it, and never between two cells of which one is the box.
			Box(new Vector3(4f, 1f, 4f), new Vector3(0.9f, 2f, 0.9f));
			var map = Collect(region);
			finder = new VoxelPathfinder(map);
			finder.Begin(from, to);
			finder.Continue(null);
			Assert.AreEqual(VoxelPathStatus.Found, finder.Result.Status);
			Assert.Greater(finder.Result.Length, (to - from).magnitude + 0.1f);
			Assert.Less(finder.Result.Length, 8.5f);
			var points = finder.Result.Points;
			for (var i = 1; i < points.Count; i++)
			{
				var a = points[i - 1];
				var b = points[i];
				Assert.AreEqual(VoxelState.Free, map.StateAt(b));
				Assert.AreEqual(VoxelState.Free, map.StateAt(new Vector3(b.x, a.y, a.z)));
				Assert.AreEqual(VoxelState.Free, map.StateAt(new Vector3(a.x, a.y, b.z)));
			}
		}

		[Test]
		public void Pathfinder_ToADestinationThatIsClosedOff_SaysSoWhileTheMapStillHasEdges()
		{
			// Open ground with a closed box on it. Nothing stands at the edge of what is collected, so the ground
			// borders what is unknown all round.
			Box(new Vector3(12f, 2f, 1f), new Vector3(3f, 4f, 0.5f));
			Box(new Vector3(12f, 2f, 4f), new Vector3(3f, 4f, 0.5f));
			Box(new Vector3(10.5f, 2f, 2.5f), new Vector3(0.5f, 4f, 3.5f));
			Box(new Vector3(13.5f, 2f, 2.5f), new Vector3(0.5f, 4f, 3.5f));
			var from = s_Origin + new Vector3(2.25f, 1.25f, 2.25f);
			var inside = s_Origin + new Vector3(11.25f, 1.25f, 2.75f);

			// The whole box is collected: nothing more can turn up that leads into it.
			var map = Collect(new Bounds(s_Origin + new Vector3(8f, 1f, 4f), new Vector3(15.9f, 1.9f, 7.9f)));
			var finder = new VoxelPathfinder(map);
			var budget = new WorkBudget(0.0);
			finder.Begin(from, inside);
			var calls = 1;
			while (!finder.Continue(budget))
			{
				calls++;
				Assert.Less(calls, 100000, "The search does not come to an end.");
			}

			Assert.AreEqual(VoxelPathStatus.NoRoute, finder.Result.Status);

			// Only the near half of the box is collected: its far half may still hold a way in.
			map = Collect(new Bounds(s_Origin + new Vector3(6f, 1f, 4f), new Vector3(11.9f, 1.9f, 7.9f)));
			finder = new VoxelPathfinder(map);
			finder.Begin(from, inside);
			finder.Continue(null);
			Assert.AreEqual(VoxelPathStatus.Partial, finder.Result.Status);

			// The far half is collected as well. The next search sees the box closed.
			map.Request(new Bounds(s_Origin + new Vector3(14f, 1f, 4f), new Vector3(3.9f, 1.9f, 7.9f)), map.Depth);
			map.Step(new WorkBudget(double.PositiveInfinity));
			finder.Begin(from, inside);
			finder.Continue(null);
			Assert.AreEqual(VoxelPathStatus.NoRoute, finder.Result.Status);
		}

		[Test]
		public void Pathfinder_WhereTheSurveyorDoesNotKnow_GoesToThatEdge_AndOnOnceItKnows()
		{
			// A floor, eight steps of half a metre going up along x, and walls all round that are higher than the steps.
			Box(new Vector3(5f, -0.6f, 2f), new Vector3(12f, 1f, 6f));
			for (var step = 1; step <= 8; step++)
			{
				var top = step * 0.5f - 0.1f;
				Box(new Vector3(step + 0.5f, (top - 0.1f) * 0.5f, 2f), new Vector3(0.9f, top + 0.1f, 2.9f));
			}

			Box(new Vector3(5f, 4.5f, 0.2f), new Vector3(10.4f, 10f, 0.4f));
			Box(new Vector3(5f, 4.5f, 3.8f), new Vector3(10.4f, 10f, 0.4f));
			Box(new Vector3(0.2f, 4.5f, 2f), new Vector3(0.4f, 10f, 4f));
			Box(new Vector3(9.8f, 4.5f, 2f), new Vector3(0.4f, 10f, 4f));
			var from = s_Origin + new Vector3(0.75f, 0.25f, 2.25f);
			var top8 = s_Origin + new Vector3(8.5f, 4.2f, 2.25f);

			// Collected up to 3 above the floor. The third step is collected, but the room above it is not, so the
			// surveyor cannot say whether one can stand there. That is the edge of what is known: the route ends on
			// the second step, and is not a missing route.
			var map = Collect(new Bounds(s_Origin + new Vector3(5f, 0.5f, 2f), new Vector3(11.9f, 4.9f, 5.9f)), new GroundSurveyor(4));
			var finder = new VoxelPathfinder(map);
			finder.Begin(from, top8);
			finder.Continue(null);
			Assert.AreEqual(VoxelPathStatus.Partial, finder.Result.Status);
			var last = finder.Result.Points[finder.Result.Points.Count - 1];
			Assert.Greater(last.x - s_Origin.x, 2f);
			Assert.Greater(last.y - s_Origin.y, 1f);
			Assert.AreEqual(VoxelSurveyor.Unknown, map.ValueAt(map.CellAt(s_Origin + new Vector3(3.25f, 1.6f, 2.25f), map.Depth)));

			// Collected to above the stairs. What was unknown is asked about again.
			map.Request(new Bounds(s_Origin + new Vector3(5f, 3.25f, 2f), new Vector3(11.9f, 10.4f, 5.9f)), map.Depth);
			map.Step(new WorkBudget(double.PositiveInfinity));
			Assert.AreEqual(VoxelSurveyor.Passable, map.ValueAt(map.CellAt(s_Origin + new Vector3(3.25f, 1.6f, 2.25f), map.Depth)));
			finder.Begin(from, top8);
			finder.Continue(null);
			Assert.AreEqual(VoxelPathStatus.Found, finder.Result.Status);
		}

		[Test]
		public void Pathfinder_WhenTheMapGrowsWhileItSearches_DoesNotCallAnOpenWayClosed()
		{
			// A corridor closed at both ends, collected at both ends and not in the middle. The search has looked at
			// the edge of the middle from the near side when the middle is collected. It must not take the middle
			// for closed when it comes to it from the far side.
			var from = s_Origin + new Vector3(1.25f, 1.25f, 1.25f);
			var to = s_Origin + new Vector3(13.25f, 1.25f, 1.25f);
			for (var callsBefore = 1; callsBefore <= 6; callsBefore++)
			{
				TearDown();
				Box(new Vector3(7f, 2f, -0.3f), new Vector3(15.2f, 4f, 0.5f));
				Box(new Vector3(7f, 2f, 2.3f), new Vector3(15.2f, 4f, 0.5f));
				Box(new Vector3(-0.3f, 2f, 1f), new Vector3(0.5f, 4f, 3f));
				Box(new Vector3(14.3f, 2f, 1f), new Vector3(0.5f, 4f, 3f));
				var map = Collect(new Bounds(s_Origin + new Vector3(1f, 1f, 1f), new Vector3(9.9f, 1.9f, 9.9f)));
				map.Request(new Bounds(s_Origin + new Vector3(13f, 1f, 1f), new Vector3(9.9f, 1.9f, 9.9f)), map.Depth);
				map.Step(new WorkBudget(double.PositiveInfinity));
				var finder = new VoxelPathfinder(map);
				var budget = new WorkBudget(0.0);
				finder.Begin(from, to);
				var ended = false;
				for (var i = 0; i < callsBefore && !ended; i++)
				{
					ended = finder.Continue(budget);
				}

				map.Request(new Bounds(s_Origin + new Vector3(7f, 1f, 1f), new Vector3(1.9f, 1.9f, 9.9f)), map.Depth);
				map.Step(new WorkBudget(double.PositiveInfinity));
				var calls = 0;
				while (!ended)
				{
					ended = finder.Continue(budget);
					calls++;
					Assert.Less(calls, 100000, "The search does not come to an end.");
				}

				Assert.AreNotEqual(VoxelPathStatus.NoRoute, finder.Result.Status, "after " + callsBefore + " calls");
				finder.Begin(from, to);
				finder.Continue(null);
				Assert.AreEqual(VoxelPathStatus.Found, finder.Result.Status);
				Assert.AreEqual(12f, finder.Result.Length, 0.01f);
			}
		}

		[Test]
		public void Map_KeepsWhatTheSurveyorSaid_AndABlockedCellStaysClosed()
		{
			Box(new Vector3(2f, 1f, 2f), new Vector3(1.9f, 2f, 1.9f));
			Physics.SyncTransforms();
			var map = new VoxelMap(Settings());
			map.Request(new Bounds(s_Origin + new Vector3(4f, 1f, 4f), new Vector3(7.9f, 1.9f, 7.9f)), map.Depth);
			map.Step(new WorkBudget(double.PositiveInfinity));
			var free = map.CellAt(s_Origin + new Vector3(6.25f, 1.25f, 6.25f), map.Depth);

			// Without a surveyor, every free cell can be passed.
			Assert.AreEqual(VoxelSurveyor.Passable, map.ValueAt(free));
			Assert.AreEqual(VoxelSurveyor.Impassable, map.ValueAt(map.CellAt(s_Origin + new Vector3(2.25f, 1.25f, 2.25f), map.Depth)));
			Assert.AreEqual(VoxelSurveyor.Unknown, map.ValueAt(map.CellAt(s_Origin + new Vector3(6.25f, 5.25f, 6.25f), map.Depth)));

			// A blocked cell is closed whatever the surveyor says when it is asked again.
			map.Block(s_Origin + new Vector3(6.25f, 1.25f, 6.25f));
			Assert.AreEqual(VoxelSurveyor.Impassable, map.ValueAt(free));
			Assert.IsFalse(map.IsIdle);
			map.Step(new WorkBudget(double.PositiveInfinity));
			Assert.AreEqual(VoxelSurveyor.Impassable, map.ValueAt(free));

			// Forgotten cells have no answer until they are collected again.
			map.Forget(new Bounds(s_Origin + new Vector3(4f, 1f, 4f), Vector3.one));
			Assert.AreEqual(VoxelSurveyor.Unknown, map.ValueAt(free));
			map.Request(new Bounds(s_Origin + new Vector3(4f, 1f, 4f), new Vector3(7.9f, 1.9f, 7.9f)), map.Depth);
			map.Step(new WorkBudget(double.PositiveInfinity));
			Assert.AreEqual(VoxelSurveyor.Impassable, map.ValueAt(free));
			Assert.AreEqual(VoxelSurveyor.Passable, map.ValueAt(map.CellAt(s_Origin + new Vector3(5.25f, 1.25f, 6.25f), map.Depth)));
		}

		[Test]
		public void Surveyor_InBatches_AnswersInALaterStep_OrInTheSameOneWhenWaitedFor()
		{
			Box(new Vector3(4f, -0.6f, 4f), new Vector3(8f, 1f, 8f));
			Physics.SyncTransforms();
			var region = new Bounds(s_Origin + new Vector3(4f, 0f, 4f), new Vector3(7.9f, 3.9f, 7.9f));
			var onTheFloor = s_Origin + new Vector3(4.25f, 0.25f, 4.25f);
			var inTheAir = s_Origin + new Vector3(4.25f, 1.25f, 4.25f);

			using (var surveyor = new RayDownSurveyor())
			{
				var map = new VoxelMap(Settings(), surveyor);
				map.Request(region, map.Depth);
				var budget = new WorkBudget(10000.0);

				// The cells are collected and the batch is handed over, but its answers are not in yet.
				Assert.IsFalse(map.Step(budget));
				Assert.IsFalse(map.IsIdle);
				Assert.AreEqual(VoxelState.Free, map.StateAt(onTheFloor));
				Assert.AreEqual(VoxelSurveyor.Unknown, map.ValueAt(map.CellAt(onTheFloor, map.Depth)));
				var calls = 0;
				while (!map.Step(budget))
				{
					surveyor.Wait();
					calls++;
					Assert.Less(calls, 100000, "The answers do not come in.");
				}

				Assert.AreEqual(VoxelSurveyor.Passable, map.ValueAt(map.CellAt(onTheFloor, map.Depth)));
				Assert.AreEqual(VoxelSurveyor.Impassable, map.ValueAt(map.CellAt(inTheAir, map.Depth)));
			}

			using (var surveyor = new RayDownSurveyor { WaitForCompletion = true })
			{
				var map = new VoxelMap(Settings(), surveyor);
				map.Request(region, map.Depth);
				Assert.IsTrue(map.Step(new WorkBudget(10000.0)));
				Assert.AreEqual(VoxelSurveyor.Passable, map.ValueAt(map.CellAt(onTheFloor, map.Depth)));
				Assert.AreEqual(VoxelSurveyor.Impassable, map.ValueAt(map.CellAt(inTheAir, map.Depth)));
			}
		}

		[Test]
		public void Map_WhenAnAnswerComesInAfterWhatItWaitedForWasCollected_AsksAgain()
		{
			// A floor whose top lies just under a block boundary: the cells one stands in are the lowest of their block,
			// and whether one can stand there rests on the block below.
			Box(new Vector3(4f, -0.6f, 4f), new Vector3(8f, 1f, 8f));
			Physics.SyncTransforms();
			var surveyor = new HeldSurveyor();
			var map = new VoxelMap(Settings(), surveyor);
			var standing = map.CellAt(s_Origin + new Vector3(4.25f, 0.25f, 4.25f), map.Depth);
			var budget = new WorkBudget(10000.0);

			// The block above the floor is collected and asked about. Its answer is worked out now, without the floor,
			// and is not given yet.
			map.Request(new Bounds(s_Origin + new Vector3(4f, 1f, 4f), new Vector3(7.9f, 1.9f, 7.9f)), map.Depth);
			Assert.IsFalse(map.Step(budget));

			// The floor is collected while that answer is still owed.
			map.Request(new Bounds(s_Origin + new Vector3(4f, -1f, 4f), new Vector3(7.9f, 1.9f, 7.9f)), map.Depth);
			Assert.IsFalse(map.Step(budget));
			Assert.AreEqual(VoxelSurveyor.Unknown, map.ValueAt(standing));

			// The answer comes in and does not know. The map asks again, and the second answer knows.
			surveyor.Held = false;
			var calls = 0;
			while (!map.Step(budget))
			{
				calls++;
				Assert.Less(calls, 100000, "The answers do not come in.");
			}

			Assert.AreEqual(VoxelSurveyor.Passable, map.ValueAt(standing));
		}

		[Test]
		public void Pathfinder_StartingBesideAClosedBox_DoesNotStartInsideIt()
		{
			// A closed box with thin walls, and a wall along its far side that leaves a slot too narrow for a cell. A
			// position in the slot lies in a cell that cannot be passed. The nearest cell that can is inside the box,
			// behind its wall; the nearest one in plain sight is at the open end of the slot.
			Box(new Vector3(4.5f, 2f, 2.575f), new Vector3(0.2f, 4f, 2.35f));
			Box(new Vector3(7f, 2f, 2.575f), new Vector3(0.2f, 4f, 2.35f));
			Box(new Vector3(5.75f, 2f, 1.5f), new Vector3(2.7f, 4f, 0.2f));
			Box(new Vector3(5.75f, 2f, 3.65f), new Vector3(2.7f, 4f, 0.2f));
			Box(new Vector3(6.525f, 2f, 4.6f), new Vector3(4.95f, 4f, 0.5f));
			var map = Collect(new Bounds(s_Origin + new Vector3(8f, 1f, 4f), new Vector3(15.9f, 1.9f, 7.9f)));
			var inTheSlot = s_Origin + new Vector3(5.25f, 1.25f, 4.05f);
			var inside = map.CellAt(s_Origin + new Vector3(5.25f, 1.25f, 3.25f), map.Depth);
			Assert.AreEqual(VoxelSurveyor.Impassable, map.ValueAt(map.CellAt(inTheSlot, map.Depth)));
			Assert.AreEqual(VoxelSurveyor.Passable, map.ValueAt(inside));

			var finder = new VoxelPathfinder(map);
			finder.Begin(inTheSlot, s_Origin + new Vector3(1.25f, 1.25f, 6.25f));
			finder.Continue(null);
			Assert.AreEqual(VoxelPathStatus.Found, finder.Result.Status);
			var first = finder.Result.Points[0] - s_Origin;
			Assert.Less(first.x, 4f);
			Assert.Greater(first.z, 4f);
		}

		[Test]
		public void Pathfinder_StartingOnASlopeOrOnStairs_StartsBesideThePosition()
		{
			var goal = s_Origin + new Vector3(1.25f, 0.4f, 4.25f);
			var region = new Bounds(s_Origin + new Vector3(8f, 2f, 4f), new Vector3(15.9f, 7.9f, 7.9f));

			// A floor, a ramp of 20 degrees up from it, and a level stretch at the top.
			Box(new Vector3(8f, -0.6f, 4f), new Vector3(16f, 1f, 8f));
			Box(new Vector3(6f, 1.13f, 4f), new Vector3(8f, 0.5f, 3f)).transform.rotation = Quaternion.Euler(0f, 0f, 20f);
			Box(new Vector3(11.8f, 2.4f, 4f), new Vector3(4.4f, 0.5f, 3f));
			var onTheRamp = StartsAlong(Collect(region, new GroundSurveyor(4)), goal, 2.6f, 13.5f, 0.23f);
			Assert.Greater(onTheRamp, 0, "No position on the ramp lay in a cell that cannot be passed.");

			// Stairs whose steps are lower than a cell and do not line up with the cells.
			TearDown();
			Box(new Vector3(8f, -0.6f, 4f), new Vector3(16f, 1f, 8f));
			for (var step = 0; step < 8; step++)
			{
				var from = 3f + step * 0.7f;
				var to = step < 7 ? 9f : 14f;
				var top = (step + 1) * 0.3f - 0.1f;
				Box(new Vector3((from + to) * 0.5f, (top - 0.1f) * 0.5f, 4f), new Vector3(to - from, top + 0.1f, 3f));
			}

			var onTheStairs = StartsAlong(Collect(region, new GroundSurveyor(4)), goal, 2.5f, 13.5f, 0.19f);
			Assert.Greater(onTheStairs, 0, "No position on the stairs lay in a cell that cannot be passed.");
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

		[Test]
		public void WalkCheck_PutsTheWalkAndTheTimesTogether()
		{
			var check = new WalkCheck(0.1f);
			var way = new List<Vector3> { new Vector3(0f, 0f, 0f), new Vector3(10f, 0f, 0f) };
			// The walk at 5 m/s is at x = 5 after a second. The place is dangerous around that moment only.
			var danger = new DangerAt { Place = new Vector3(5f, 0f, 0f), From = 0.8f, To = 1.2f };

			Assert.IsFalse(check.IsClear(way, 5f, 0f, danger));
			Assert.IsTrue(check.IsClear(way, 5f, 0.5f, danger), "Begun half a second later, the walk passes after the danger.");
			Assert.IsTrue(check.IsClear(way, 10f, 0f, danger), "At twice the speed, the walk passes before the danger.");
			danger.Place = Vector3.zero;
			danger.From = 0.2f;
			Assert.IsFalse(check.IsClear(way, 5f, 0.5f, danger), "The wait at the first point is part of the walk.");
		}

		[Test]
		public void SafePlaces_KeepsWhatIsNeverInDanger_AndGivesTheNearestThatCanBeWalkedToInTime()
		{
			var map = Collect(new Bounds(s_Origin + new Vector3(4f, 1f, 2f), new Vector3(8f, 2f, 4f)));
			var from = s_Origin + new Vector3(1.25f, 1.25f, 1.25f);
			var places = new SafePlaces(map);
			// West of x = 3 danger comes after half a second, and between 3 and 5 after two seconds: only east of 5 is safe.
			var danger = new DangerWestOf { Origin = s_Origin };

			places.List(from, 8f);
			places.Judge(danger, 10f, 3);
			Assert.IsFalse(places.IsJudged, "Only as many places as asked for are judged in a call.");
			places.Judge(danger, 10f, 1000);
			Assert.IsTrue(places.IsJudged);
			Assert.Greater(places.Count, 0);

			Assert.IsTrue(places.Nearest(from, 20f, 0.1f, danger, 12, out var place));
			Assert.Greater(place.x, s_Origin.x + 5f);
			Assert.Less(place.x, s_Origin.x + 6f, "The nearest safe place is just past the line.");
			Assert.IsFalse(places.Nearest(from, 1f, 0.1f, danger, 12, out _), "At a slow pace, danger comes before the walk is out of it.");
		}

		sealed class DangerWestOf : ITimedDanger
		{
			public Vector3 Origin;

			public bool IsDangerous(Vector3 point, float seconds)
			{
				var x = point.x - Origin.x;
				return (x < 3f && seconds >= 0.5f) || (x < 5f && seconds >= 2f);
			}
		}

		sealed class DangerAt : ITimedDanger
		{
			public Vector3 Place;
			public float From;
			public float To;

			public bool IsDangerous(Vector3 point, float seconds)
			{
				return (point - Place).magnitude < 0.6f && seconds >= From && seconds <= To;
			}
		}

		// Keeps a route in the layer of cells the test starts in, so that it cannot go over a wall.
		sealed class OneLayerSurveyor : VoxelSurveyor
		{
			public override void Ask(VoxelMap map, Vector3Int block)
			{
				var values = new byte[VoxelMap.BlockCells];
				for (var i = 0; i < values.Length; i++)
				{
					var cell = VoxelMap.CellInBlock(block, i);
					values[i] = cell.y == 2 && map.StateAt(cell, map.Depth) == VoxelState.Free ? Passable : Impassable;
				}

				map.Answer(block, values);
			}
		}

		// On foot, from the states alone: free with headroom, and something in the cell below. Where a cell it needs
		// is not collected, it does not know.
		sealed class GroundSurveyor : VoxelSurveyor
		{
			readonly int m_Headroom;

			public GroundSurveyor(int headroom)
			{
				m_Headroom = headroom;
			}

			public override void Ask(VoxelMap map, Vector3Int block)
			{
				var values = new byte[VoxelMap.BlockCells];
				for (var i = 0; i < values.Length; i++)
				{
					var cell = VoxelMap.CellInBlock(block, i);
					var answer = Passable;
					for (var up = 0; up < m_Headroom && answer != Impassable; up++)
					{
						var state = map.StateAt(cell + Vector3Int.up * up, map.Depth);
						answer =
							state == VoxelState.Free ? answer
							: state == VoxelState.Unknown ? Unknown
							: Impassable;
					}

					var below = map.StateAt(cell + Vector3Int.down, map.Depth);
					if (answer != Impassable && below != VoxelState.Solid)
					{
						answer = below == VoxelState.Unknown ? Unknown : Impassable;
					}

					values[i] = answer;
				}

				map.Answer(block, values);
			}
		}

		// Works an answer out when it is asked, from the states as they are then, and gives it later: free with
		// something in the cell below can be passed, and with a cell below that is not collected it does not know.
		sealed class HeldSurveyor : VoxelSurveyor
		{
			readonly List<KeyValuePair<Vector3Int, byte[]>> m_Answers = new List<KeyValuePair<Vector3Int, byte[]>>();

			public bool Held = true;

			public override bool IsBusy => m_Answers.Count > 0;

			public override void Ask(VoxelMap map, Vector3Int block)
			{
				var values = new byte[VoxelMap.BlockCells];
				for (var i = 0; i < values.Length; i++)
				{
					var cell = VoxelMap.CellInBlock(block, i);
					var below = map.StateAt(cell + Vector3Int.down, map.Depth);
					values[i] =
						map.StateAt(cell, map.Depth) != VoxelState.Free ? Impassable
						: below == VoxelState.Unknown ? Unknown
						: below == VoxelState.Solid ? Passable
						: Impassable;
				}

				m_Answers.Add(new KeyValuePair<Vector3Int, byte[]>(block, values));
			}

			public override void Update(VoxelMap map, WorkBudget budget)
			{
				if (Held && !budget.IsUnlimited)
				{
					return;
				}

				var answers = m_Answers.ToArray();
				m_Answers.Clear();
				foreach (var answer in answers)
				{
					map.Answer(answer.Key, answer.Value);
				}
			}
		}

		// Asks physics in a batch: a free cell can be passed when a ray down from its centre meets something within a
		// cell and a half.
		sealed class RayDownSurveyor : BatchedVoxelSurveyor
		{
			readonly List<RaycastCommand> m_Staged = new List<RaycastCommand>();
			readonly List<int> m_First = new List<int>();
			NativeArray<RaycastCommand> m_Commands;
			NativeArray<RaycastHit> m_Hits;
			int m_Read;

			protected override void Prepare(VoxelMap map, Vector3Int block)
			{
				m_First.Add(m_Staged.Count);
				var parameters = new QueryParameters(~0, false, QueryTriggerInteraction.Ignore, false);
				for (var i = 0; i < VoxelMap.BlockCells; i++)
				{
					var centre = map.CellCenter(VoxelMap.CellInBlock(block, i), map.Depth);
					m_Staged.Add(new RaycastCommand(centre, Vector3.down, parameters, map.CellSize(map.Depth) * 1.5f));
				}
			}

			protected override JobHandle Schedule()
			{
				Reserve(ref m_Commands, m_Staged.Count);
				Reserve(ref m_Hits, m_Staged.Count);
				for (var i = 0; i < m_Staged.Count; i++)
				{
					m_Commands[i] = m_Staged[i];
					m_Hits[i] = default;
				}

				return RaycastCommand.ScheduleBatch(
					m_Commands.GetSubArray(0, m_Staged.Count),
					m_Hits.GetSubArray(0, m_Staged.Count),
					16,
					1
				);
			}

			protected override byte[] Read(VoxelMap map, Vector3Int block)
			{
				var values = new byte[VoxelMap.BlockCells];
				for (var i = 0; i < values.Length; i++)
				{
					var free = map.StateAt(VoxelMap.CellInBlock(block, i), map.Depth) == VoxelState.Free;
					values[i] = free && m_Hits[m_First[m_Read] + i].normal != Vector3.zero ? Passable : Impassable;
				}

				m_Read++;
				if (m_Read == m_First.Count)
				{
					m_Staged.Clear();
					m_First.Clear();
					m_Read = 0;
				}

				return values;
			}

			protected override void Release()
			{
				if (m_Commands.IsCreated)
				{
					m_Commands.Dispose();
					m_Hits.Dispose();
				}
			}
		}

		// Starts a search from positions on the ground along a line, half a metre above the feet as a walker hands them
		// over. Every search must find the route, and start within a metre of the position and within a cell and a half
		// of its height. Returns how many positions lay in a cell that cannot be passed.
		int StartsAlong(VoxelMap map, Vector3 goal, float fromX, float toX, float step)
		{
			var finder = new VoxelPathfinder(map);
			var notPassable = 0;
			for (var x = fromX; x <= toX; x += step)
			{
				Assert.IsTrue(Physics.Raycast(s_Origin + new Vector3(x, 8f, 4.1f), Vector3.down, out var hit, 20f));
				var position = hit.point + Vector3.up * 0.5f;
				if (map.ValueAt(map.CellAt(position, map.Depth)) != VoxelSurveyor.Passable)
				{
					notPassable++;
				}

				finder.Begin(position, goal);
				finder.Continue(null);
				Assert.AreEqual(VoxelPathStatus.Found, finder.Result.Status, "at x " + x);
				var start = finder.Result.Points[0] - position;
				Assert.Less(new Vector2(start.x, start.z).magnitude, 1f, "at x " + x);
				Assert.Less(Mathf.Abs(start.y), 0.76f, "at x " + x);
			}

			return notPassable;
		}

		static NavigationSettings Settings()
		{
			return new NavigationSettings { BaseSize = 8f, Depth = 4 };
		}

		VoxelMap Collect(Bounds region, VoxelSurveyor surveyor = null)
		{
			Physics.SyncTransforms();
			var map = new VoxelMap(Settings(), surveyor ?? new OneLayerSurveyor());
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
