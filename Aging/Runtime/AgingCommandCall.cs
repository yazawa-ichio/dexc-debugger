using System.Threading.Tasks;

namespace Dexc.Aging
{
	/// <summary>
	/// Runs one command of the Dexc debug menu. The four base types of a command share no public base, so each has a call
	/// of its own that knows how to make its request.
	/// </summary>
	internal abstract class AgingCommandCall
	{
		private Task<CommandExecutionResult> m_Task;

		public abstract object Command { get; }

		public bool IsDone => m_Task != null && m_Task.IsCompleted;

		public bool Succeeded => IsDone && !m_Task.IsFaulted && m_Task.Result.Status == CommandExecutionStatus.Succeeded;

		public string Failure
		{
			get
			{
				if (!IsDone || Succeeded)
					return null;
				return m_Task.IsFaulted ? m_Task.Exception.GetBaseException().Message : m_Task.Result.Status + ": " + m_Task.Result.Message;
			}
		}

		public void Start()
		{
			try
			{
				m_Task = Run();
			}
			catch (System.Exception exception)
			{
				m_Task = Task.FromException<CommandExecutionResult>(exception);
			}
		}

		protected abstract Task<CommandExecutionResult> Run();

		public sealed class Plain : AgingCommandCall
		{
			private readonly DebugCommand m_Command;

			public Plain(DebugCommand command) => m_Command = command;

			public override object Command => m_Command;

			protected override Task<CommandExecutionResult> Run() => Task.FromResult(DebugCommand.Draft.CreateRequest(m_Command).Dispatch());
		}

		public sealed class Plain<TOutput> : AgingCommandCall
		{
			private readonly DebugCommand<TOutput> m_Command;

			public Plain(DebugCommand<TOutput> command) => m_Command = command;

			public override object Command => m_Command;

			protected override Task<CommandExecutionResult> Run() =>
				Task.FromResult<CommandExecutionResult>(DebugCommand.Draft.CreateRequest(m_Command).Dispatch());
		}

		public sealed class Async : AgingCommandCall
		{
			private readonly AsyncDebugCommand m_Command;

			public Async(AsyncDebugCommand command) => m_Command = command;

			public override object Command => m_Command;

			protected override Task<CommandExecutionResult> Run() => DebugCommand.Draft.CreateRequest(m_Command).DispatchAsync().AsTask();
		}

		public sealed class Async<TOutput> : AgingCommandCall
		{
			private readonly AsyncDebugCommand<TOutput> m_Command;

			public Async(AsyncDebugCommand<TOutput> command) => m_Command = command;

			public override object Command => m_Command;

			protected override async Task<CommandExecutionResult> Run() => await DebugCommand.Draft.CreateRequest(m_Command).DispatchAsync();
		}
	}
}
