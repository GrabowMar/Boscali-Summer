using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Picture card for the running world event on the Theater (STR) page: event art or a warning icon, a clock counting down
/// to its end, the title, and a text that says which side it affects.
/// </summary>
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
        frame.SetLeftBar(alert ? 3f : 0f, ink);
        frame.Paint(AvInk.Surface, Color.clear);
        plateBack.color = AvStyleHost.FuiColor("surface-sunken", AvInk.Ground);
        glyph.color = ink.WithAlpha(0.75f);
        clockFrame.Paint(AvInk.Ground.WithAlpha(0.92f), Color.clear);
        clockText.color = ink;
        title.color = alert ? ink : AvInk.Ink;
        body.color = AvInk.Dim;
    }

    private static Rect CropUv(Sprite sp, float dstW, float dstH)
    {
        Texture2D tex = sp.texture;
        Rect r = sp.textureRect;
        Rect src = new Rect(r.x / tex.width, r.y / tex.height, r.width / tex.width, r.height / tex.height);
        float srcAsp = r.width / r.height;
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

/// <summary>
/// Colours for the Theater (STR) page, and text rules that turn all-caps titles and log lines into normal case while
/// keeping acronyms such as SAM, FOB and HQ.
/// </summary>
internal static class StrUiKit
{
    public static Color PickedColor() => AvStyleHost.FuiColor("select", AvTheme.Accent);

    public static Color SunkenSurface() => AvStyleHost.FuiColor("surface-sunken", AvInk.Ground);

    public static Color RaisedSlot() => AvStyleHost.FuiColor("inert", AvInk.Raised);

    public static Color FriendlyBlue() => AvInk.Friendly;

    public static Color ObjectiveColor(WarObjectiveState state) => state switch
    {
        WarObjectiveState.UnderAttack => AvInk.State(AvState.Danger),
        WarObjectiveState.Threatened or WarObjectiveState.Withdrawing => AvInk.State(AvState.Caution),
        WarObjectiveState.Holding => AvInk.Friendly,
        WarObjectiveState.Target or WarObjectiveState.LeftAlone => AvInk.Dim,
        _ => AvInk.Ink, // our attack, like the reticle on the map; red is for what the enemy does to us
    };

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
        if (state != nextState)
        {
            state = nextState;
            Restyle();
        }
    }

    public void Place(float x, float y, float w, float h = 22f)
    {
        AvLay.Place(Rect, x, y, w, h);
        AvLay.Place(dot.rectTransform, 8f, (h - 6f) * 0.5f, 6f, 6f);
        AvLay.Place(label.rectTransform, 20f, 0f, Mathf.Max(0f, w - 28f), h);
    }

    public void Restyle()
    {
        Color c = state == AvState.Inert ? AvInk.Dim : AvInk.State(state);
        bool inert = state == AvState.Inert;
        back.Paint(inert ? StrUiKit.SunkenSurface() : c.WithAlpha(0.12f), Color.clear);
        dot.Paint(c, Color.clear);
        label.color = c;
    }
}

internal sealed class StrAvatar
{
    public readonly RectTransform Rect;
    private readonly AvFrame circle;
    private readonly TMP_Text text;

    public StrAvatar(RectTransform parent, string name = "Avatar")
    {
        Rect = AvLay.Child(parent, name);
        circle = AvFrame.Add(Rect, "Circle", default);
        circle.Radius = 0f;
        circle.Stroke = 0f;
        AvLay.Fill(circle.rectTransform);
        text = AvText.Make(Rect, "Initials", AvTextRole.Head, MfdStrings.Theater.Co, TextAlignmentOptions.Center);
        AvText.Fit(text, false);
        AvLay.Fill(text.rectTransform);
        Restyle();
    }

    public void Set(string initials) => AvText.Set(text, initials ?? MfdStrings.Theater.Co);

    public void Place(float x, float y, float size = 36f)
    {
        circle.Radius = 0f;
        AvLay.Place(Rect, x, y, size, size);
    }

    public void Restyle()
    {
        circle.Paint(StrUiKit.RaisedSlot(), Color.clear);
        text.color = AvInk.Ink;
    }
}
