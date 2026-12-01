using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Dexc.Navigation;
using UnityEngine;

namespace DexcDebugger.Samples.NavigationDemo
{
	/// <summary>Builds the demo world, runs every case against it, and writes what it measured.</summary>
	public static class DemoRun
	{
		const float DeltaTime = 1f / 60f;
		const float Speed = 5f;

		static readonly Vector3 s_Start = new Vector3(-55f, 0f, -55f);
		static readonly Vector3 s_Across = new Vector3(55f, 0f, 55f);
		static readonly Vector3 s_Platform = new Vector3(25.25f, 4.25f, -25.25f);
		static readonly Vector3 s_Pen = new Vector3(-30f, 0f, 38f);
		static readonly Vector3 s_Terrain = new Vector3(32f, 3.75f, 32f);
		static readonly Vector3 s_Closed = new Vector3(-30f, 0f, -30f);

		// A point half a cell above the feet lies in the cell the character stands in.
		static readonly Vector3 s_Feet = new Vector3(0f, 0.5f, 0f);

		/// <summary>Runs in the open scene, which must be empty, and writes the report into the folder.</summary>
		public static string Run(string outputFolder, bool writeImages)
		{
			var report = new StringBuilder();
			Directory.CreateDirectory(outputFolder);
			var backend = "Mono";
#if ENABLE_IL2CPP
			backend = "IL2CPP";
#endif
			report.AppendLine("environment: platform=" + Application.platform + " editor=" + Application.isEditor + " debugBuild=" + UnityEngine.Debug.isDebugBuild + " backend=" + backend + " unity=" + Application.unityVersion);
			var colliders = DemoWorld.Build();
			Physics.SyncTransforms();
			report.AppendLine("world: colliders=" + colliders);

			MeasureWholeWorld(report);
			DemoBatchedQueries.Measure(report, DemoWorld.Bounds);
			DemoWorld.BuildExtras();
			Physics.SyncTransforms();
			MeasureNear(report);
			DemoFight.Measure(report, outputFolder);
			MeasureWalks(report, outputFolder, writeImages);
			File.WriteAllText(outputFolder + "/report.txt", report.ToString());
			return report.ToString();
		}

