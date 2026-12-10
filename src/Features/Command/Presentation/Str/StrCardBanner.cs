using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.Str;

internal sealed class StrCardBanner : AvPart
{
    private const float PlateH = 96f;
    private const float Pad = 10f;
    private const float ClockW = 64f;
    private const float ClockH = 20f;
    private const int MaxArtBytes = 2 * 1024 * 1024;

    private readonly AvFrame frame;
    private readonly Image plateBack;
    private readonly RawImage art;
    private readonly TMP_Text glyph;
    private readonly AvFrame clockFrame;
    private readonly TMP_Text clockText;
    private readonly TMP_Text title;
    private readonly TMP_Text body;

    private Sprite boundSprite;
    private string boundKey = string.Empty;
    private AvState state = AvState.Inert;

    public StrCardBanner(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "StrCardBanner");
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f;
        frame.Stroke = 1f;
        frame.Bracket = 0f;
        AvLay.Fill(frame.rectTransform);

        plateBack = AvLay.Solid(Rect, "PlateBack", AvTheme.SurfaceInert);
        var artGo = new GameObject("Art", typeof(RectTransform), typeof(CanvasRenderer));
        artGo.transform.SetParent(Rect, false);
        art = artGo.AddComponent<RawImage>();
        art.raycastTarget = false;
        art.enabled = false;

        glyph = AvIcons.Make(Rect, AvIcon.Flag, 28f, AvTheme.Dim);
        clockFrame = AvFrame.Add(Rect, "ClockFrame", default);
        clockFrame.Radius = 0f;
        clockFrame.Stroke = 0f;
        clockFrame.Bracket = 0f;
        clockText = AvText.Make(Rect, "Clock", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.Center);
        AvText.Fit(clockText, false);

        title = AvText.Make(Rect, "Title", AvTextRole.Title, string.Empty, TextAlignmentOptions.TopLeft, true);
        body = AvText.Make(Rect, "Body", AvTextRole.ProseSmall, string.Empty, TextAlignmentOptions.TopLeft, true);
        Restyle();
    }

    public void Bind(string artKey, string titleText, string bodyText, string clockStr, AvState nextState, AvIcon fallbackIcon = AvIcon.Flag)
    {
        if (!string.Equals(boundKey, artKey ?? string.Empty, System.StringComparison.Ordinal))
        {
            boundKey = artKey ?? string.Empty;
            boundSprite = !string.IsNullOrEmpty(boundKey)
                ? AssetStore.Sprite("BoscaliSummer.EventsArt." + boundKey + ".jpg", 100f, MaxArtBytes)
                : null;
        }

        bool hasArt = boundSprite != null;
        art.texture = hasArt ? boundSprite.texture : null;
        art.enabled = hasArt;
        AvBind.Active(glyph, !hasArt);
        if (!hasArt) AvIcons.Set(glyph, fallbackIcon, 28f);

        bool hasClock = !string.IsNullOrEmpty(clockStr);
        AvBind.Active(clockFrame, hasClock);
        AvBind.Active(clockText, hasClock);
        AvText.Set(clockText, clockStr ?? string.Empty);

        bool grew = AvText.Set(title, titleText ?? string.Empty);
        grew |= AvText.Set(body, bodyText ?? string.Empty);
        if (nextState != state) { state = nextState; Restyle(); }
        if (grew) Changed();
    }

    public override float Measure(float width)
    {
        float w = Mathf.Max(40f, width - 2f * Pad);
        float th = string.IsNullOrEmpty(title.text) ? 0f : AvText.Height(title, w) + 4f;
        float bh = string.IsNullOrEmpty(body.text) ? 0f : AvText.Height(body, w) + 4f;
        return PlateH + 8f + th + bh + 6f;
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float w = Mathf.Max(40f, s.W - 2f * Pad);
        AvLay.Place(plateBack.rectTransform, 1f, 1f, s.W - 2f, PlateH);
        AvLay.Place(art.rectTransform, 1f, 1f, s.W - 2f, PlateH);
        if (boundSprite != null && boundSprite.texture != null && boundSprite.texture.width > 0 && boundSprite.texture.height > 0)
            art.uvRect = CropUv(boundSprite, s.W - 2f, PlateH);

        AvLay.Place(glyph.rectTransform, (s.W - 28f) * 0.5f, (PlateH - 28f) * 0.5f, 28f, 28f);
        float clockX = s.W - ClockW - 8f;
        AvLay.Place(clockFrame.rectTransform, clockX, 6f, ClockW, ClockH);
        AvLay.Place(clockText.rectTransform, clockX, 6f, ClockW, ClockH);

        float y = PlateH + 8f;
        if (!string.IsNullOrEmpty(title.text))
        {
            float th = AvText.Height(title, w);
            AvLay.Place(title.rectTransform, Pad, y, w, th);
            y += th + 4f;
        }
        if (!string.IsNullOrEmpty(body.text))
        {
            float bh = AvText.Height(body, w);
            AvLay.Place(body.rectTransform, Pad, y, w, bh);
        }
    }

    public override void Restyle()
    {
        Color ink = AvInk.State(state);
        bool alert = state == AvState.Caution || state == AvState.Danger;
        Color border = alert ? ink.WithAlpha(0.45f) : Color.clear;
        frame.SetTopSpecular(Color.white.WithAlpha(0.055f));
        frame.SetBracket(4f, (alert ? ink : AvInk.Hairline).WithAlpha(0.5f));
        frame.SetLeftBar(alert ? 3f : 0f, ink);
        frame.Paint(AvInk.Surface, border);
        plateBack.color = AvStyleHost.FuiColor("surface-sunken", AvInk.Ground);
        glyph.color = ink.WithAlpha(0.75f);
        clockFrame.Paint(AvInk.Ground.WithAlpha(0.92f), Color.clear);
        clockText.color = ink;
        title.color = state == AvState.Inert || state == AvState.Info ? AvInk.Ink : ink;
        body.color = AvInk.Dim;
    }

    private static Rect CropUv(Sprite sp, float dstW, float dstH)
    {
        Texture2D tex = sp.texture;
        Rect r = sp.textureRect;
        Rect src = new Rect(r.x / tex.width, r.y / tex.height, r.width / tex.width, r.height / tex.height);
        float srcAsp = (r.width / r.height);
        float dstAsp = dstW / Mathf.Max(1f, dstH);
        if (dstAsp > srcAsp)
        {
            float keep = src.height * srcAsp / dstAsp;
            return new Rect(src.x, src.y + (src.height - keep) * 0.5f, src.width, keep);
        }
        float keepW = src.width * dstAsp / srcAsp;
        return new Rect(src.x + (src.width - keepW) * 0.5f, src.y, keepW, src.height);
    }
}

