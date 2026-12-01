using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Dexc.Aging
{
	/// <summary>
	/// Writes the state of the game's virtual gamepad, as a person's hands would set it. The game reads it the way it
	/// reads a real gamepad.
	/// </summary>
	internal sealed class AgingPad<TContext>
	{
		private readonly Gamepad m_Gamepad;
		private AgingOperation<TContext> m_Operation;
		private bool m_Pressed;

		/// <param name="gamepad">Null in a test that only looks at <see cref="State"/>.</param>
		public AgingPad(Gamepad gamepad) => m_Gamepad = gamepad;

		/// <summary>What was written last.</summary>
		public GamepadState State { get; private set; }

		/// <summary>Whether an operation is keeping an input applied.</summary>
		public bool IsHolding => m_Operation != null;

		/// <summary>Gives the inputs of the operation: the presses for one frame, the rest until <see cref="Release"/>.</summary>
		public void Start(AgingOperation<TContext> operation, TContext context)
		{
			m_Operation = operation;
			m_Pressed = false;
			Write(context);
		}

		/// <summary>Call every frame: reads the values of the held inputs again, and lets go of what was only pressed.</summary>
		public void Update(TContext context)
		{
			if (m_Operation == null)
				return;
			var holds = false;
			foreach (var input in m_Operation.Inputs)
				holds |= input.IsHeld;
			if (!holds)
			{
				Release();
				return;
			}

			Write(context);
		}

		public void Release()
		{
			m_Operation = null;
			Queue(default);
		}

		private void Write(TContext context)
		{
			var state = default(GamepadState);
			foreach (var input in m_Operation.Inputs)
			{
				switch (input.Control)
				{
					case AgingInput<TContext>.Target.LeftStick:
						state.leftStick = Vector2.ClampMagnitude(input.Stick.Read(context), 1f);
						break;
					case AgingInput<TContext>.Target.RightStick:
						state.rightStick = Vector2.ClampMagnitude(input.Stick.Read(context), 1f);
						break;
					default:
						if (input.IsHeld || !m_Pressed)
							state = state.WithButton(input.Button);
						break;
				}
			}

			m_Pressed = true;
			Queue(state);
		}

		private void Queue(GamepadState state)
		{
			State = state;
			if (m_Gamepad != null && m_Gamepad.added)
				InputSystem.QueueStateEvent(m_Gamepad, state);
		}
	}

	/// <summary>The pointer the runner presses UI elements with: a mouse of its own, so the game's devices stay untouched.</summary>
	internal sealed class AgingPointer : IDisposable
	{
		private Mouse m_Mouse;
		private Vector2 m_Position;
		private int m_Down;

		/// <summary>Where it pressed last, in screen pixels.</summary>
		public Vector2 Position => m_Position;

		/// <summary>How many presses it gave.</summary>
		public int Presses { get; private set; }

		/// <summary>Moves to the point and presses. The button comes up on the next <see cref="Update"/>.</summary>
		public void Press(Vector2 screen)
		{
			if (m_Mouse == null || !m_Mouse.added)
				m_Mouse = InputSystem.AddDevice<Mouse>("Dexc Aging Pointer");
			m_Position = screen;
			InputSystem.QueueStateEvent(m_Mouse, new MouseState { position = screen });
			InputSystem.QueueStateEvent(m_Mouse, new MouseState { position = screen }.WithButton(MouseButton.Left));
			m_Down = 2;
			Presses++;
		}

		public void Update()
		{
			if (m_Down == 0 || --m_Down > 0)
				return;
			InputSystem.QueueStateEvent(m_Mouse, new MouseState { position = m_Position });
		}

		public void Dispose()
		{
			if (m_Mouse != null && m_Mouse.added)
				InputSystem.RemoveDevice(m_Mouse);
			m_Mouse = null;
		}
	}
}