		static void MeasureWholeWorld(StringBuilder report)
		{
			report.AppendLine();
			report.AppendLine("whole world collected at once (smallest cell 0.5)");
			var settings = new NavigationSettings();
			var ability = new MoveAbility();
			var plain = new VoxelMap(settings);
			var watch = Stopwatch.StartNew();
			plain.Request(DemoWorld.Bounds, plain.Depth);
			plain.Step(new WorkBudget(double.PositiveInfinity));
			watch.Stop();
			report.AppendLine(Line("  collection, no surveyor (every free cell passes): queries={0} ms={1:F1}", plain.QueryCount, watch.Elapsed.TotalMilliseconds));

			var fromStates = new VoxelMap(settings, new VoxelGroundSurveyor(4, 1));
			watch = Stopwatch.StartNew();
			fromStates.Request(DemoWorld.Bounds, fromStates.Depth);
			fromStates.Step(new WorkBudget(double.PositiveInfinity));
			watch.Stop();
			report.AppendLine(Line("  collection, surveyor that reads the states: queries={0} ms={1:F1}", fromStates.QueryCount, watch.Elapsed.TotalMilliseconds));

			var surveyor = new ProbedGroundSurveyor(ability, settings.LayerMask);
			var map = new VoxelMap(settings, surveyor);
			watch = Stopwatch.StartNew();
			map.Request(DemoWorld.Bounds, map.Depth);
			map.Step(new WorkBudget(double.PositiveInfinity));
			watch.Stop();
			report.AppendLine(Line("  collection, surveyor that asks physics in batches: queries={0} ms={1:F1} cellsAsked={2} batches={3}", map.QueryCount, watch.Elapsed.TotalMilliseconds, surveyor.QueryCount, surveyor.BatchCount));

			foreach (var wait in new[] { false, true })
			{
				var slicedSurveyor = new ProbedGroundSurveyor(ability, settings.LayerMask) { WaitForCompletion = wait };
				var sliced = new VoxelMap(settings, slicedSurveyor);
				var budget = new WorkBudget(2.0);
				var waited = new Stopwatch();
				sliced.Request(DemoWorld.Bounds, sliced.Depth);
				while (!sliced.Step(budget))
				{
					// The rest of a frame: by the next frame the batch is done.
					waited.Start();
					slicedSurveyor.Wait();
					waited.Stop();
				}

				report.AppendLine(Line("  collection within 2 ms a call, batches {0}: calls={1} longest={2:F2} worked={3:F1} queries={4} cellsAsked={5} batches={6} betweenCallsMs={7:F1}", wait ? "waited for" : "not waited for", budget.Slices, budget.LongestSliceMilliseconds, budget.WorkedMilliseconds, sliced.QueryCount, slicedSurveyor.QueryCount, slicedSurveyor.BatchCount, waited.Elapsed.TotalMilliseconds));
				slicedSurveyor.Dispose();
			}

			var forcedSurveyor = new ProbedGroundSurveyor(ability, settings.LayerMask);
			var forced = new VoxelMap(settings, forcedSurveyor);
			var forcedBudget = new WorkBudget(2.0, 100.0);
			forced.Request(DemoWorld.Bounds, forced.Depth);
			while (!forced.Step(forcedBudget))
			{
				forcedSurveyor.Wait();
			}

			report.AppendLine(Line("  collection within 2 ms a call, to the end after 100 ms: calls={0} longest={1:F2} worked={2:F1} queries={3}", forcedBudget.Slices, forcedBudget.LongestSliceMilliseconds, forcedBudget.WorkedMilliseconds, forced.QueryCount));
			forcedSurveyor.Dispose();

			Routes(report, "surveyor that asks physics", map);
			Routes(report, "surveyor that reads the states", fromStates);
			report.AppendLine("  where a search starts, for positions on the ground (surveyor that asks physics)");
			Starts(report, "open ground with boxes", map, settings, new Rect(-22f, -12f, 14f, 14f), 0.37f);
			Starts(report, "the ramp", map, settings, new Rect(23.2f, -47.2f, 3.6f, 12.6f), 0.23f);
			Starts(report, "the terrain", map, settings, new Rect(16.4f, 16.4f, 31.2f, 31.2f), 0.74f);
			surveyor.Dispose();
		}

