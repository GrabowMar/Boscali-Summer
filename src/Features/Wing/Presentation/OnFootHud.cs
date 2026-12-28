using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation;

// The little the pilot sees on foot: a dot for the eyes, what the use key would do, the stamina line once a sprint has
// cost something, the keys for the first seconds, and a short blink when climbing in or out of a unit.
internal sealed class OnFootHud : MonoBehaviour
{
    private const int SortingOrder = 31000;
    private const float HintSeconds = 14f, BlinkSeconds = .45f;
    private static readonly Color Ink = new Color(.95f, .94f, .9f, 1f);
    private static readonly Color Winded = new Color(1f, .42f, .32f, 1f);

    private Image dot, page, staminaBack, staminaFill, blink;
    private TextMeshProUGUI prompt, hints;
    private string useKey = "E", shownFocus;
    private float shownAt, blinkAt = -10f, staminaAlpha;

    internal static OnFootHud Create(string leaveLabel)
    {
        var go = new GameObject("BoscaliSummer.OnFootHud", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        var hud = go.AddComponent<OnFootHud>();
        hud.Build(leaveLabel);
        return hud;
    }

    private void Build(string leaveLabel)
    {
        Canvas canvas = GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        CanvasScaler scaler = GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        var root = (RectTransform)transform;

        UnitControlSettings settings = UnitControlSettings.Instance;
        if (settings != null) useKey = Key(settings.OnFootUseKey.Value);
        string leaveKey = settings != null ? Key(settings.ReleaseControlKey.Value) : "BKSP";

        dot = Panel(root, "Dot", new Color(Ink.r, Ink.g, Ink.b, .6f), Vector2.zero, new Vector2(5f, 5f));
        page = Panel(root, "Page", new Color(.04f, .05f, .05f, .78f), Vector2.zero, Vector2.zero);
        prompt = Text(root, "Prompt", AvTextRole.Head, 23f, TextAlignmentOptions.Top);
        Anchor(prompt.rectTransform, new Vector2(.5f, .5f), new Vector2(0f, -50f), new Vector2(720f, 0f));
        prompt.rectTransform.pivot = new Vector2(.5f, 1f);
        prompt.textWrappingMode = TextWrappingModes.Normal;
        prompt.overflowMode = TextOverflowModes.Overflow;
        staminaBack = Panel(root, "Stamina", new Color(0f, 0f, 0f, .35f), new Vector2(0f, -96f), new Vector2(150f, 3f));
        staminaFill = Panel(staminaBack.rectTransform, "Fill", Ink, Vector2.zero, Vector2.zero);
        RectTransform fill = staminaFill.rectTransform;
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = Vector2.one;
        fill.pivot = new Vector2(0f, .5f);
        fill.offsetMin = fill.offsetMax = Vector2.zero;

        hints = Text(root, "Keys", AvTextRole.Label, 16f, TextAlignmentOptions.BottomLeft);
        hints.rectTransform.anchorMin = hints.rectTransform.anchorMax = hints.rectTransform.pivot = Vector2.zero;
        hints.rectTransform.anchoredPosition = new Vector2(48f, 44f);
        hints.rectTransform.sizeDelta = new Vector2(1400f, 30f);
        hints.characterSpacing = 4f;
        hints.text = "WASD  MOVE     SHIFT  SPRINT     CTRL  CROUCH     SPACE  JUMP     " + useKey + "  USE"
            + (string.IsNullOrEmpty(leaveLabel) ? "" : "     " + leaveKey + "  " + leaveLabel);

        blink = AvLay.Solid(root, "Blink", new Color(0f, 0f, 0f, 0f));
        AvLay.Fill(blink.rectTransform);
        blink.raycastTarget = false;
        shownAt = Time.unscaledTime;
    }

    private static string Key(KeyCode key) => key switch
    {
        KeyCode.Backspace => "BKSP",
        KeyCode.Return => "ENTER",
        _ => key.ToString().ToUpperInvariant()
    };

    private static Image Panel(RectTransform parent, string name, Color color, Vector2 at, Vector2 size)
    {
        Image image = AvLay.Solid(parent, name, color);
        image.raycastTarget = false;
        Anchor(image.rectTransform, new Vector2(.5f, .5f), at, size);
        return image;
    }

    private static TextMeshProUGUI Text(RectTransform parent, string name, AvTextRole role, float size, TextAlignmentOptions align)
    {
        TextMeshProUGUI text = AvText.Make(parent, name, role, "", align, false);
        AvText.Size(text, size);
        text.richText = false;
        text.raycastTarget = false;
        text.color = Ink;
        text.outlineWidth = .2f;
        text.outlineColor = new Color32(0, 0, 0, 170);
        return text;
    }

    private static void Anchor(RectTransform rect, Vector2 anchor, Vector2 at, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = at;
        rect.sizeDelta = size;
    }

    // A black blink that clears over half a second: covers the cut into or out of a unit.
    internal void Blink() => blinkAt = Time.unscaledTime;

    internal void Frame(bool walking, float stamina, bool winded, string focus)
    {
        float now = Time.unscaledTime;
        float sinceBlink = now - blinkAt;
        blink.color = new Color(0f, 0f, 0f, sinceBlink < BlinkSeconds ? 1f - sinceBlink / BlinkSeconds : 0f);

        bool show = walking && !DynamicMap.mapMaximized;
        dot.enabled = show;
        string wanted = show ? focus : null;
        if (wanted != shownFocus)
        {
            shownFocus = wanted;
            bool read = wanted != null && wanted.IndexOf('\n') >= 0;
            prompt.text = string.IsNullOrEmpty(wanted) ? "" : read ? wanted : useKey + "   " + AvStyleHost.Wording(wanted);
            page.enabled = read;
            if (read)
            {
                Vector2 size = prompt.GetPreferredValues(wanted, 720f, 0f);
                Anchor(page.rectTransform, new Vector2(.5f, .5f), new Vector2(0f, -50f - size.y * .5f), size + new Vector2(56f, 36f));
            }
        }

        staminaAlpha = Mathf.MoveTowards(staminaAlpha, show && stamina < .99f ? 1f : 0f, Time.unscaledDeltaTime * 3f);
        staminaBack.color = new Color(0f, 0f, 0f, .35f * staminaAlpha);
        Color tone = winded ? Winded : Ink;
        staminaFill.color = new Color(tone.r, tone.g, tone.b, .85f * staminaAlpha);
        staminaFill.rectTransform.localScale = new Vector3(Mathf.Clamp01(stamina), 1f, 1f);

        float hintAge = now - shownAt;
        hints.alpha = show ? Mathf.Clamp01((HintSeconds - hintAge) / 2f) * .7f : 0f;
    }
}
