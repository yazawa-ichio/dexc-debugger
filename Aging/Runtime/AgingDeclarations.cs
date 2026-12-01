using System;
using UnityEngine;
using UnityEngine.InputSystem.LowLevel;

namespace Dexc.Aging
{
	/// <summary>One input on the virtual gamepad: which control, and what goes into it.</summary>
	public sealed class AgingInput<TContext>
	{
		internal enum Target
		{
			Button,
			LeftStick,
			RightStick,
		}

		private AgingInput(Target control, GamepadButton button, bool isHeld, IAgingValue<TContext, Vector2> stick)
		{
			Control = control;
			Button = button;
			IsHeld = isHeld;
			Stick = stick;
		}

		internal Target Control { get; }
		internal GamepadButton Button { get; }
		internal bool IsHeld { get; }
		internal IAgingValue<TContext, Vector2> Stick { get; }

		/// <summary>Presses the button and lets it go.</summary>
		public static AgingInput<TContext> Press(GamepadButton button) => new AgingInput<TContext>(Target.Button, button, false, null);

		/// <summary>Keeps the button down until the next operation is picked.</summary>
		public static AgingInput<TContext> Hold(GamepadButton button) => new AgingInput<TContext>(Target.Button, button, true, null);

		/// <summary>Keeps the stick where the value says, read again each frame, until the next operation is picked.</summary>
		public static AgingInput<TContext> LeftStick(IAgingValue<TContext, Vector2> value) =>
			new AgingInput<TContext>(Target.LeftStick, default, true, value ?? throw new ArgumentNullException(nameof(value)));

		/// <inheritdoc cref="LeftStick"/>
		public static AgingInput<TContext> RightStick(IAgingValue<TContext, Vector2> value) =>
			new AgingInput<TContext>(Target.RightStick, default, true, value ?? throw new ArgumentNullException(nameof(value)));
	}

	/// <summary>What a row picks: an operation, a command of the debug menu, a flow, or waiting.</summary>
	public sealed class AgingAction<TContext>
	{
		internal enum Type
		{
			Operation,
			Element,
			Command,
			Flow,
			Wait,
		}

		private AgingAction(Type kind, object target, float seconds)
		{
			Kind = kind;
			Target = target;
			Seconds = seconds;
		}

		internal Type Kind { get; }

		/// <summary>The operation, the element rule, the call of the command, the flow, or the condition waited for.</summary>
		internal object Target { get; }

		internal float Seconds { get; }

		public static AgingAction<TContext> Do(AgingOperation<TContext> operation) => Create(Type.Operation, operation);

		public static AgingAction<TContext> Do(IAgingElement<TContext> element) => Create(Type.Element, element);

		/// <summary>A command the game registered with the Dexc debug menu. It writes to the game, so only a shortcut may pick it.</summary>
		public static AgingAction<TContext> Command(DebugCommand command) =>
			Create(Type.Command, new AgingCommandCall.Plain(command ?? throw new ArgumentNullException(nameof(command))));

		/// <inheritdoc cref="Command(DebugCommand)"/>
		public static AgingAction<TContext> Command<TOutput>(DebugCommand<TOutput> command) =>
			Create(Type.Command, new AgingCommandCall.Plain<TOutput>(command ?? throw new ArgumentNullException(nameof(command))));

		/// <inheritdoc cref="Command(DebugCommand)"/>
		public static AgingAction<TContext> Command(AsyncDebugCommand command) =>
			Create(Type.Command, new AgingCommandCall.Async(command ?? throw new ArgumentNullException(nameof(command))));

		/// <inheritdoc cref="Command(DebugCommand)"/>
		public static AgingAction<TContext> Command<TOutput>(AsyncDebugCommand<TOutput> command) =>
			Create(Type.Command, new AgingCommandCall.Async<TOutput>(command ?? throw new ArgumentNullException(nameof(command))));

		public static AgingAction<TContext> Run(IAgingFlow<TContext> flow) => Create(Type.Flow, flow);

		/// <summary>Gives no input until the condition holds or the time is up. Waiting on nothing is not allowed.</summary>
		public static AgingAction<TContext> Wait(IAgingCondition<TContext> until, float seconds) =>
			new AgingAction<TContext>(Type.Wait, until ?? throw new ArgumentNullException(nameof(until)), seconds);

