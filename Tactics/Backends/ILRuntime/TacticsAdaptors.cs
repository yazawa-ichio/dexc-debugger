using System;
using System.Collections.Generic;
using Dexc.Autopilot;
using Dexc.Navigation;
using ILRuntime.CLR.Method;
using ILRuntime.Runtime.Enviorment;
using ILRuntime.Runtime.Intepreter;
using ILRuntimeDomain = ILRuntime.Runtime.Enviorment.AppDomain;

namespace Dexc.Tactics
{
	/// <summary>
	/// Registers what lets a <see cref="TacticsBrain{TContext}"/> call a part that exists only in the interpreter: a
	/// condition, an action or a chooser an agent wrote as a definition. Give it to <see cref="ILRuntimeBackend"/>. A
	/// plan may mix such parts with parts compiled into the application; the brain does not tell them apart.
	/// </summary>
	public sealed class TacticsILRuntimeSetup<TContext> : IILRuntimeSetup
	{
		public void Prepare(ILRuntimeDomain domain)
		{
			domain.RegisterCrossBindingAdaptor(new ConditionAdaptor());
			domain.RegisterCrossBindingAdaptor(new ActionAdaptor());
			domain.RegisterCrossBindingAdaptor(new ChooserAdaptor());
		}

		/// <summary>The compiled half of a part: it forwards each member to the interpreted method of the same name.</summary>
		abstract class Forwarder : CrossBindingAdaptorType
		{
			readonly ILRuntimeDomain m_Domain;

			protected Forwarder(ILRuntimeDomain domain, ILTypeInstance instance)
			{
				m_Domain = domain;
				ILInstance = instance;
			}

			public ILTypeInstance ILInstance { get; }

			protected IMethod Find(string name, int parameters) =>
				ILInstance.Type.GetMethod(name, parameters) ?? throw new MissingMethodException(ILInstance.Type.FullName, name);

			protected object Call(IMethod method, params object[] arguments) => m_Domain.Invoke(method, ILInstance, arguments);

			// A part is recorded by the name of its class, wherever it was written.
			public override string ToString() => ILInstance.Type.Name;
		}

		sealed class ConditionAdaptor : CrossBindingAdaptor
		{
			public override Type BaseCLRType => typeof(ITacticsCondition<TContext>);
			public override Type AdaptorType => typeof(Adaptor);

			public override object CreateCLRInstance(ILRuntimeDomain appdomain, ILTypeInstance instance) =>
				new Adaptor(appdomain, instance);

			sealed class Adaptor : Forwarder, ITacticsCondition<TContext>
			{
				readonly IMethod m_Holds;

				public Adaptor(ILRuntimeDomain domain, ILTypeInstance instance)
					: base(domain, instance) => m_Holds = Find("Holds", 1);

				public bool Holds(TacticsView<TContext> view) => (bool)Call(m_Holds, view);
			}
		}

		sealed class ActionAdaptor : CrossBindingAdaptor
		{
			public override Type BaseCLRType => typeof(ITacticsAction<TContext>);
			public override Type AdaptorType => typeof(Adaptor);

			public override object CreateCLRInstance(ILRuntimeDomain appdomain, ILTypeInstance instance) =>
				new Adaptor(appdomain, instance);

			sealed class Adaptor : Forwarder, ITacticsAction<TContext>
			{
				readonly IMethod m_CanBeCutShort;
				readonly IMethod m_LimitSeconds;
				readonly IMethod m_IsDone;
				readonly IMethod m_Moves;
				readonly IMethod m_Move;

				public Adaptor(ILRuntimeDomain domain, ILTypeInstance instance)
					: base(domain, instance)
				{
					m_CanBeCutShort = Find("get_CanBeCutShort", 0);
					m_LimitSeconds = Find("get_LimitSeconds", 0);
					m_IsDone = Find("IsDone", 1);
					m_Moves = Find("Moves", 1);
					m_Move = Find("Move", 1);
				}

				public bool CanBeCutShort => (bool)Call(m_CanBeCutShort);

				public float LimitSeconds => (float)Call(m_LimitSeconds);

				public bool IsDone(TacticsView<TContext> view) => (bool)Call(m_IsDone, view);

				public bool Moves(TacticsView<TContext> view) => (bool)Call(m_Moves, view);

				public MoveIntent Move(TacticsView<TContext> view) => (MoveIntent)Call(m_Move, view);
			}
		}

		sealed class ChooserAdaptor : CrossBindingAdaptor
		{
			public override Type BaseCLRType => typeof(ITacticsChooser<TContext>);
			public override Type AdaptorType => typeof(Adaptor);

			public override object CreateCLRInstance(ILRuntimeDomain appdomain, ILTypeInstance instance) =>
				new Adaptor(appdomain, instance);

			sealed class Adaptor : Forwarder, ITacticsChooser<TContext>
			{
				readonly IMethod m_Choose;

				public Adaptor(ILRuntimeDomain domain, ILTypeInstance instance)
					: base(domain, instance) => m_Choose = Find("Choose", 2);

				public int Choose(TacticsView<TContext> view, IReadOnlyList<TacticsSubject> subjects) =>
					(int)Call(m_Choose, view, subjects);
			}
		}
	}
}
