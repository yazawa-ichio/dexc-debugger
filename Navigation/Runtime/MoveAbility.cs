namespace Dexc.Navigation
{
	/// <summary>The size of the character and what it can do on foot. The application sets the values.</summary>
	public sealed class MoveAbility
	{
		public float Radius = 0.3f;

		public float Height = 1.8f;

		/// <summary>The highest step it walks up without a special move.</summary>
		public float StepHeight = 0.4f;

		/// <summary>The deepest drop it walks off.</summary>
		public float MaxDrop = 1f;

		/// <summary>How far ahead a direction is judged.</summary>
		public float Look = 1.2f;

		/// <summary>How far ahead ground is looked for once the ground ahead is missing.</summary>
		public float ProbeRange = 4f;
	}
}
