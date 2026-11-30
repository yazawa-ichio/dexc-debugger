using Dexc.Navigation;
using UnityEngine;

namespace DexcDebugger.Samples.NavigationDemo
{
	/// <summary>
	/// A rule for a character on foot: the cell is free, there is headroom above it, and there is something to stand on
	/// within a few cells below. The map alone only knows where nothing collides.
	/// </summary>
	public sealed class GroundedRule : IVoxelRule
	{
		readonly int m_Headroom;
		readonly int m_MaxDrop;

		/// <param name="headroom">How many cells, counting the cell itself, must be free.</param>
		/// <param name="maxDrop">How many cells below the cell the ground may be.</param>
		public GroundedRule(int headroom, int maxDrop)
		{
			m_Headroom = headroom;
			m_MaxDrop = maxDrop;
		}

		public bool CanPass(VoxelMap map, Vector3Int cell)
		{
			var level = map.Depth;
			for (var i = 0; i < m_Headroom; i++)
			{
				if (map.StateAt(new Vector3Int(cell.x, cell.y + i, cell.z), level) != VoxelState.Free)
				{
					return false;
				}
			}

			for (var i = 1; i <= m_MaxDrop; i++)
			{
				var state = map.StateAt(new Vector3Int(cell.x, cell.y - i, cell.z), level);
				if (state == VoxelState.Solid || state == VoxelState.Mixed)
				{
					return true;
				}

				if (state != VoxelState.Free)
				{
					return false;
				}
			}

			return false;
		}
	}
}
