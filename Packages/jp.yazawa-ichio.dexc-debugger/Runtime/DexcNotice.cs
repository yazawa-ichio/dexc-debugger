using System;
using System.Diagnostics;

namespace Dexc
{
	public enum DebugDialogKind
	{
		Normal,
		Confirmation,
		Error,
	}

	/// <summary>Hears what the game tells through <see cref="DebugNotice"/>. Called on the main thread, as the game calls.</summary>
	public interface IDebugNoticeListener
	{
		void OnDialogOpening(DebugDialogKind kind, string name);

		void OnSceneChanged(string name);

		void OnUIChanged();

		void OnBusyBegan(string name);

		void OnBusyEnded(string name);
	}

	/// <summary>
	/// What the game tells tools that drive or watch it, so that they need not search the whole game to find out. The
	/// calls vanish from a build without DEXC_DEBUGGER.
	/// </summary>
	public static class DebugNotice
	{
		/// <summary>Call before a dialog is shown.</summary>
		[Conditional("DEXC_DEBUGGER")]
		public static void DialogOpening(DebugDialogKind kind, string name)
		{
#if DEXC_DEBUGGER
			var listeners = DexcRoot.Current.NoticeListeners;
			for (var index = listeners.Count - 1; index >= 0; index--)
				listeners[index].OnDialogOpening(kind, name);
#endif
		}

		[Conditional("DEXC_DEBUGGER")]
		public static void SceneChanged(string name)
		{
#if DEXC_DEBUGGER
			var listeners = DexcRoot.Current.NoticeListeners;
			for (var index = listeners.Count - 1; index >= 0; index--)
				listeners[index].OnSceneChanged(name);
#endif
		}

		/// <summary>Call when a UI root opened or closed.</summary>
		[Conditional("DEXC_DEBUGGER")]
		public static void UIChanged()
		{
#if DEXC_DEBUGGER
			var listeners = DexcRoot.Current.NoticeListeners;
			for (var index = listeners.Count - 1; index >= 0; index--)
				listeners[index].OnUIChanged();
#endif
		}

		/// <summary>Call around work the game waits on, such as loading a scene.</summary>
		[Conditional("DEXC_DEBUGGER")]
		public static void BusyBegan(string name)
		{
#if DEXC_DEBUGGER
			var listeners = DexcRoot.Current.NoticeListeners;
			for (var index = listeners.Count - 1; index >= 0; index--)
				listeners[index].OnBusyBegan(name);
#endif
		}

		[Conditional("DEXC_DEBUGGER")]
		public static void BusyEnded(string name)
		{
#if DEXC_DEBUGGER
			var listeners = DexcRoot.Current.NoticeListeners;
			for (var index = listeners.Count - 1; index >= 0; index--)
				listeners[index].OnBusyEnded(name);
#endif
		}

		public static void AddListener(IDebugNoticeListener listener)
		{
			if (listener == null)
				throw new ArgumentNullException(nameof(listener));
#if DEXC_DEBUGGER
			DexcRoot.Current.NoticeListeners.Add(listener);
#endif
		}

		public static void RemoveListener(IDebugNoticeListener listener)
		{
#if DEXC_DEBUGGER
			DexcRoot.Current.NoticeListeners.Remove(listener);
#endif
		}
	}
}
