using System.Collections.Generic;
using UnityEngine;

namespace Dexc.Navigation
{
	public enum NavigatorState
	{
		/// <summary>No destination.</summary>
		Idle,

		/// <summary>Working out where to go; there is no point to head for yet.</summary>
		Planning,

		/// <summary>There is a point to head for.</summary>
		Moving,

		Arrived,

		/// <summary>Everything around is collected and no way on was found.</summary>
		NoRoute,
	}

	/// <summary>
	/// Leads a position to a destination. Each update it collects the map around the position, keeps a route, and says
	/// which point to head for next. It rides a long-range route when the project set one up between the two ends, and
	/// searches the map for the way onto it and off it. How the game is moved towards the point is not its business.
	/// </summary>
	public sealed class Navigator
	{
		// How many route points before the end of a partial route the next search is started.
		const int ReplanAhead = 12;
		const int LookAhead = 2;
		const int RetriesBeforeNoRoute = 30;

		struct Leg
		{
			public Vector3 Goal;
			public List<Vector3> Rail;
		}

		readonly VoxelMap m_Map;
		readonly IVoxelRule m_Rule;
		readonly RouteGraph m_Routes;
		readonly NavigationSettings m_Settings;
		readonly VoxelPathfinder m_Finder;
		readonly WorkBudget m_CollectBudget;
		readonly List<Leg> m_Legs = new List<Leg>();

		int m_Leg;
		List<Vector3> m_Path;
		bool m_PathIsPartial;
		int m_Index;
		bool m_Searching;
		WorkBudget m_SearchBudget;
		bool m_HasCollectCenter;
		Vector3 m_CollectCenter;
		int m_Retries;
		Vector3 m_LastBlocked;
		bool m_HasLastBlocked;

		public Navigator(VoxelMap map, NavigationSettings settings, IVoxelRule rule, RouteGraph routes = null)
		{
			m_Map = map;
			m_Settings = settings;
			m_Rule = rule;
			m_Routes = routes;
			m_Finder = new VoxelPathfinder(map);
			m_CollectBudget = new WorkBudget(settings.FrameMilliseconds * 0.5);
		}

		public NavigatorState State { get; private set; }

		/// <summary>The point to head for. Valid while the state is <see cref="NavigatorState.Moving"/>.</summary>
		public Vector3 Target { get; private set; }

		/// <summary>How many searches were started so far.</summary>
		public int SearchCount { get; private set; }

		/// <summary>Whether the current destination is reached over a long-range route.</summary>
		public bool UsesLongRange { get; private set; }

		public void SetDestination(Vector3 position, Vector3 destination)
		{
			m_Legs.Clear();
			m_Leg = 0;
			m_Path = null;
			m_Searching = false;
			m_Retries = 0;
			UsesLongRange = false;
			List<Vector3> rail = null;
			if (m_Routes != null && m_Routes.PointCount > 0)
			{
				var entry = m_Routes.Nearest(position);
				var exit = m_Routes.Nearest(destination);
				if (entry != exit)
				{
					rail = m_Routes.Find(entry, exit, out _);
				}
			}

			if (rail != null)
			{
				UsesLongRange = true;
				m_Legs.Add(new Leg { Goal = rail[0] });
				m_Legs.Add(new Leg { Goal = rail[rail.Count - 1], Rail = rail });
			}

			m_Legs.Add(new Leg { Goal = destination });
			State = NavigatorState.Planning;
		}

		/// <summary>
		/// Says that the game could not move on from the position although the route led on. What was collected around
		/// the position is collected again. When that did not help and the report comes again from the same place, the
		/// route point that could not be reached is blocked.
		/// </summary>
		public void ReportBlocked(Vector3 position)
		{
			var onSearchedPath = m_Path != null && m_Legs[m_Leg].Rail == null;
			if (onSearchedPath && m_HasLastBlocked && (m_LastBlocked - position).sqrMagnitude < 1f)
			{
				m_Map.Block(m_Path[m_Index]);
			}
			else
			{
				m_Map.Forget(new Bounds(position, Vector3.one * m_Map.CellSize(0) * 0.5f));
			}

			m_HasLastBlocked = true;
			m_LastBlocked = position;
			m_HasCollectCenter = false;
			m_Path = null;
			m_Searching = false;
			if (State == NavigatorState.Moving)
			{
				State = NavigatorState.Planning;
			}
		}

