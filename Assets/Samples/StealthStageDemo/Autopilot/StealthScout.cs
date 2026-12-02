using System.Collections.Generic;
using Dexc.Navigation;
using UnityEngine;

namespace DexcDebugger.Samples.StealthStageDemo.Autopilot
{
	/// <summary>
	/// Says where the player can walk in a stage, for the map of Dexc Navigation. A cell can be passed when there is
	/// floor right under it and a box of the player's size touches nothing. The player and the guards move, so they are
	/// left out: a map holds what stands still.
	/// </summary>
	public sealed class StealthSurveyor : VoxelSurveyor
	{
		private const float Radius = 0.5f;
		private const float Height = 2f;
		private const float Step = 0.4f;

		private readonly RaycastHit[] m_Hits = new RaycastHit[8];
		private readonly Collider[] m_Touched = new Collider[8];

		/// <summary>Whether the collider belongs to something that walks about.</summary>
		public static bool IsMover(Collider collider) => collider is CharacterController || collider.GetComponent<StealthGuardController>() != null;

		public override void Ask(VoxelMap map, Vector3Int block)
		{
			var values = new byte[VoxelMap.BlockCells];
			var size = map.CellSize(map.Depth);
			var blockLevel = map.Depth - VoxelMap.BlockShift;
			// Nothing in the block and nothing under it: no cell of it has floor. A new array is all zero, so it is filled.
			var isAir = map.StateAt(block, blockLevel) == VoxelState.Free && map.StateAt(block + Vector3Int.down, blockLevel) == VoxelState.Free;
			for (var index = 0; index < values.Length; index++)
				values[index] = isAir ? Impassable : Judge(map.CellCenter(VoxelMap.CellInBlock(block, index), map.Depth), size);
			map.Answer(block, values);
		}

		private byte Judge(Vector3 centre, float size)
		{
			var count = Physics.RaycastNonAlloc(centre, Vector3.down, m_Hits, size, ~0, QueryTriggerInteraction.Ignore);
			var hasFloor = false;
			for (var index = 0; index < count; index++)
				hasFloor |= !IsMover(m_Hits[index].collider);
			if (!hasFloor)
				return Impassable;
			var bottom = centre.y - size * 0.5f;
			var body = new Vector3(centre.x, bottom + (Step + Height) * 0.5f, centre.z);
			count = Physics.OverlapBoxNonAlloc(body, new Vector3(Radius, (Height - Step) * 0.5f, Radius), m_Touched, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
			for (var index = 0; index < count; index++)
			{
				if (!IsMover(m_Touched[index]))
					return Impassable;
			}

			return Passable;
		}
	}

	/// <summary>
	/// Where the guards will be and what they will see, for some seconds from now. A guard walks its round at a steady
	/// pace and looks where it walks, so this is worked out from the game's own values: the round, the pace, the angle
	/// and the distance of its sight. It looks a little further and wider than the game does.
	/// </summary>
	public sealed class StealthWatch
	{
		/// <summary>How far ahead it looks. Longer than a guard takes for its round, so a place unseen for this long is never seen.</summary>
		public const float Horizon = 10f;

		private const float StepSeconds = 0.05f;
		private const int Steps = 200;
		private const float CautiousDistance = 0.7f;
		private const float CautiousAngle = 10f;
		private const float CloseDistance = 0.25f;
		private const float CloseAngle = 3f;
		private const float EyeHeight = 0.45f;

		private readonly RaycastHit[] m_Hits = new RaycastHit[8];
		private Vector3[] m_Positions = new Vector3[0];
		private Vector3[] m_Forwards = new Vector3[0];
		private int m_Guards;
		private float m_Distance;
		private float m_HalfAngle;
		private float m_ExtraDistance = CautiousDistance;
		private float m_ExtraAngle = CautiousAngle;

