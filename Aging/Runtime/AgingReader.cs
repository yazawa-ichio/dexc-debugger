using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Dexc.Aging
{
	/// <summary>
	/// Reads one state value for the runner and keeps what it read last, so that the runner can tell a change and its
	/// direction without knowing the type.
	/// </summary>
	internal abstract class AgingReader<TContext>
	{
		protected AgingReader(AgingDefinition definition) => Definition = definition;

		public AgingDefinition Definition { get; }

		/// <summary>Read once when the set was loaded: a declaration does not change.</summary>
		public bool ChangesOverTime { get; protected set; }

		/// <summary>Whether the last read differs from the one before. False after the first read.</summary>
		public bool Changed { get; protected set; }

		/// <summary>Above zero when the last read went up, below when it went down, zero when it has no order or did not change.</summary>
		public int Sign { get; protected set; }

		public abstract string Text { get; }

		/// <summary>Reads the value and compares it with the last read.</summary>
		public abstract void Read(TContext context);

		/// <summary>Reads the value again and tells whether it differs from the last read, without keeping it.</summary>
		public abstract bool Differs(TContext context);

		public bool Matches(AgingDirection direction)
		{
			if (!Changed)
				return false;
			switch (direction)
			{
				case AgingDirection.Increase:
					return Sign > 0;
				case AgingDirection.Decrease:
					return Sign < 0;
				default:
					return true;
			}
		}

		/// <returns>Null for a definition that is not a value of a supported type.</returns>
		public static AgingReader<TContext> Create(AgingDefinition definition)
		{
			switch (definition.Value)
			{
				case IAgingValue<TContext, bool> value:
					return new Reader<bool>(definition, value, (before, after) => 0, item => item ? "true" : "false");
				case IAgingValue<TContext, int> value:
					return new Reader<int>(definition, value, (before, after) => after.CompareTo(before), item => item.ToString(CultureInfo.InvariantCulture));
				case IAgingValue<TContext, long> value:
					return new Reader<long>(definition, value, (before, after) => after.CompareTo(before), item => item.ToString(CultureInfo.InvariantCulture));
				case IAgingValue<TContext, float> value:
					return new Reader<float>(definition, value, (before, after) => after.CompareTo(before), item => item.ToString("R", CultureInfo.InvariantCulture));
				case IAgingValue<TContext, string> value:
					return new Reader<string>(definition, value, (before, after) => 0, item => item);
				case IAgingValue<TContext, Vector2> value:
					return new Reader<Vector2>(definition, value, (before, after) => 0, item => item.ToString("F3", CultureInfo.InvariantCulture));
				case IAgingValue<TContext, Vector3> value:
					return new Reader<Vector3>(definition, value, (before, after) => 0, item => item.ToString("F3", CultureInfo.InvariantCulture));
				default:
					return null;
			}
		}

		private sealed class Reader<T> : AgingReader<TContext>
		{
			private readonly IAgingValue<TContext, T> m_Value;
			private readonly Comparison<T> m_Order;
			private readonly Func<T, string> m_Format;
			private T m_Last;
			private bool m_HasLast;

			public Reader(AgingDefinition definition, IAgingValue<TContext, T> value, Comparison<T> order, Func<T, string> format)
				: base(definition)
			{
				m_Value = value;
				m_Order = order;
				m_Format = format;
				ChangesOverTime = value.ChangesOverTime;
			}

			public override string Text => m_HasLast ? m_Format(m_Last) : null;

			public override void Read(TContext context)
			{
				var now = m_Value.Read(context);
				Changed = m_HasLast && !EqualityComparer<T>.Default.Equals(m_Last, now);
				Sign = Changed ? m_Order(m_Last, now) : 0;
				m_Last = now;
				m_HasLast = true;
			}

			public override bool Differs(TContext context) => m_HasLast && !EqualityComparer<T>.Default.Equals(m_Last, m_Value.Read(context));
		}
	}
}