		private static AgingAction<TContext> Create(Type kind, object target) =>
			new AgingAction<TContext>(kind, target ?? throw new ArgumentNullException(nameof(target)), 0f);
	}

	/// <summary>One answer a person or an agent may give to a row that asks.</summary>
	public sealed class AgingOption<TContext>
	{
		public AgingOption(string label, AgingAction<TContext> action)
		{
			Label = label ?? throw new ArgumentNullException(nameof(label));
			Action = action ?? throw new ArgumentNullException(nameof(action));
		}

		internal string Label { get; }
		internal AgingAction<TContext> Action { get; }
	}

	/// <summary>One row of a selection rule. Rows are tried from the top, and the first whose condition holds is taken.</summary>
	public sealed class AgingRule<TContext>
	{
		private AgingRule(object scene, IAgingCondition<TContext> condition, AgingAction<TContext> action)
		{
			Scene = scene;
			Condition = condition;
			Action = action;
		}

		/// <summary>An <see cref="IAgingScene{TContext}"/> or an <see cref="AgingUIScene{TContext}"/>. Null in a row of a strategy.</summary>
		internal object Scene { get; }

		/// <summary>Null for a row that always holds.</summary>
		internal IAgingCondition<TContext> Condition { get; }

		/// <summary>Null for a row that asks.</summary>
		internal AgingAction<TContext> Action { get; }

		internal string Question { get; private set; }
		internal AgingImportance Importance { get; private set; }
		internal AgingOption<TContext>[] Options { get; private set; }

		public static AgingRule<TContext> In(IAgingScene<TContext> scene, IAgingCondition<TContext> condition, AgingAction<TContext> action) =>
			Create(scene ?? throw new ArgumentNullException(nameof(scene)), condition ?? throw new ArgumentNullException(nameof(condition)), action);

		public static AgingRule<TContext> In(IAgingScene<TContext> scene, AgingAction<TContext> action) =>
			Create(scene ?? throw new ArgumentNullException(nameof(scene)), null, action);

		public static AgingRule<TContext> In(AgingUIScene<TContext> scene, IAgingCondition<TContext> condition, AgingAction<TContext> action) =>
			Create(scene ?? throw new ArgumentNullException(nameof(scene)), condition ?? throw new ArgumentNullException(nameof(condition)), action);

		public static AgingRule<TContext> In(AgingUIScene<TContext> scene, AgingAction<TContext> action) =>
			Create(scene ?? throw new ArgumentNullException(nameof(scene)), null, action);

		/// <summary>A row of a strategy, which has no scene.</summary>
		public static AgingRule<TContext> When(IAgingCondition<TContext> condition, AgingAction<TContext> action) =>
			Create(null, condition ?? throw new ArgumentNullException(nameof(condition)), action);

		/// <summary>A row that asks for a judgment in place of picking.</summary>
		public static AgingRule<TContext> Ask(
			IAgingCondition<TContext> condition,
			string question,
			AgingImportance importance,
			params AgingOption<TContext>[] options
		)
		{
			if (options == null || options.Length == 0)
				throw new ArgumentException("A row that asks needs options.", nameof(options));
			return new AgingRule<TContext>(null, condition ?? throw new ArgumentNullException(nameof(condition)), null)
			{
				Question = question ?? throw new ArgumentNullException(nameof(question)),
				Importance = importance,
				Options = options,
			};
		}

		private static AgingRule<TContext> Create(object scene, IAgingCondition<TContext> condition, AgingAction<TContext> action) =>
			new AgingRule<TContext>(scene, condition, action ?? throw new ArgumentNullException(nameof(action)));
	}

	/// <summary>A change of a state value: up, down, or to anything else.</summary>
	public sealed class AgingChange<TContext>
	{
		private AgingChange(object value, AgingDirection direction)
		{
			Value = value ?? throw new ArgumentNullException(nameof(value));
			Direction = direction;
		}

		/// <summary>The <see cref="IAgingValue{TContext, T}"/> of one of the supported types.</summary>
		internal object Value { get; }

		internal AgingDirection Direction { get; }

		public static AgingChange<TContext> Of(IAgingValue<TContext, bool> value, AgingDirection direction) => new AgingChange<TContext>(value, direction);

		public static AgingChange<TContext> Of(IAgingValue<TContext, int> value, AgingDirection direction) => new AgingChange<TContext>(value, direction);

		public static AgingChange<TContext> Of(IAgingValue<TContext, long> value, AgingDirection direction) => new AgingChange<TContext>(value, direction);

