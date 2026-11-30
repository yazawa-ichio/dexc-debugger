using Dexc.Navigation;
using UnityEngine;

namespace DexcDebugger.Samples.NavigationDemo
{
	/// <summary>
	/// Stands in for a game's character: it carries out the decisions of a <see cref="NearMover"/>. A real game would
	/// turn a decision into input here. It is moved by physics queries alone, so it runs the same without Play Mode.
	/// </summary>
	public sealed class DemoWalker
	{
		const float Skin = 0.02f;
		const float FallSpeed = 10f;

		readonly MoveAbility m_Ability;
		readonly float m_Speed;
		bool m_Hopping;
		bool m_Falling;
		Vector3 m_HopFrom;
		Vector3 m_HopTo;
		float m_HopTime;
		float m_HopDuration;

		public DemoWalker(MoveAbility ability, float speed, Vector3 position)
		{
			m_Ability = ability;
			m_Speed = speed;
			Position = position;
		}

		/// <summary>Where the feet are.</summary>
		public Vector3 Position { get; private set; }

		public float Travelled { get; private set; }

		/// <summary>How many times it lost the ground under its feet.</summary>
		public int Falls { get; private set; }

		public int Jumps { get; private set; }

		public int Climbs { get; private set; }

		public void Step(MoveDecision decision, float deltaTime)
		{
			var before = Position;
			if (m_Hopping)
			{
				Hop(deltaTime);
			}
			else if (decision.Kind == NearMover.Walk)
			{
				WalkStep(decision.Direction, deltaTime);
			}
			else if (decision.Kind == JumpGapKind.KindName)
			{
				Jumps++;
				BeginHop(Position + decision.Direction * (decision.Facts.LandingDistance + m_Ability.Radius));
			}
			else if (decision.Kind == ClimbLedgeKind.KindName)
			{
				Climbs++;
				BeginHop(Position + decision.Direction * (decision.Facts.BlockDistance + m_Ability.Radius * 2f) + Vector3.up * decision.Facts.LedgeHeight);
			}
			else
			{
				Settle(deltaTime);
			}

			var moved = Position - before;
			moved.y = 0f;
			Travelled += moved.magnitude;
		}

		void WalkStep(Vector3 direction, float deltaTime)
		{
			var radius = m_Ability.Radius;
			var distance = m_Speed * deltaTime;
			var bottom = Position + Vector3.up * (m_Ability.StepHeight + radius);
			var top = Position + Vector3.up * Mathf.Max(m_Ability.Height - radius, m_Ability.StepHeight + radius);
			if (Physics.CapsuleCast(bottom, top, radius * 0.9f, direction, out var hit, distance + Skin, ~0, QueryTriggerInteraction.Ignore))
			{
				distance = Mathf.Max(hit.distance - Skin, 0f);
			}

			Position += direction * distance;
			Settle(deltaTime);
		}

		// Puts the feet on the ground under them, or lets them fall when there is none within reach.
		void Settle(float deltaTime)
		{
			var from = Position + Vector3.up * (m_Ability.StepHeight + 0.05f);
			var reach = m_Ability.StepHeight + m_Ability.MaxDrop + 0.15f;
			if (Physics.Raycast(from, Vector3.down, out var ground, reach, ~0, QueryTriggerInteraction.Ignore))
			{
				Position = new Vector3(Position.x, ground.point.y, Position.z);
				m_Falling = false;
				return;
			}

			if (!m_Falling)
			{
				m_Falling = true;
				Falls++;
			}

			Position += Vector3.down * (FallSpeed * deltaTime);
		}

		void BeginHop(Vector3 to)
		{
			m_Hopping = true;
			m_HopFrom = Position;
			m_HopTo = to;
			m_HopTime = 0f;
			m_HopDuration = Mathf.Max((to - Position).magnitude / m_Speed, 0.2f);
		}

		void Hop(float deltaTime)
		{
			m_HopTime += deltaTime;
			var t = Mathf.Clamp01(m_HopTime / m_HopDuration);
			Position = Vector3.Lerp(m_HopFrom, m_HopTo, t) + Vector3.up * (Mathf.Sin(t * Mathf.PI) * 0.5f);
			if (t >= 1f)
			{
				m_Hopping = false;
				Settle(deltaTime);
			}
		}
	}
}
