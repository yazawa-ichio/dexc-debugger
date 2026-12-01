#if DEXC_AGING_HAS_UITK
using UnityEngine;
using UnityEngine.UIElements;

namespace Dexc.Aging
{
	/// <summary>The UI Toolkit half of <see cref="AgingUIAccess"/>.</summary>
	internal static partial class AgingUIAccess
	{
		private static bool TryPointUIToolkit(object target, out Vector2 point)
		{
			if (target is VisualElement element && element.panel != null)
			{
				var root = element.panel.visualTree.worldBound;
				if (root.width > 0f && root.height > 0f)
				{
					var center = element.worldBound.center;
					point = new Vector2(center.x * Screen.width / root.width, Screen.height - center.y * Screen.height / root.height);
					return true;
				}
			}

			point = default;
			return false;
		}

		private static bool EnterUIToolkit(object target, string text)
		{
			if (target is TextField textField)
			{
				textField.value = text;
				return true;
			}

			return false;
		}

		private static bool SelectUIToolkit(object target, string item)
		{
			if (target is DropdownField dropdownField && dropdownField.choices.Contains(item))
			{
				dropdownField.value = item;
				return true;
			}

			return false;
		}

		private static void ScanUIToolkit(AgingUIList list)
		{
			var documents = Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None);
			System.Array.Sort(documents, (left, right) => left.sortingOrder.CompareTo(right.sortingOrder));
			foreach (var document in documents)
			{
				var root = document.rootVisualElement;
				if (root == null || root.panel == null)
					continue;
				var started = false;
				foreach (var element in root.Query<VisualElement>().Build())
				{
					var role = Role(element);
					if (role == AgingUIRole.Other || !element.enabledInHierarchy || !element.visible || element.resolvedStyle.display == DisplayStyle.None)
						continue;
					var picked = element.panel.Pick(element.worldBound.center);
					if (picked != null && picked != element && !element.Contains(picked))
						continue;
					if (!started)
					{
						list.Root(document);
						started = true;
					}

					list.Add(role, Label(element), Value(element), true, null, element);
				}
			}
		}

		private static AgingUIRole Role(VisualElement element)
		{
			switch (element)
			{
				case Button _:
					return AgingUIRole.Button;
				case Toggle _:
					return AgingUIRole.Toggle;
				case TextField _:
					return AgingUIRole.TextField;
				case Slider _:
				case SliderInt _:
					return AgingUIRole.Slider;
				case DropdownField _:
					return AgingUIRole.Dropdown;
				default:
					return AgingUIRole.Other;
			}
		}

		private static string Label(VisualElement element)
		{
			switch (element)
			{
				case TextElement text:
					return text.text;
				case BaseField<bool> field:
					return field.label;
				case BaseField<string> field:
					return field.label;
				case BaseField<float> field:
					return field.label;
				case BaseField<int> field:
					return field.label;
				default:
					return element.name;
			}
		}

		private static string Value(VisualElement element)
		{
			switch (element)
			{
				case BaseField<bool> field:
					return field.value ? "true" : "false";
				case BaseField<string> field:
					return field.value;
				case BaseField<float> field:
					return field.value.ToString(System.Globalization.CultureInfo.InvariantCulture);
				case BaseField<int> field:
					return field.value.ToString(System.Globalization.CultureInfo.InvariantCulture);
				default:
					return null;
			}
		}
	}
}
#endif
