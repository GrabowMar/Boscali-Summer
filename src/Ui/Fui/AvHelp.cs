using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BoscaliSummer.Ui.Fui
{
    public sealed class AvHelpScope : MonoBehaviour
    {
        internal AvFooter Footer;
        public void Show(string text, string controlName = null) => Footer?.SetHint(text, controlName);
        public void Clear() => Footer?.SetHint(null);
    }

    public sealed class AvHelpTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private string text;
        private bool hovered;
        private AvHelpScope scope;

        public TMP_Text Label;

        public string Text
        {
            get => text;
            set { if (text == value) return; text = value; if (hovered && scope != null) { if (string.IsNullOrEmpty(value)) scope.Clear(); else Show(); } }
        }

        public static AvHelpTip Attach(GameObject target, string text, TMP_Text label = null)
        {
            if (target == null) return null;
            if (!target.TryGetComponent<AvHelpTip>(out var tip)) tip = target.AddComponent<AvHelpTip>();
            if (label != null) tip.Label = label;
            tip.Text = text;
            return tip;
        }

        private void Show() => scope.Show(text, Label != null ? Label.text : null);

        public void OnPointerEnter(PointerEventData e)
        {
            hovered = true;
            if (scope == null) scope = GetComponentInParent<AvHelpScope>();
            if (string.IsNullOrEmpty(text)) return;
            if (scope != null) Show();
        }

        public void OnPointerExit(PointerEventData e)
        {
            hovered = false;
            if (scope != null) scope.Clear();
        }

        private void OnDisable()
        {
            hovered = false;
            if (scope != null) scope.Clear();
        }
    }
}
