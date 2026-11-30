using System.Collections.Generic;
using UnityEngine;

namespace Dexc.Navigation
{
	/// <summary>Says whether a route may pass through a cell of the smallest size. The application supplies it to raise the precision.</summary>
	public interface IVoxelRule
	{
		bool CanPass(VoxelMap map, Vector3Int cell);
	}

	public enum VoxelPathStatus
	{
		/// <summary>The route reaches the destination.</summary>
		Found,

		/// <summary>The route ends where the collected cells end, on the way to the destination.</summary>
		Partial,

		/// <summary>The collected cells hold no way on.</summary>
		NoRoute,
	}

	public sealed class VoxelPath
	{
		/// <summary>The centres of the cells the route goes through, from the start.</summary>
		public readonly List<Vector3> Points = new List<Vector3>();

		public VoxelPathStatus Status = VoxelPathStatus.NoRoute;

		public float Length;

		/// <summary>How many cells of the smallest size were taken out of the open list.</summary>
		public int Expanded;

		/// <summary>How many groups of the coarse level were taken out of the open list.</summary>
		public int CoarseExpanded;
	}

	/// <summary>
	/// Finds a route over the cells of a <see cref="VoxelMap"/>. It searches a coarse level first, over links that were
	/// measured on the smallest cells, and then the smallest cells inside the coarse cells of that route. A coarse cell
	/// is split into the groups of small cells that reach each other without leaving it; two groups of neighbouring
	/// coarse cells are linked when one step leads from one to the other. Groups and links are kept, and worked out again
	/// where the map changed. A search is begun and then continued call by call, each call within a budget.
	/// </summary>
	public sealed class VoxelPathfinder
	{
		// A coarse cell is this many halvings above the smallest cell: four small cells along each edge.
		const int Shift = 2;
		const int Side = 1 << Shift;
		const int FineOffset = 1 << 20;
		const long FineMask = (1L << 21) - 1;
		const int CoarseOffset = 1 << 18;
		const long CoarseMask = (1L << 19) - 1;
		const int LabelShift = 57;
		const int SnapRadius = 2;
		const int ExpansionsPerCheck = 32;

		static readonly Vector3Int[] s_Steps = BuildSteps();

		sealed class Region
		{
			public byte[] Labels;
			public int Count;
			public List<long>[] Links;
			public Vector3Int[] Frontier;
			public bool[] HasFrontier;
			public int BuiltVersion;
			public int CheckedVersion;
		}

		enum Stage
		{
			Done,
			Coarse,
			Fine,
		}

		readonly VoxelMap m_Map;
		readonly int m_Level;
		readonly Dictionary<long, Region> m_Regions = new Dictionary<long, Region>();
		readonly MinHeap m_Open = new MinHeap();
		readonly Dictionary<long, float> m_Cost = new Dictionary<long, float>();
		readonly Dictionary<long, long> m_From = new Dictionary<long, long>();
		readonly HashSet<long> m_Corridor = new HashSet<long>();
		readonly Stack<Vector3Int> m_Fill = new Stack<Vector3Int>();
		readonly bool[] m_Passable = new bool[Side * Side * Side];
		readonly bool[] m_Unknown = new bool[Side * Side * Side];

		IVoxelRule m_Rule;
		Stage m_Stage;
		VoxelPath m_Result = new VoxelPath();
		int m_SearchVersion;
		Vector3Int m_Start;
		Vector3Int m_Goal;
		Vector3Int m_GoalCoarse;
		long m_StartNode;
		long m_GoalNode;
		bool m_HasGoalNode;
		long m_BestFrontier;
		float m_BestFrontierScore;
		bool m_HasFrontier;
		long m_FineStart;
		long m_FineGoal;
		VoxelPathStatus m_FineStatus;

		public VoxelPathfinder(VoxelMap map)
		{
			m_Map = map;
			m_Level = map.Depth;
		}

		/// <summary>The result of the last search. Complete once <see cref="Continue"/> returned true.</summary>
		public VoxelPath Result => m_Result;

		/// <summary>How many coarse cells have their groups worked out at the moment.</summary>
		public int MeasuredCellCount => m_Regions.Count;

