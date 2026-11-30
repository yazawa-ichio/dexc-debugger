using UnityEngine;

namespace Dexc.Navigation
{
	/// <summary>What a <see cref="NearMover"/> decided for now. Turning it into input is up to the application.</summary>
	public struct MoveDecision
	{
		/// <summary>The horizontal direction to move in, or zero to stay.</summary>
		public Vector3 Direction;

		/// <summary><see cref="NearMover.Walk"/>, or the name of the <see cref="IMoveKind"/> to make. Null when staying.</summary>
		public string Kind;

		/// <summary>What was found in that direction.</summary>
		public LocalFacts Facts;

		/// <summary>Set once when the character was meant to move and has not got anywhere for a while.</summary>
		public bool IsStuck;
	}
}
