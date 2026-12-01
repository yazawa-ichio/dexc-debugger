using System.Collections.Generic;

namespace Dexc.Aging
{
	/// <summary>Stops and resumes the game's time, so that a real-time scene can wait for an answer.</summary>
	public interface IAgingPause
	{
		void Pause();

		void Resume();
	}

	/// <summary>
	/// The UI the game shows, told by the game. Without one, the runner looks through the whole UI by itself, which costs
	/// far more.
	/// </summary>
	public interface IAgingUISource
	{
		/// <summary>Called when the UI changed and when an operation is picked, not every frame.</summary>
		void Collect(AgingUIList list);
	}

	/// <summary>What <see cref="IAgingUISource"/> fills: the roots from back to front, each with its elements.</summary>
	public sealed class AgingUIList
	{
		internal readonly List<object> Roots = new List<object>();

		/// <summary>The kind of each root that is a dialog, by its place in <see cref="Roots"/>.</summary>
		internal readonly Dictionary<int, DebugDialogKind> Dialogs = new Dictionary<int, DebugDialogKind>();
		internal readonly List<AgingUIElement> Elements = new List<AgingUIElement>();

		/// <summary>Starts the elements of one UI root the game shows.</summary>
		public void Root(object root) => Roots.Add(root ?? throw new System.ArgumentNullException(nameof(root)));

		/// <summary>Starts the elements of one dialog the game shows, with its kind.</summary>
		public void Dialog(object root, DebugDialogKind kind)
		{
			Root(root);
			Dialogs[Roots.Count - 1] = kind;
		}

		/// <param name="eventName">The name of the event the game registered on it. Null when it has none.</param>
		/// <param name="target">What its position is taken from: a uGUI component or a UI Toolkit element.</param>
		public void Add(AgingUIRole role, string text, string value, bool isEnabled, string eventName, object target)
		{
			if (Roots.Count == 0)
				throw new System.InvalidOperationException("Call Root before Add.");
			Elements.Add(new AgingUIElement(Roots[Roots.Count - 1], role, text, value, isEnabled, eventName, target));
		}

		internal void Clear()
		{
			Roots.Clear();
			Dialogs.Clear();
			Elements.Clear();
		}
	}

	/// <summary>One UI element an operation can be given to.</summary>
	public sealed class AgingUIElement
	{
		internal AgingUIElement(object root, AgingUIRole role, string text, string value, bool isEnabled, string eventName, object target)
		{
			Root = root;
			Role = role;
			Text = text;
			Value = value;
			IsEnabled = isEnabled;
			EventName = eventName;
			Target = target;
		}

		internal object Root { get; }

		public AgingUIRole Role { get; }

		/// <summary>The text it shows.</summary>
		public string Text { get; }

		public string Value { get; }

		public bool IsEnabled { get; }

		/// <summary>The name of the event the game registered on it. Null when the game gave none.</summary>
		public string EventName { get; }

		/// <summary>What its position is taken from: a uGUI component or a UI Toolkit element.</summary>
		public object Target { get; }
	}
}
