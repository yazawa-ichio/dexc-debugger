using System;
using Dexc.Autopilot;
using ILRuntime.CLR.Method;
using ILRuntime.Runtime.Enviorment;
using ILRuntime.Runtime.Intepreter;
using UnityEngine;
using ILRuntimeDomain = ILRuntime.Runtime.Enviorment.AppDomain;

namespace Dexc.Aging
{
	/// <summary>
	/// Registers what lets the runner call a definition, a class that exists only in the interpreter, through the
	/// interface of its kind. Give it to <see cref="ILRuntimeBackend"/>.
	/// </summary>
	public sealed class AgingILRuntimeSetup<TContext> : IILRuntimeSetup
		where TContext : AgingContext<TContext>
	{
		public void Prepare(ILRuntimeDomain domain)
		{
			domain.RegisterCrossBindingAdaptor(new ValueAdaptor<bool>());
			domain.RegisterCrossBindingAdaptor(new ValueAdaptor<int>());
			domain.RegisterCrossBindingAdaptor(new ValueAdaptor<long>());
			domain.RegisterCrossBindingAdaptor(new ValueAdaptor<float>());
			domain.RegisterCrossBindingAdaptor(new ValueAdaptor<string>());
			domain.RegisterCrossBindingAdaptor(new ValueAdaptor<Vector2>());
			domain.RegisterCrossBindingAdaptor(new ValueAdaptor<Vector3>());
			domain.RegisterCrossBindingAdaptor(new SceneAdaptor());
			domain.RegisterCrossBindingAdaptor(new ElementAdaptor());
			domain.RegisterCrossBindingAdaptor(new ConditionAdaptor());
			domain.RegisterCrossBindingAdaptor(new FlowAdaptor());
			domain.RegisterCrossBindingAdaptor(new GoalAdaptor());
		}

		/// <summary>The compiled half of a definition: it forwards each member to the interpreted method of the same name.</summary>
		private abstract class Forwarder : CrossBindingAdaptorType
		{
			private readonly ILRuntimeDomain m_Domain;

			protected Forwarder(ILRuntimeDomain domain, ILTypeInstance instance)
			{
				m_Domain = domain;
				ILInstance = instance;
			}

			public ILTypeInstance ILInstance { get; }

			protected IMethod Find(string name, int parameters) =>
				ILInstance.Type.GetMethod(name, parameters)
				?? throw new MissingMethodException(ILInstance.Type.FullName, name);

			protected object Call(IMethod method, params object[] arguments) => m_Domain.Invoke(method, ILInstance, arguments);

			public override string ToString() => ILInstance.Type.FullName;
		}

		private sealed class ValueAdaptor<T> : CrossBindingAdaptor
		{
			public override Type BaseCLRType => typeof(IAgingValue<TContext, T>);
			public override Type AdaptorType => typeof(Adaptor);

			public override object CreateCLRInstance(ILRuntimeDomain appdomain, ILTypeInstance instance) => new Adaptor(appdomain, instance);

			private sealed class Adaptor : Forwarder, IAgingValue<TContext, T>
			{
				private readonly IMethod m_ChangesOverTime;
				private readonly IMethod m_Read;

				public Adaptor(ILRuntimeDomain domain, ILTypeInstance instance)
					: base(domain, instance)
				{
					m_ChangesOverTime = Find("get_ChangesOverTime", 0);
					m_Read = Find("Read", 1);
				}

				public bool ChangesOverTime => (bool)Call(m_ChangesOverTime);

				public T Read(TContext context) => (T)Call(m_Read, context);
			}
		}

		private sealed class SceneAdaptor : CrossBindingAdaptor
		{
			public override Type BaseCLRType => typeof(IAgingScene<TContext>);
			public override Type AdaptorType => typeof(Adaptor);

			public override object CreateCLRInstance(ILRuntimeDomain appdomain, ILTypeInstance instance) => new Adaptor(appdomain, instance);

			private sealed class Adaptor : Forwarder, IAgingScene<TContext>
			{
				private readonly IMethod m_Kind;
				private readonly IMethod m_Guaranteed;
				private readonly IMethod m_IsActive;
				private readonly IMethod m_IsAccepting;
				private readonly IMethod m_Variant;

				public Adaptor(ILRuntimeDomain domain, ILTypeInstance instance)
					: base(domain, instance)
				{
					m_Kind = Find("get_Kind", 0);
					m_Guaranteed = Find("get_Guaranteed", 0);
					m_IsActive = Find("IsActive", 1);
					m_IsAccepting = Find("IsAccepting", 1);
					m_Variant = Find("Variant", 1);
				}

				public AgingSceneKind Kind => (AgingSceneKind)Call(m_Kind);

				public AgingAction<TContext>[] Guaranteed => (AgingAction<TContext>[])Call(m_Guaranteed);

				public bool IsActive(TContext context) => (bool)Call(m_IsActive, context);

				public bool IsAccepting(TContext context) => (bool)Call(m_IsAccepting, context);

				public int Variant(TContext context) => (int)Call(m_Variant, context);
			}
		}

		private sealed class ElementAdaptor : CrossBindingAdaptor
		{
			public override Type BaseCLRType => typeof(IAgingElement<TContext>);
			public override Type AdaptorType => typeof(Adaptor);

			public override object CreateCLRInstance(ILRuntimeDomain appdomain, ILTypeInstance instance) => new Adaptor(appdomain, instance);

			private sealed class Adaptor : Forwarder, IAgingElement<TContext>
			{
				private readonly IMethod m_Action;
				private readonly IMethod m_Expects;
				private readonly IMethod m_TakesEffectTwice;
				private readonly IMethod m_Matches;
				private readonly IMethod m_Value;

				public Adaptor(ILRuntimeDomain domain, ILTypeInstance instance)
					: base(domain, instance)
				{
					m_Action = Find("get_Action", 0);
					m_Expects = Find("get_Expects", 0);
					m_TakesEffectTwice = Find("get_TakesEffectTwice", 0);
					m_Matches = Find("Matches", 2);
					m_Value = Find("Value", 1);
				}

				public AgingUIAction Action => (AgingUIAction)Call(m_Action);

				public AgingReaction<TContext> Expects => (AgingReaction<TContext>)Call(m_Expects);

				public bool TakesEffectTwice => (bool)Call(m_TakesEffectTwice);

				public bool Matches(TContext context, AgingUIElement element) => (bool)Call(m_Matches, context, element);

				public string Value(TContext context) => (string)Call(m_Value, context);
			}
		}

		private sealed class ConditionAdaptor : CrossBindingAdaptor
		{
			public override Type BaseCLRType => typeof(IAgingCondition<TContext>);
			public override Type AdaptorType => typeof(Adaptor);

			public override object CreateCLRInstance(ILRuntimeDomain appdomain, ILTypeInstance instance) => new Adaptor(appdomain, instance);

			private sealed class Adaptor : Forwarder, IAgingCondition<TContext>
			{
				private readonly IMethod m_Holds;

				public Adaptor(ILRuntimeDomain domain, ILTypeInstance instance)
					: base(domain, instance) => m_Holds = Find("Holds", 1);

				public bool Holds(TContext context) => (bool)Call(m_Holds, context);
			}
		}

		private sealed class FlowAdaptor : CrossBindingAdaptor
		{
			public override Type BaseCLRType => typeof(IAgingFlow<TContext>);
			public override Type AdaptorType => typeof(Adaptor);

			public override object CreateCLRInstance(ILRuntimeDomain appdomain, ILTypeInstance instance) => new Adaptor(appdomain, instance);

			private sealed class Adaptor : Forwarder, IAgingFlow<TContext>
			{
				private readonly IMethod m_Boundary;
				private readonly IMethod m_Rules;
				private readonly IMethod m_Shortcut;
				private readonly IMethod m_LimitSeconds;
				private readonly IMethod m_LimitOperations;
				private readonly IMethod m_Requires;

				public Adaptor(ILRuntimeDomain domain, ILTypeInstance instance)
					: base(domain, instance)
				{
					m_Boundary = Find("get_Boundary", 0);
					m_Rules = Find("get_Rules", 0);
					m_Shortcut = Find("get_Shortcut", 0);
					m_LimitSeconds = Find("get_LimitSeconds", 0);
					m_LimitOperations = Find("get_LimitOperations", 0);
					m_Requires = Find("Requires", 1);
				}

				public AgingBoundary<TContext> Boundary => (AgingBoundary<TContext>)Call(m_Boundary);

				public AgingRule<TContext>[] Rules => (AgingRule<TContext>[])Call(m_Rules);

				public AgingRule<TContext>[] Shortcut => (AgingRule<TContext>[])Call(m_Shortcut);

				public float LimitSeconds => (float)Call(m_LimitSeconds);

				public int LimitOperations => (int)Call(m_LimitOperations);

				public bool Requires(TContext context) => (bool)Call(m_Requires, context);
			}
		}

		private sealed class GoalAdaptor : CrossBindingAdaptor
		{
			public override Type BaseCLRType => typeof(IAgingGoal<TContext>);
			public override Type AdaptorType => typeof(Adaptor);

			public override object CreateCLRInstance(ILRuntimeDomain appdomain, ILTypeInstance instance) => new Adaptor(appdomain, instance);

			private sealed class Adaptor : Forwarder, IAgingGoal<TContext>
			{
				private readonly IMethod m_Invariants;
				private readonly IMethod m_LimitSeconds;
				private readonly IMethod m_IsAchieved;
				private readonly IMethod m_Progress;

				public Adaptor(ILRuntimeDomain domain, ILTypeInstance instance)
					: base(domain, instance)
				{
					m_Invariants = Find("get_Invariants", 0);
					m_LimitSeconds = Find("get_LimitSeconds", 0);
					m_IsAchieved = Find("IsAchieved", 1);
					m_Progress = Find("Progress", 1);
				}

				public IAgingCondition<TContext>[] Invariants => (IAgingCondition<TContext>[])Call(m_Invariants);

				public float LimitSeconds => (float)Call(m_LimitSeconds);

				public bool IsAchieved(TContext context) => (bool)Call(m_IsAchieved, context);

				public float Progress(TContext context) => (float)Call(m_Progress, context);
			}
		}
	}
}
