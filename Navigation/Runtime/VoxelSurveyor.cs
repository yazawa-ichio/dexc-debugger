using UnityEngine;

namespace Dexc.Navigation
{
	/// <summary>
	/// Says, for the smallest cells of a <see cref="VoxelMap"/>, whether a route may pass through them. The project
	/// supplies it. How it finds out is its own business: from the states the map collected, from physics queries of
	/// its own, from anything else the project knows.
	/// <para>
	/// The map asks block by block. A block is <see cref="VoxelMap.BlockEdge"/> cells along each edge. It is asked about
	/// once all of its cells are collected, and again when cells around it are collected while some of its answers were
	/// <see cref="Unknown"/>. The answer is one value for each cell of the block, given to
	/// <see cref="VoxelMap.Answer"/>, in the call or in a later <see cref="Update"/>.
	/// </para>
	/// </summary>
	public abstract class VoxelSurveyor
	{
		/// <summary>Cannot be said yet: it depends on something that is not collected. A route does not pass, and the cell counts as the edge of what is known.</summary>
		public const byte Unknown = 0;

		/// <summary>A route does not pass.</summary>
		public const byte Impassable = 1;

		/// <summary>A route may pass. Values above this one are the project's own; a route does not pass through them.</summary>
		public const byte Passable = 2;

		/// <summary>Asks about one block.</summary>
		public abstract void Ask(VoxelMap map, Vector3Int block);

		/// <summary>
		/// Called every time the map is stepped, for answers that take time. With a budget that is not limited, every
		/// answer that is owed must be given before it returns.
		/// </summary>
		public virtual void Update(VoxelMap map, WorkBudget budget) { }

		/// <summary>Whether answers are still owed.</summary>
		public virtual bool IsBusy => false;
	}
}
