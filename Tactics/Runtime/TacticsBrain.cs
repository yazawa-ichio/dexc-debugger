using System;
using System.Collections.Generic;
using UnityEngine;

namespace Dexc.Tactics
{
	/// <summary>
	/// What the parts read: the application's context, the position, the chosen subject, how long things have lasted
	/// and how long ago the game told of something. Reading changes nothing.
	/// </summary>
	public sealed class TacticsView<TContext>
	{
		readonly Dictionary<string, float> m_Noticed = new Dictionary<string, float>();
		readonly Dictionary<KeyValuePair<string, int>, float> m_NoticedOf = new Dictionary<KeyValuePair<string, int>, float>();
		readonly int m_SightMask;
		bool m_SightKnown;
		bool m_InSight;

		internal TacticsView(int sightMask)
		{
			m_SightMask = sightMask;
		}

		public TContext Context { get; internal set; }

		public Vector3 Position { get; internal set; }

		public bool HasSubject { get; internal set; }

		public TacticsSubject Subject { get; internal set; }

		/// <summary>The time since the first decision.</summary>
		public float Now { get; internal set; }

		/// <summary>How long the stance has lasted.</summary>
		public float StanceSeconds { get; internal set; }

		/// <summary>How long the action has run. Zero when none runs.</summary>
		public float ActionSeconds { get; internal set; }

		/// <summary>The distance to the subject along the ground.</summary>
		public float Distance
		{
			get
			{
				var offset = Subject.Position - Position;
				offset.y = 0f;
				return offset.magnitude;
			}
		}

		/// <summary>Whether no collider lies on the straight line to the subject. Asked of physics once a decision.</summary>
		public bool InSight
		{
			get
			{
				if (!m_SightKnown)
				{
					m_SightKnown = true;
					m_InSight = HasSubject && !Physics.Linecast(Position, Subject.Position, m_SightMask, QueryTriggerInteraction.Ignore);
				}

				return m_InSight;
			}
		}

		/// <summary>How long ago the game told of something under the category. Infinite when it never did.</summary>
		public float Since(string category)
		{
			return m_Noticed.TryGetValue(category, out var at) ? Now - at : float.PositiveInfinity;
		}

		/// <summary>The same, for what the game told about the subject.</summary>
		public float SinceOfSubject(string category)
		{
			return HasSubject && m_NoticedOf.TryGetValue(new KeyValuePair<string, int>(category, Subject.Id), out var at)
				? Now - at
				: float.PositiveInfinity;
		}

		internal void Note(string category)
		{
			m_Noticed[category] = Now;
		}

		internal void Note(string category, int subject)
		{
			m_NoticedOf[new KeyValuePair<string, int>(category, subject)] = Now;
		}

		internal void BeginDecision()
		{
			m_SightKnown = false;
		}
	}

	/// <summary>
	/// Runs a <see cref="TacticsPlan{TContext}"/>. It holds how far the deciding has got: the stance, the action that
	/// runs and how long each has lasted. The parts hold nothing. At every decision it looks at what cuts in first,
	/// then at the ways out of the stance, then at the rows of the stance, and records what it chose and why. The same
	/// facts in the same order lead to the same choices.
	/// </summary>
	public sealed class TacticsBrain<TContext> : IDebugNoticeListener, IDisposable
	{
		readonly TacticsPlan<TContext> m_Plan;
		readonly ITacticsRecord m_Record;
		readonly TacticsView<TContext> m_View;
		readonly Dictionary<string, ITacticsNoticeSubject> m_Heard = new Dictionary<string, ITacticsNoticeSubject>();
		TacticsStance<TContext> m_Stance;
		ITacticsAction<TContext> m_Action;
		float m_StanceBegan;
		float m_ActionBegan;
		int m_SubjectId;
		bool m_HadSubject;
		bool m_HeldRecorded;
		bool m_ChoiceOpen;

		/// <param name="record">Null to record nothing.</param>
		/// <param name="sightMask">The layers that block the line of sight.</param>
		public TacticsBrain(TacticsPlan<TContext> plan, ITacticsRecord record = null, int sightMask = ~0)
		{
			m_Plan = plan;
			m_Record = record;
			m_View = new TacticsView<TContext>(sightMask);
			m_Stance = plan.Start;
		}

		public TacticsStance<TContext> Stance => m_Stance;

		/// <summary>
		/// What the last decision that chose something chose and why: one line, its choices in order with "; " between.
		/// A definition of Dexc Aging that reads it as a value puts the choices into the record of Dexc Aging, since that
		/// records a value when it changes.
		/// </summary>
		public string LastChoice { get; private set; }

		/// <summary>The action that runs, or null.</summary>
		public ITacticsAction<TContext> Action => m_Action;

		/// <summary>
		/// Hears what the game tells under the category, through the notices of Dexc. The time since is then in the view.
		/// </summary>
		/// <param name="subject">Says which subject a notice is about. Null when the notices are not about a subject.</param>
		public void Listen(string category, ITacticsNoticeSubject subject = null)
		{
			if (m_Heard.ContainsKey(category))
			{
				return;
			}

			m_Heard.Add(category, subject);
			DebugNotice.AddListener(category, this);
		}

		/// <summary>The same as a notice under the category, for facts that reach the application some other way.</summary>
		public void Note(string category)
		{
			m_View.Note(category);
		}

		/// <summary>The same, for a fact about one subject.</summary>
		public void Note(string category, int subject)
		{
			m_View.Note(category, subject);
		}