		/// <summary>Works out the guards' rounds from where they are now.</summary>
		public void Predict(StealthStageDemoController game)
		{
			m_Guards = game.Guards.Count;
			m_Distance = game.DetectionDistance;
			m_HalfAngle = game.FieldOfView * 0.5f;
			if (m_Positions.Length < m_Guards * Steps)
			{
				m_Positions = new Vector3[m_Guards * Steps];
				m_Forwards = new Vector3[m_Guards * Steps];
			}

			var pace = game.GuardMoveSpeed * StepSeconds;
			for (var guard = 0; guard < m_Guards; guard++)
			{
				var source = game.Guards[guard];
				var route = source.PatrolRoute;
				var index = source.PatrolIndex;
				var position = source.transform.position;
				var forward = source.transform.forward;
				for (var step = 0; step < Steps; step++)
				{
					m_Positions[guard * Steps + step] = position;
					m_Forwards[guard * Steps + step] = forward;
					// The same walk as the guard's own: turn at a point of the round, otherwise go on to the next one.
					for (var turn = 0; turn < route.Length; turn++)
					{
						var offset = route[index] - position;
						offset.y = 0f;
						if (offset.sqrMagnitude >= 0.04f)
						{
							forward = offset.normalized;
							position += forward * Mathf.Min(offset.magnitude, pace);
							break;
						}

						index = (index + 1) % route.Length;
						var next = route[index] - position;
						next.y = 0f;
						if (next.sqrMagnitude > 0.0001f)
							forward = next.normalized;
					}
				}
			}
		}

		/// <summary>How many seconds from now the place is first seen, or infinity when it is not seen at all.</summary>
		/// <param name="centre">Where the middle of the player would be.</param>
		public float SeenAfter(Vector3 centre)
		{
			for (var step = 0; step < Steps; step++)
			{
				if (IsSeen(step, centre))
					return step * StepSeconds;
			}

			return float.PositiveInfinity;
		}

		/// <summary>Whether a walk along the points, begun after the delay, is seen at no moment. A walk longer than the horizon is not clear.</summary>
		/// <param name="closely">
		/// How much further and wider than the game the guards are taken to see. Not closely: by enough to begin a walk
		/// on. Closely: by little, for a walk that is under way and should not be given up over nothing.
		/// </param>
		public bool IsWalkClear(List<Vector3> points, float height, float speed, float delay, bool closely)
		{
			m_ExtraDistance = closely ? CloseDistance : CautiousDistance;
			m_ExtraAngle = closely ? CloseAngle : CautiousAngle;
			var isClear = IsWalkUnseen(points, height, speed, delay);
			m_ExtraDistance = CautiousDistance;
			m_ExtraAngle = CautiousAngle;
			return isClear;
		}

		private bool IsWalkUnseen(List<Vector3> points, float height, float speed, float delay)
		{
			var step = Mathf.RoundToInt(delay / StepSeconds);
			for (var early = 0; early < step; early++)
			{
				if (IsSeen(early, At(points[0], height)))
					return false;
			}

			var pace = speed * StepSeconds;
			for (var index = 1; index < points.Count; index++)
			{
				var from = At(points[index - 1], height);
				var to = At(points[index], height);
				var length = (to - from).magnitude;
				for (var done = 0f; done < length; done += pace, step++)
				{
					if (step >= Steps || IsSeen(step, Vector3.Lerp(from, to, done / length)))
						return false;
				}
			}

			return step < Steps && !IsSeen(step, At(points[points.Count - 1], height));
		}

		private static Vector3 At(Vector3 point, float height) => new Vector3(point.x, height, point.z);

		private bool IsSeen(int step, Vector3 centre)
		{
			for (var guard = 0; guard < m_Guards; guard++)
			{
				var position = m_Positions[guard * Steps + step];
				var offset = centre - position;
				offset.y = 0f;
				var distance = m_Distance + m_ExtraDistance;
				if (offset.sqrMagnitude > distance * distance)
					continue;
				if (offset.sqrMagnitude > 0.0001f && Vector3.Angle(m_Forwards[guard * Steps + step], offset) > m_HalfAngle + m_ExtraAngle)
					continue;
				if (!IsHidden(position + Vector3.up * EyeHeight, centre + Vector3.up * EyeHeight))
					return true;
			}

			return false;
		}

		/// <summary>Whether something that stands still is between the two points. Neither end is where a guard or the player is now, so those are left out.</summary>
		private bool IsHidden(Vector3 from, Vector3 to)
		{
			var offset = to - from;
			var count = Physics.RaycastNonAlloc(from, offset.normalized, m_Hits, offset.magnitude, ~0, QueryTriggerInteraction.Ignore);
			for (var index = 0; index < count; index++)
			{
				if (!StealthSurveyor.IsMover(m_Hits[index].collider))
					return true;
			}

			return false;
		}
	}

	/// <summary>
	/// What the autopilot knows about the stage it is in: where the player can walk, the way to a place, what the guards
	/// will see, and where to hide. Parts of Dexc Tactics read it as facts and ask it for the way. It decides nothing
	/// about what to do.
	/// </summary>
	public sealed class StealthScout
	{
		private const float FeetAbove = 0.05f;
		private const float StartDelay = 0.4f;
		private const int CoversAFrame = 24;
		private const int CoversTried = 12;