		// For positions on the ground of an area: whether the cell of the position can be passed, and if not, where the
		// search starts instead. The position handed to a search is half a metre above the feet, as in the walks.
		static void Starts(StringBuilder report, string name, VoxelMap map, NavigationSettings settings, Rect area, float step)
		{
			var finder = new VoxelPathfinder(map);
			var level = map.Depth;
			var samples = 0;
			var direct = 0;
			var moved = 0;
			var none = 0;
			var noneWithOneInSight = 0;
			var noneThatTheOldWayStarted = 0;
			var pastANearerCell = 0;
			var farthest = 0f;
			var highest = 0f;
			var total = 0f;
			var examples = new StringBuilder();
			var tooSteep = 0;
			var steepest = 0f;
			var steepestMoved = 0f;
			for (var z = area.yMin; z <= area.yMax; z += step)
			{
				for (var x = area.xMin; x <= area.xMax; x += step)
				{
					if (!Physics.Raycast(new Vector3(x, 20f, z), Vector3.down, out var hit, 40f, settings.LayerMask, QueryTriggerInteraction.Ignore))
					{
						continue;
					}

					if (hit.normal.y < 0.5f)
					{
						tooSteep++;
						continue;
					}

					var slope = Mathf.Acos(Mathf.Clamp01(hit.normal.y)) * Mathf.Rad2Deg;
					steepest = Mathf.Max(steepest, slope);
					samples++;
					var from = hit.point + s_Feet;
					var cell = map.CellAt(from, level);
					if (map.ValueAt(cell) == VoxelSurveyor.Passable)
					{
						direct++;
						continue;
					}

					// The nearest cell that can be passed, with and without a clear line to it, and within the two
					// cells the start was looked for in before.
					var nearest = float.MaxValue;
					var nearestInSight = float.MaxValue;
					var withinTwo = false;
					for (var dx = -8; dx <= 8; dx++)
					{
						for (var dy = -2; dy <= 2; dy++)
						{
							for (var dz = -8; dz <= 8; dz++)
							{
								var candidate = cell + new Vector3Int(dx, dy, dz);
								if (map.ValueAt(candidate) != VoxelSurveyor.Passable)
								{
									continue;
								}

								var centre = map.CellCenter(candidate, level);
								var distance = (centre - from).magnitude;
								nearest = Mathf.Min(nearest, distance);
								withinTwo |= Mathf.Abs(dx) <= 2 && Mathf.Abs(dz) <= 2;
								if (distance < nearestInSight && !Physics.Linecast(from, centre, settings.LayerMask, QueryTriggerInteraction.Ignore))
								{
									nearestInSight = distance;
								}
							}
						}
					}

					finder.Begin(from, s_Start + s_Feet);
					finder.Continue(null);
					if (finder.Result.Points.Count == 0)
					{
						none++;
						if (nearestInSight < float.MaxValue)
						{
							noneWithOneInSight++;
						}

						if (withinTwo)
						{
							noneThatTheOldWayStarted++;
						}

						if (none <= 4)
						{
							examples.AppendLine(Line("      no route from ({0:F2}, {1:F2}, {2:F2}): nearest passable {3:F2}, nearest in sight {4:F2}, state of the cell {5}", from.x, from.y, from.z, nearest == float.MaxValue ? -1f : nearest, nearestInSight == float.MaxValue ? -1f : nearestInSight, map.StateAt(cell, level)));
						}

						continue;
					}

					moved++;
					steepestMoved = Mathf.Max(steepestMoved, slope);
					var start = finder.Result.Points[0];
					var offset = (start - from).magnitude;
					total += offset;
					farthest = Mathf.Max(farthest, offset);
					highest = Mathf.Max(highest, Mathf.Abs(start.y - from.y));
					if (offset > nearest + 0.01f)
					{
						pastANearerCell++;
						if (pastANearerCell <= 4)
						{
							examples.AppendLine(Line("      past a nearer cell at ({0:F2}, {1:F2}, {2:F2}): started {3:F2} away, nearest passable {4:F2}", from.x, from.y, from.z, offset, nearest));
						}
					}
				}
			}

			report.AppendLine(
				Line(
					"    {0}: positions={1} cellPassable={2} startMoved={3} (mean {4:F2} m, farthest {5:F2} m, most up or down {6:F2} m, pastANearerCell={7}) noRoute={8} (ofThose: aStartInSight={9}, startedBefore={10}) steepestDegrees={11:F1} steepestWhereMovedDegrees={12:F1} leftOutAsSteeperThan60Degrees={13}",
					name,
					samples,
					direct,
					moved,
					moved > 0 ? total / moved : 0f,
					farthest,
					highest,
					pastANearerCell,
					none,
					noneWithOneInSight,
					noneThatTheOldWayStarted,
					steepest,
					steepestMoved,
					tooSteep
				)
			);
			report.Append(examples);
		}

		static void Routes(StringBuilder report, string name, VoxelMap map)
		{
			report.AppendLine("  routes, " + name);
			Stopwatch watch;
			var targets = new[]
			{
				new KeyValuePair<string, Vector3>("across", s_Across),
				new KeyValuePair<string, Vector3>("to the platform", s_Platform),
				new KeyValuePair<string, Vector3>("into the pen", s_Pen),
				new KeyValuePair<string, Vector3>("onto the terrain", s_Terrain),
				new KeyValuePair<string, Vector3>("into the closed cube", s_Closed),
			};
			foreach (var target in targets)
			{
				var finder = new VoxelPathfinder(map);
				watch = Stopwatch.StartNew();
				finder.Begin(s_Start + s_Feet, target.Value + s_Feet);
				finder.Continue(null);
				watch.Stop();
				var first = watch.Elapsed.TotalMilliseconds;
				var measured = finder.MeasuredCellCount;
				var later = double.MaxValue;
				for (var i = 0; i < 3; i++)
				{
					watch = Stopwatch.StartNew();
					finder.Begin(s_Start + s_Feet, target.Value + s_Feet);
					finder.Continue(null);
					watch.Stop();
					later = System.Math.Min(later, watch.Elapsed.TotalMilliseconds);
				}

				var path = finder.Result;
				report.AppendLine(Line("    route {0}: status={1} length={2:F1} expanded={3} coarseExpanded={4} coarseCellsMeasured={5} firstMs={6:F2} laterMs={7:F2}", target.Key, path.Status, path.Length, path.Expanded, path.CoarseExpanded, measured, first, later));

				var slicedFinder = new VoxelPathfinder(map);
				var searchBudget = new WorkBudget(1.0);
				slicedFinder.Begin(s_Start + s_Feet, target.Value + s_Feet);
				while (!slicedFinder.Continue(searchBudget))
				{
				}

				report.AppendLine(Line("      within 1 ms a call, first time: calls={0} longest={1:F2} worked={2:F1} status={3} length={4:F1}", searchBudget.Slices, searchBudget.LongestSliceMilliseconds, searchBudget.WorkedMilliseconds, slicedFinder.Result.Status, slicedFinder.Result.Length));
			}
		}