internal enum StrApp6Shape : byte { Friendly, Hostile, Neutral, Unknown }

internal static class StrUiKit
{
    public static Color PickedColor() => AvStyleHost.FuiColor("picked", AvTheme.Picked);

    public static Color SunkenSurface() => AvStyleHost.FuiColor("surface-sunken", AvInk.Ground);

    public static Color RaisedSlot() => AvStyleHost.FuiColor("inert", AvInk.Raised);

    public static Color FriendlyBlue() => AvStyleHost.FuiColor("info", AvTheme.Unity(new Rgba(0.416f, 0.651f, 1.0f, 1.0f)));

    public static string InitialsOf(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "CO";
        string s = raw.Trim();
        if (s.StartsWith("GEN.", System.StringComparison.OrdinalIgnoreCase)) s = s.Substring(4).TrimStart();
        else if (s.StartsWith("GEN ", System.StringComparison.OrdinalIgnoreCase)) s = s.Substring(4).TrimStart();
        if (s.Length == 0) return "CO";
        int space = s.IndexOf(' ');
        if (space > 0 && space + 1 < s.Length)
            return char.ToUpperInvariant(s[0]).ToString() + char.ToUpperInvariant(s[space + 1]);
        return s.Length >= 2
            ? char.ToUpperInvariant(s[0]).ToString() + char.ToUpperInvariant(s[1])
            : char.ToUpperInvariant(s[0]).ToString();
    }

    public static string MixedTitle(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = raw.Trim();
        var sb = new System.Text.StringBuilder(s.Length);
        int i = 0;
        while (i < s.Length)
        {
            if (!char.IsLetterOrDigit(s[i]))
            {
                sb.Append(s[i]);
                i++;
                continue;
            }
            int start = i;
            while (i < s.Length && char.IsLetterOrDigit(s[i])) i++;
            string word = s.Substring(start, i - start);
            if (IsAcronym(word)) sb.Append(word.ToUpperInvariant());
            else
            {
                sb.Append(char.ToUpperInvariant(word[0]));
                for (int k = 1; k < word.Length; k++) sb.Append(char.ToLowerInvariant(word[k]));
            }
        }
        return sb.ToString();
    }

