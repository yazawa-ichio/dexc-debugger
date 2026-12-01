using Dexc.Navigation;
using UnityEngine;

namespace DexcDebugger.Samples.NavigationDemo
{
	/// <summary>
	/// A surveyor for a character on foot that asks nothing: it reads the states the map collected. A cell can be
	/// passed when it is free, there is headroom above it, and there is something to stand on within a few cells below.
	/// Where a cell it needs is not collected, it says that it does not know. What stands on the edge of a cell looks a
	/// cell wider than it is, so a route may keep too close to an edge.
	/// </summary>
	public sealed class VoxelGroundSurveyor : VoxelSurveyor
	{
		static readonly byte[] s_None = Filled(Impassable);

		readonly int m_Headroom;
		readonly int m_MaxDrop;

		/// <param name="headroom">How many cells, counting the cell itself, must be free.</param>
		/// <param name="maxDrop">How many cells below the cell the ground may be.</param>
		public VoxelGroundSurveyor(int headroom, int maxDrop)
		{
			m_Headroom = headroom;
			m_MaxDrop = maxDrop;
		}

		public override void Ask(VoxelMap map, Vector3Int block)
		{
			var blockLevel = map.Depth - VoxelMap.BlockShift;
			if (m_MaxDrop <= VoxelMap.BlockEdge && map.StateAt(block, blockLevel) == VoxelState.Free && map.StateAt(block + Vector3Int.down, blockLevel) == VoxelState.Free)
			{
				// Nothing in the block and nothing under it: no cell has ground.
				map.Answer(block, s_None);
				return;
			}

			var values = new byte[VoxelMap.BlockCells];
			for (var i = 0; i < VoxelMap.BlockCells; i++)
			{
				values[i] = Judge(map, VoxelMap.CellInBlock(block, i));
			}

			map.Answer(block, values);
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

		byte Judge(VoxelMap map, Vector3Int cell)
		{
			var level = map.Depth;
			var answer = Passable;
			for (var i = 0; i < m_Headroom; i++)
			{
				var state = map.StateAt(new Vector3Int(cell.x, cell.y + i, cell.z), level);
				if (state == VoxelState.Unknown)
				{
					// Unknown for now, unless something known further up is in the way.
					answer = Unknown;
				}
				else if (state != VoxelState.Free)
				{
					return Impassable;
				}
			}

			for (var i = 1; i <= m_MaxDrop; i++)
			{
				var state = map.StateAt(new Vector3Int(cell.x, cell.y - i, cell.z), level);
				if (state == VoxelState.Solid || state == VoxelState.Mixed)
				{
					return answer;
				}

				if (state == VoxelState.Unknown)
				{
					return Unknown;
				}

				if (state != VoxelState.Free)
				{
					return Impassable;
				}
			}

			return Impassable;
		}
	}
}
