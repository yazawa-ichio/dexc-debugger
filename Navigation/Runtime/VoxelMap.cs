using System.Collections.Generic;
using UnityEngine;

namespace Dexc.Navigation
{
	public enum VoxelState : byte
	{
		/// <summary>Not looked at yet.</summary>
		Unknown,

		/// <summary>No collider touches the cell.</summary>
		Free,

		/// <summary>A cell of the smallest size that a collider touches.</summary>
		Solid,

		/// <summary>A collider touches the cell, and the cell is split further.</summary>
		Mixed,

		/// <summary>
		/// Nothing was collected in the cell, but it was reported as a place that cannot be passed. It is not something
		/// to stand on either.
		/// </summary>
		Blocked,
	}

	/// <summary>The sizes the application chooses for a <see cref="VoxelMap"/>.</summary>
	public sealed class NavigationSettings
	{
		/// <summary>The edge of the largest cells.</summary>
		public float BaseSize = 16f;

		/// <summary>
		/// How many times a cell is halved. The smallest cell is the base size divided by two to this power. At least 2.
		/// </summary>
		public int Depth = 5;

		/// <summary>The layers whose colliders are collected. Triggers are never collected.</summary>
		public int LayerMask = ~0;

		/// <summary>How far around the position a <see cref="Navigator"/> collects, horizontally.</summary>
		public float CollectRange = 24f;

		/// <summary>How far above and below the position a <see cref="Navigator"/> collects.</summary>
		public float CollectHeight = 8f;

		/// <summary>The time a <see cref="Navigator"/> may work per update, shared by collecting and searching.</summary>
		public double FrameMilliseconds = 2.0;

		/// <summary>The time after which a search of a <see cref="Navigator"/> runs to the end in one update.</summary>
		public double ForceAfterMilliseconds = double.PositiveInfinity;
	}

	/// <summary>
	/// Space as cells that are free, solid, mixed or not looked at yet. A mixed cell is split into eight, down to the
	/// smallest size. Cells are filled by asking physics whether anything overlaps a box, a little at a time.
	/// <para>
	/// On top of the states, every smallest cell holds one value that says whether a route may pass through it. The
	/// values come from the <see cref="VoxelSurveyor"/> the project supplies, block by block, once a block is collected.
	/// </para>
	/// </summary>
	public sealed class VoxelMap
	{
		/// <summary>A block is a cube of smallest cells: two to this power along each edge.</summary>
		public const int BlockShift = 2;

		/// <summary>How many smallest cells a block has along each edge.</summary>
		public const int BlockEdge = 1 << BlockShift;

		/// <summary>How many smallest cells a block holds.</summary>
		public const int BlockCells = BlockEdge * BlockEdge * BlockEdge;

		// A query box reaches this far past its cell, so a thin surface that lies on a cell boundary is still found.
		const float Padding = 0.001f;
		const int QueriesPerCheck = 64;

		struct Node
		{
			public int FirstChild;
			public int Parent;
			public VoxelState State;
			public bool Complete;
		}

		struct Work
		{
			public int Node;
			public Vector3Int Root;
			public Vector3Int Cell;
			public Vector3 Min;
			public int Depth;
			public int TargetDepth;
			public Bounds Region;
		}

		readonly List<Node> m_Nodes = new List<Node>();
		readonly Dictionary<Vector3Int, int> m_Roots = new Dictionary<Vector3Int, int>();
		readonly Dictionary<Vector3Int, int> m_Stamps = new Dictionary<Vector3Int, int>();
		readonly HashSet<Vector3Int> m_Blocked = new HashSet<Vector3Int>();
		readonly Queue<Work> m_Queue = new Queue<Work>();
		readonly Dictionary<Vector3Int, byte[]> m_Blocks = new Dictionary<Vector3Int, byte[]>(BlockComparer.Instance);
		readonly HashSet<Vector3Int> m_Uncertain = new HashSet<Vector3Int>(BlockComparer.Instance);
		readonly Queue<Vector3Int> m_Asks = new Queue<Vector3Int>();
		readonly HashSet<Vector3Int> m_AskQueued = new HashSet<Vector3Int>(BlockComparer.Instance);
		readonly HashSet<Vector3Int> m_Owed = new HashSet<Vector3Int>(BlockComparer.Instance);
		readonly HashSet<Vector3Int> m_AskAgain = new HashSet<Vector3Int>(BlockComparer.Instance);
		readonly List<Vector3Int> m_Scratch = new List<Vector3Int>();
		readonly VoxelSurveyor m_Surveyor;
		bool m_HasNew;
		Vector3Int m_NewMin;
		Vector3Int m_NewMax;
		readonly float m_BaseSize;
		readonly int m_Depth;
		readonly int m_LayerMask;