		private readonly NavigationSettings m_Settings = new NavigationSettings { CollectRange = 20f, CollectHeight = 2f, FrameMilliseconds = 8.0 };
		private readonly MoveAbility m_Ability = new MoveAbility { Radius = 0.42f, Height = 2f };
		private readonly StealthWatch m_Watch = new StealthWatch();
		private readonly WorkBudget m_Whole = new WorkBudget(double.PositiveInfinity);
		private readonly List<Vector3> m_Candidates = new List<Vector3>();
		private readonly List<Vector3> m_Covers = new List<Vector3>();
		private readonly List<Vector3> m_Nearest = new List<Vector3>();

		private StealthStageDemoController m_Game;
		private Transform m_Player;
		private int m_BuildFrame;
		private VoxelMap m_Map;
		private VoxelPathfinder m_Finder;
		private Navigator m_Navigator;
		private NearMover m_Mover;
		private bool m_IsReady;
		private int m_Judged;
		private bool m_HasDestination;
		private Vector3 m_Destination;
		private Vector3 m_Feet;
		private float m_Height;
		private float m_BuiltAt;

		/// <summary>Whether the walk from here to the exit is seen by no guard, begun now or a moment later, with the guards taken to see further than they do.</summary>
		public bool WayIsClear { get; private set; }

		/// <summary>Whether a guard sees the walk from here to the exit, going on now. Also while the stage is not known yet.</summary>
		public bool WayIsWatched { get; private set; }

		/// <summary>Whether a guard will see this place within the time the scout looks ahead.</summary>
		public bool WillBeSeenHere { get; private set; }

		/// <summary>Whether there is a place no guard ever sees that can be walked to unseen from here.</summary>
		public bool HasCover { get; private set; }

		public Vector3 Cover { get; private set; }

		public Vector3 Exit { get; private set; }

		/// <summary>How many places no guard ever sees were found in this stage.</summary>
		public int CoverCount => m_Covers.Count;

		/// <summary>How long the longest update took, in milliseconds.</summary>
		public double LongestMilliseconds { get; private set; }

		/// <summary>How long after the stage was built the scout knew it, in seconds of the game.</summary>
		public float ReadySeconds { get; private set; }

		/// <summary>The state of the scout in a line, for a report.</summary>
		public string Describe() =>
			"ready=" + m_IsReady + " mapIdle=" + (m_Map != null && m_Map.IsIdle) + " candidates=" + m_Candidates.Count + " judged=" + m_Judged + " covers=" + m_Covers.Count
			+ " way=" + (m_Finder != null ? m_Finder.Result.Status + "/" + m_Finder.Result.Points.Count : "none") + " clear=" + WayIsClear + " watched=" + WayIsWatched + " seenHere=" + WillBeSeenHere
			+ " hasCover=" + HasCover + " navigator=" + (m_Navigator != null ? m_Navigator.State.ToString() : "none") + " feet=" + m_Feet;

		/// <summary>Looks at the stage as it is this frame.</summary>
		public void Observe(StealthStageDemoController game)
		{
			var watch = System.Diagnostics.Stopwatch.StartNew();
			m_Game = game;
			WayIsClear = false;
			WayIsWatched = true;
			WillBeSeenHere = false;
			if (game.PlayerTransform != m_Player)
			{
				// The stage was built again. What it replaced is gone only after this frame.
				m_Player = game.PlayerTransform;
				m_BuildFrame = Time.frameCount + 1;
				m_Map = null;
				HasCover = false;
			}

			if (m_Map == null)
			{
				if (Time.frameCount < m_BuildFrame)
					return;
				Build();
			}

			var centre = game.PlayerPosition;
			m_Height = centre.y;
			m_Feet = centre + Vector3.down * (m_Ability.Height * 0.5f - FeetAbove);
			Exit = new Vector3(game.ExitPosition.x, m_Feet.y, game.ExitPosition.z);
			m_Navigator.Update(m_Feet);
			if (game.State != StealthStageState.Running)
				return;
			if (!m_IsReady)
			{
				if (!m_Map.IsIdle)
					return;
				m_IsReady = true;
				ReadySeconds = Time.time - m_BuiltAt;
				ListCandidates();
			}

			m_Watch.Predict(game);
			JudgeCandidates();
			WillBeSeenHere = m_Watch.SeenAfter(centre) < StealthWatch.Horizon;
			var found = Find(Exit);
			// Between deciding and the stick moving some time passes, so a walk to begin must also be clear a little later.
			WayIsClear = found && IsUnseen(0f, false) && IsUnseen(StartDelay, false);
			WayIsWatched = !found || !IsUnseen(0f, true);
			if (!WillBeSeenHere)
				HasCover = false;
			else if (!HasCover || !Find(Cover) || !IsUnseen(0f, true))
				ChooseCover();
			LongestMilliseconds = System.Math.Max(LongestMilliseconds, watch.Elapsed.TotalMilliseconds);
		}

