using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Presentation;

internal static class SqdTone
{
    public static Color Rail(AvState state)
    {
        switch (state)
        {
            case AvState.Ready: return AvTheme.RailReady;
            case AvState.Caution: return AvTheme.RailCaution;
            case AvState.Danger: return AvTheme.RailDanger;
            case AvState.Info: return AvTheme.RailInfo;
            default: return AvTheme.RailInert;
        }
    }

    public static Color Text(AvState state)
    {
        if (state == AvState.Info) return AvStyleHost.FuiInk("chip info", AvTheme.RailInfo);
        return AvStyleHost.FuiInk(state == AvState.Inert ? "row-value" : "row-value " + AvStates.Class(state), AvTheme.TextPrimary);
    }

    public static Color Select => AvStyleHost.FuiBorder("cell", AvTheme.Selected, "on");

    public static AvIcon Glyph(AvState state)
    {
        switch (state)
        {
            case AvState.Ready: return AvIcon.CircleCheck;
            case AvState.Caution: return AvIcon.AlertTriangle;
            case AvState.Danger: return AvIcon.AlertCircle;
            default: return AvIcon.Circle;
        }
    }

    public static AvGaugeGraphic MakeBar(RectTransform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var g = go.AddComponent<AvGaugeGraphic>();
        g.Shape = AvGaugeShape.Bar;
        g.Track = AvTheme.Hairline;
        g.raycastTarget = false;
        return g;
    }

    public static void SetBar(AvGaugeGraphic bar, float value, Color fill, Color? track = null)
    {
        if (bar == null) return;
        Color nextTrack = track ?? AvTheme.Hairline;
        bool colorChanged = bar.FillColor != fill || bar.FillEnd != fill || bar.Track != nextTrack;
        if (colorChanged)
        {
            bar.Track = nextTrack;
            bar.FillColor = fill;
            bar.FillEnd = fill;
            bar.SetVerticesDirty();
        }
        bar.Value = value;
    }
}

internal sealed class AvPortrait : AvPart
{
    private readonly AvFrame frame;
    private readonly Image image;
    private readonly TMP_Text fallback;
    private readonly float height;
    private Vector2 area;
    private WingPilot shownPilot;
    private int pilotLook = int.MinValue, pilotFaction = int.MinValue;
    private bool pilotSet;

    public AvPortrait(RectTransform parent, string name, string fallbackWord = "NO VISUAL", float measuredHeight = AvGridTokens.Metric)
    {
        height = measuredHeight;
        Rect = AvLay.Child(parent, "Portrait " + name);
        frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(4f)); frame.Bracket = 4f; AvLay.Fill(frame.rectTransform);
        var go = new GameObject("Image", typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(Rect, false);
        image = go.AddComponent<Image>();
        image.type = Image.Type.Simple; image.preserveAspect = true; image.raycastTarget = false; image.enabled = false;
        fallback = AvText.Make(Rect, "Fallback", AvTextRole.Micro, fallbackWord, TextAlignmentOptions.Center, true);
        Restyle();
    }

    public string Help { set { frame.raycastTarget = value != null; AvHelpTip.Attach(frame.gameObject, value); } }

    public void Set(Sprite sprite)
    {
        pilotSet = false;
        if (image.sprite != sprite) image.sprite = sprite;
        bool has = sprite != null;
        if (image.enabled != has) image.enabled = has;
        AvBind.Active(fallback, !has);
        PlaceImage();
    }

    public void SetPilot(WingPilot pilot)
    {
        int currentFaction = pilot != null && pilot.PortraitFaction >= 0 ? pilot.PortraitFaction : PortraitFactions.Local;
        if (pilotSet && ReferenceEquals(pilot, shownPilot) && pilotLook == WingPilotRoster.LookVersion && pilotFaction == currentFaction) return;
        pilotSet = true; shownPilot = pilot; pilotLook = WingPilotRoster.LookVersion; pilotFaction = currentFaction;
        Sprite s = PilotPortrait.For(pilot);
        if (image.sprite != s) image.sprite = s;
        bool has = s != null;
        if (image.enabled != has) image.enabled = has;
        AvBind.Color(image, pilot != null ? Color.white : Color.white.WithAlpha(0.3f));
        AvBind.Active(fallback, !has);
        PlaceImage();
    }