    // Wire headlines arrive in capitals; lower everything but acronyms and digit words so a feed row reads as a sentence.
    public static string Sentence(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        for (int k = 0; k < raw.Length; k++) if (char.IsLower(raw[k])) return raw;
        var sb = new System.Text.StringBuilder(raw.Length);
        bool first = true;
        for (int i = 0; i < raw.Length;)
        {
            if (!char.IsLetterOrDigit(raw[i])) { sb.Append(raw[i++]); continue; }
            int start = i;
            bool digit = false;
            while (i < raw.Length && char.IsLetterOrDigit(raw[i])) digit |= char.IsDigit(raw[i++]);
            string word = raw.Substring(start, i - start);
            sb.Append(digit || IsAcronym(word) ? word : first ? char.ToUpperInvariant(word[0]) + word.Substring(1).ToLowerInvariant() : word.ToLowerInvariant());
            first = false;
        }
        return sb.ToString();
    }

    private static bool IsAcronym(string w)
    {
        string u = w.ToUpperInvariant();
        return u == "DEFCON" || u == "MANPADS" || u == "HQ" || u == "SAM" || u == "AAA" || u == "EW" || u == "SOF" ||
               u == "FOB" || u == "OPS" || u == "AI" || u == "ATK" || u == "DEF" ||
               u == "RDY" || u == "II" || u == "III" || u == "IV" || u == "NE" ||
               u == "NW" || u == "SE" || u == "SW" || u == "BDF" || u == "PALA";
    }
}

internal sealed class StrPill
{
    public readonly RectTransform Rect;
    private readonly AvFrame back;
    private readonly AvFrame dot;
    private readonly TMP_Text label;
    private Color tintColor;
    private bool useCustomColor;
    private AvState state = AvState.Inert;

    public StrPill(RectTransform parent, string name = "Pill")
    {
        Rect = AvLay.Child(parent, name);
        back = AvFrame.Add(Rect, "Back", default);
        back.Radius = 0f;
        back.Stroke = 0f;
        AvLay.Fill(back.rectTransform);

        dot = AvFrame.Add(Rect, "Dot", default);
        dot.Radius = 0f;
        dot.Stroke = 0f;

        label = AvText.Make(Rect, "Label", AvTextRole.Label, string.Empty, TextAlignmentOptions.MidlineLeft);
        label.fontStyle = FontStyles.UpperCase;
        AvText.Fit(label, false);
        Restyle();
    }

    public float PreferredWidth => Mathf.Ceil(8f + 6f + 6f + AvText.Width(label) + 10f);

    public void Set(string text, AvState nextState)
    {
        AvText.Set(label, text ?? string.Empty);
        if (state != nextState || useCustomColor)
        {
            state = nextState;
            useCustomColor = false;
            Restyle();
        }
    }

    public void SetCustom(string text, Color ink)
    {
        AvText.Set(label, text ?? string.Empty);
        tintColor = ink;
        useCustomColor = true;
        Restyle();
    }

    public void Place(float x, float y, float w, float h = 22f)
    {
        AvLay.Place(Rect, x, y, w, h);
        AvLay.Place(dot.rectTransform, 8f, (h - 6f) * 0.5f, 6f, 6f);
        AvLay.Place(label.rectTransform, 20f, 0f, Mathf.Max(0f, w - 28f), h);
    }

    public void Restyle()
    {
        Color c = useCustomColor ? tintColor : (state == AvState.Inert ? AvInk.Dim : AvInk.State(state));
        bool inert = !useCustomColor && state == AvState.Inert;
        // A thin tinted outline over a faint fill reads as a status label; the old solid fill read as a second button.
        Color bg = inert ? AvInk.Raised : c.WithAlpha(0.08f);
        back.Stroke = inert ? 0f : 1f;
        back.SetVerticesDirty();
        back.Paint(bg, inert ? Color.clear : c.WithAlpha(0.55f));
        dot.Paint(c, Color.clear);
        label.color = c;
    }
}

internal sealed class StrAvatar
{
    public readonly RectTransform Rect;
    private readonly AvFrame circle;
    private readonly TMP_Text text;
    private readonly TMP_Text rankEmblem;
    private readonly bool tacticalBadge;
    private Color rimColor;
    private Color emblemColor;
    private bool hasCustomColors;

