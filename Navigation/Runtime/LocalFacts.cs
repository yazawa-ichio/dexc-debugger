using UnityEngine;

namespace Dexc.Navigation
{
	/// <summary>What physics says about one direction from where the character stands. Nothing here depends on the game.</summary>
	public struct LocalFacts
	{
		/// <summary>The horizontal direction that was looked at.</summary>
		public Vector3 Direction;

		/// <summary>How far the body can go before something higher than a step is in the way, up to the distance looked at.</summary>
		public float BlockDistance;

		/// <summary>The distance that was looked at.</summary>
		public float Look;

		/// <summary>Whether there is ground at the end of that distance, within a step up and the deepest drop down.</summary>
		public bool HasGround;

		/// <summary>How much higher that ground is than the feet. Negative when lower.</summary>
		public float GroundDelta;

		/// <summary>When the ground ahead is missing: how far away ground at about the same height starts again, or 0.</summary>
		public float LandingDistance;

		/// <summary>When something is in the way: how high its top is above the feet, or 0 when no top was found.</summary>
		public float LedgeHeight;

		public bool IsBlocked => BlockDistance < Look - 0.01f;
	}
}