		/// <param name="surveyor">Says where a route may pass. Without one, a route may pass through every free cell.</param>
		public VoxelMap(NavigationSettings settings, VoxelSurveyor surveyor = null)
		{
			m_BaseSize = settings.BaseSize;
			m_Depth = settings.Depth;
			m_LayerMask = settings.LayerMask;
			m_Surveyor = surveyor ?? new FreeCells();
		}

		/// <summary>The level of the smallest cells. Level 0 is the largest.</summary>
		public int Depth => m_Depth;

		/// <summary>How many physics queries were made so far.</summary>
		public long QueryCount { get; private set; }

		/// <summary>Whether no requested work is waiting, and the surveyor owes no answer.</summary>
		public bool IsIdle => m_Queue.Count == 0 && m_Asks.Count == 0 && !m_HasNew && !m_Surveyor.IsBusy;

		/// <summary>Goes up every time a cell changes. Lets a reader notice that what it worked out is out of date.</summary>
		public int Version { get; private set; }

		public float CellSize(int level) => m_BaseSize / (1 << level);

		public Vector3Int CellAt(Vector3 point, int level)
		{
			var size = CellSize(level);
			return new Vector3Int(Mathf.FloorToInt(point.x / size), Mathf.FloorToInt(point.y / size), Mathf.FloorToInt(point.z / size));
		}

		public Vector3 CellCenter(Vector3Int cell, int level)
		{
			var size = CellSize(level);
			return new Vector3((cell.x + 0.5f) * size, (cell.y + 0.5f) * size, (cell.z + 0.5f) * size);
		}

		/// <summary>The block that holds a smallest cell.</summary>
		public static Vector3Int BlockOf(Vector3Int cell)
		{
			return new Vector3Int(cell.x >> BlockShift, cell.y >> BlockShift, cell.z >> BlockShift);
		}

		/// <summary>Where the value of a smallest cell lies in the answer for its block.</summary>
		public static int IndexInBlock(Vector3Int cell)
		{
			return (cell.x & (BlockEdge - 1))
				| ((cell.y & (BlockEdge - 1)) << BlockShift)
				| ((cell.z & (BlockEdge - 1)) << (BlockShift * 2));
		}

		/// <summary>The smallest cell that lies at the given place of a block's answer.</summary>
		public static Vector3Int CellInBlock(Vector3Int block, int index)
		{
			return new Vector3Int(
				(block.x << BlockShift) + (index & (BlockEdge - 1)),
				(block.y << BlockShift) + ((index >> BlockShift) & (BlockEdge - 1)),
				(block.z << BlockShift) + ((index >> (BlockShift * 2)) & (BlockEdge - 1))
			);
		}

		/// <summary>Asks for the cells that touch the region to be looked at, down to the given level.</summary>
		public void Request(Bounds region, int level)
		{
			var min = CellAt(region.min, 0);
			var max = CellAt(region.max, 0);
			for (var x = min.x; x <= max.x; x++)
			{
				for (var y = min.y; y <= max.y; y++)
				{
					for (var z = min.z; z <= max.z; z++)
					{
						var key = new Vector3Int(x, y, z);
						if (!m_Roots.TryGetValue(key, out var root))
						{
							root = m_Nodes.Count;
							m_Nodes.Add(
								new Node
								{
									FirstChild = -1,
									Parent = -1,
									State = VoxelState.Unknown,
								}
							);
							m_Roots.Add(key, root);
						}

						if (m_Nodes[root].Complete)
						{
							continue;
						}

						m_Queue.Enqueue(
							new Work
							{
								Node = root,
								Root = key,
								Cell = key,
								Min = new Vector3(x, y, z) * m_BaseSize,
								Depth = 0,
								TargetDepth = Mathf.Min(level, m_Depth),
								Region = region,
							}
						);
					}
				}
			}
		}

