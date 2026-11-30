using Dexc.Navigation;

namespace DexcDebugger.Samples.NavigationDemo
{
	/// <summary>Jumps to ground that starts again within a distance when the ground ahead is missing.</summary>
	public sealed class JumpGapKind : IMoveKind
	{
		public const string KindName = "Jump";

		readonly float m_MaxDistance;

		public JumpGapKind(float maxDistance)
		{
			m_MaxDistance = maxDistance;
		}

		public string Name => KindName;

		public bool Offer(in LocalFacts facts, MoveAbility ability, out float penalty)
		{
			penalty = 0.2f;
			return !facts.HasGround && !facts.IsBlocked && facts.LandingDistance > 0f && facts.LandingDistance <= m_MaxDistance;
		}
	}

	/// <summary>Climbs onto something in the way when its top is within reach.</summary>
	public sealed class ClimbLedgeKind : IMoveKind
	{
		public const string KindName = "Climb";

		readonly float m_MaxHeight;

		public ClimbLedgeKind(float maxHeight)
		{
			m_MaxHeight = maxHeight;
		}

		public string Name => KindName;

		public bool Offer(in LocalFacts facts, MoveAbility ability, out float penalty)
		{
			penalty = 0.3f;
			return facts.IsBlocked && facts.BlockDistance < ability.Radius * 2f && facts.LedgeHeight > ability.StepHeight && facts.LedgeHeight <= m_MaxHeight;
		}
	}
}
