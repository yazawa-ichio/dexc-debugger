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

		/// <summary>How many times a cell is halved. The smallest cell is the base size divided by two to this power.</summary>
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
	/// </summary>
	public sealed class VoxelMap
	{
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
		readonly float m_BaseSize;
		readonly int m_Depth;
		readonly int m_LayerMask;

		public VoxelMap(NavigationSettings settings)
		{
			m_BaseSize = settings.BaseSize;
			m_Depth = settings.Depth;
			m_LayerMask = settings.LayerMask;
		}

		/// <summary>The level of the smallest cells. Level 0 is the largest.</summary>
		public int Depth => m_Depth;

		/// <summary>How many physics queries were made so far.</summary>
		public long QueryCount { get; private set; }

		/// <summary>Whether no requested work is waiting.</summary>
		public bool IsIdle => m_Queue.Count == 0;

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
		/// Does requested work until none is left or the budget's time for this call is used up. True when none is left.
		/// </summary>
		public bool Step(WorkBudget budget)
		{
			budget.BeginSlice();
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

			budget.EndSlice();
			return m_Queue.Count == 0;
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
			if (m_Blocked.Add(cell))
			{
				Touch(new Vector3Int(cell.x >> m_Depth, cell.y >> m_Depth, cell.z >> m_Depth));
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
	}
}