		static void MeasureNear(StringBuilder report)
		{
			report.AppendLine();
			report.AppendLine("near-range cases");
			var ability = new MoveAbility();

			// A pole thinner than a cell stands on the straight line.
			var mover = new NearMover(ability);
			var walker = new DemoWalker(ability, Speed, new Vector3(-43f, 0f, 43f));
			var goal = new Vector3(-33f, 0f, 43f);
			var pole = new Vector3(-38f, 0f, 43f);
			var clearance = float.MaxValue;
			var frames = 0;
			var deciding = new Stopwatch();
			var longestDecision = 0.0;
			for (; frames < 360 && Flat(walker.Position - goal).magnitude > 0.3f; frames++)
			{
				var before = deciding.Elapsed.TotalMilliseconds;
				deciding.Start();
				var decision = mover.Decide(walker.Position, MoveIntent.Toward(goal), DeltaTime);
				deciding.Stop();
				longestDecision = System.Math.Max(longestDecision, deciding.Elapsed.TotalMilliseconds - before);
				walker.Step(decision, DeltaTime);
				clearance = Mathf.Min(clearance, Flat(walker.Position - pole).magnitude);
			}

			report.AppendLine(Line("  round a pole thinner than a cell: arrived={0} seconds={1:F2} nearestToPoleCentre={2:F2} travelled={3:F1} queries={4}", Flat(walker.Position - goal).magnitude <= 0.3f, frames * DeltaTime, clearance, walker.Travelled, mover.QueryCount));
			report.AppendLine(Line("    decisions={0} msADecision={1:F4} longestDecisionMs={2:F4} queriesADecision={3:F1}", frames, deciding.Elapsed.TotalMilliseconds / frames, longestDecision, (double)mover.QueryCount / frames));

			// The intent points off the side of a raised slab.
			mover = new NearMover(ability);
			walker = new DemoWalker(ability, Speed, new Vector3(-41f, 1.75f, 34f));
			for (var i = 0; i < 180; i++)
			{
				walker.Step(mover.Decide(walker.Position, MoveIntent.Toward(new Vector3(-41f, 1.75f, 40f)), DeltaTime), DeltaTime);
			}

			report.AppendLine(Line("  towards a point off an edge 1.75 high: endZ={0:F2} (edge at 35.50) endY={1:F2} falls={2}", walker.Position.z, walker.Position.y, walker.Falls));

			// The intent points across a gap of 2 between two slabs.
			for (var withJump = 0; withJump < 2; withJump++)
			{
				mover = new NearMover(ability);
				if (withJump == 1)
				{
					mover.Add(new JumpGapKind(3f));
				}

				walker = new DemoWalker(ability, Speed, new Vector3(-41f, 1.75f, 34f));
				goal = new Vector3(-35f, 1.75f, 34f);
				for (var i = 0; i < 240 && Flat(walker.Position - goal).magnitude > 0.3f; i++)
				{
					walker.Step(mover.Decide(walker.Position, MoveIntent.Toward(goal), DeltaTime), DeltaTime);
				}

				report.AppendLine(Line("  across a gap of 2, jump {0}: arrived={1} endX={2:F2} endY={3:F2} jumps={4} falls={5}", withJump == 1 ? "supplied" : "not supplied", Flat(walker.Position - goal).magnitude <= 0.3f, walker.Position.x, walker.Position.y, walker.Jumps, walker.Falls));
			}

			// A crate 1 high, more than a step, with the goal on top of it.
			mover = new NearMover(ability);
			mover.Add(new ClimbLedgeKind(1.2f));
			walker = new DemoWalker(ability, Speed, new Vector3(-24f, 0f, 43f));
			goal = new Vector3(-20f, 1f, 43f);
			for (var i = 0; i < 240 && Flat(walker.Position - goal).magnitude > 0.3f; i++)
			{
				walker.Step(mover.Decide(walker.Position, MoveIntent.Toward(goal), DeltaTime), DeltaTime);
			}

			report.AppendLine(Line("  onto a crate 1 high, climb supplied: arrived={0} endY={1:F2} climbs={2}", Flat(walker.Position - goal).magnitude <= 0.3f, walker.Position.y, walker.Climbs));

			// Taking a place relative to a subject.
			var subject = new Vector3(-22f, 0f, 38f);
			var stances = new[] { MoveStance.Approach, MoveStance.Keep, MoveStance.Retreat };
			var starts = new[] { new Vector3(-31f, 0f, 38f), new Vector3(-31f, 0f, 38f), new Vector3(-23.5f, 0f, 38f) };
			for (var s = 0; s < stances.Length; s++)
			{
				mover = new NearMover(ability);
				walker = new DemoWalker(ability, Speed, starts[s]);
				for (var i = 0; i < 240; i++)
				{
					walker.Step(mover.Decide(walker.Position, MoveIntent.Around(subject, 4f, stances[s]), DeltaTime), DeltaTime);
				}

				report.AppendLine(Line("  {0} at 4 from a subject, starting at {1:F1}: endDistance={2:F2}", stances[s], Flat(starts[s] - subject).magnitude, Flat(walker.Position - subject).magnitude));
			}

			mover = new NearMover(ability);
			walker = new DemoWalker(ability, Speed, new Vector3(-26f, 0f, 38f));
			var nearest = float.MaxValue;
			var farthest = 0f;
			var swept = 0f;
			var lastAngle = Mathf.Atan2(walker.Position.z - subject.z, walker.Position.x - subject.x);
			for (var i = 0; i < 480; i++)
			{
				walker.Step(mover.Decide(walker.Position, MoveIntent.Around(subject, 4f, MoveStance.Circle), DeltaTime), DeltaTime);
				var distance = Flat(walker.Position - subject).magnitude;
				nearest = Mathf.Min(nearest, distance);
				farthest = Mathf.Max(farthest, distance);
				var angle = Mathf.Atan2(walker.Position.z - subject.z, walker.Position.x - subject.x);
				swept += Mathf.Abs(Mathf.DeltaAngle(lastAngle * Mathf.Rad2Deg, angle * Mathf.Rad2Deg));
				lastAngle = angle;
			}

			report.AppendLine(Line("  circling a subject at 4 for 8 s, a crate near the circle: nearest={0:F2} farthest={1:F2} sweptDegrees={2:F0} travelled={3:F1}", nearest, farthest, swept, walker.Travelled));
		}

