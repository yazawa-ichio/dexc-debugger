using System.Collections.Generic;

namespace Dexc.Aging
{
	/// <summary>
	/// The game as definitions see it. The game derives it and adds its own members, which definitions read. The members
	/// here are what the runner gives every definition: the parameters of the policy, the state of the run, and variables.
	/// </summary>
	public abstract class AgingContext<TContext>
		where TContext : AgingContext<TContext>
	{
		private readonly Dictionary<AgingParameter, float> m_Parameters = new Dictionary<AgingParameter, float>();
		private readonly Dictionary<AgingParameter, bool> m_Successes = new Dictionary<AgingParameter, bool>();
		private readonly Dictionary<IAgingFlow<TContext>, int> m_Failures = new Dictionary<IAgingFlow<TContext>, int>();
		private readonly Dictionary<IAgingFlow<TContext>, float> m_Seconds = new Dictionary<IAgingFlow<TContext>, float>();
		private readonly Dictionary<AgingParameter, int> m_References = new Dictionary<AgingParameter, int>();
		private System.Random m_Random = new System.Random(0);

		public bool Flag(AgingParameter parameter) => Number(parameter) != 0f;

		public float Number(AgingParameter parameter)
		{
			Note(parameter);
			return m_Parameters.TryGetValue(parameter, out var value) ? value : parameter.Initial;
		}

		public int Choice(AgingParameter parameter) => (int)Number(parameter);

		/// <summary>Whether this run of the operation is meant to succeed, drawn by the runner each time one runs.</summary>
		public bool Succeeds(AgingParameter parameter)
		{
			Note(parameter);
			return !m_Successes.TryGetValue(parameter, out var succeeds) || succeeds;
		}

		/// <summary>How many times in a row the flow ended without reaching its boundary.</summary>
		public int Failures(IAgingFlow<TContext> flow) => m_Failures.TryGetValue(flow, out var count) ? count : 0;

		/// <summary>How long the flow has been running. Zero while it is not.</summary>
		public float Seconds(IAgingFlow<TContext> flow) => m_Seconds.TryGetValue(flow, out var seconds) ? seconds : 0f;

		/// <summary>Variables that last as long as the runner.</summary>
		public AgingVariables Global { get; } = new AgingVariables();

		/// <summary>Variables that last while one goal and policy pair runs.</summary>
		public AgingVariables Goal { get; } = new AgingVariables();

		/// <summary>Variables that last while the current flow runs, through any interruption of it.</summary>
		public AgingVariables Flow { get; internal set; } = new AgingVariables();

		/// <summary>For "any of these will do": a number from zero up to, not including, the count, from the seed of the run.</summary>
		public int Any(int count) => m_Random.Next(count);

		internal void SetParameter(AgingParameter parameter, float value) => m_Parameters[parameter] = value;

		/// <summary>How many times definitions read the parameter. One never read changes nothing, whatever a policy sets.</summary>
		internal int References(AgingParameter parameter) => m_References.TryGetValue(parameter, out var count) ? count : 0;

		private void Note(AgingParameter parameter)
		{
			m_References.TryGetValue(parameter, out var count);
			m_References[parameter] = count + 1;
		}

		internal void SetSuccess(AgingParameter parameter, bool succeeds) => m_Successes[parameter] = succeeds;

		internal void SetFailures(IAgingFlow<TContext> flow, int count) => m_Failures[flow] = count;

		internal void SetSeconds(IAgingFlow<TContext> flow, float seconds) => m_Seconds[flow] = seconds;

		internal void Seed(int seed) => m_Random = new System.Random(seed);
	}

	/// <summary>The variables of one scope. A variable that was never set reads as its initial value.</summary>
	public sealed class AgingVariables
	{
		private readonly Dictionary<AgingVariable, int> m_Values = new Dictionary<AgingVariable, int>();

		public int Get(AgingVariable variable) => m_Values.TryGetValue(variable, out var value) ? value : variable.Initial;

		public void Set(AgingVariable variable, int value) => m_Values[variable] = value;

		internal void Clear() => m_Values.Clear();
	}

	/// <summary>The parameters every game has, which the runner itself applies when it gives input.</summary>
	public static class AgingCommon
	{
		/// <summary>Seconds between seeing a situation and acting on it.</summary>
		public static readonly AgingParameter ReactionDelay =
			new AgingParameter(AgingParameterType.Number, 0f, 0f, 5f, "Seconds between seeing a situation and acting on it.");

		/// <summary>Seconds between one input and the next.</summary>
		public static readonly AgingParameter InputInterval =
			new AgingParameter(AgingParameterType.Number, 0f, 0f, 5f, "Seconds between one input and the next.");
	}
}
