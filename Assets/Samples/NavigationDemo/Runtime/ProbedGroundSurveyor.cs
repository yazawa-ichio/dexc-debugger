using System.Collections.Generic;
using Dexc.Navigation;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace DexcDebugger.Samples.NavigationDemo
{
	/// <summary>
	/// A surveyor for a character on foot that asks physics, in batches on the job system. A cell can be passed when
	/// it is free, a ray down from its centre meets ground within the cell below, and a box of the character's width, from
	/// the height of a step it walks up to its own height above the bottom of the cell, touches nothing. That box is wider
	/// than a cell, so it is kept off the ground, or it would touch every slope. The states the map collected only pick
	/// the cells that are asked about: the free cells with something in the cell below.
	/// </summary>
	public sealed class ProbedGroundSurveyor : BatchedVoxelSurveyor
	{
		static readonly byte[] s_None = Filled(Impassable);
		static readonly byte[] s_LowestUnknown = LowestUnknown();

		readonly MoveAbility m_Ability;
		readonly QueryParameters m_Parameters;
		readonly List<RaycastCommand> m_Rays = new List<RaycastCommand>();
		readonly List<OverlapBoxCommand> m_Boxes = new List<OverlapBoxCommand>();
		readonly List<byte> m_Cells = new List<byte>();
		readonly List<byte[]> m_Values = new List<byte[]>();
		readonly List<int> m_First = new List<int>();
		NativeArray<RaycastCommand> m_RayCommands;
		NativeArray<RaycastHit> m_RayHits;
		NativeArray<OverlapBoxCommand> m_BoxCommands;
		NativeArray<ColliderHit> m_BoxHits;
		int m_Read;

		public ProbedGroundSurveyor(MoveAbility ability, int layerMask)
		{
			m_Ability = ability;
			m_Parameters = new QueryParameters(layerMask, false, QueryTriggerInteraction.Ignore, false);
		}

		/// <summary>How many cells were asked about so far. Each takes one ray and one box.</summary>
		public long QueryCount { get; private set; }

		protected override void Prepare(VoxelMap map, Vector3Int block)
		{
			var depth = map.Depth;
			var blockLevel = depth - VoxelMap.BlockShift;
			m_First.Add(m_Cells.Count);
			var free = map.StateAt(block, blockLevel) == VoxelState.Free;
			if (free)
			{
				// Nothing is in the block, so only its lowest cells can have something in the cell below.
				var under = map.StateAt(block + Vector3Int.down, blockLevel);
				if (under == VoxelState.Free)
				{
					m_Values.Add(s_None);
					return;
				}

				if (under == VoxelState.Unknown)
				{
					m_Values.Add(s_LowestUnknown);
					return;
				}
			}

			var values = new byte[VoxelMap.BlockCells];
			for (var i = 0; i < VoxelMap.BlockCells; i++)
			{
				values[i] = Impassable;
				if (free && ((i >> VoxelMap.BlockShift) & (VoxelMap.BlockEdge - 1)) != 0)
				{
					continue;
				}

				var cell = VoxelMap.CellInBlock(block, i);
				if (!free && map.StateAt(cell, depth) != VoxelState.Free)
				{
					continue;
				}

				var below = map.StateAt(cell + Vector3Int.down, depth);
				if (below == VoxelState.Unknown)
				{
					values[i] = Unknown;
					continue;
				}

				if (below != VoxelState.Solid && below != VoxelState.Mixed)
				{
					continue;
				}

				// The ground lies somewhere in the cell below, so at most a cell and a half under the centre where it
				// is level. On a slope it lies lower under the centre than where it touches the cell below, so the
				// ray reaches further by the height of a step.
				var size = map.CellSize(depth);
				var centre = map.CellCenter(cell, depth);
				m_Rays.Add(new RaycastCommand(centre, Vector3.down, m_Parameters, size * 1.5f + m_Ability.StepHeight));
				var low = centre.y - size * 0.5f + m_Ability.StepHeight;
				var high = centre.y - size * 0.5f + m_Ability.Height;
				m_Boxes.Add(
					new OverlapBoxCommand(
						new Vector3(centre.x, (low + high) * 0.5f, centre.z),
						new Vector3(m_Ability.Radius, (high - low) * 0.5f, m_Ability.Radius),
						Quaternion.identity,
						m_Parameters
					)
				);
				m_Cells.Add((byte)i);
			}

			m_Values.Add(values);
		}

		protected override JobHandle Schedule()
		{
			var count = m_Cells.Count;
			QueryCount += count;
			if (count == 0)
			{
				return default;
			}

			Reserve(ref m_RayCommands, count);
			Reserve(ref m_RayHits, count);
			Reserve(ref m_BoxCommands, count);
			Reserve(ref m_BoxHits, count);
			for (var i = 0; i < count; i++)
			{
				m_RayCommands[i] = m_Rays[i];
				m_BoxCommands[i] = m_Boxes[i];
				m_RayHits[i] = default;
				m_BoxHits[i] = default;
			}

			var rays = RaycastCommand.ScheduleBatch(m_RayCommands.GetSubArray(0, count), m_RayHits.GetSubArray(0, count), 64, 1);
			var boxes = OverlapBoxCommand.ScheduleBatch(m_BoxCommands.GetSubArray(0, count), m_BoxHits.GetSubArray(0, count), 64, 1);
			return JobHandle.CombineDependencies(rays, boxes);
		}

		protected override byte[] Read(VoxelMap map, Vector3Int block)
		{
			var values = m_Values[m_Read];
			var end = m_Read + 1 < m_First.Count ? m_First[m_Read + 1] : m_Cells.Count;
			for (var i = m_First[m_Read]; i < end; i++)
			{
				// A hit has a normal. Asking for the collider would look up an object, and one that was destroyed since.
				if (m_RayHits[i].normal != Vector3.zero && m_BoxHits[i].instanceID == 0)
				{
					values[m_Cells[i]] = Passable;
				}
			}

			m_Read++;
			if (m_Read == m_Values.Count)
			{
				Clear();
			}

			return values;
		}

		protected override void Release()
		{
			Clear();
			Free(ref m_RayCommands);
			Free(ref m_RayHits);
			Free(ref m_BoxCommands);
			Free(ref m_BoxHits);
		}

		void Clear()
		{
			m_Rays.Clear();
			m_Boxes.Clear();
			m_Cells.Clear();
			m_Values.Clear();
			m_First.Clear();
			m_Read = 0;
		}

		static void Free<T>(ref NativeArray<T> array)
			where T : struct
		{
			if (array.IsCreated)
			{
				array.Dispose();
			}
		}

		// Nothing in the block, and what is under it is not collected: its lowest cells cannot be judged.
		static byte[] LowestUnknown()
		{
			var values = Filled(Impassable);
			for (var i = 0; i < values.Length; i++)
			{
				if (((i >> VoxelMap.BlockShift) & (VoxelMap.BlockEdge - 1)) == 0)
				{
					values[i] = Unknown;
				}
			}

			return values;
		}

		static byte[] Filled(byte value)
		{
			var values = new byte[VoxelMap.BlockCells];
			for (var i = 0; i < values.Length; i++)
			{
				values[i] = value;
			}

			return values;
		}
	}
}