		/// <summary>The point to head for now on the way to a place. It is the place where the player stands while the way is worked out.</summary>
		public Vector3 RouteTo(Vector3 destination)
		{
			if (m_Navigator == null)
				return destination;
			if (!m_HasDestination || (destination - m_Destination).sqrMagnitude > 0.01f)
			{
				m_HasDestination = true;
				m_Destination = destination;
				m_Navigator.SetDestination(m_Feet, destination);
				m_Navigator.Update(m_Feet);
			}

			switch (m_Navigator.State)
			{
				case NavigatorState.Moving:
					return m_Navigator.Target;
				case NavigatorState.Arrived:
					return destination;
				default:
					return m_Feet;
			}
		}

		/// <summary>Turns a move into the direction of the stick.</summary>
		public Vector2 Steer(MoveIntent move, float seconds)
		{
			if (m_Mover == null)
				return Vector2.zero;
			var direction = m_Mover.Decide(m_Feet, move, seconds).Direction;
			return new Vector2(direction.x, direction.z);
		}

		private void Build()
		{
			Physics.SyncTransforms();
			m_Map = new VoxelMap(m_Settings, new StealthSurveyor());
			m_Finder = new VoxelPathfinder(m_Map);
			m_Navigator = new Navigator(m_Map, m_Settings);
			m_Mover = new NearMover(m_Ability);
			m_IsReady = false;
			m_HasDestination = false;
			m_Candidates.Clear();
			m_Covers.Clear();
			m_Judged = 0;
			m_Feet = m_Game.PlayerPosition + Vector3.down * (m_Ability.Height * 0.5f - FeetAbove);
			m_BuiltAt = Time.time;
		}

		/// <summary>Finds the way from here to a place. The questions about a walk that follow are about this way.</summary>
		private bool Find(Vector3 destination)
		{
			m_Finder.Begin(m_Feet, destination);
			m_Finder.Continue(m_Whole);
			return m_Finder.Result.Status == VoxelPathStatus.Found;
		}

		private bool IsUnseen(float delay, bool closely) => m_Watch.IsWalkClear(m_Finder.Result.Points, m_Height, m_Game.PlayerMoveSpeed, delay, closely);

		/// <summary>Every place a metre apart where the player can stand, around where the stage began.</summary>
		private void ListCandidates()
		{
			var range = Mathf.FloorToInt(m_Settings.CollectRange);
			for (var x = -range; x <= range; x++)
			{
				for (var z = -range; z <= range; z++)
				{
					var point = new Vector3(Mathf.Floor(m_Feet.x) + x + 0.25f, m_Feet.y, Mathf.Floor(m_Feet.z) + z + 0.25f);
					if (m_Map.ValueAt(m_Map.CellAt(point, m_Map.Depth)) == VoxelSurveyor.Passable)
						m_Candidates.Add(point);
				}
			}
		}

		/// <summary>Goes through some of the places each frame and keeps those no guard sees during a whole round.</summary>
		private void JudgeCandidates()
		{
			for (var count = 0; count < CoversAFrame && m_Judged < m_Candidates.Count; count++, m_Judged++)
			{
				var point = m_Candidates[m_Judged];
				if (float.IsPositiveInfinity(m_Watch.SeenAfter(new Vector3(point.x, m_Height, point.z))))
					m_Covers.Add(point);
			}
		}

		/// <summary>The nearest of the hidden places that can be walked to unseen from here.</summary>
		private void ChooseCover()
		{
			HasCover = false;
			m_Nearest.Clear();
			m_Nearest.AddRange(m_Covers);
			for (var tried = 0; tried < CoversTried && m_Nearest.Count > 0; tried++)
			{
				var best = 0;
				for (var index = 1; index < m_Nearest.Count; index++)
				{
					if ((m_Nearest[index] - m_Feet).sqrMagnitude < (m_Nearest[best] - m_Feet).sqrMagnitude)
						best = index;
				}

				var cover = m_Nearest[best];
				m_Nearest.RemoveAt(best);
				if (!Find(cover) || !IsUnseen(0f, false) || !IsUnseen(StartDelay, false))
					continue;
				Cover = cover;
				HasCover = true;
				return;
			}
		}
	}
}
