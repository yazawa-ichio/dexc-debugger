using System.Collections.Generic;
using UnityEngine;

namespace Dexc.Navigation
{
	/// <summary>
	/// Decides, from physics queries around the character, which way to move right now and by which kind of move. It
	/// looks at a ring of directions, works out the facts of each, lets walking and the application's moves say which of
	/// them they can take, and picks the one that serves the intent best. It keeps nothing about the world.
	/// </summary>
	public sealed class NearMover
	{
		public const string Walk = "Walk";

		const int Directions = 16;
		const float StuckSeconds = 1f;
		const float StuckDistance = 0.3f;
		const float Tolerance = 0.25f;

		readonly MoveAbility m_Ability;
		readonly int m_LayerMask;
		readonly List<IMoveKind> m_Kinds = new List<IMoveKind>();
		Vector3 m_LastDirection;
		Vector3 m_StuckOrigin;
		float m_StuckTime;
		float m_StuckFarthest;

		public NearMover(MoveAbility ability, int layerMask = ~0)
		{
			m_Ability = ability;
			m_LayerMask = layerMask;
		}

		/// <summary>How many physics queries were made so far.</summary>
		public long QueryCount { get; private set; }

		/// <summary>Adds a move of the application's. Moves added earlier are asked first.</summary>
		public void Add(IMoveKind kind)
		{
			m_Kinds.Add(kind);
		}

		/// <summary>Decides the move for now. The position is where the feet are.</summary>
		public MoveDecision Decide(Vector3 position, MoveIntent intent, float deltaTime)
		{
			var wanted = Wanted(position, intent, out var reach);
			if (wanted == Vector3.zero)
			{
				m_StuckTime = 0f;
				m_StuckFarthest = 0f;
				m_StuckOrigin = position;
				return default;
			}

			var decision = default(MoveDecision);
			var best = float.NegativeInfinity;
			var look = Mathf.Min(m_Ability.Look, Mathf.Max(reach, m_Ability.Radius));

			// Most of the time the wanted direction is clear, and nothing else needs to be looked at.
			var straight = Probe(position, wanted, look);
			var straightScore = Score(straight, wanted, out var kind);
			if (straightScore > 0.99f)
			{
				decision = new MoveDecision
				{
					Direction = wanted,
					Kind = kind,
					Facts = straight,
				};
			}
			else
			{
				Consider(straight, straightScore, kind, ref decision, ref best);
				for (var i = 0; i < Directions; i++)
				{
					var angle = i * (360f / Directions);
					var direction = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
					if (Vector3.Dot(direction, wanted) < -0.3f)
					{
						continue;
					}

					var facts = Probe(position, direction, look);
					var score = Score(facts, wanted, out kind);
					Consider(facts, score, kind, ref decision, ref best);
				}
			}

			m_LastDirection = decision.Direction;
			// How far it got from where the time started, not where it is at the end: going out and coming back the
			// same way is not being stuck.
			m_StuckFarthest = Mathf.Max(m_StuckFarthest, (position - m_StuckOrigin).magnitude);
			m_StuckTime += deltaTime;
			if (m_StuckTime >= StuckSeconds)
			{
				decision.IsStuck = m_StuckFarthest < StuckDistance;
				m_StuckTime = 0f;
				m_StuckFarthest = 0f;
				m_StuckOrigin = position;
			}

			return decision;
		}

		void Consider(in LocalFacts facts, float score, string kind, ref MoveDecision decision, ref float best)
		{
			if (kind == null)
			{
				return;
			}

			// Staying with the direction of the last decision keeps the character from wavering between two sides.
			if (Vector3.Dot(facts.Direction, m_LastDirection) > 0.9f)
			{
				score += 0.1f;
			}

			if (score > best)
			{
				best = score;
				decision = new MoveDecision
				{
					Direction = facts.Direction,
					Kind = kind,
					Facts = facts,
				};
			}
		}

