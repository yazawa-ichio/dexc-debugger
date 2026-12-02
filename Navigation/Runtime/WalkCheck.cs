using System.Collections.Generic;
using UnityEngine;

namespace Dexc.Navigation
{
	/// <summary>
	/// Says whether a place is dangerous at a time to come. The project writes it from what its game knows: who looks
	/// where, what falls when. It answers that a place is dangerous for a time it knows nothing about.
	/// </summary>
	public interface ITimedDanger
	{
		/// <param name="point">A point of a way, at the height the way's points have.</param>
		/// <param name="seconds">How long from now.</param>
		bool IsDangerous(Vector3 point, float seconds);
	}

	/// <summary>
	/// Walks a way ahead of time and says whether it stays out of danger. The way is a list of points as a search or a
	/// navigator hands them out. What is dangerous is the project's to say; putting the walk and the times together is
	/// done here.
	/// </summary>
	public sealed class WalkCheck
	{
		readonly float m_StepSeconds;

		/// <param name="stepSeconds">How far apart in time the moments are that are looked at.</param>
		public WalkCheck(float stepSeconds = 0.05f)
		{
			m_StepSeconds = stepSeconds;
		}

		/// <summary>
		/// Whether a walk along the points is in danger at no moment. The walk waits at the first point for the delay,
		/// then goes at the speed from point to point. Where it ends must be out of danger at the moment it gets there.
		/// </summary>
		public bool IsClear(List<Vector3> points, float speed, float delay, ITimedDanger danger)
		{
			if (points.Count == 0)
			{
				return true;
			}

			var step = Mathf.RoundToInt(delay / m_StepSeconds);
			for (var early = 0; early < step; early++)
			{
				if (danger.IsDangerous(points[0], early * m_StepSeconds))
				{
					return false;
				}
			}

			var pace = speed * m_StepSeconds;
			for (var index = 1; index < points.Count; index++)
			{
				var from = points[index - 1];
				var to = points[index];
				var length = (to - from).magnitude;
				for (var done = 0f; done < length; done += pace, step++)
				{
					if (danger.IsDangerous(Vector3.Lerp(from, to, done / length), step * m_StepSeconds))
					{
						return false;
					}
				}
			}

			return !danger.IsDangerous(points[points.Count - 1], step * m_StepSeconds);
		}
	}
}
