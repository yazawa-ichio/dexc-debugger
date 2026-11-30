using UnityEngine;

namespace Dexc.Navigation
{
	public enum MoveStance
	{
		/// <summary>Get to the distance and stop.</summary>
		Approach,

		/// <summary>Stay at the distance: come closer when further, back off when nearer.</summary>
		Keep,

		/// <summary>Go round the subject at the distance.</summary>
		Circle,

		/// <summary>Get away to the distance and stop.</summary>
		Retreat,
	}

	/// <summary>
	/// What a <see cref="NearMover"/> is asked to do: head for a point, or take a place relative to a subject. A route
	/// supplies the first; whatever decides how to fight supplies the second.
	/// </summary>
	public struct MoveIntent
	{
		public bool HasSubject;

		/// <summary>The point to head for, or the position of the subject.</summary>
		public Vector3 Point;

		public float Distance;

		public MoveStance Stance;

		public static MoveIntent Toward(Vector3 point)
		{
			return new MoveIntent { Point = point };
		}

		public static MoveIntent Around(Vector3 subject, float distance, MoveStance stance)
		{
			return new MoveIntent
			{
				HasSubject = true,
				Point = subject,
				Distance = distance,
				Stance = stance,
			};
		}
	}
}