		public static AgingChange<TContext> Of(IAgingValue<TContext, float> value, AgingDirection direction) => new AgingChange<TContext>(value, direction);

		public static AgingChange<TContext> Of(IAgingValue<TContext, string> value, AgingDirection direction) => new AgingChange<TContext>(value, direction);

		public static AgingChange<TContext> Of(IAgingValue<TContext, Vector2> value, AgingDirection direction) => new AgingChange<TContext>(value, direction);

		public static AgingChange<TContext> Of(IAgingValue<TContext, Vector3> value, AgingDirection direction) => new AgingChange<TContext>(value, direction);
	}

	/// <summary>What an operation is expected to bring about.</summary>
	public sealed class AgingReaction<TContext>
	{
		internal enum Type
		{
			SceneChanges,
			Changes,
			Reaches,
			Nothing,
		}

		private AgingReaction(Type kind, AgingChange<TContext> change, AgingBoundary<TContext> boundary)
		{
			Kind = kind;
			Change = change;
			Boundary = boundary;
		}

		internal Type Kind { get; }
		internal AgingChange<TContext> Change { get; }
		internal AgingBoundary<TContext> Boundary { get; }

		public static AgingReaction<TContext> SceneChanges() => new AgingReaction<TContext>(Type.SceneChanges, null, null);

		public static AgingReaction<TContext> Changes(AgingChange<TContext> change) =>
			new AgingReaction<TContext>(Type.Changes, change ?? throw new ArgumentNullException(nameof(change)), null);

		public static AgingReaction<TContext> Reaches(AgingBoundary<TContext> boundary) =>
			new AgingReaction<TContext>(Type.Reaches, null, boundary ?? throw new ArgumentNullException(nameof(boundary)));

		/// <summary>No reaction is the normal outcome.</summary>
		public static AgingReaction<TContext> Nothing() => new AgingReaction<TContext>(Type.Nothing, null, null);
	}

	/// <summary>The value a policy gives a parameter: fixed, or drawn from a distribution.</summary>
	public sealed class AgingSetting
	{
		internal enum Type
		{
			Fixed,
			Spread,
			Rate,
		}

		private AgingSetting(Type kind, AgingParameter parameter, float value, float deviation)
		{
			Kind = kind;
			Parameter = parameter ?? throw new ArgumentNullException(nameof(parameter));
			Value = value;
			Deviation = deviation;
		}

		internal Type Kind { get; }
		internal AgingParameter Parameter { get; }
		internal float Value { get; }
		internal float Deviation { get; }

		public static AgingSetting Fixed(AgingParameter parameter, float value) => new AgingSetting(Type.Fixed, parameter, value, 0f);

		/// <summary>Drawn each time a goal and policy pair starts.</summary>
		public static AgingSetting Spread(AgingParameter parameter, float mean, float deviation) => new AgingSetting(Type.Spread, parameter, mean, deviation);

		/// <summary>Drawn each time an operation runs: the share of runs meant to succeed.</summary>
		public static AgingSetting Rate(AgingParameter parameter, float rate) => new AgingSetting(Type.Rate, parameter, rate, 0f);
	}

	/// <summary>A result a policy should get: the share of runs of an action that come off.</summary>
	public sealed class AgingExpectation<TContext>
	{
		public AgingExpectation(AgingAction<TContext> action, float rate)
		{
			Action = action ?? throw new ArgumentNullException(nameof(action));
			Rate = rate;
		}

		internal AgingAction<TContext> Action { get; }
		internal float Rate { get; }
	}

	/// <summary>A goal and policy pair of a mission, and what the mission needs of it.</summary>
	public sealed class AgingMissionEntry<TContext>
	{
		/// <param name="limitScale">Multiplies the limits of the goal under this policy. One for no change.</param>
		public AgingMissionEntry(AgingStrategy<TContext> strategy, AgingPolicy<TContext> policy, AgingRequirement requirement, float limitScale)
		{
			Strategy = strategy ?? throw new ArgumentNullException(nameof(strategy));
			Policy = policy ?? throw new ArgumentNullException(nameof(policy));
			Requirement = requirement;
			LimitScale = limitScale;
		}

		internal AgingStrategy<TContext> Strategy { get; }
		internal AgingPolicy<TContext> Policy { get; }
		internal AgingRequirement Requirement { get; }
		internal float LimitScale { get; }
	}
}