		/// <summary>Starts a search. Without a rule, a route may pass through every free cell.</summary>
		public void Begin(Vector3 from, Vector3 to, IVoxelRule rule)
		{
			if (m_Rule != rule)
			{
				m_Regions.Clear();
				m_Rule = rule;
			}

			m_Result = new VoxelPath();
			m_SearchVersion = m_Map.Version;
			m_Open.Clear();
			m_Cost.Clear();
			m_From.Clear();
			m_HasFrontier = false;
			m_Stage = Stage.Done;
			var goalCell = m_Map.CellAt(to, m_Level);
			m_GoalCoarse = Coarse(goalCell);
			if (!Snap(m_Map.CellAt(from, m_Level), out m_Start))
			{
				return;
			}

			m_StartNode = Node(Coarse(m_Start), LabelOf(m_Start));
			m_HasGoalNode = Snap(goalCell, out m_Goal);
			if (m_HasGoalNode)
			{
				m_GoalNode = Node(Coarse(m_Goal), LabelOf(m_Goal));
				m_GoalCoarse = Coarse(m_Goal);
			}

			m_Cost[m_StartNode] = 0f;
			m_Open.Push(0f, m_StartNode);
			m_Stage = Stage.Coarse;
		}

		/// <summary>
		/// Goes on with the search until it ends or the budget's time for this call is used up. True when it ended. Without
		/// a budget it runs to the end.
		/// </summary>
		public bool Continue(WorkBudget budget)
		{
			if (m_Stage == Stage.Done)
			{
				return true;
			}

			budget?.BeginSlice();
			if (m_Stage == Stage.Coarse && !SearchCoarse(budget))
			{
				budget.EndSlice();
				return false;
			}

			if (m_Stage == Stage.Fine && !SearchFine(budget))
			{
				budget.EndSlice();
				return false;
			}

			budget?.EndSlice();
			return true;
		}

		// Returns false when the budget's time ran out before the stage ended.
		bool SearchCoarse(WorkBudget budget)
		{
			var reached = false;
			var target = 0L;
			var worked = false;
			while (m_Open.Count > 0)
			{
				// Every call takes at least one node, so a budget of no time still gets the search to its end.
				if (worked && budget != null && budget.IsSliceOver)
				{
					return false;
				}

				worked = true;
				var current = m_Open.Pop();
				var coarse = CoarseOf(current);
				var label = LabelOfNode(current);
				var region = RegionOf(coarse);
				if (label > region.Count)
				{
					// The cell changed since this node was queued.
					continue;
				}

				m_Result.CoarseExpanded++;
				if (m_HasGoalNode && current == m_GoalNode)
				{
					reached = true;
					target = current;
					break;
				}

				var links = LinksOf(coarse, region, label);
				if (region.HasFrontier[label])
				{
					var score = Heuristic(coarse, m_GoalCoarse);
					if (!m_HasFrontier || score < m_BestFrontierScore)
					{
						m_HasFrontier = true;
						m_BestFrontier = current;
						m_BestFrontierScore = score;
					}

					if (!m_HasGoalNode && current != m_StartNode)
					{
						// The destination is not collected yet. The first group at the edge that comes off the open
						// list is the one a route through what is still unknown would most likely go through. The
						// group the search starts in is only kept as a candidate, or standing at the edge of what is
						// collected would end the search on the spot, whichever way the destination lies.
						break;
					}
				}

				var cost = m_Cost[current];
				for (var i = 0; i < links.Count; i++)
				{
					var next = links[i];
					var nextCost = cost + 1f;
					if (m_Cost.TryGetValue(next, out var known) && known <= nextCost)
					{
						continue;
					}

					m_Cost[next] = nextCost;
					m_From[next] = current;
					m_Open.Push(nextCost + Heuristic(CoarseOf(next), m_GoalCoarse), next);
				}
			}

			if (!reached)
			{
				if (!m_HasFrontier)
				{
					m_Stage = Stage.Done;
					return true;
				}

				target = m_BestFrontier;
			}

			m_Corridor.Clear();
			var node = target;
			m_Corridor.Add(CoarseKey(CoarseOf(node)));
			while (node != m_StartNode)
			{
				node = m_From[node];
				m_Corridor.Add(CoarseKey(CoarseOf(node)));
			}

			m_FineStatus = reached ? VoxelPathStatus.Found : VoxelPathStatus.Partial;
			var goal = m_Goal;
			if (!reached)
			{
				var targetRegion = RegionOf(CoarseOf(target));
				goal = targetRegion.Frontier[LabelOfNode(target)];
			}

			m_FineStart = FineKey(m_Start);
			m_FineGoal = FineKey(goal);
			m_Goal = goal;
			m_Open.Clear();
			m_Cost.Clear();
			m_From.Clear();
			m_Cost[m_FineStart] = 0f;
			m_Open.Push(Heuristic(m_Start, goal), m_FineStart);
			m_Stage = Stage.Fine;
			return true;
		}