		public void Update(Vector3 position)
		{
			Collect(position);
			if (State != NavigatorState.Planning && State != NavigatorState.Moving)
			{
				return;
			}

			var leg = m_Legs[m_Leg];
			if (leg.Rail != null)
			{
				if (m_Path == null)
				{
					m_Path = leg.Rail;
					m_PathIsPartial = false;
					m_Index = 0;
				}
			}
			else
			{
				Search(position, leg.Goal);
			}

			if (m_Path == null)
			{
				if (State != NavigatorState.NoRoute)
				{
					State = NavigatorState.Planning;
				}

				return;
			}

			var reach = m_Map.CellSize(m_Map.Depth) * 1.5f;
			var last = m_Path.Count - 1;
			// The position cuts corners, so it may pass a point at a distance and still be at one further on.
			for (var i = Mathf.Min(m_Index + LookAhead + 1, last); i >= m_Index; i--)
			{
				if (IsNear(position, m_Path[i], reach))
				{
					m_Index = Mathf.Min(i + 1, last);
					break;
				}
			}

			if (m_Index == last && IsNear(position, m_Path[last], reach))
			{
				m_Path = null;
				if (m_PathIsPartial)
				{
					State = NavigatorState.Planning;
					return;
				}

				m_Leg++;
				if (m_Leg == m_Legs.Count)
				{
					State = NavigatorState.Arrived;
					return;
				}

				State = NavigatorState.Planning;
				return;
			}

			Target = m_Path[Mathf.Min(m_Index + LookAhead, last)];
			State = NavigatorState.Moving;
		}

		void Collect(Vector3 position)
		{
			var range = m_Settings.CollectRange;
			if (!m_HasCollectCenter || Horizontal(position - m_CollectCenter).sqrMagnitude > range * range / 16f)
			{
				m_HasCollectCenter = true;
				m_CollectCenter = position;
				var size = new Vector3(range * 2f, m_Settings.CollectHeight * 2f, range * 2f);
				m_Map.Request(new Bounds(position, size), m_Map.Depth);
			}

			if (!m_Map.IsIdle)
			{
				m_Map.Step(m_CollectBudget);
			}
		}

		void Search(Vector3 position, Vector3 goal)
		{
			if (!m_Searching)
			{
				var needed = m_Path == null || (m_PathIsPartial && m_Path.Count - 1 - m_Index < ReplanAhead);
				if (!needed)
				{
					return;
				}

				// A route that is still being followed is carried on from its end. By the time the search is done the
				// position is no longer where it was when the search started.
				m_Finder.Begin(m_Path != null ? m_Path[m_Path.Count - 1] : position, goal, m_Rule);
				m_SearchBudget = new WorkBudget(m_Settings.FrameMilliseconds * 0.5, m_Settings.ForceAfterMilliseconds);
				m_Searching = true;
				SearchCount++;
			}

			if (!m_Finder.Continue(m_SearchBudget))
			{
				return;
			}

			m_Searching = false;
			var result = m_Finder.Result;
			if (result.Status == VoxelPathStatus.NoRoute)
			{
				// While the map around is still being collected, a missing route only means it is too early.
				if (!m_Map.IsIdle)
				{
					return;
				}

				m_Retries++;
				if (m_Path == null && m_Retries > RetriesBeforeNoRoute)
				{
					State = NavigatorState.NoRoute;
				}

				return;
			}

			m_Retries = 0;
			if (m_Path != null)
			{
				var joined = new List<Vector3>(m_Path.Count - m_Index + result.Points.Count);
				for (var i = m_Index; i < m_Path.Count; i++)
				{
					joined.Add(m_Path[i]);
				}

				for (var i = 1; i < result.Points.Count; i++)
				{
					joined.Add(result.Points[i]);
				}

				m_Path = joined;
			}
			else
			{
				m_Path = result.Points;
			}

			m_PathIsPartial = result.Status == VoxelPathStatus.Partial;
			m_Index = 0;
		}

		bool IsNear(Vector3 position, Vector3 point, float reach)
		{
			var offset = point - position;
			// A route point lies in the cell above what is stood on, so it is within a cell of the position when the
			// position is really there. More than that, and the point is on something above or below.
			var height = m_Map.CellSize(m_Map.Depth) * 2f;
			return Horizontal(offset).sqrMagnitude < reach * reach && Mathf.Abs(offset.y) < height;
		}

		static Vector3 Horizontal(Vector3 vector)
		{
			vector.y = 0f;
			return vector;
		}
	}
}
