using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.Str;

internal sealed class StrCardBanner : AvPart
{
    private const float DefaultPlateH = 96f;
    private const float Pad = 10f;
    private const float PlateInset = 8f;
    private const float ClockW = 64f;
    private const float ClockH = 20f;
    private const int MaxArtBytes = 2 * 1024 * 1024;

    private readonly float plateH;
    private readonly AvFrame frame;
    private readonly Image rail;
    private readonly Image plateBack;
    private readonly RawImage art;
    private readonly AvFrame plateFrame;
    private readonly TMP_Text glyph;
    private readonly AvFrame clockFrame;
    private readonly TMP_Text clockText;
    private readonly TMP_Text title;
    private readonly TMP_Text body;

    private Sprite boundSprite;
    private string boundKey = string.Empty;
    private AvState state = AvState.Inert;

    public StrCardBanner(RectTransform parent, float plateHeight = DefaultPlateH)
    {
        plateH = Mathf.Max(36f, plateHeight);
        Rect = AvLay.Child(parent, "StrCardBanner");
        frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(6f));
        AvLay.Fill(frame.rectTransform);
        rail = AvLay.Solid(Rect, "Rail", Color.clear);

        plateBack = AvLay.Solid(Rect, "PlateBack", AvTheme.SurfaceInert);
        var artGo = new GameObject("Art", typeof(RectTransform), typeof(CanvasRenderer));
        artGo.transform.SetParent(Rect, false);
        art = artGo.AddComponent<RawImage>();
        art.raycastTarget = false;
        art.enabled = false;

        plateFrame = AvFrame.Add(Rect, "PlateFrame", AvChamfer.Diagonal(5f));
        plateFrame.Bracket = 5f;
        glyph = AvIcons.Make(Rect, AvIcon.Flag, 26f, AvTheme.Dim);
        clockFrame = AvFrame.Add(Rect, "ClockFrame", AvChamfer.Diagonal(4f));
        clockText = AvText.Make(Rect, "Clock", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.Center);
        AvText.Fit(clockText, false);

        title = AvText.Make(Rect, "Title", AvTextRole.Head, string.Empty, TextAlignmentOptions.TopLeft, true);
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
        if (!hasArt) AvIcons.Set(glyph, fallbackIcon, 26f);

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
        return PlateInset + plateH + 8f + th + bh + 6f;
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float w = Mathf.Max(40f, s.W - 2f * Pad);
        float pw = Mathf.Max(40f, s.W - 2f * PlateInset);
        AvLay.Place(rail.rectTransform, 0f, 3f, 2f, Mathf.Max(0f, s.H - 6f));
        AvLay.Place(plateBack.rectTransform, PlateInset, PlateInset, pw, plateH);
        AvLay.Place(art.rectTransform, PlateInset, PlateInset, pw, plateH);
        AvLay.Place(plateFrame.rectTransform, PlateInset, PlateInset, pw, plateH);
        if (boundSprite != null && boundSprite.texture != null && boundSprite.texture.width > 0 && boundSprite.texture.height > 0)
            art.uvRect = CropUv(boundSprite, pw, plateH);

        AvLay.Place(glyph.rectTransform, PlateInset + (pw - 26f) * 0.5f, PlateInset + (plateH - 26f) * 0.5f, 26f, 26f);
        float clockX = PlateInset + pw - ClockW - 6f;
        float clockY = PlateInset + 6f;
        AvLay.Place(clockFrame.rectTransform, clockX, clockY, ClockW, ClockH);
        AvLay.Place(clockText.rectTransform, clockX, clockY, ClockW, ClockH);

        float y = PlateInset + plateH + 8f;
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
        AvStyle cardStyle = AvStyleHost.FuiStyle("card");
        AvStyle rowStyle = AvStyleHost.FuiStyle("row", state);
        Color ink = state == AvState.Inert
            ? AvStyleHost.FuiInk("title", AvTheme.TextPrimary)
            : AvStyleHost.FuiInk("row-value", state, AvTheme.TextPrimary);
        Color border = state == AvState.Inert
            ? AvStyleHost.Resolve(cardStyle.Border, AvTheme.Hairline)
            : AvInk.State(state).WithAlpha(0.65f);
        frame.Paint(AvStyleHost.Resolve(cardStyle.Background, AvTheme.Surface), border);
        rail.color = state == AvState.Inert ? Color.clear : AvStyleHost.Resolve(rowStyle.Rail, AvTheme.RailInfo);
        plateBack.color = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
        plateFrame.Paint(Color.clear, AvStyleHost.FuiColor("hairline", AvTheme.Hairline));
        plateFrame.BracketColor = state == AvState.Inert
            ? AvStyleHost.FuiFill("card-bracket", AvTheme.Frame)
            : AvInk.State(state);
        plateFrame.SetVerticesDirty();
        glyph.color = ink.WithAlpha(0.8f);
        Color clockBack = AvStyleHost.FuiColor("ground", AvTheme.Ground).WithAlpha(0.92f);
        clockFrame.Paint(clockBack, border);
        clockText.color = ink;
        title.color = ink;
        body.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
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
