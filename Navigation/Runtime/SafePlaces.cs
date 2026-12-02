using System.Collections.Generic;
using UnityEngine;

namespace Dexc.Navigation
{
	/// <summary>
	/// The places of a map that are out of danger for a whole stretch of time, and the nearest of them that can be
	/// walked to without meeting danger. What is dangerous is the project's to say. It lists the places that can be
	/// stood on, asks about each over the time, and searches the way to the ones it tries.
	/// </summary>
	public sealed class SafePlaces
	{
		readonly VoxelMap m_Map;
		readonly VoxelPathfinder m_Finder;
		readonly WalkCheck m_Check;
		readonly float m_StepSeconds;
		readonly WorkBudget m_Whole = new WorkBudget(double.PositiveInfinity);
		readonly List<Vector3> m_Listed = new List<Vector3>();
		readonly List<Vector3> m_Safe = new List<Vector3>();
		readonly List<Vector3> m_Left = new List<Vector3>();
		int m_Judged;

		/// <param name="stepSeconds">How far apart in time the moments are that are asked about.</param>
		public SafePlaces(VoxelMap map, float stepSeconds = 0.05f)
		{
			m_Map = map;
			m_Finder = new VoxelPathfinder(map);
			m_Check = new WalkCheck(stepSeconds);
			m_StepSeconds = stepSeconds;
		}

		/// <summary>How many places were found to be out of danger so far.</summary>
		public int Count => m_Safe.Count;

		/// <summary>Whether every listed place was asked about.</summary>
		public bool IsJudged => m_Judged == m_Listed.Count;

		/// <summary>
		/// Lists the places that can be stood on around a point, at its height, the spacing apart. What was listed and
		/// found before is dropped. The map around must be collected by then.
		/// </summary>
		public void List(Vector3 centre, float range, float spacing = 1f)
		{
			m_Listed.Clear();
			m_Safe.Clear();
			m_Judged = 0;
			var count = Mathf.FloorToInt(range / spacing);
			for (var x = -count; x <= count; x++)
			{
				for (var z = -count; z <= count; z++)
				{
					var cell = m_Map.CellAt(centre + new Vector3(x * spacing, 0f, z * spacing), m_Map.Depth);
					if (m_Map.ValueAt(cell) == VoxelSurveyor.Passable)
					{
						m_Listed.Add(m_Map.CellCenter(cell, m_Map.Depth));
					}
				}
			}
		}

		/// <summary>
		/// Asks about some more of the listed places and keeps those in danger at no moment of the time. The time is
		/// taken from now on, so it should cover whatever comes round again.
		/// </summary>
		/// <param name="most">How many places are asked about in this call.</param>
		public void Judge(ITimedDanger danger, float seconds, int most)
		{
			var steps = Mathf.RoundToInt(seconds / m_StepSeconds);
			for (var count = 0; count < most && m_Judged < m_Listed.Count; count++, m_Judged++)
			{
				var place = m_Listed[m_Judged];
				var isSafe = true;
				for (var step = 0; step < steps && isSafe; step++)
				{
					isSafe = !danger.IsDangerous(place, step * m_StepSeconds);
				}

				if (isSafe)
				{
					m_Safe.Add(place);
				}
			}
		}

		/// <summary>
		/// The nearest of the safe places that can be walked to without meeting danger. The walk must stay clear both
		/// begun now and begun the delay later. Only the nearest few, in a straight line, are tried.
		/// </summary>
		/// <param name="tries">How many places a way is searched to at most.</param>
		public bool Nearest(Vector3 from, float speed, float delay, ITimedDanger danger, int tries, out Vector3 place)
		{
			m_Left.Clear();
			m_Left.AddRange(m_Safe);
			for (var tried = 0; tried < tries && m_Left.Count > 0; tried++)
			{
				var best = 0;
				for (var index = 1; index < m_Left.Count; index++)
				{
					if ((m_Left[index] - from).sqrMagnitude < (m_Left[best] - from).sqrMagnitude)
					{
						best = index;
					}
				}

				place = m_Left[best];
				m_Left.RemoveAt(best);
				m_Finder.Begin(from, place);
				m_Finder.Continue(m_Whole);
				if (m_Finder.Result.Status != VoxelPathStatus.Found)
				{
					continue;
				}

				var way = m_Finder.Result.Points;
				if (m_Check.IsClear(way, speed, 0f, danger) && m_Check.IsClear(way, speed, delay, danger))
				{
					return true;
				}
			}

			place = default;
			return false;
		}
	}
}
