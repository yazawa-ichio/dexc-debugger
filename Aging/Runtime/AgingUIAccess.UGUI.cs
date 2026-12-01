#if DEXC_AGING_HAS_UGUI
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Dexc.Aging
{
	/// <summary>The uGUI half of <see cref="AgingUIAccess"/>.</summary>
	internal static partial class AgingUIAccess
	{
		private static bool TryPointUGUI(object target, out Vector2 point)
		{
			if (target is Component component && component != null && component.transform is RectTransform rect)
			{
				var canvas = component.GetComponentInParent<Canvas>();
				var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
				point = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center));
				return true;
			}

			point = default;
			return false;
		}

		private static bool EnterUGUI(object target, string text)
		{
			if (target is TMPro.TMP_InputField tmp)
			{
				tmp.text = text;
				tmp.onEndEdit.Invoke(text);
				return true;
			}

			if (target is InputField field)
			{
				field.text = text;
				field.onEndEdit.Invoke(text);
				return true;
			}

			return false;
		}

		private static bool SelectUGUI(object target, string item)
		{
			if (target is TMPro.TMP_Dropdown tmp)
			{
				var index = tmp.options.FindIndex(option => option.text == item);
				if (index < 0)
					return false;
				tmp.value = index;
				return true;
			}

			if (target is Dropdown dropdown)
			{
				var index = dropdown.options.FindIndex(option => option.text == item);
				if (index < 0)
					return false;
				dropdown.value = index;
				return true;
			}

			return false;
		}

		private static void ScanUGUI(AgingUIList list)
		{
			var system = EventSystem.current;
			var hits = new List<RaycastResult>();
			var byCanvas = new Dictionary<Canvas, List<Selectable>>();
			var order = new List<Canvas>();
			foreach (var selectable in Selectable.allSelectablesArray)
			{
				if (!selectable.IsInteractable() || !selectable.isActiveAndEnabled)
					continue;
				var canvas = selectable.GetComponentInParent<Canvas>();
				if (canvas == null)
					continue;
				canvas = canvas.rootCanvas;
				if (system != null && TryScreenPoint(selectable, out var point))
				{
					hits.Clear();
					system.RaycastAll(new PointerEventData(system) { position = point }, hits);
					if (hits.Count > 0 && !hits[0].gameObject.transform.IsChildOf(selectable.transform))
						continue;
				}

				if (!byCanvas.TryGetValue(canvas, out var found))
				{
					byCanvas.Add(canvas, found = new List<Selectable>());
					order.Add(canvas);
				}

				found.Add(selectable);
			}

			order.Sort((left, right) => left.sortingOrder.CompareTo(right.sortingOrder));
			foreach (var canvas in order)
			{
				list.Root(canvas);
				foreach (var selectable in byCanvas[canvas])
					list.Add(Role(selectable), Label(selectable), Value(selectable), true, null, selectable);
			}
		}

		private static AgingUIRole Role(Selectable selectable)
		{
			switch (selectable)
			{
				case Button _:
					return AgingUIRole.Button;
				case Toggle _:
					return AgingUIRole.Toggle;
				case InputField _:
				case TMPro.TMP_InputField _:
					return AgingUIRole.TextField;
				case Slider _:
					return AgingUIRole.Slider;
				case Dropdown _:
				case TMPro.TMP_Dropdown _:
					return AgingUIRole.Dropdown;
				default:
					return AgingUIRole.Other;
			}
		}

		private static string Label(Selectable selectable)
		{
			var tmp = selectable.GetComponentInChildren<TMPro.TMP_Text>();
			if (tmp != null)
				return tmp.text;
			var text = selectable.GetComponentInChildren<Text>();
			return text != null ? text.text : selectable.name;
		}

		private static string Value(Selectable selectable)
		{
			switch (selectable)
			{
				case Toggle toggle:
					return toggle.isOn ? "true" : "false";
				case InputField field:
					return field.text;
				case TMPro.TMP_InputField field:
					return field.text;
				case Slider slider:
					return slider.value.ToString(System.Globalization.CultureInfo.InvariantCulture);
				default:
					return null;
			}
		}
	}
}
#endif