		static void MeasureWalks(StringBuilder report, string outputFolder, bool writeImages)
		{
			report.AppendLine();
			report.AppendLine("walking from an empty map, 2 ms of work a frame, 60 frames a second, speed 5");
			Walk(report, "across", s_Start, s_Across, null, false, writeImages ? outputFolder + "/walk-across.png" : null);
			Walk(report, "to the platform", s_Start, s_Platform, null, false, null);
			Walk(report, "into the pen", s_Start, s_Pen, null, false, null);
			Walk(report, "onto the terrain", s_Start, s_Terrain, null, false, null);
			Walk(report, "into the closed cube, which cannot be reached", new Vector3(-30f, 0f, -40f), s_Closed, null, false, null, 900f);

			var routes = new RouteGraph();
			var a = routes.AddPoint(new Vector3(-56f, 0.5f, -56f));
			var b = routes.AddPoint(new Vector3(-56f, 0.5f, 56f));
			var c = routes.AddPoint(new Vector3(56f, 0.5f, 56f));
			var d = routes.AddPoint(new Vector3(56f, 0.5f, -56f));
			routes.AddLink(a, b, new Vector3(-60f, 0.5f, -20f), new Vector3(-52f, 0.5f, 10f));
			routes.AddLink(b, c, new Vector3(0f, 0.5f, 60f));
			routes.AddLink(a, d);
			routes.AddLink(d, c, new Vector3(60f, 0.5f, 0f));
			var from = new Vector3(-50f, 0f, -40f);
			var to = new Vector3(48f, 0f, 40f);
			Walk(report, "a trip without the long-range route", from, to, null, false, null);
			Walk(report, "the same trip with the long-range route", from, to, routes, false, writeImages ? outputFolder + "/walk-long-range.png" : null);

			Walk(report, "across, with a walled trap built in the way after 4 s", s_Start, s_Across, null, true, writeImages ? outputFolder + "/walk-trap.png" : null);
		}