		/// <summary>
		/// Does requested work until none is left or the budget's time for this call is used up: collects cells, asks the
		/// surveyor about the blocks that are collected, and lets the surveyor go on with answers it owes. True when
		/// nothing is left and no answer is owed. With a budget that is not limited, it goes on until then.
		/// </summary>
		public bool Step(WorkBudget budget)
		{
			budget.BeginSlice();

			// Answers that are in are taken first, and what was asked before is handed on: an answer is what a route
			// needs.
			m_Surveyor.Update(this, budget);
			Advance(budget);

			// What was asked just now is handed on in the same call. Only a budget that is not limited goes on after
			// that, until no answer is owed.
			while (!budget.IsSliceOver && (m_Surveyor.IsBusy || m_Asks.Count > 0 || m_Queue.Count > 0))
			{
				m_Surveyor.Update(this, budget);
				Advance(budget);
				if (!budget.IsUnlimited)
				{
					break;
				}
			}

			budget.EndSlice();
			return IsIdle;
		}

		// Asks about the blocks that are collected, then collects, and again while that gave more to ask about.
		void Advance(WorkBudget budget)
		{
			do
			{
				while (m_Asks.Count > 0)
				{
					var block = m_Asks.Dequeue();
					m_AskQueued.Remove(block);
					if (IsCollected(block))
					{
						m_Owed.Add(block);
						m_Surveyor.Ask(this, block);
						if (budget.IsSliceOver)
						{
							break;
						}
					}
				}

				var sinceCheck = 0;
				while (m_Queue.Count > 0)
				{
					if (Process(m_Queue.Dequeue()))
					{
						sinceCheck++;
					}

					if (sinceCheck >= QueriesPerCheck)
					{
						sinceCheck = 0;
						if (budget.IsSliceOver)
						{
							break;
						}
					}
				}

				if (m_Queue.Count == 0 && m_HasNew)
				{
					// What was requested is collected. Blocks that did not know, in and next to where something was
					// collected, are asked again now: once, and not every time a block around them is done.
					m_HasNew = false;
					var min = m_NewMin - Vector3Int.one;
					var max = m_NewMax + Vector3Int.one;
					foreach (var block in m_Uncertain)
					{
						if (Within(block, min, max))
						{
							QueueAsk(block);
						}
					}

					// An answer that is still owed there may have been worked out before all of this was collected.
					// If it turns out not to know, the block is asked once more.
					foreach (var block in m_Owed)
					{
						if (Within(block, min, max))
						{
							m_AskAgain.Add(block);
						}
					}
				}
			} while (!budget.IsSliceOver && (m_Queue.Count > 0 || m_Asks.Count > 0));
		}

		/// <summary>
		/// The surveyor's answer for a block: one value for each of its cells, placed by <see cref="IndexInBlock"/>. The
		/// map keeps the array, so it must not be changed afterwards; the same array may be given for many blocks. An
		/// answer for a block that was forgotten since it was asked about is dropped.
		/// </summary>
		public void Answer(Vector3Int block, byte[] values)
		{
			m_Owed.Remove(block);
			var again = m_AskAgain.Remove(block);
			if (!IsCollected(block))
			{
				return;
			}

			foreach (var cell in m_Blocked)
			{
				if (BlockOf(cell) == block && values[IndexInBlock(cell)] != VoxelSurveyor.Impassable)
				{
					values = (byte[])values.Clone();
					values[IndexInBlock(cell)] = VoxelSurveyor.Impassable;
				}
			}

			var uncertain = false;
			for (var i = 0; i < BlockCells; i++)
			{
				uncertain |= values[i] == VoxelSurveyor.Unknown;
			}

			if (uncertain)
			{
				m_Uncertain.Add(block);
				if (again)
				{
					QueueAsk(block);
				}
			}
			else
			{
				m_Uncertain.Remove(block);
			}

			if (m_Blocks.TryGetValue(block, out var before) && Same(before, values))
			{
				// Asked again and nothing new: the map did not change.
				return;
			}

			m_Blocks[block] = values;
			Touch(RootOf(block));
		}

