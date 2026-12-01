using UnityEngine;

namespace Dexc.Aging
{
	/// <summary>
	/// What the runner does with the UI itself: listing the elements when the game gives no <see cref="IAgingUISource"/>,
	/// finding where an element is on the screen, and putting a value into one.
	/// </summary>
	internal static partial class AgingUIAccess
	{
		/// <summary>
		/// Lists the elements of uGUI and UI Toolkit that are enabled, shown, and not under another element. It looks
		/// through every canvas and document, which is why a game with much UI should give a source instead.
		/// </summary>
		public static void Scan(AgingUIList list)
		{
#if DEXC_AGING_HAS_UGUI
			ScanUGUI(list);
#endif
#if DEXC_AGING_HAS_UITK
			ScanUIToolkit(list);
#endif
		}

		/// <summary>The middle of the element in screen pixels, from the bottom left.</summary>
		public static bool TryScreenPoint(object target, out Vector2 point)
		{
#if DEXC_AGING_HAS_UGUI
			if (TryPointUGUI(target, out point))
				return true;
#endif
#if DEXC_AGING_HAS_UITK
			if (TryPointUIToolkit(target, out point))
				return true;
#endif
			point = default;
			return false;
		}

		/// <summary>Puts text into an input field through the field's own handling, as the Input System carries no characters to it.</summary>
		public static bool Enter(object target, string text)
		{
#if DEXC_AGING_HAS_UGUI
			if (EnterUGUI(target, text))
				return true;
#endif
#if DEXC_AGING_HAS_UITK
			if (EnterUIToolkit(target, text))
				return true;
#endif
			return false;
		}

		/// <summary>Picks the item with the text from a dropdown.</summary>
		public static bool Select(object target, string item)
		{
#if DEXC_AGING_HAS_UGUI
			if (SelectUGUI(target, item))
				return true;
#endif
#if DEXC_AGING_HAS_UITK
			if (SelectUIToolkit(target, item))
				return true;
#endif
			return false;
		}
	}
}
