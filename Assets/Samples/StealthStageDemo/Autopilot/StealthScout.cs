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
	/// and the distance of its sight. Dexc Navigation asks it, as a danger in time, about the points of a walk.
	/// </summary>
	public sealed class StealthWatch
	{
		/// <summary>How far ahead it looks. Longer than a guard takes for its round, so a place unseen for this long is never seen.</summary>
		public const float Horizon = 10f;

		/// <summary>How far apart in time the moments are that it knows the guards at.</summary>
		public const float StepSeconds = 0.05f;

		private const int Steps = 200;
		private const float EyeHeight = 0.45f;

		private readonly RaycastHit[] m_Hits = new RaycastHit[8];
		private Vector3[] m_Positions = new Vector3[0];
		private Vector3[] m_Forwards = new Vector3[0];
		private int m_Guards;
		private float m_Distance;
		private float m_HalfAngle;
		private float m_Height;

		public StealthWatch()
		{
			Cautious = new Sight(this, 0.7f, 10f);
			Close = new Sight(this, 0.25f, 3f);
		}

		/// <summary>The guards taken to see further and wider than they do, by enough to begin a walk on.</summary>
		public ITimedDanger Cautious { get; }

		/// <summary>The guards taken to see only a little further than they do, for a walk that is under way and should not be given up over nothing.</summary>
		public ITimedDanger Close { get; }

		/// <summary>Works out the guards' rounds from where they are now.</summary>
		/// <param name="height">The height of the player's middle. The points of a way lie at the feet.</param>
		public void Predict(StealthStageDemoController game, float height)
		{
			m_Height = height;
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

		/// <summary>How many seconds from now the place is first seen, judged with care, or infinity when it is not seen at all.</summary>
		public float SeenAfter(Vector3 point)
		{
			for (var step = 0; step < Steps; step++)
			{
				if (Cautious.IsDangerous(point, step * StepSeconds))
					return step * StepSeconds;
			}

			return float.PositiveInfinity;
		}

		private bool IsSeen(int step, Vector3 point, float extraDistance, float extraAngle)
		{
			var centre = new Vector3(point.x, m_Height, point.z);
			for (var guard = 0; guard < m_Guards; guard++)
			{
				var position = m_Positions[guard * Steps + step];
				var offset = centre - position;
				offset.y = 0f;
				var distance = m_Distance + extraDistance;
				if (offset.sqrMagnitude > distance * distance)
					continue;
				if (offset.sqrMagnitude > 0.0001f && Vector3.Angle(m_Forwards[guard * Steps + step], offset) > m_HalfAngle + extraAngle)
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

		/// <summary>The guards' sight with a margin, as a danger in time. Past what the watch looks ahead, every place is dangerous.</summary>
		private sealed class Sight : ITimedDanger
		{
			private readonly StealthWatch m_Watch;
			private readonly float m_ExtraDistance;
			private readonly float m_ExtraAngle;

			public Sight(StealthWatch watch, float extraDistance, float extraAngle)
			{
				m_Watch = watch;
				m_ExtraDistance = extraDistance;
				m_ExtraAngle = extraAngle;
			}

			public bool IsDangerous(Vector3 point, float seconds)
			{
				var step = Mathf.RoundToInt(seconds / StepSeconds);
				return step >= Steps || m_Watch.IsSeen(step, point, m_ExtraDistance, m_ExtraAngle);
			}
		}
	}

	/// <summary>
	/// What the autopilot knows about the stage it is in: where the player can walk, the way to a place, what the guards
	/// will see, and where to hide. Parts of Dexc Tactics read it as facts and ask it for the way. It decides nothing
	/// about what to do. A fact is worked out when it is asked for, once a frame.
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
		private readonly WalkCheck m_Check = new WalkCheck(StealthWatch.StepSeconds);
		private readonly WorkBudget m_Whole = new WorkBudget(double.PositiveInfinity);
		private readonly System.Diagnostics.Stopwatch m_Clock = new System.Diagnostics.Stopwatch();

		private StealthStageDemoController m_Game;
		private Transform m_Player;
		private int m_BuildFrame;
		private VoxelMap m_Map;
		private VoxelPathfinder m_Finder;
		private Navigator m_Navigator;
		private NearMover m_Mover;
		private SafePlaces m_Places;
		private bool m_IsReady;
		private bool m_CanJudge;
		private bool? m_WayIsClear;
		private bool? m_WayIsWatched;
		private bool? m_WillBeSeenHere;
		private bool m_CoverIsJudged;
		private bool m_HasCover;
		private bool m_HasDestination;
		private Vector3 m_Destination;
		private Vector3 m_Feet;
		private float m_BuiltAt;
		private double m_Longest;

		/// <summary>Whether the walk from here to the exit is seen by no guard, begun now or a moment later, with the guards taken to see further than they do.</summary>
		public bool WayIsClear
		{
			get
			{
				if (!m_CanJudge)
					return false;
				m_Clock.Start();
				// Between deciding and the stick moving some time passes, so a walk to begin must also be clear a little later.
				if (m_WayIsClear == null)
					m_WayIsClear = Find(Exit) && CanBeBegun(m_Finder.Result.Points);
				m_Clock.Stop();
				return m_WayIsClear.Value;
			}
		}

		/// <summary>Whether a guard sees the walk from here to the exit, going on now. Also true while the stage is not known yet.</summary>
		public bool WayIsWatched
		{
			get
			{
				if (!m_CanJudge)
					return true;
				m_Clock.Start();
				if (m_WayIsWatched == null)
					m_WayIsWatched = !Find(Exit) || !IsUnseen(m_Finder.Result.Points, 0f, m_Watch.Close);
				m_Clock.Stop();
				return m_WayIsWatched.Value;
			}
		}

		/// <summary>Whether a guard will see this place within the time the scout looks ahead.</summary>
		public bool WillBeSeenHere
		{
			get
			{
				m_Clock.Start();
				var will = IsSeenHere();
				m_Clock.Stop();
				return will;
			}
		}

		/// <summary>Whether there is a place no guard ever sees that can be walked to unseen from here.</summary>
		public bool HasCover
		{
			get
			{
				m_Clock.Start();
				JudgeCover();
				m_Clock.Stop();
				return m_HasCover;
			}
		}

		public Vector3 Cover { get; private set; }

		public Vector3 Exit { get; private set; }

		/// <summary>How many places no guard ever sees were found in this stage.</summary>
		public int CoverCount => m_Places != null ? m_Places.Count : 0;

		/// <summary>How long the scout worked in the frame it worked longest in, in milliseconds.</summary>
		public double LongestMilliseconds => System.Math.Max(m_Longest, m_Clock.Elapsed.TotalMilliseconds);

		/// <summary>How long after the stage was built the scout knew it, in seconds of the game.</summary>
		public float ReadySeconds { get; private set; }

		/// <summary>The state of the scout in a line, for a report.</summary>
		public string Describe() =>
			"ready=" + m_IsReady + " mapIdle=" + (m_Map != null && m_Map.IsIdle) + " judged=" + (m_Places != null && m_Places.IsJudged) + " covers=" + CoverCount
			+ " way=" + (m_Finder != null ? m_Finder.Result.Status + "/" + m_Finder.Result.Points.Count : "none") + " clear=" + WayIsClear + " watched=" + WayIsWatched + " seenHere=" + WillBeSeenHere
			+ " hasCover=" + HasCover + " navigator=" + (m_Navigator != null ? m_Navigator.State.ToString() : "none") + " feet=" + m_Feet;

		/// <summary>Looks at the stage as it is this frame.</summary>
		public void Observe(StealthStageDemoController game)
		{
			m_Longest = LongestMilliseconds;
			m_Clock.Restart();
			Look(game);
			m_Clock.Stop();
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

		private void Look(StealthStageDemoController game)
		{
			m_Game = game;
			m_CanJudge = false;
			m_WayIsClear = null;
			m_WayIsWatched = null;
			m_WillBeSeenHere = null;
			m_CoverIsJudged = false;
			if (game.PlayerTransform != m_Player)
			{
				// The stage was built again. What it replaced is gone only after this frame.
				m_Player = game.PlayerTransform;
				m_BuildFrame = Time.frameCount + 1;
				m_Map = null;
				m_HasCover = false;
			}

			if (m_Map == null)
			{
				if (Time.frameCount < m_BuildFrame)
					return;
				Build();
			}

			var centre = game.PlayerPosition;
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
				m_Places.List(m_Feet, m_Settings.CollectRange);
			}

			m_Watch.Predict(game, centre.y);
			m_Places.Judge(m_Watch.Cautious, StealthWatch.Horizon, CoversAFrame);
			m_CanJudge = true;
		}

		private void Build()
		{
			Physics.SyncTransforms();
			m_Map = new VoxelMap(m_Settings, new StealthSurveyor());
			m_Finder = new VoxelPathfinder(m_Map);
			m_Navigator = new Navigator(m_Map, m_Settings);
			m_Mover = new NearMover(m_Ability);
			m_Places = new SafePlaces(m_Map, StealthWatch.StepSeconds);
			m_IsReady = false;
			m_HasDestination = false;
			m_Feet = m_Game.PlayerPosition + Vector3.down * (m_Ability.Height * 0.5f - FeetAbove);
			m_BuiltAt = Time.time;
		}

		private bool IsSeenHere()
		{
			if (!m_CanJudge)
				return false;
			if (m_WillBeSeenHere == null)
				m_WillBeSeenHere = m_Watch.SeenAfter(m_Feet) < StealthWatch.Horizon;
			return m_WillBeSeenHere.Value;
		}

		/// <summary>Keeps the hidden place it has while the walk there is still unseen, and looks for another when not.</summary>
		private void JudgeCover()
		{
			if (m_CoverIsJudged || !m_CanJudge)
				return;
			m_CoverIsJudged = true;
			if (!IsSeenHere())
				m_HasCover = false;
			else if (!m_HasCover || !Find(Cover) || !IsUnseen(m_Finder.Result.Points, 0f, m_Watch.Close))
			{
				m_HasCover = m_Places.Nearest(m_Feet, m_Game.PlayerMoveSpeed, StartDelay, m_Watch.Cautious, CoversTried, out var cover);
				if (m_HasCover)
					Cover = cover;
			}
		}

		/// <summary>Finds the way from here to a place.</summary>
		private bool Find(Vector3 destination)
		{
			m_Finder.Begin(m_Feet, destination);
			m_Finder.Continue(m_Whole);
			return m_Finder.Result.Status == VoxelPathStatus.Found;
		}

		private bool IsUnseen(List<Vector3> way, float delay, ITimedDanger sight) => m_Check.IsClear(way, m_Game.PlayerMoveSpeed, delay, sight);

		private bool CanBeBegun(List<Vector3> way) => IsUnseen(way, 0f, m_Watch.Cautious) && IsUnseen(way, StartDelay, m_Watch.Cautious);
	}
}
