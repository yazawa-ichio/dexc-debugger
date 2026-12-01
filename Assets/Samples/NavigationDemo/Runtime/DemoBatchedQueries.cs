using System.Diagnostics;
using System.Globalization;
using System.Text;
using Unity.Collections;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;

namespace DexcDebugger.Samples.NavigationDemo
{
	/// <summary>
	/// Measures what the same physics queries cost when asked one by one and when handed to the job system as a batch.
	/// Not a part of the navigation: it only says what a batched way of looking at the world would have to work with.
	/// </summary>
	public static class DemoBatchedQueries
	{
		const float Cell = 0.5f;
		const int Layers = 8;
		const int SmallBatch = 1024;
		const int SmallBatches = 128;

		public static void Measure(StringBuilder report, Bounds world)
		{
			report.AppendLine();
			report.AppendLine(Line("queries one by one and as a batch (job workers={0})", JobsUtility.JobWorkerCount));
			var parameters = new QueryParameters(~0, false, QueryTriggerInteraction.Ignore, false);
			var countX = Mathf.RoundToInt(world.size.x / Cell);
			var countZ = Mathf.RoundToInt(world.size.z / Cell);
			MeasureBoxes(report, world, parameters, countX, countZ);
			MeasureRays(report, world, parameters, countX * 2, countZ * 2);
			CheckSceneChanges(report, world, parameters);
		}

		// A batch that is still running while colliders are added and removed and physics is stepped: what a batch that
		// is not waited for meets in a game.
		static void CheckSceneChanges(StringBuilder report, Bounds world, QueryParameters parameters)
		{
			const int Rounds = 200;
			const int Side = 256;
			var count = Side * Side;
			var commands = new NativeArray<RaycastCommand>(count, Allocator.Persistent);
			var results = new NativeArray<RaycastHit>(count, Allocator.Persistent);
			// Stepping physics by hand needs the simulation mode changed, and in the Editor that is written into the
			// project's settings. So physics is only stepped in a Player.
			var step = !Application.isEditor;
			var mode = Physics.simulationMode;
			if (step)
			{
				Physics.simulationMode = SimulationMode.Script;
			}
			var runningAfterSchedule = 0;
			var runningAfterAdd = 0;
			var runningAfterSync = 0;
			var runningAfterSimulate = 0;
			var runningAfterDestroy = 0;
			var failures = 0;
			var fewest = int.MaxValue;
			var most = 0;
			var longestChange = 0.0;
			var longestWait = 0.0;
			GameObject previous = null;
			var watch = new Stopwatch();
			for (var round = 0; round < Rounds; round++)
			{
				for (var i = 0; i < count; i++)
				{
					var x = world.min.x + (i % Side + 0.5f) * world.size.x / Side;
					var z = world.min.z + (i / Side + 0.5f) * world.size.z / Side;
					commands[i] = new RaycastCommand(new Vector3(x, 30f, z), Vector3.down, parameters, 60f);
				}

				try
				{
					var handle = RaycastCommand.ScheduleBatch(commands, results, 64, 1);
					JobHandle.ScheduleBatchedJobs();
					if (!handle.IsCompleted)
					{
						runningAfterSchedule++;
					}

					watch.Restart();
					var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
					box.transform.position = new Vector3(world.min.x + 8f + round % 100, 20f, world.min.z + 8f + round % 90);
					box.transform.localScale = new Vector3(6f, 1f, 6f);
					if (!handle.IsCompleted)
					{
						runningAfterAdd++;
					}

					Physics.SyncTransforms();
					if (!handle.IsCompleted)
					{
						runningAfterSync++;
					}

					if (step)
					{
						Physics.Simulate(0.02f);
					}

					if (!handle.IsCompleted)
					{
						runningAfterSimulate++;
					}

					if (previous != null)
					{
						Object.DestroyImmediate(previous);
					}

					if (!handle.IsCompleted)
					{
						runningAfterDestroy++;
					}

					previous = box;
					longestChange = System.Math.Max(longestChange, watch.Elapsed.TotalMilliseconds);
					watch.Restart();
					handle.Complete();
					longestWait = System.Math.Max(longestWait, watch.Elapsed.TotalMilliseconds);
					var hits = 0;
					for (var i = 0; i < count; i++)
					{
						if (results[i].normal != Vector3.zero)
						{
							hits++;
						}
					}

					fewest = Mathf.Min(fewest, hits);
					most = Mathf.Max(most, hits);
				}
				catch (System.Exception exception)
				{
					failures++;
					if (failures == 1)
					{
						report.AppendLine("  a batch running while the scene changes: " + exception.GetType().Name + ": " + exception.Message);
					}
				}
			}

			if (previous != null)
			{
				Object.DestroyImmediate(previous);
			}

			Physics.SyncTransforms();
			if (step)
			{
				Physics.simulationMode = mode;
			}

			commands.Dispose();
			results.Dispose();
			report.AppendLine(
				Line(
					"  a batch of {0} rays running while a collider is added, transforms are synced, physics is stepped and a collider is destroyed: rounds={1} failures={2} stillRunningAfterSchedule={3} afterAdd={4} afterSync={5} afterSimulate={6} afterDestroy={7} hitsFewest={8} hitsMost={9} longestChangeMs={10:F2} longestWaitMs={11:F2}",
					count,
					Rounds,
					failures,
					runningAfterSchedule,
					runningAfterAdd,
					runningAfterSync,
					runningAfterSimulate,
					runningAfterDestroy,
					fewest,
					most,
					longestChange,
					longestWait
				)
			);
		}