		bool SearchFine(WorkBudget budget)
		{
			var found = false;
			var sinceCheck = 0;
			while (m_Open.Count > 0)
			{
				if (sinceCheck >= ExpansionsPerCheck)
				{
					sinceCheck = 0;
					if (budget != null && budget.IsSliceOver)
					{
						return false;
					}
				}

				sinceCheck++;
				var currentKey = m_Open.Pop();
				m_Result.Expanded++;
				if (currentKey == m_FineGoal)
				{
					found = true;
					break;
				}

				var current = FineCell(currentKey);
				var cost = m_Cost[currentKey];
				for (var i = 0; i < s_Steps.Length; i++)
				{
					var step = s_Steps[i];
					var next = current + step;
					if (!m_Corridor.Contains(CoarseKey(Coarse(next))))
					{
						continue;
					}

					if (!CanPass(next))
					{
						continue;
					}

					var nextKey = FineKey(next);
					var diagonal = step.y != 0 && (step.x != 0 || step.z != 0);
					var nextCost = cost + (diagonal ? 1.4142f : 1f);
					if (m_Cost.TryGetValue(nextKey, out var known) && known <= nextCost)
					{
						continue;
					}

					m_Cost[nextKey] = nextCost;
					m_From[nextKey] = currentKey;
					m_Open.Push(nextCost + Heuristic(next, m_Goal), nextKey);
				}
			}

			m_Stage = Stage.Done;
			if (!found)
			{
				// The map changed under the search. The caller searches again.
				return true;
			}

			var points = m_Result.Points;
			var key = m_FineGoal;
			points.Add(m_Map.CellCenter(FineCell(key), m_Level));
			while (key != m_FineStart)
			{
				key = m_From[key];
				points.Add(m_Map.CellCenter(FineCell(key), m_Level));
			}

			points.Reverse();
			m_Result.Length = m_Cost[m_FineGoal] * m_Map.CellSize(m_Level);
			m_Result.Status = m_FineStatus;
			return true;
		}

		bool CanPass(Vector3Int cell)
		{
			return m_Rule != null ? m_Rule.CanPass(m_Map, cell) : m_Map.StateAt(cell, m_Level) == VoxelState.Free;
		}

		// The cell itself when it can be passed, or else the nearest cell around it that can.
		bool Snap(Vector3Int cell, out Vector3Int result)
		{
			result = cell;
			if (LabelOf(cell) != 0)
			{
				return true;
			}

			var best = int.MaxValue;
			for (var x = -SnapRadius; x <= SnapRadius; x++)
			{
				for (var y = -SnapRadius; y <= SnapRadius; y++)
				{
					for (var z = -SnapRadius; z <= SnapRadius; z++)
					{
						var distance = x * x + y * y + z * z;
						if (distance >= best)
						{
							continue;
						}

						var candidate = cell + new Vector3Int(x, y, z);
						if (LabelOf(candidate) != 0)
						{
							best = distance;
							result = candidate;
						}
					}
				}
			}

			return best != int.MaxValue;
		}

		static Vector3Int Coarse(Vector3Int cell)
		{
			return new Vector3Int(cell.x >> Shift, cell.y >> Shift, cell.z >> Shift);
		}

		static int Local(Vector3Int cell)
		{
			return (cell.x & (Side - 1)) | ((cell.y & (Side - 1)) << Shift) | ((cell.z & (Side - 1)) << (Shift * 2));
		}

		static long FineKey(Vector3Int cell)
		{
			return (cell.x + FineOffset) | ((long)(cell.y + FineOffset) << 21) | ((long)(cell.z + FineOffset) << 42);
		}