    public StrAvatar(RectTransform parent, string name = "Avatar", bool tacticalBadge = false)
    {
        this.tacticalBadge = tacticalBadge;
        Rect = AvLay.Child(parent, name);
        circle = AvFrame.Add(Rect, "Circle", default);
        circle.Radius = 0f;
        circle.Stroke = tacticalBadge ? 1f : 0f;
        AvLay.Fill(circle.rectTransform);
        if (tacticalBadge)
        {
            rankEmblem = AvIcons.Make(Rect, AvIcon.Star, 10f, Color.white);
            text = AvText.Make(Rect, "Initials", AvTextRole.DataSmall, MfdStrings.Theater.Co, TextAlignmentOptions.Center);
        }
        else
        {
            text = AvText.Make(Rect, "Initials", AvTextRole.Head, MfdStrings.Theater.Co, TextAlignmentOptions.Center);
        }
        AvText.Fit(text, false);
        if (!tacticalBadge) AvLay.Fill(text.rectTransform);
        Restyle();
    }

    public void Set(string initials) => AvText.Set(text, initials ?? MfdStrings.Theater.Co);

    public void SetBadge(string initials, AvIcon emblem, Color rim, Color emblemTint)
    {
        AvText.Set(text, initials ?? MfdStrings.Theater.Co);
        if (rankEmblem != null && emblem != AvIcon.None) AvIcons.Set(rankEmblem, emblem, 10f);
        rimColor = rim;
        emblemColor = emblemTint;
        hasCustomColors = true;
        Restyle();
    }

    public void Place(float x, float y, float size = 36f)
    {
        circle.Radius = 0f;
        AvLay.Place(Rect, x, y, size, size);
        if (tacticalBadge)
        {
            if (rankEmblem != null) AvLay.Place(rankEmblem.rectTransform, (size - 10f) * 0.5f, 3.5f, 10f, 10f);
            AvLay.Place(text.rectTransform, 2f, 13f, Mathf.Max(12f, size - 4f), Mathf.Max(14f, size - 15f));
        }
    }

    public void Restyle()
    {
        if (tacticalBadge)
        {
            Color rim = hasCustomColors ? rimColor : AvInk.Select;
            Color emb = hasCustomColors ? emblemColor : AvInk.State(AvState.Caution);
            circle.Paint(StrUiKit.SunkenSurface(), rim.WithAlpha(0.45f));
            circle.SetBracket(5f, rim.WithAlpha(0.85f));
            if (rankEmblem != null) rankEmblem.color = emb;
            text.color = AvInk.Ink;
            return;
        }
        circle.Paint(StrUiKit.RaisedSlot(), Color.clear);
        text.color = AvInk.Ink;
    }
}

internal sealed class StrApp6Mark : MaskableGraphic
{
    public StrApp6Shape Shape;

    public static StrApp6Mark Add(RectTransform parent, string name, StrApp6Shape shape)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var m = go.AddComponent<StrApp6Mark>();
        m.Shape = shape;
        m.raycastTarget = false;
        return m;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        Vector2 c = r.center;
        float t = 1.5f;
        switch (Shape)
        {
            case StrApp6Shape.Hostile:
                float d = Mathf.Min(r.width, r.height) * 0.42f;
                Segment(vh, new Vector2(c.x, c.y + d), new Vector2(c.x + d, c.y), t, color);
                Segment(vh, new Vector2(c.x + d, c.y), new Vector2(c.x, c.y - d), t, color);
                Segment(vh, new Vector2(c.x, c.y - d), new Vector2(c.x - d, c.y), t, color);
                Segment(vh, new Vector2(c.x - d, c.y), new Vector2(c.x, c.y + d), t, color);
                break;
            case StrApp6Shape.Neutral:
                float s = Mathf.Min(r.width, r.height) * 0.38f;
                Box(vh, c.x - s, c.y - s, c.x + s, c.y + s, t, color);
                break;
            default:
                float hw = Mathf.Min(6.5f, r.width * 0.46f);
                float hh = Mathf.Min(4.5f, r.height * 0.34f);
                Box(vh, c.x - hw, c.y - hh, c.x + hw, c.y + hh, t, color);
                break;
        }
    }

    private static void Box(VertexHelper vh, float x0, float y0, float x1, float y1, float t, Color c)
    {
        AvMesh.Quad(vh, x0, y1 - t, x1, y1, c);
        AvMesh.Quad(vh, x0, y0, x1, y0 + t, c);
        AvMesh.Quad(vh, x0, y0 + t, x0 + t, y1 - t, c);
        AvMesh.Quad(vh, x1 - t, y0 + t, x1, y1 - t, c);
    }

    private static void Segment(VertexHelper vh, Vector2 a, Vector2 b, float width, Color c)
    {
        Vector2 dir = (b - a).normalized;
        Vector2 n = new Vector2(-dir.y, dir.x) * (width * 0.5f);
        int idx = vh.currentVertCount;
        vh.AddVert(a - n, c, Vector4.zero);
        vh.AddVert(a + n, c, Vector4.zero);
        vh.AddVert(b + n, c, Vector4.zero);
        vh.AddVert(b - n, c, Vector4.zero);
        vh.AddTriangle(idx, idx + 1, idx + 2);
        vh.AddTriangle(idx, idx + 2, idx + 3);
    }
}