		void IDebugNoticeListener.OnNotice<T>(string category, T notice)
		{
			if (m_Heard.TryGetValue(category, out var subject) && subject != null && subject.TryGetSubject(notice, out var id))
			{
				m_View.Note(category, id);
			}
			else
			{
				m_View.Note(category);
			}
		}

		public void Dispose()
		{
			foreach (var category in m_Heard.Keys)
			{
				DebugNotice.RemoveListener(category, this);
			}

			m_Heard.Clear();
		}

		/// <summary>
		/// Stops what runs, as when something else takes the controls. The next decision starts from the facts as they
		/// are then.
		/// </summary>
		public void Release()
		{
			m_ChoiceOpen = false;
			if (m_Action != null)
			{
				Write("cut", Name(m_Action), "released");
				m_Action = null;
			}
		}

		/// <summary>Makes one decision.</summary>
		/// <param name="seconds">The time since the last decision.</param>
		public TacticsIntent<TContext> Decide(TContext context, Vector3 position, IReadOnlyList<TacticsSubject> subjects, float seconds)
		{
			m_ChoiceOpen = false;
			var view = m_View;
			view.Now += seconds;
			view.Context = context;
			view.Position = position;
			view.BeginDecision();
			view.StanceSeconds = view.Now - m_StanceBegan;
			view.ActionSeconds = m_Action != null ? view.Now - m_ActionBegan : 0f;
			Face(subjects);

			if (m_Action != null)
			{
				if (m_Action.IsDone(view))
				{
					Write("done", Name(m_Action), null);
					m_Action = null;
				}
				else if (m_Action.LimitSeconds > 0f && view.ActionSeconds >= m_Action.LimitSeconds)
				{
					Write("no-effect", Name(m_Action), null);
					m_Action = null;
				}
			}

			var began = false;
			var free = m_Action == null || m_Action.CanBeCutShort;
			var reacting = false;
			foreach (var rule in m_Plan.Reactions)
			{
				if (rule.Condition != null && !rule.Condition.Holds(view))
				{
					continue;
				}

				reacting = true;
				if (rule.Action == m_Action)
				{
					break;
				}

				if (!free)
				{
					if (!m_HeldRecorded)
					{
						m_HeldRecorded = true;
						Write("held", Name(rule.Action), Name(m_Action));
					}

					break;
				}

				Begin(rule, "reaction");
				began = true;
				break;
			}

			if (!reacting && free)
			{
				foreach (var way in m_Stance.Switches)
				{
					if (way.Condition.Holds(view))
					{
						m_Stance = way.To;
						m_StanceBegan = view.Now;
						view.StanceSeconds = 0f;
						Write("stance", m_Stance.Name, Name(way.Condition));
						break;
					}
				}

				ITacticsAction<TContext> chosen = null;
				foreach (var rule in m_Stance.Rules)
				{
					if (rule.Condition != null && !rule.Condition.Holds(view))
					{
						continue;
					}

					chosen = rule.Action;
					if (chosen != m_Action)
					{
						Begin(rule, "action");
						began = true;
					}

					break;
				}

				if (chosen == null && m_Action != null)
				{
					Write("cut", Name(m_Action), null);
					m_Action = null;
				}
			}

			var intent = new TacticsIntent<TContext> { Action = m_Action, Began = began };
			if (m_Action != null)
			{
				intent.HasMove = m_Action.Moves(view);
				if (intent.HasMove)
				{
					intent.Move = m_Action.Move(view);
				}
			}

			return intent;
		}

		void Face(IReadOnlyList<TacticsSubject> subjects)
		{
			var view = m_View;
			var index = -1;
			if (m_Plan.Chooser != null && subjects != null && subjects.Count > 0)
			{
				// The chooser sees the subject it chose last, wherever that one is now.
				view.HasSubject = false;
				for (var i = 0; i < subjects.Count && m_HadSubject; i++)
				{
					if (subjects[i].Id == m_SubjectId)
					{
						view.HasSubject = true;
						view.Subject = subjects[i];
					}
				}

				index = m_Plan.Chooser.Choose(view, subjects);
			}

			if (subjects == null || index < 0 || index >= subjects.Count)
			{
				if (m_HadSubject)
				{
					Write("subject", "none", null);
				}

				m_HadSubject = false;
				view.HasSubject = false;
				view.Subject = default;
				return;
			}

			var subject = subjects[index];
			if (!m_HadSubject || subject.Id != m_SubjectId)
			{
				Write("subject", subject.Id.ToString(), Name(m_Plan.Chooser));
			}

			m_HadSubject = true;
			m_SubjectId = subject.Id;
			view.HasSubject = true;
			view.Subject = subject;
			view.BeginDecision();
		}

		void Begin(TacticsRule<TContext> rule, string kind)
		{
			if (m_Action != null)
			{
				Write("cut", Name(m_Action), Name(rule.Action));
			}

			m_Action = rule.Action;
			m_ActionBegan = m_View.Now;
			m_View.ActionSeconds = 0f;
			m_HeldRecorded = false;
			Write(kind, Name(rule.Action), Name(rule.Condition));
		}

		void Write(string kind, string name, string because)
		{
			var line = m_Stance.Name + ": " + kind + " " + name + (because != null ? " <- " + because : "");
			LastChoice = m_ChoiceOpen ? LastChoice + "; " + line : line;
			m_ChoiceOpen = true;
			m_Record?.Write(kind, name, because);
		}

		/// <summary>The name a part is recorded by: the name of its class, unless it says otherwise.</summary>
		public static string NameOf(object part) => Name(part);

		static string Name(object part)
		{
			if (part == null)
			{
				return null;
			}

			var text = part.ToString();
			return text == part.GetType().ToString() ? part.GetType().Name : text;
		}
	}
}