		// How well a direction serves the wanted one, and the kind of move that takes it. Kind is null when none can.
		float Score(in LocalFacts facts, Vector3 wanted, out string kind)
		{
			var alignment = Vector3.Dot(facts.Direction, wanted);
			var room = facts.BlockDistance / facts.Look;
			if (facts.HasGround && facts.BlockDistance > m_Ability.Radius * 0.5f)
			{
				kind = Walk;
				return alignment - (1f - room);
			}

			for (var i = 0; i < m_Kinds.Count; i++)
			{
				if (m_Kinds[i].Offer(facts, m_Ability, out var penalty))
				{
					kind = m_Kinds[i].Name;
					return alignment - penalty;
				}
			}

			kind = null;
			return float.NegativeInfinity;
		}

		// The horizontal direction the intent asks for, or zero when it asks to stay. Reach is how far there is to go.
		Vector3 Wanted(Vector3 position, MoveIntent intent, out float reach)
		{
			var offset = intent.Point - position;
			offset.y = 0f;
			var distance = offset.magnitude;
			reach = float.MaxValue;
			if (!intent.HasSubject)
			{
				reach = distance;
				return distance < 0.05f ? Vector3.zero : offset / distance;
			}

			if (distance < 0.001f)
			{
				return Vector3.zero;
			}

			var toward = offset / distance;
			var error = distance - intent.Distance;
			switch (intent.Stance)
			{
				case MoveStance.Approach:
					reach = error;
					return error > Tolerance ? toward : Vector3.zero;
				case MoveStance.Retreat:
					reach = -error;
					return error < -Tolerance ? -toward : Vector3.zero;
				case MoveStance.Keep:
					reach = Mathf.Abs(error);
					if (Mathf.Abs(error) <= Tolerance)
					{
						return Vector3.zero;
					}

					return error > 0f ? toward : -toward;
				default:
					var tangent = new Vector3(-toward.z, 0f, toward.x);
					return (tangent + toward * Mathf.Clamp(error, -1f, 1f)).normalized;
			}
		}

		LocalFacts Probe(Vector3 position, Vector3 direction, float look)
		{
			var ability = m_Ability;
			var radius = ability.Radius;
			var facts = new LocalFacts
			{
				Direction = direction,
				Look = look,
				BlockDistance = look,
			};
			var bottom = position + Vector3.up * (ability.StepHeight + radius);
			var top = position + Vector3.up * Mathf.Max(ability.Height - radius, ability.StepHeight + radius);
			QueryCount++;
			if (
				Physics.CapsuleCast(
					bottom,
					top,
					radius * 0.9f,
					direction,
					out var blocked,
					look,
					m_LayerMask,
					QueryTriggerInteraction.Ignore
				)
			)
			{
				facts.BlockDistance = blocked.distance;
			}

			var ahead = position + direction * facts.BlockDistance;
			var above = Vector3.up * (ability.StepHeight + 0.05f);
			QueryCount++;
			if (
				Physics.Raycast(
					ahead + above,
					Vector3.down,
					out var ground,
					ability.StepHeight * 2f + ability.MaxDrop + 0.1f,
					m_LayerMask,
					QueryTriggerInteraction.Ignore
				)
			)
			{
				var delta = ground.point.y - position.y;
				if (delta >= -ability.MaxDrop - 0.01f)
				{
					facts.HasGround = true;
					facts.GroundDelta = delta;
				}
			}

			if (!facts.HasGround)
			{
				for (var distance = facts.BlockDistance + radius; distance <= ability.ProbeRange; distance += radius)
				{
					QueryCount++;
					if (
						Physics.Raycast(
							position + direction * distance + above,
							Vector3.down,
							ability.StepHeight * 2f + 0.1f,
							m_LayerMask,
							QueryTriggerInteraction.Ignore
						)
					)
					{
						facts.LandingDistance = distance;
						break;
					}
				}
			}

			if (facts.IsBlocked)
			{
				var over = position + direction * (facts.BlockDistance + radius * 2f) + Vector3.up * (ability.Height * 2f);
				QueryCount++;
				if (Physics.Raycast(over, Vector3.down, out var ledge, ability.Height * 2f, m_LayerMask, QueryTriggerInteraction.Ignore))
				{
					facts.LedgeHeight = Mathf.Max(ledge.point.y - position.y, 0f);
				}
			}

			return facts;
		}
	}
}