internal sealed class StrSectionBar : AvPart
{
    private readonly Image leftTick, rule, ruleCap;
    private readonly TMP_Text icon, title, summary;
    private readonly bool hasIcon;

    public StrSectionBar(RectTransform parent, string titleText, string summaryText = "", AvIcon leadingIcon = AvIcon.None)
    {
        Rect = AvLay.Child(parent, "SectionBar " + titleText);
        leftTick = AvLay.Solid(Rect, "Tick", Color.clear);
        hasIcon = leadingIcon != AvIcon.None;
        icon = hasIcon ? AvIcons.Make(Rect, leadingIcon, 14f, Color.white) : null;
        title = AvText.Make(Rect, "Title", AvTextRole.Head, titleText ?? string.Empty, TextAlignmentOptions.MidlineLeft);
        summary = AvText.Make(Rect, "Summary", AvTextRole.ProseSmall, summaryText ?? string.Empty, TextAlignmentOptions.MidlineRight);
        rule = AvLay.Solid(Rect, "Rule", Color.clear);
        ruleCap = AvLay.Solid(Rect, "RuleCap", Color.clear);
        rule.enabled = false;
        ruleCap.enabled = false;
        AvText.Fit(title, false);
        AvText.Fit(summary, false);
        Restyle();
    }

    public void Set(string titleText, string summaryText)
    {
        if (AvText.Set(title, titleText ?? string.Empty) | AvText.Set(summary, summaryText ?? string.Empty))
            Changed();
    }

    public void SetSummary(string summaryText) => AvText.Set(summary, summaryText ?? string.Empty);

    public override float Measure(float width) => 22f;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        AvLay.Place(leftTick.rectTransform, 0f, (s.H - 12f) * 0.5f, 2f, 12f);
        float textX = hasIcon ? 23f : 6f;
        if (hasIcon && icon != null) AvLay.Place(icon.rectTransform, 5f, (s.H - 14f) * 0.5f, 14f, 14f);
        float sw = summary.text.Length > 0 ? Mathf.Min(s.W * 0.5f, AvText.Width(summary) + 6f) : 0f;
        AvLay.Place(title.rectTransform, textX, 0f, Mathf.Max(0f, s.W - textX - sw - 8f), s.H);
        summary.gameObject.SetActive(summary.text.Length > 0);
        if (summary.text.Length > 0) AvLay.Place(summary.rectTransform, s.W - sw, 0f, sw, s.H);

        float ruleStart = textX + AvText.Width(title) + 10f;
        float ruleEnd = summary.text.Length > 0 ? s.W - sw - 10f : s.W - 2f;
        float gap = ruleEnd - ruleStart;
        bool showRule = gap >= 28f;
        rule.enabled = showRule;
        ruleCap.enabled = showRule;
        if (showRule)
        {
            AvLay.Place(rule.rectTransform, ruleStart, s.H * 0.5f, gap, 1f);
            AvLay.Place(ruleCap.rectTransform, ruleEnd - 1f, s.H * 0.5f - 1.5f, 1f, 4f);
        }
    }

    public override void Restyle()
    {
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        leftTick.color = select;
        if (icon != null) icon.color = select.WithAlpha(0.85f);
        title.color = AvInk.Ink;
        summary.color = AvInk.Dim;
        rule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline).WithAlpha(0.5f);
        ruleCap.color = AvStyleHost.FuiColor("frame", AvTheme.Frame).WithAlpha(0.75f);
    }
}
