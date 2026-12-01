using System;
using System.Collections.Generic;
using UnityEngine;

namespace Dexc.Aging
{
	internal enum AgingKind
	{
		Value,
		Scene,
		UIScene,
		Element,
		Operation,
		Boundary,
		Flow,
		ResolveFlow,
		Goal,
		Strategy,
		Parameter,
		Policy,
		Mission,
		Variable,
		Guidance,
		Restriction,
	}

	/// <summary>One definition as the entry declared it.</summary>
	internal sealed class AgingDefinition
	{
		public AgingDefinition(AgingKind kind, object value, string name, string path)
		{
			Kind = kind;
			Value = value;
			Name = name;
			Path = path;
		}

		public AgingKind Kind { get; }

		/// <summary>The object of the interface or of the data type of the kind.</summary>
		public object Value { get; }

		public string Name { get; }

		/// <summary>The source file, relative to the folder of the definitions.</summary>
		public string Path { get; }
	}

	/// <summary>
	/// The definitions of one load. The entry the control side generates makes each definition and adds it here, with its
	/// name and the file it came from.
	/// </summary>
	public sealed class AgingSet<TContext>
	{
		private readonly List<AgingDefinition> m_Definitions = new List<AgingDefinition>();
		private readonly Dictionary<object, AgingDefinition> m_ByValue = new Dictionary<object, AgingDefinition>();
		private readonly HashSet<string> m_Names = new HashSet<string>();

		internal IReadOnlyList<AgingDefinition> Definitions => m_Definitions;

		/// <returns>Null for an object the entry did not add, such as a condition nested in a definition.</returns>
		internal AgingDefinition Find(object value) => value != null && m_ByValue.TryGetValue(value, out var definition) ? definition : null;

		public void Add(IAgingValue<TContext, bool> definition, string name, string path) => Add(AgingKind.Value, definition, name, path);

		public void Add(IAgingValue<TContext, int> definition, string name, string path) => Add(AgingKind.Value, definition, name, path);

		public void Add(IAgingValue<TContext, long> definition, string name, string path) => Add(AgingKind.Value, definition, name, path);

		public void Add(IAgingValue<TContext, float> definition, string name, string path) => Add(AgingKind.Value, definition, name, path);

		public void Add(IAgingValue<TContext, string> definition, string name, string path) => Add(AgingKind.Value, definition, name, path);

		public void Add(IAgingValue<TContext, Vector2> definition, string name, string path) => Add(AgingKind.Value, definition, name, path);

		public void Add(IAgingValue<TContext, Vector3> definition, string name, string path) => Add(AgingKind.Value, definition, name, path);

		public void Add(IAgingScene<TContext> definition, string name, string path) => Add(AgingKind.Scene, definition, name, path);

		public void Add(AgingUIScene<TContext> definition, string name, string path) => Add(AgingKind.UIScene, definition, name, path);

		public void Add(IAgingElement<TContext> definition, string name, string path) => Add(AgingKind.Element, definition, name, path);

		public void Add(AgingOperation<TContext> definition, string name, string path) => Add(AgingKind.Operation, definition, name, path);

		public void Add(AgingBoundary<TContext> definition, string name, string path) => Add(AgingKind.Boundary, definition, name, path);

		public void Add(IAgingFlow<TContext> definition, string name, string path) => Add(AgingKind.Flow, definition, name, path);

		public void Add(AgingResolveFlow<TContext> definition, string name, string path) => Add(AgingKind.ResolveFlow, definition, name, path);

		public void Add(IAgingGoal<TContext> definition, string name, string path) => Add(AgingKind.Goal, definition, name, path);

		public void Add(AgingStrategy<TContext> definition, string name, string path) => Add(AgingKind.Strategy, definition, name, path);

		public void Add(AgingParameter definition, string name, string path) => Add(AgingKind.Parameter, definition, name, path);

		public void Add(AgingPolicy<TContext> definition, string name, string path) => Add(AgingKind.Policy, definition, name, path);

		public void Add(AgingMission<TContext> definition, string name, string path) => Add(AgingKind.Mission, definition, name, path);

		public void Add(AgingVariable definition, string name, string path) => Add(AgingKind.Variable, definition, name, path);

		public void Add(AgingGuidance<TContext> definition, string name, string path) => Add(AgingKind.Guidance, definition, name, path);

		public void Add(AgingRestriction<TContext> definition, string name, string path) => Add(AgingKind.Restriction, definition, name, path);

		private void Add(AgingKind kind, object value, string name, string path)
		{
			if (value == null)
				throw new ArgumentNullException("definition", "The definition " + name + " is null.");
			if (!m_Names.Add(name ?? throw new ArgumentNullException(nameof(name))))
				throw new ArgumentException("Two definitions are named " + name + ".");
			if (m_ByValue.ContainsKey(value))
				throw new ArgumentException("The definition " + name + " was added twice.");
			var definition = new AgingDefinition(kind, value, name, path);
			m_Definitions.Add(definition);
			m_ByValue.Add(value, definition);
		}
	}
}
