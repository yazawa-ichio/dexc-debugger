using System.Collections.Generic;
using UnityEngine;

namespace Dexc.Navigation
{
	/// <summary>
	/// Long-range routes the project sets up: points, the links between them, and for each link the points its curve
	/// goes through. Nothing here is found by looking at the world.
	/// </summary>
	public sealed class RouteGraph
	{
		sealed class Link
		{
			public int From;
			public int To;
			public Vector3[] Shape;
			public float Length;
		}

		readonly List<Vector3> m_Points = new List<Vector3>();
		readonly List<Link> m_Links = new List<Link>();

		public int AddPoint(Vector3 position)
		{
			m_Points.Add(position);
			return m_Points.Count - 1;
		}

		/// <summary>Links two points both ways. The curve goes through the control points; without any it is straight.</summary>
		public void AddLink(int from, int to, params Vector3[] controls)
		{
			var knots = new List<Vector3> { m_Points[from] };
			knots.AddRange(controls);
			knots.Add(m_Points[to]);
			var shape = Sample(knots, 8);
			var length = 0f;
			for (var i = 1; i < shape.Length; i++)
			{
				length += Vector3.Distance(shape[i - 1], shape[i]);
			}

			m_Links.Add(
				new Link
				{
					From = from,
					To = to,
					Shape = shape,
					Length = length,
				}
			);
		}

		public int PointCount => m_Points.Count;

		/// <summary>The point nearest to a position, or -1 when there are none.</summary>
		public int Nearest(Vector3 position)
		{
			var best = -1;
			var bestDistance = float.MaxValue;
			for (var i = 0; i < m_Points.Count; i++)
			{
				var distance = (m_Points[i] - position).sqrMagnitude;
				if (distance < bestDistance)
				{
					bestDistance = distance;
					best = i;
				}
			}

			return best;
		}

		public Vector3 Point(int index) => m_Points[index];

		/// <summary>The shortest route between two points as a line of positions, or null when they are not linked.</summary>
		public List<Vector3> Find(int from, int to, out float length)
		{
			var count = m_Points.Count;
			var cost = new float[count];
			var via = new int[count];
			var done = new bool[count];
			for (var i = 0; i < count; i++)
			{
				cost[i] = float.MaxValue;
				via[i] = -1;
			}

			cost[from] = 0f;
			while (true)
			{
				var current = -1;
				for (var i = 0; i < count; i++)
				{
					if (!done[i] && cost[i] < float.MaxValue && (current < 0 || cost[i] < cost[current]))
					{
						current = i;
					}
				}

				if (current < 0 || current == to)
				{
					break;
				}

				done[current] = true;
				for (var i = 0; i < m_Links.Count; i++)
				{
					var link = m_Links[i];
					if (link.From != current && link.To != current)
					{
						continue;
					}

					var other = link.From == current ? link.To : link.From;
					if (cost[current] + link.Length < cost[other])
					{
						cost[other] = cost[current] + link.Length;
						via[other] = i;
					}
				}
			}

			length = cost[to];
			if (cost[to] == float.MaxValue)
			{
				return null;
			}

			var parts = new List<Link>();
			var node = to;
			while (node != from)
			{
				var link = m_Links[via[node]];
				parts.Add(link);
				node = link.From == node ? link.To : link.From;
			}

			parts.Reverse();
			var line = new List<Vector3> { m_Points[from] };
			node = from;
			foreach (var link in parts)
			{
				var forward = link.From == node;
				for (var i = 1; i < link.Shape.Length; i++)
				{
					line.Add(forward ? link.Shape[i] : link.Shape[link.Shape.Length - 1 - i]);
				}

				node = forward ? link.To : link.From;
			}

			return line;
		}

		static Vector3[] Sample(List<Vector3> knots, int perSegment)
		{
			if (knots.Count == 2)
			{
				return new[] { knots[0], knots[1] };
			}

			var result = new List<Vector3> { knots[0] };
			for (var i = 0; i < knots.Count - 1; i++)
			{
				var p0 = knots[Mathf.Max(i - 1, 0)];
				var p1 = knots[i];
				var p2 = knots[i + 1];
				var p3 = knots[Mathf.Min(i + 2, knots.Count - 1)];
				for (var step = 1; step <= perSegment; step++)
				{
					var t = step / (float)perSegment;
					result.Add(CatmullRom(p0, p1, p2, p3, t));
				}
			}

			return result.ToArray();
		}

		static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
		{
			var t2 = t * t;
			var t3 = t2 * t;
			return 0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (3f * p1 - p0 - 3f * p2 + p3) * t3);
		}
	}
}
