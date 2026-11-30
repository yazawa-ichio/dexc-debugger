using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Dexc
{
	/// <summary>What a notice of the category <see cref="DebugNotice.Dialog"/> carries.</summary>
	public enum DebugDialogKind
	{
		Normal,
		Confirmation,
		Error,
	}

	/// <summary>
	/// Hears the notices of the categories it was added for. Called on the main thread, as the game calls.
	/// </summary>
	public interface IDebugNoticeListener
	{
		void OnNotice<T>(string category, T notice);
	}

	/// <summary>
	/// What the game tells tools that drive or watch it, so that they need not search the whole game to find out. A
	/// notice goes under a category, which says what kind of thing happened, and carries a value of the game's own
	/// choosing, which says which one. The game may tell of its own events under its own categories. The calls vanish
	/// from a build without DEXC_DEBUGGER.
	/// </summary>
	public static class DebugNotice
	{
		/// <summary>A dialog is about to be shown. Notify before it appears, with a <see cref="DebugDialogKind"/>.</summary>
		public const string Dialog = "Dialog";

		/// <summary>The scene changed. The notice says which scene.</summary>
		public const string Scene = "Scene";

		/// <summary>A UI root opened or closed. The notice says which UI.</summary>
		public const string UI = "UI";

		/// <summary>Work the game waits on, such as loading a scene, began. The notice says which work.</summary>
		public const string BusyBegan = "BusyBegan";

		/// <summary>The work told of with <see cref="BusyBegan"/> ended.</summary>
		public const string BusyEnded = "BusyEnded";

		[Conditional("DEXC_DEBUGGER")]
		public static void Notify<T>(string category, T notice)
		{
#if DEXC_DEBUGGER
			if (!DexcRoot.Current.NoticeListeners.TryGetValue(category, out var listeners))
				return;
			for (var index = listeners.Count - 1; index >= 0; index--)
				listeners[index].OnNotice(category, notice);
#endif
		}

		public static void AddListener(string category, IDebugNoticeListener listener)
		{
			if (category == null)
				throw new ArgumentNullException(nameof(category));
			if (listener == null)
				throw new ArgumentNullException(nameof(listener));
#if DEXC_DEBUGGER
			var all = DexcRoot.Current.NoticeListeners;
			if (!all.TryGetValue(category, out var listeners))
				all.Add(category, listeners = new List<IDebugNoticeListener>());
			listeners.Add(listener);
#endif
		}

		public static void RemoveListener(string category, IDebugNoticeListener listener)
		{
#if DEXC_DEBUGGER
			if (DexcRoot.Current.NoticeListeners.TryGetValue(category, out var listeners))
				listeners.Remove(listener);
#endif
		}
	}
}
