using System;
using Cysharp.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation;

// The little the pilot sees on foot: a dot for the eyes, what the use key would do and what the thing it works reads, the
// stamina line once a sprint has cost something, the keys for the first seconds, the round edge of an eyepiece, and a blink
// when climbing in or out of a unit.
internal sealed class OnFootHud : MonoBehaviour
{
    private const int SortingOrder = 31000;
    internal const float BlinkSeconds = .45f;
    private const float HintSeconds = 14f, PromptAt = -50f, ReadoutGap = 18f;
    private const int LensTexels = 256;
    private static readonly Color Ink = new Color(.95f, .94f, .9f, 1f);
    private static readonly Color Winded = new Color(1f, .42f, .32f, 1f);

    private Image dot, page, staminaBack, staminaFill, blink;
    private RawImage lens;
    private Texture2D lensEdge;
    private TextMeshProUGUI prompt, readout, hints;
    private string useKey = "E", shownFocus, shownDetail;
    private ulong promptHash;
    private float shownAt, blinkAt = -10f, blinkFor = BlinkSeconds, staminaAlpha;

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

        lens = new GameObject("Lens", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        lens.rectTransform.SetParent(root, false);
        lens.raycastTarget = false;
        lens.color = Color.black;       // its texture is all alpha
        lens.enabled = false;
        AvLay.Fill(lens.rectTransform);

        dot = Panel(root, "Dot", new Color(Ink.r, Ink.g, Ink.b, .6f), Vector2.zero, new Vector2(5f, 5f));
        page = Panel(root, "Page", new Color(.04f, .05f, .05f, .78f), Vector2.zero, Vector2.zero);
        prompt = Text(root, "Prompt", AvTextRole.Head, 23f, TextAlignmentOptions.Top);
        Anchor(prompt.rectTransform, new Vector2(.5f, .5f), new Vector2(0f, -50f), new Vector2(720f, 0f));
        prompt.rectTransform.pivot = new Vector2(.5f, 1f);
        prompt.textWrappingMode = TextWrappingModes.Normal;
        prompt.overflowMode = TextOverflowModes.Overflow;
        readout = Text(root, "Readout", AvTextRole.Data, 17f, TextAlignmentOptions.TopLeft);
        readout.rectTransform.pivot = new Vector2(.5f, 1f);
        readout.textWrappingMode = TextWrappingModes.NoWrap;
        readout.overflowMode = TextOverflowModes.Overflow;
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

    // Black round a clear disc with a soft edge.
    private static Texture2D Edge()
    {
        var edge = new Texture2D(LensTexels, LensTexels, TextureFormat.Alpha8, false) { name = "OnFootLens", wrapMode = TextureWrapMode.Clamp };
        var alpha = new byte[LensTexels * LensTexels];
        for (int y = 0; y < LensTexels; y++)
            for (int x = 0; x < LensTexels; x++)
            {
                float out_ = new Vector2(x + .5f - LensTexels * .5f, y + .5f - LensTexels * .5f).magnitude / (LensTexels * .5f);
                alpha[y * LensTexels + x] = (byte)(255f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.86f, .95f, out_)));
            }
        edge.SetPixelData(alpha, 0);
        edge.Apply(false, true);
        return edge;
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

    private void OnDestroy()
    {
        if (lensEdge != null) Destroy(lensEdge);
    }

    // A black blink that clears over half a second, or as long as is slept: covers the cut into or out of a unit.
    internal void Blink(float seconds = BlinkSeconds)
    {
        blinkAt = Time.unscaledTime;
        blinkFor = Mathf.Max(seconds, .05f);
    }

    internal void Frame(bool walking, float stamina, bool winded, string focus, string detail, bool eyepiece)
    {
        float now = Time.unscaledTime;
        float sinceBlink = now - blinkAt;
        blink.color = new Color(0f, 0f, 0f, Mathf.Clamp01(1.5f * (1f - sinceBlink / blinkFor)));     // quite dark for the first third

        bool show = walking && !DynamicMap.mapMaximized;
        if (eyepiece && lensEdge == null) lens.texture = lensEdge = Edge();
        lens.enabled = show && eyepiece;
        if (lens.enabled)       // stays round on every screen
        {
            Rect area = ((RectTransform)transform).rect;
            float wide = area.width / Mathf.Max(area.height, 1f);
            lens.uvRect = new Rect(.5f - wide * .5f, 0f, wide, 1f);
        }
        dot.enabled = show && !eyepiece;
        string wanted = show ? focus : null, lines = show ? detail : null;
        if (wanted != shownFocus || lines != shownDetail)
        {
            shownFocus = wanted;
            shownDetail = lines;
            bool read = wanted != null && wanted.IndexOf('\n') >= 0, gauges = !read && !string.IsNullOrEmpty(lines);
            if (string.IsNullOrEmpty(wanted))
            {
                if (promptHash != 0UL)
                {
                    prompt.SetCharArray(Array.Empty<char>(), 0, 0);
                    promptHash = 0UL;
                }
            }
            else if (read)
            {
                using (var sb = ZString.CreateStringBuilder())
                {
                    sb.Append(wanted);
                    AvZString.Set(prompt, sb.AsArraySegment(), ref promptHash);
                }
            }
            else
            {
                using (var sb = ZString.CreateStringBuilder())
                {
                    sb.Append(useKey);
                    sb.Append("   ");
                    sb.Append(AvStyleHost.Wording(wanted));
                    AvZString.Set(prompt, sb.AsArraySegment(), ref promptHash);
                }
            }
            readout.text = gauges ? lines : "";
            page.enabled = read || gauges;
            if (page.enabled)
            {
                Vector2 size = read ? prompt.GetPreferredValues(wanted, 720f, 0f) : readout.GetPreferredValues(lines);
                float top = read ? PromptAt : PromptAt - prompt.GetPreferredValues(prompt.text, 720f, 0f).y - ReadoutGap;
                Anchor(page.rectTransform, new Vector2(.5f, .5f), new Vector2(0f, top - size.y * .5f), size + new Vector2(56f, read ? 36f : 24f));
                if (gauges)
                {
                    readout.rectTransform.sizeDelta = size;
                    readout.rectTransform.anchoredPosition = new Vector2(0f, top);
                }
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