		static bool Within(Vector3Int block, Vector3Int min, Vector3Int max)
		{
			return block.x >= min.x && block.x <= max.x && block.y >= min.y && block.y <= max.y && block.z >= min.z && block.z <= max.z;
		}

		static bool Same(byte[] a, byte[] b)
		{
			if (a == b)
			{
				return true;
			}

			for (var i = 0; i < BlockCells; i++)
			{
				if (a[i] != b[i])
				{
					return false;
				}
			}

			return true;
		}

		/// <summary>
		/// What the surveyor said about a smallest cell. <see cref="VoxelSurveyor.Unknown"/> while the cell is not
		/// collected or not answered yet.
		/// </summary>
		public byte ValueAt(Vector3Int cell)
		{
			return m_Blocks.TryGetValue(BlockOf(cell), out var values) ? values[IndexInBlock(cell)] : VoxelSurveyor.Unknown;
		}

		/// <summary>Whether no collider of the collected layers lies on the straight line between two points.</summary>
		internal bool IsOpen(Vector3 from, Vector3 to)
		{
			QueryCount++;
			return !Physics.Linecast(from, to, m_LayerMask, QueryTriggerInteraction.Ignore);
		}

		/// <summary>The answer for a block, or null when there is none yet.</summary>
		internal byte[] ValuesOf(Vector3Int block)
		{
			return m_Blocks.TryGetValue(block, out var values) ? values : null;
		}

		/// <summary>The state of a cell of the given level. Unknown also when a mixed cell above it was not split yet.</summary>
		public VoxelState StateAt(Vector3Int cell, int level)
		{
			if (level == m_Depth && m_Blocked.Count > 0 && m_Blocked.Contains(cell))
			{
				return VoxelState.Blocked;
			}

			var key = new Vector3Int(cell.x >> level, cell.y >> level, cell.z >> level);
			if (!m_Roots.TryGetValue(key, out var index))
			{
				return VoxelState.Unknown;
			}

			for (var depth = 0; depth < level; depth++)
			{
				var node = m_Nodes[index];
				if (node.State != VoxelState.Mixed)
				{
					return node.State;
				}

				if (node.FirstChild < 0)
				{
					return VoxelState.Unknown;
				}

				var shift = level - depth - 1;
				var child = ((cell.x >> shift) & 1) | (((cell.y >> shift) & 1) << 1) | (((cell.z >> shift) & 1) << 2);
				index = node.FirstChild + child;
			}

			return m_Nodes[index].State;
		}

		/// <summary>The state of the smallest cell that holds the point.</summary>
		public VoxelState StateAt(Vector3 point)
		{
			return StateAt(CellAt(point, m_Depth), m_Depth);
		}

		/// <summary>
		/// Marks the smallest cell that holds the point as blocked. For a place that turned out to be impassable
		/// although nothing was collected there. The mark stays when the cell is collected again.
		/// </summary>
		public void Block(Vector3 point)
		{
			var cell = CellAt(point, m_Depth);
			if (!m_Blocked.Add(cell))
			{
				return;
			}

			Touch(new Vector3Int(cell.x >> m_Depth, cell.y >> m_Depth, cell.z >> m_Depth));
			var block = BlockOf(cell);
			if (m_Blocks.TryGetValue(block, out var values) && values[IndexInBlock(cell)] != VoxelSurveyor.Impassable)
			{
				values = (byte[])values.Clone();
				values[IndexInBlock(cell)] = VoxelSurveyor.Impassable;
				m_Blocks[block] = values;
			}

			// What the surveyor said around the cell may have rested on it: something to stand on, for one.
			for (var x = -1; x <= 1; x++)
			{
				for (var y = -1; y <= 1; y++)
				{
					for (var z = -1; z <= 1; z++)
					{
						var near = block + new Vector3Int(x, y, z);
						if (m_Blocks.ContainsKey(near))
						{
							QueueAsk(near);
						}
					}
				}
			}
		}

