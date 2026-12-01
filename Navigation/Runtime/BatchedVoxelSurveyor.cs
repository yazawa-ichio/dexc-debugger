using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace Dexc.Navigation
{
	/// <summary>
	/// A base for a surveyor that hands its questions to the job system as a batch, such as batched physics queries.
	/// It decides when blocks go into a batch, when the batch is handed over and when its results are read. What is
	/// asked about a block and what the results mean is left to the class that derives from it.
	/// <para>
	/// By default a batch is not waited for: its results are read in the first update after it is done, and the cells
	/// stay unknown until then. In the checks made with Unity 6000.3, a batch of physics queries that was still running
	/// when a collider was added had ended by the time the collider was there, and nothing failed.
	/// </para>
	/// </summary>
	public abstract class BatchedVoxelSurveyor : VoxelSurveyor, IDisposable
	{
		readonly Queue<Vector3Int> m_Asked = new Queue<Vector3Int>();
		readonly List<Vector3Int> m_Batch = new List<Vector3Int>();
		JobHandle m_Handle;
		bool m_Running;

		/// <summary>Whether an update waits for the batch it handed over, and gives the answers before it returns.</summary>
		public bool WaitForCompletion;

		/// <summary>The most blocks that go into one batch.</summary>
		public int BlocksPerBatch = 1024;

		/// <summary>How many batches were handed over so far.</summary>
		public int BatchCount { get; private set; }

		public sealed override bool IsBusy => m_Running || m_Asked.Count > 0;

		public sealed override void Ask(VoxelMap map, Vector3Int block)
		{
			m_Asked.Enqueue(block);
		}

		public sealed override void Update(VoxelMap map, WorkBudget budget)
		{
			var wait = WaitForCompletion || budget.IsUnlimited;
			if (m_Running)
			{
				if (!wait && !m_Handle.IsCompleted)
				{
					return;
				}

				Finish(map);
			}

			while (m_Asked.Count > 0)
			{
				m_Batch.Clear();
				do
				{
					var block = m_Asked.Dequeue();
					m_Batch.Add(block);
					Prepare(map, block);
				} while (m_Asked.Count > 0 && m_Batch.Count < BlocksPerBatch && !budget.IsSliceOver);

				m_Handle = Schedule();
				JobHandle.ScheduleBatchedJobs();
				m_Running = true;
				BatchCount++;
				if (!wait)
				{
					return;
				}

				Finish(map);
				if (budget.IsSliceOver)
				{
					return;
				}
			}
		}

		/// <summary>
		/// Waits for the batch that is running, if any. Its answers are given in the next update. For a caller that goes
		/// from one update to the next in less time than a frame takes, such as a measurement.
		/// </summary>
		public void Wait()
		{
			if (m_Running)
			{
				m_Handle.Complete();
			}
		}

		/// <summary>Waits for the batch that is running and frees what the surveyor holds. Its answers are dropped.</summary>
		public void Dispose()
		{
			if (m_Running)
			{
				m_Handle.Complete();
				m_Running = false;
			}

			m_Batch.Clear();
			m_Asked.Clear();
			Release();
		}

		/// <summary>Adds what is to be asked about the block to the batch that is being put together.</summary>
		protected abstract void Prepare(VoxelMap map, Vector3Int block);

		/// <summary>Hands the batch that was put together to the job system.</summary>
		protected abstract JobHandle Schedule();

		/// <summary>
		/// The answer for a block, from the results of the batch. Called once the batch is done, block by block in the
		/// order of <see cref="Prepare"/>. The array is kept by the map: see <see cref="VoxelMap.Answer"/>.
		/// </summary>
		protected abstract byte[] Read(VoxelMap map, Vector3Int block);

		/// <summary>Frees the native memory the surveyor holds.</summary>
		protected abstract void Release();

		/// <summary>Makes a native array hold at least the given number of items. What it held is lost when it grows.</summary>
		protected static void Reserve<T>(ref NativeArray<T> array, int count)
			where T : struct
		{
			if (array.IsCreated && array.Length >= count)
			{
				return;
			}

			if (array.IsCreated)
			{
				array.Dispose();
			}

			array = new NativeArray<T>(
				Mathf.NextPowerOfTwo(Mathf.Max(count, 64)),
				Allocator.Persistent,
				NativeArrayOptions.UninitializedMemory
			);
		}

		void Finish(VoxelMap map)
		{
			m_Handle.Complete();
			m_Running = false;
			for (var i = 0; i < m_Batch.Count; i++)
			{
				map.Answer(m_Batch[i], Read(map, m_Batch[i]));
			}

			m_Batch.Clear();
		}
	}
}