		static void Walk(StringBuilder report, string name, Vector3 start, Vector3 destination, RouteGraph routes, bool trap, string image, float maxSeconds = 180f)
		{
			Walk(report, name, start, destination, routes, trap, image, maxSeconds, false);
			Walk(report, name + " (batches waited for)", start, destination, routes, trap, null, maxSeconds, true);
		}

		static void Walk(StringBuilder report, string name, Vector3 start, Vector3 destination, RouteGraph routes, bool trap, string image, float maxSeconds, bool wait)
		{
			DemoWorld.RemoveTrap();
			Physics.SyncTransforms();
			var settings = new NavigationSettings();
			var ability = new MoveAbility();
			var surveyor = new ProbedGroundSurveyor(ability, settings.LayerMask) { WaitForCompletion = wait };
			var map = new VoxelMap(settings, surveyor);
			var navigator = new Navigator(map, settings, routes);
			var mover = new NearMover(ability);
			var betweenFrames = new Stopwatch();
			var longestBetween = 0.0;

			// A route may rise one cell per step, which can be a ledge of up to a cell. The walker must be able
			// to get up one, or it stops in front of every such place.
			mover.Add(new ClimbLedgeKind(1f));
			var walker = new DemoWalker(ability, Speed, start);
			var times = new List<double>();
			var trace = new List<Vector3>();
			var waiting = 0;
			var stuck = 0;
			var trapBuilt = false;
			var frames = 0;
			var watch = new Stopwatch();
			var collectedFrames = 0;
			var longest = 0.0;
			var longestWithout = 0.0;
			var longestNote = "";
			navigator.SetDestination(start + s_Feet, destination + s_Feet);
			for (; frames < 60 * maxSeconds; frames++)
			{
				var position = walker.Position + s_Feet;
				var collectionsBefore = System.GC.CollectionCount(0);
				var queriesBefore = map.QueryCount;
				var searchesBefore = navigator.SearchCount;
				watch.Restart();
				navigator.Update(position);
				var navigatorMilliseconds = watch.Elapsed.TotalMilliseconds;
				var decision = default(MoveDecision);
				if (navigator.State == NavigatorState.Moving)
				{
					decision = mover.Decide(walker.Position, MoveIntent.Toward(navigator.Target), DeltaTime);
				}

				watch.Stop();
				var milliseconds = watch.Elapsed.TotalMilliseconds;
				var collections = System.GC.CollectionCount(0) - collectionsBefore;
				times.Add(milliseconds);
				if (collections > 0)
				{
					collectedFrames++;
				}
				else if (milliseconds > longestWithout)
				{
					longestWithout = milliseconds;
				}

				if (milliseconds > longest)
				{
					longest = milliseconds;
					longestNote = Line("frame={0} navigatorMs={5:F3} moverMs={6:F3} collections={1} mapQueries={2} searchesStarted={3} state={4}", frames, collections, map.QueryCount - queriesBefore, navigator.SearchCount - searchesBefore, navigator.State, navigatorMilliseconds, milliseconds - navigatorMilliseconds);
				}

				if (navigator.State == NavigatorState.Arrived || navigator.State == NavigatorState.NoRoute)
				{
					break;
				}

				if (navigator.State != NavigatorState.Moving)
				{
					waiting++;
				}

				if (decision.IsStuck)
				{
					stuck++;
					navigator.ReportBlocked(position);
				}

				if (trap && !trapBuilt && frames == 240 && navigator.State == NavigatorState.Moving)
				{
					trapBuilt = true;
					DemoWorld.BuildTrap(walker.Position, Flat(navigator.Target - position).normalized);
					Physics.SyncTransforms();
				}

				walker.Step(decision, DeltaTime);
				if (frames % 6 == 0)
				{
					trace.Add(walker.Position);
				}

				// The rest of the frame. In a game the batch that was handed over runs while the frame goes on, and is
				// done by the next update. Here the next update follows at once, so the batch is waited for, and the
				// time is kept apart from the work.
				var before = betweenFrames.Elapsed.TotalMilliseconds;
				betweenFrames.Start();
				surveyor.Wait();
				betweenFrames.Stop();
				longestBetween = System.Math.Max(longestBetween, betweenFrames.Elapsed.TotalMilliseconds - before);
			}

			times.Sort();
			var total = 0.0;
			foreach (var time in times)
			{
				total += time;
			}

			report.AppendLine(Line("  {0}: state={1} seconds={2:F1} travelled={3:F1} straight={4:F1} longRange={5}", name, navigator.State, frames * DeltaTime, walker.Travelled, Flat(destination - start).magnitude, navigator.UsesLongRange));
			report.AppendLine(Line("    frames={0} waitingFrames={1} workMsMedian={2:F3} workMs95={3:F3} workMsMax={4:F3} workMsTotal={5:F1}", times.Count, waiting, times[times.Count / 2], times[(int)(times.Count * 0.95)], times[times.Count - 1], total));
			report.AppendLine(Line("    longestFrame: {0}; framesWithGarbageCollection={1} workMsMaxWithoutOne={2:F3}", longestNote, collectedFrames, longestWithout));
			report.AppendLine(Line("    searches={0} stuckReports={1} falls={2} climbs={3} mapQueries={4} moverQueries={5}", navigator.SearchCount, stuck, walker.Falls, walker.Climbs, map.QueryCount, mover.QueryCount));
			report.AppendLine(Line("    cellsAsked={0} batches={1} betweenFramesMsTotal={2:F1} betweenFramesMsMax={3:F3}", surveyor.QueryCount, surveyor.BatchCount, betweenFrames.Elapsed.TotalMilliseconds, longestBetween));
			surveyor.Dispose();
			if (image != null)
			{
				WriteSlice(map, trace, image);
			}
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

		// The cells one above the ground as seen from above, with the places the walker went through.
		static void WriteSlice(VoxelMap map, List<Vector3> trace, string file)
		{
			var level = map.Depth;
			var size = map.CellSize(level);
			var cells = Mathf.RoundToInt(128f / size);
			const int Scale = 3;
			var width = cells * Scale;
			var texture = new Texture2D(width, width, TextureFormat.RGB24, false);
			var pixels = new Color32[width * width];
			for (var z = 0; z < cells; z++)
			{
				for (var x = 0; x < cells; x++)
				{
					Color32 color;
					switch (map.StateAt(new Vector3Int(x - cells / 2, 1, z - cells / 2), level))
					{
						case VoxelState.Free:
							color = new Color32(245, 245, 245, 255);
							break;
						case VoxelState.Solid:
							color = new Color32(40, 40, 40, 255);
							break;
						case VoxelState.Mixed:
							color = new Color32(150, 150, 150, 255);
							break;
						default:
							color = new Color32(120, 150, 200, 255);
							break;
					}

					Fill(pixels, width, x * Scale, z * Scale, Scale, color);
				}
			}

			foreach (var point in trace)
			{
				var px = Mathf.FloorToInt((point.x + 64f) / size) * Scale;
				var pz = Mathf.FloorToInt((point.z + 64f) / size) * Scale;
				if (px >= 0 && pz >= 0 && px < width && pz < width)
				{
					Fill(pixels, width, px, pz, Scale, new Color32(220, 30, 30, 255));
				}
			}

			texture.SetPixels32(pixels);
			texture.Apply();
			File.WriteAllBytes(file, texture.EncodeToPNG());
			Object.DestroyImmediate(texture);
		}

		static void Fill(Color32[] pixels, int width, int x, int y, int size, Color32 color)
		{
			for (var dy = 0; dy < size; dy++)
			{
				for (var dx = 0; dx < size; dx++)
				{
					pixels[(y + dy) * width + x + dx] = color;
				}
			}
		}
	}
}