		/// <summary>
		/// Throws away what was collected in the largest cells that touch the region, so that it is collected again when
		/// requested. For when the colliders there changed.
		/// </summary>
		public void Forget(Bounds region)
		{
			var min = CellAt(region.min, 0);
			var max = CellAt(region.max, 0);
			for (var x = min.x; x <= max.x; x++)
			{
				for (var y = min.y; y <= max.y; y++)
				{
					for (var z = min.z; z <= max.z; z++)
					{
						var key = new Vector3Int(x, y, z);
						if (!m_Roots.TryGetValue(key, out var root))
						{
							continue;
						}

						// The nodes under the old root stay in the list unused. A map is not forgotten often.
						m_Nodes[root] = new Node
						{
							FirstChild = -1,
							Parent = -1,
							State = VoxelState.Unknown,
						};
						m_Scratch.Clear();
						foreach (var block in m_Blocks.Keys)
						{
							if (RootOf(block) == key)
							{
								m_Scratch.Add(block);
							}
						}
						foreach (var block in m_Scratch)
						{
							m_Blocks.Remove(block);
							m_Uncertain.Remove(block);
						}
						Touch(key);
					}
				}
			}
		}

		/// <summary>The version at which a cell under the given largest cell last changed, or 0.</summary>
		internal int StampOf(Vector3Int root)
		{
			return m_Stamps.TryGetValue(root, out var stamp) ? stamp : 0;
		}

		void Touch(Vector3Int root)
		{
			Version++;
			m_Stamps[root] = Version;
		}

		Vector3Int RootOf(Vector3Int block)
		{
			var level = m_Depth - BlockShift;
			return new Vector3Int(block.x >> level, block.y >> level, block.z >> level);
		}

		// Whether every cell of the block has a state.
		bool IsCollected(Vector3Int block)
		{
			var level = m_Depth - BlockShift;
			if (!m_Roots.TryGetValue(RootOf(block), out var index))
			{
				return false;
			}

			for (var depth = 0; depth < level; depth++)
			{
				var node = m_Nodes[index];
				if (node.Complete)
				{
					return true;
				}

				if (node.FirstChild < 0)
				{
					return false;
				}

				var shift = level - depth - 1;
				index = node.FirstChild + (((block.x >> shift) & 1) | (((block.y >> shift) & 1) << 1) | (((block.z >> shift) & 1) << 2));
			}

			return m_Nodes[index].Complete;
		}

		void QueueAsk(Vector3Int block)
		{
			if (m_AskQueued.Add(block))
			{
				m_Asks.Enqueue(block);
			}
		}

		// The blocks under a node that has just become complete are asked about. Where they lie is kept, and once what
		// was requested is collected, the blocks there and next to there whose answers held an unknown are asked again:
		// what they did not know may be what was collected now. Only collecting leads here, never an answer, so two
		// blocks that do not know cannot keep asking about each other.
		void QueueCollected(Work work)
		{
			var level = m_Depth - BlockShift;
			if (work.Depth > level)
			{
				var up = work.Depth - level;
				var index = work.Node;
				for (var i = 0; i < up; i++)
				{
					index = m_Nodes[index].Parent;
				}

				if (m_Nodes[index].Complete)
				{
					QueueWithNeighbours(new Vector3Int(work.Cell.x >> up, work.Cell.y >> up, work.Cell.z >> up));
				}

				return;
			}

			var span = 1 << (level - work.Depth);
			var first = work.Cell * span;
			for (var x = 0; x < span; x++)
			{
				for (var y = 0; y < span; y++)
				{
					for (var z = 0; z < span; z++)
					{
						QueueWithNeighbours(first + new Vector3Int(x, y, z));
					}
				}
			}
		}

		void QueueWithNeighbours(Vector3Int block)
		{
			QueueAsk(block);
			if (!m_HasNew)
			{
				m_HasNew = true;
				m_NewMin = block;
				m_NewMax = block;
				return;
			}

			m_NewMin = Vector3Int.Min(m_NewMin, block);
			m_NewMax = Vector3Int.Max(m_NewMax, block);
		}