		static Vector3Int FineCell(long key)
		{
			return new Vector3Int(
				(int)(key & FineMask) - FineOffset,
				(int)((key >> 21) & FineMask) - FineOffset,
				(int)((key >> 42) & FineMask) - FineOffset
			);
		}

		static long CoarseKey(Vector3Int coarse)
		{
			return (coarse.x + CoarseOffset) | ((long)(coarse.y + CoarseOffset) << 19) | ((long)(coarse.z + CoarseOffset) << 38);
		}

		static long Node(Vector3Int coarse, int label)
		{
			return CoarseKey(coarse) | ((long)label << LabelShift);
		}

		static Vector3Int CoarseOf(long node)
		{
			return new Vector3Int(
				(int)(node & CoarseMask) - CoarseOffset,
				(int)((node >> 19) & CoarseMask) - CoarseOffset,
				(int)((node >> 38) & CoarseMask) - CoarseOffset
			);
		}

		static int LabelOfNode(long node)
		{
			return (int)((node >> LabelShift) & 127);
		}

		int LabelOf(Vector3Int cell)
		{
			return RegionOf(Coarse(cell)).Labels[Local(cell)];
		}

		Region RegionOf(Vector3Int coarse)
		{
			var key = CoarseKey(coarse);
			if (m_Regions.TryGetValue(key, out var region))
			{
				// Looked at once in this search already. The version it was checked at must stay as it is: the map may
				// have changed since, and that change is not looked at here.
				if (region.CheckedVersion >= m_SearchVersion)
				{
					return region;
				}

				if (!IsStale(coarse, region))
				{
					region.CheckedVersion = m_Map.Version;
					return region;
				}

				// What this cell's neighbours worked out about it is out of date as well.
				for (var x = -1; x <= 1; x++)
				{
					for (var y = -1; y <= 1; y++)
					{
						for (var z = -1; z <= 1; z++)
						{
							if (m_Regions.TryGetValue(CoarseKey(coarse + new Vector3Int(x, y, z)), out var neighbour))
							{
								System.Array.Clear(neighbour.Links, 0, neighbour.Links.Length);
							}
						}
					}
				}
			}

			region = Measure(coarse);
			m_Regions[key] = region;
			return region;
		}

		// A rule may look a few cells past the cell it is asked about, so a change within one coarse cell counts.
		bool IsStale(Vector3Int coarse, Region region)
		{
			var shift = m_Level - Shift;
			var min = new Vector3Int((coarse.x - 1) >> shift, (coarse.y - 1) >> shift, (coarse.z - 1) >> shift);
			var max = new Vector3Int((coarse.x + 1) >> shift, (coarse.y + 1) >> shift, (coarse.z + 1) >> shift);
			for (var x = min.x; x <= max.x; x++)
			{
				for (var y = min.y; y <= max.y; y++)
				{
					for (var z = min.z; z <= max.z; z++)
					{
						if (m_Map.StampOf(new Vector3Int(x, y, z)) > region.BuiltVersion)
						{
							return true;
						}
					}
				}
			}

			return false;
		}

		Region Measure(Vector3Int coarse)
		{
			var origin = new Vector3Int(coarse.x << Shift, coarse.y << Shift, coarse.z << Shift);
			var labels = new byte[Side * Side * Side];
			for (var z = 0; z < Side; z++)
			{
				for (var y = 0; y < Side; y++)
				{
					for (var x = 0; x < Side; x++)
					{
						var cell = origin + new Vector3Int(x, y, z);
						var local = Local(cell);
						m_Passable[local] = CanPass(cell);
						m_Unknown[local] = !m_Passable[local] && m_Map.StateAt(cell, m_Level) == VoxelState.Unknown;
					}
				}
			}

			var frontier = new Vector3Int[Side * Side * Side + 1];
			var hasFrontier = new bool[Side * Side * Side + 1];
			var count = 0;
			for (var z = 0; z < Side; z++)
			{
				for (var y = 0; y < Side; y++)
				{
					for (var x = 0; x < Side; x++)
					{
						var seed = origin + new Vector3Int(x, y, z);
						if (!m_Passable[Local(seed)] || labels[Local(seed)] != 0)
						{
							continue;
						}

						count++;
						labels[Local(seed)] = (byte)count;
						m_Fill.Push(seed);
						while (m_Fill.Count > 0)
						{
							var cell = m_Fill.Pop();
							for (var i = 0; i < s_Steps.Length; i++)
							{
								var next = cell + s_Steps[i];
								if (Coarse(next) != coarse)
								{
									continue;
								}

								var local = Local(next);
								if (m_Unknown[local] && !hasFrontier[count])
								{
									hasFrontier[count] = true;
									frontier[count] = cell;
								}

								if (m_Passable[local] && labels[local] == 0)
								{
									labels[local] = (byte)count;
									m_Fill.Push(next);
								}
							}
						}
					}
				}
			}

			return new Region
			{
				Labels = labels,
				Count = count,
				Links = new List<long>[count + 1],
				Frontier = frontier,
				HasFrontier = hasFrontier,
				BuiltVersion = m_Map.Version,
				CheckedVersion = m_Map.Version,
			};
		}