		// Is anything in the cell: what the collection asks for every cell.
		static void MeasureBoxes(StringBuilder report, Bounds world, QueryParameters parameters, int countX, int countZ)
		{
			var count = countX * countZ * Layers;
			var half = Vector3.one * (Cell * 0.5f + 0.001f);
			var centres = new NativeArray<Vector3>(count, Allocator.Persistent);
			var index = 0;
			for (var y = 0; y < Layers; y++)
			{
				for (var z = 0; z < countZ; z++)
				{
					for (var x = 0; x < countX; x++)
					{
						centres[index++] = new Vector3(world.min.x + (x + 0.5f) * Cell, (y + 0.5f) * Cell, world.min.z + (z + 0.5f) * Cell);
					}
				}
			}

			var watch = Stopwatch.StartNew();
			var solid = 0;
			for (var i = 0; i < count; i++)
			{
				if (Physics.CheckBox(centres[i], half, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
				{
					solid++;
				}
			}

			watch.Stop();
			report.AppendLine(Line("  boxes one by one: count={0} solid={1} ms={2:F1} usEach={3:F3}", count, solid, watch.Elapsed.TotalMilliseconds, watch.Elapsed.TotalMilliseconds * 1000.0 / count));

			var commands = new NativeArray<OverlapBoxCommand>(count, Allocator.Persistent);
			var results = new NativeArray<ColliderHit>(count, Allocator.Persistent);
			foreach (var perJob in new[] { 16, 64, 512 })
			{
				watch = Stopwatch.StartNew();
				for (var i = 0; i < count; i++)
				{
					commands[i] = new OverlapBoxCommand(centres[i], half, Quaternion.identity, parameters);
				}

				var fill = watch.Elapsed.TotalMilliseconds;
				var handle = OverlapBoxCommand.ScheduleBatch(commands, results, perJob, 1);
				var scheduled = watch.Elapsed.TotalMilliseconds;
				handle.Complete();
				var completed = watch.Elapsed.TotalMilliseconds;
				solid = 0;
				for (var i = 0; i < count; i++)
				{
					if (results[i].instanceID != 0)
					{
						solid++;
					}
				}

				watch.Stop();
				report.AppendLine(
					Line(
						"  boxes as one batch, {0} a job: solid={1} fillMs={2:F1} scheduleMs={3:F2} waitMs={4:F1} readMs={5:F1} totalMs={6:F1} usEach={7:F3}",
						perJob,
						solid,
						fill,
						scheduled - fill,
						completed - scheduled,
						watch.Elapsed.TotalMilliseconds - completed,
						watch.Elapsed.TotalMilliseconds,
						watch.Elapsed.TotalMilliseconds * 1000.0 / count
					)
				);
			}

			// The size a frame of 1 to 2 ms would hand over: scheduled, waited for at once, and read.
			var longest = 0.0;
			var total = 0.0;
			var longestMain = 0.0;
			var totalMain = 0.0;
			var stride = count / SmallBatches;
			for (var batch = 0; batch < SmallBatches; batch++)
			{
				var smallCommands = commands.GetSubArray(batch * stride, SmallBatch);
				var smallResults = results.GetSubArray(batch * stride, SmallBatch);
				watch = Stopwatch.StartNew();
				for (var i = 0; i < SmallBatch; i++)
				{
					smallCommands[i] = new OverlapBoxCommand(centres[batch * stride + i], half, Quaternion.identity, parameters);
				}

				var handle = OverlapBoxCommand.ScheduleBatch(smallCommands, smallResults, 64, 1);
				var main = watch.Elapsed.TotalMilliseconds;
				handle.Complete();
				var waited = watch.Elapsed.TotalMilliseconds;
				var found = 0;
				for (var i = 0; i < SmallBatch; i++)
				{
					if (smallResults[i].instanceID != 0)
					{
						found++;
					}
				}

				watch.Stop();
				// What the main thread spends when it does not wait: filling and scheduling now, reading later.
				main += watch.Elapsed.TotalMilliseconds - waited;
				total += watch.Elapsed.TotalMilliseconds;
				totalMain += main;
				longest = System.Math.Max(longest, watch.Elapsed.TotalMilliseconds);
				longestMain = System.Math.Max(longestMain, main);
			}

			report.AppendLine(
				Line(
					"  boxes in batches of {0}: batches={1} msABatch={2:F3} longest={3:F3} usEach={4:F3}; without the wait: msABatch={5:F3} longest={6:F3} usEach={7:F3}",
					SmallBatch,
					SmallBatches,
					total / SmallBatches,
					longest,
					total * 1000.0 / (SmallBatches * SmallBatch),
					totalMain / SmallBatches,
					longestMain,
					totalMain * 1000.0 / (SmallBatches * SmallBatch)
				)
			);

			watch = Stopwatch.StartNew();
			solid = 0;
			for (var batch = 0; batch < SmallBatches; batch++)
			{
				for (var i = 0; i < SmallBatch; i++)
				{
					if (Physics.CheckBox(centres[batch * stride + i], half, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
					{
						solid++;
					}
				}
			}

			watch.Stop();
			report.AppendLine(Line("  the same boxes one by one: msABatch={0:F3} usEach={1:F3}", watch.Elapsed.TotalMilliseconds / SmallBatches, watch.Elapsed.TotalMilliseconds * 1000.0 / (SmallBatches * SmallBatch)));
			commands.Dispose();
			results.Dispose();
			centres.Dispose();
		}

		// Where is the ground under a point, and is there room to stand on it: what a footing check would ask.
		static void MeasureRays(StringBuilder report, Bounds world, QueryParameters parameters, int countX, int countZ)
		{
			var count = countX * countZ;
			var spacing = Cell * 0.5f;
			var origins = new NativeArray<Vector3>(count, Allocator.Persistent);
			var index = 0;
			for (var z = 0; z < countZ; z++)
			{
				for (var x = 0; x < countX; x++)
				{
					origins[index++] = new Vector3(world.min.x + (x + 0.5f) * spacing, 30f, world.min.z + (z + 0.5f) * spacing);
				}
			}

			var grounds = new NativeArray<Vector3>(count, Allocator.Persistent);
			var watch = Stopwatch.StartNew();
			var hits = 0;
			for (var i = 0; i < count; i++)
			{
				if (Physics.Raycast(origins[i], Vector3.down, out var hit, 60f, ~0, QueryTriggerInteraction.Ignore))
				{
					grounds[hits++] = hit.point;
				}
			}

			watch.Stop();
			report.AppendLine(Line("  rays down one by one: count={0} hits={1} ms={2:F1} usEach={3:F3}", count, hits, watch.Elapsed.TotalMilliseconds, watch.Elapsed.TotalMilliseconds * 1000.0 / count));

			var commands = new NativeArray<RaycastCommand>(count, Allocator.Persistent);
			var results = new NativeArray<RaycastHit>(count, Allocator.Persistent);
			watch = Stopwatch.StartNew();
			for (var i = 0; i < count; i++)
			{
				commands[i] = new RaycastCommand(origins[i], Vector3.down, parameters, 60f);
			}

			var fill = watch.Elapsed.TotalMilliseconds;
			var handle = RaycastCommand.ScheduleBatch(commands, results, 64, 1);
			var scheduled = watch.Elapsed.TotalMilliseconds;
			handle.Complete();
			var completed = watch.Elapsed.TotalMilliseconds;
			var batchHits = 0;
			for (var i = 0; i < count; i++)
			{
				if (results[i].normal != Vector3.zero)
				{
					batchHits++;
				}
			}

			watch.Stop();
			report.AppendLine(
				Line(
					"  rays down as one batch: hits={0} fillMs={1:F1} scheduleMs={2:F2} waitMs={3:F1} readMs={4:F1} totalMs={5:F1} usEach={6:F3}",
					batchHits,
					fill,
					scheduled - fill,
					completed - scheduled,
					watch.Elapsed.TotalMilliseconds - completed,
					watch.Elapsed.TotalMilliseconds,
					watch.Elapsed.TotalMilliseconds * 1000.0 / count
				)
			);
			commands.Dispose();
			results.Dispose();

			// A flat box the width of a cell, pushed down one metre from half a metre above each point of ground.
			var foot = new Vector3(Cell * 0.5f, 0.05f, Cell * 0.5f);
			watch = Stopwatch.StartNew();
			var standing = 0;
			for (var i = 0; i < hits; i++)
			{
				if (Physics.BoxCast(grounds[i] + Vector3.up * 0.5f, foot, Vector3.down, Quaternion.identity, 1f, ~0, QueryTriggerInteraction.Ignore))
				{
					standing++;
				}
			}

			watch.Stop();
			report.AppendLine(Line("  box casts down one by one: count={0} hits={1} ms={2:F1} usEach={3:F3}", hits, standing, watch.Elapsed.TotalMilliseconds, watch.Elapsed.TotalMilliseconds * 1000.0 / hits));

			var casts = new NativeArray<BoxcastCommand>(hits, Allocator.Persistent);
			var castResults = new NativeArray<RaycastHit>(hits, Allocator.Persistent);
			watch = Stopwatch.StartNew();
			for (var i = 0; i < hits; i++)
			{
				casts[i] = new BoxcastCommand(grounds[i] + Vector3.up * 0.5f, foot, Quaternion.identity, Vector3.down, parameters, 1f);
			}

			fill = watch.Elapsed.TotalMilliseconds;
			handle = BoxcastCommand.ScheduleBatch(casts, castResults, 64, 1);
			scheduled = watch.Elapsed.TotalMilliseconds;
			handle.Complete();
			completed = watch.Elapsed.TotalMilliseconds;
			standing = 0;
			for (var i = 0; i < hits; i++)
			{
				if (castResults[i].normal != Vector3.zero)
				{
					standing++;
				}
			}

			watch.Stop();
			report.AppendLine(
				Line(
					"  box casts down as one batch: hits={0} fillMs={1:F1} scheduleMs={2:F2} waitMs={3:F1} readMs={4:F1} totalMs={5:F1} usEach={6:F3}",
					standing,
					fill,
					scheduled - fill,
					completed - scheduled,
					watch.Elapsed.TotalMilliseconds - completed,
					watch.Elapsed.TotalMilliseconds,
					watch.Elapsed.TotalMilliseconds * 1000.0 / hits
				)
			);
			casts.Dispose();
			castResults.Dispose();
			origins.Dispose();
			grounds.Dispose();
		}

		static string Line(string format, params object[] values)
		{
			return string.Format(CultureInfo.InvariantCulture, format, values);
		}
	}
}