		// Returns whether a physics query was made.
		bool Process(Work work)
		{
			var size = CellSize(work.Depth);
			var bounds = new Bounds(work.Min + Vector3.one * (size * 0.5f), Vector3.one * size);
			if (!bounds.Intersects(work.Region))
			{
				return false;
			}

			var node = m_Nodes[work.Node];
			if (node.Complete)
			{
				return false;
			}

			var queried = false;
			if (node.State == VoxelState.Unknown)
			{
				queried = true;
				QueryCount++;
				var half = Vector3.one * (size * 0.5f + Padding);
				var hit = Physics.CheckBox(bounds.center, half, Quaternion.identity, m_LayerMask, QueryTriggerInteraction.Ignore);
				if (!hit)
				{
					node.State = VoxelState.Free;
				}
				else if (work.Depth == m_Depth)
				{
					node.State = VoxelState.Solid;
				}
				else
				{
					node.State = VoxelState.Mixed;
				}

				m_Nodes[work.Node] = node;
				Touch(work.Root);
				if (node.State != VoxelState.Mixed)
				{
					MarkComplete(work.Node);
					QueueCollected(work);
				}
			}

			if (node.State != VoxelState.Mixed || work.Depth >= work.TargetDepth)
			{
				return queried;
			}

			if (node.FirstChild < 0)
			{
				node.FirstChild = m_Nodes.Count;
				for (var i = 0; i < 8; i++)
				{
					m_Nodes.Add(
						new Node
						{
							FirstChild = -1,
							Parent = work.Node,
							State = VoxelState.Unknown,
						}
					);
				}

				m_Nodes[work.Node] = node;
			}

			var childSize = size * 0.5f;
			for (var i = 0; i < 8; i++)
			{
				if (m_Nodes[node.FirstChild + i].Complete)
				{
					continue;
				}

				var offset = new Vector3(i & 1, (i >> 1) & 1, (i >> 2) & 1) * childSize;
				m_Queue.Enqueue(
					new Work
					{
						Node = node.FirstChild + i,
						Root = work.Root,
						Cell = work.Cell * 2 + new Vector3Int(i & 1, (i >> 1) & 1, (i >> 2) & 1),
						Min = work.Min + offset,
						Depth = work.Depth + 1,
						TargetDepth = work.TargetDepth,
						Region = work.Region,
					}
				);
			}

			return queried;
		}

		// A node is complete once nothing under it is unknown. Work is not queued for a complete node again.
		void MarkComplete(int index)
		{
			while (index >= 0)
			{
				var node = m_Nodes[index];
				node.Complete = true;
				m_Nodes[index] = node;
				var parent = node.Parent;
				if (parent < 0)
				{
					return;
				}

				var first = m_Nodes[parent].FirstChild;
				for (var i = 0; i < 8; i++)
				{
					if (!m_Nodes[first + i].Complete)
					{
						return;
					}
				}

				index = parent;
			}
		}

		// The hash of a Vector3Int throws most of z away and lays y over x, so tens of thousands of blocks that lie
		// side by side would share a few thousand hashes. This one spreads them.
		sealed class BlockComparer : IEqualityComparer<Vector3Int>
		{
			public static readonly BlockComparer Instance = new BlockComparer();

			public bool Equals(Vector3Int a, Vector3Int b)
			{
				return a.x == b.x && a.y == b.y && a.z == b.z;
			}

			public int GetHashCode(Vector3Int block)
			{
				unchecked
				{
					return (block.x * 73856093) ^ (block.y * 19349663) ^ (block.z * 83492791);
				}
			}
		}

		// What is used when the project supplies no surveyor: a route may pass through every free cell.
		sealed class FreeCells : VoxelSurveyor
		{
			static readonly byte[] s_AllPassable = Filled(Passable);

			public override void Ask(VoxelMap map, Vector3Int block)
			{
				if (map.StateAt(block, map.m_Depth - BlockShift) == VoxelState.Free && map.m_Blocked.Count == 0)
				{
					map.Answer(block, s_AllPassable);
					return;
				}

				var values = new byte[BlockCells];
				for (var i = 0; i < BlockCells; i++)
				{
					values[i] = map.StateAt(CellInBlock(block, i), map.m_Depth) == VoxelState.Free ? Passable : Impassable;
				}

				map.Answer(block, values);
			}

			static byte[] Filled(byte value)
			{
				var values = new byte[BlockCells];
				for (var i = 0; i < BlockCells; i++)
				{
					values[i] = value;
				}

				return values;
			}
		}
	}
}