		List<long> LinksOf(Vector3Int coarse, Region region, int label)
		{
			var links = region.Links[label];
			if (links != null)
			{
				return links;
			}

			links = new List<long>();
			var origin = new Vector3Int(coarse.x << Shift, coarse.y << Shift, coarse.z << Shift);
			for (var z = 0; z < Side; z++)
			{
				for (var y = 0; y < Side; y++)
				{
					for (var x = 0; x < Side; x++)
					{
						var cell = origin + new Vector3Int(x, y, z);
						if (region.Labels[Local(cell)] != label)
						{
							continue;
						}

						for (var i = 0; i < s_Steps.Length; i++)
						{
							var next = cell + s_Steps[i];
							var nextCoarse = Coarse(next);
							if (nextCoarse == coarse)
							{
								continue;
							}

							var nextLabel = RegionOf(nextCoarse).Labels[Local(next)];
							if (nextLabel == 0)
							{
								if (!region.HasFrontier[label] && m_Map.StateAt(next, m_Level) == VoxelState.Unknown)
								{
									region.HasFrontier[label] = true;
									region.Frontier[label] = cell;
								}

								continue;
							}

							var link = Node(nextCoarse, nextLabel);
							if (!links.Contains(link))
							{
								links.Add(link);
							}
						}
					}
				}
			}

			region.Links[label] = links;
			return links;
		}

		static Vector3Int[] BuildSteps()
		{
			var steps = new List<Vector3Int>();
			var sides = new[] { new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0), new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1) };
			foreach (var side in sides)
			{
				steps.Add(side);
				steps.Add(side + Vector3Int.up);
				steps.Add(side + Vector3Int.down);
			}

			steps.Add(Vector3Int.up);
			steps.Add(Vector3Int.down);
			return steps.ToArray();
		}

		static float Heuristic(Vector3Int a, Vector3Int b)
		{
			return Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y) + Mathf.Abs(a.z - b.z);
		}

		sealed class MinHeap
		{
			readonly List<KeyValuePair<float, long>> m_Items = new List<KeyValuePair<float, long>>();

			public int Count => m_Items.Count;

			public void Clear()
			{
				m_Items.Clear();
			}

			public void Push(float priority, long value)
			{
				m_Items.Add(new KeyValuePair<float, long>(priority, value));
				var i = m_Items.Count - 1;
				while (i > 0)
				{
					var parent = (i - 1) / 2;
					if (m_Items[parent].Key <= m_Items[i].Key)
					{
						break;
					}

					var swap = m_Items[parent];
					m_Items[parent] = m_Items[i];
					m_Items[i] = swap;
					i = parent;
				}
			}

			public long Pop()
			{
				var top = m_Items[0].Value;
				var last = m_Items.Count - 1;
				m_Items[0] = m_Items[last];
				m_Items.RemoveAt(last);
				var i = 0;
				while (true)
				{
					var left = i * 2 + 1;
					var right = left + 1;
					var smallest = i;
					if (left < m_Items.Count && m_Items[left].Key < m_Items[smallest].Key)
					{
						smallest = left;
					}

					if (right < m_Items.Count && m_Items[right].Key < m_Items[smallest].Key)
					{
						smallest = right;
					}

					if (smallest == i)
					{
						break;
					}

					var swap = m_Items[smallest];
					m_Items[smallest] = m_Items[i];
					m_Items[i] = swap;
					i = smallest;
				}

				return top;
			}
		}
	}
}