    private void PlaceImage()
    {
        float w = area.x, h = area.y;
        Sprite sprite = image.sprite;
        if (sprite != null && sprite.rect.height > 0f && w > 0f && h > 0f)
        {
            float aspect = sprite.rect.width / sprite.rect.height;
            if (w / h > aspect) w = h * aspect; else h = w / aspect;
        }
        AvBind.Place((RectTransform)image.transform, 3f + (area.x - w) * .5f, 3f + (area.y - h) * .5f, w, h);
    }

    public override float Measure(float width) => height;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        area = new Vector2(Mathf.Max(0f, s.W - 6f), Mathf.Max(0f, s.H - 6f));
        PlaceImage();
        AvBind.Place(fallback.rectTransform, 4f, 4f, s.W - 8f, s.H - 8f);
    }

    public override void Restyle()
    {
        frame.PaintCard("card inert", AvTheme.SurfaceInert, AvTheme.Hairline);
        Color bc = AvStyleHost.FuiFill("card-bracket", AvTheme.Frame);
        if (frame.BracketColor != bc) { frame.BracketColor = bc; frame.SetVerticesDirty(); }
        AvBind.Color(fallback, AvInk.Muted);
    }
}

internal sealed class SqdProofStrip : AvPart
{
    private const float Height = 92f, Inset = 6f;
    private readonly AvFrame[] frames;
    private readonly Image[] images;
    private readonly bool[] hover;

    public SqdProofStrip(RectTransform parent, int count, Action<int> onPick, string help)
    {
        Rect = AvLay.Child(parent, "Proofs");
        frames = new AvFrame[count]; images = new Image[count]; hover = new bool[count];
        for (int i = 0; i < count; i++)
        {
            int index = i;
            frames[i] = AvFrame.Add(Rect, "Proof " + i, AvChamfer.Diagonal(4f));
            var go = new GameObject("Image", typeof(RectTransform), typeof(CanvasRenderer));
            go.transform.SetParent(frames[i].rectTransform, false);
            images[i] = go.AddComponent<Image>();
            images[i].preserveAspect = true; images[i].raycastTarget = false; images[i].enabled = false;
            AvLay.Fill((RectTransform)go.transform, Inset);
            AvHit hit = AvHit.On(frames[i]);
            hit.Hover = h => { hover[index] = h; Restyle(); };
            hit.Click = e => onPick?.Invoke(index);
            AvHelpTip.Attach(frames[i].gameObject, help);
        }
        Restyle();
    }

    public void Set(int index, Sprite sprite)
    {
        if (index < 0 || index >= images.Length || images[index].sprite == sprite) return;
        images[index].sprite = sprite; images[index].enabled = sprite != null;
    }

    public override float Measure(float width) => Height;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float cell = AvFlowMath.ColumnWidth(s.W, frames.Length, AvGridTokens.Gap);
        for (int i = 0; i < frames.Length; i++) AvLay.Place(frames[i].rectTransform, i * (cell + AvGridTokens.Gap), 0f, cell, s.H);
    }

    public override void Restyle()
    {
        AvStyle style = AvStyleHost.FuiStyle("card inert");
        Color fill = AvStyleHost.Resolve(style.Background, AvTheme.SurfaceInert);
        Color border = AvStyleHost.Resolve(style.Border, AvTheme.Hairline);
        Color select = SqdTone.Select;
        for (int i = 0; i < frames.Length; i++)
        {
            frames[i].Paint(fill, hover[i] ? select : border);
            float br = hover[i] ? 5f : 0f;
            if (frames[i].Bracket != br || frames[i].BracketColor != select)
            {
                frames[i].Bracket = br;
                frames[i].BracketColor = select;
                frames[i].SetVerticesDirty();
            }
        }
    }
}
