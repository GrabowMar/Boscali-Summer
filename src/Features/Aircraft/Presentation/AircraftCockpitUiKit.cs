using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Resolved palette for a cockpit theme preset, backed by shipped .avss stylesheets via AvStyleHost.
/// </summary>
public readonly struct CockpitThemePalette
{
    public readonly Color Ground;
    public readonly Color Surface;
    public readonly Color Raised;
    public readonly Color Inert;
    public readonly Color Hairline;
    public readonly Color Frame;
    public readonly Color Ink;
    public readonly Color Dim;
    public readonly Color Muted;
    public readonly Color Accent;
    public readonly Color Primary;
    public readonly Color Ready;
    public readonly Color Caution;
    public readonly Color Danger;
    public readonly Color Info;
    public readonly Color Friendly;
    public readonly Color Hostile;

    public CockpitThemePalette(
        Color ground, Color surface, Color raised, Color inert,
        Color hairline, Color frame, Color ink, Color dim, Color muted,
        Color accent, Color primary, Color ready, Color caution, Color danger,
        Color info, Color friendly, Color hostile)
    {
        Ground = ground;
        Surface = surface;
        Raised = raised;
        Inert = inert;
        Hairline = hairline;
        Frame = frame;
        Ink = ink;
        Dim = dim;
        Muted = muted;
        Accent = accent;
        Primary = primary;
        Ready = ready;
        Caution = caution;
        Danger = danger;
        Info = info;
        Friendly = friendly;
        Hostile = hostile;
    }

    public Color ForSeverity(AlertSeverity severity)
    {
        switch (severity)
        {
            case AlertSeverity.Danger: return Danger;
            case AlertSeverity.Caution: return Caution;
            default: return Ready;
        }
    }

    public static AvThemeId ResolveThemeId(string styleSheetKey)
    {
        if (string.IsNullOrEmpty(styleSheetKey)) return AvThemeId.Portal;
        switch (styleSheetKey)
        {
            case "amber": return AvThemeId.Amber;
            case "nightops": return AvThemeId.NightOps;
            case "glass": return AvThemeId.Glass;
            case "phosphor": return AvThemeId.Phosphor;
            case "ace": return AvThemeId.Ace;
            case "steel": return AvThemeId.Steel;
            case "fieldops": return AvThemeId.FieldOps;
            case "tactical": return AvThemeId.Tactical;
            default: return AvThemeId.Portal;
        }
    }

    public static CockpitThemePalette Resolve(CockpitThemePreset preset) =>
        Resolve(CockpitThemeCatalog.Get(preset));

    public static CockpitThemePalette Resolve(in CockpitThemeSpec spec)
    {
        AvPalette pal = AvStyleHost.PreviewPalette(ResolveThemeId(spec.StyleSheetKey));
        Color ground = AvTheme.Unity(pal.Ground);
        Color surface = AvTheme.Unity(pal.Surface);
        Color raised = AvTheme.Unity(pal.SurfaceRaised);
        Color inert = AvTheme.Unity(pal.SurfaceInert);
        Color hairline = AvTheme.Unity(pal.Hairline);
        Color frame = AvTheme.Unity(pal.Frame);
        Color ink = AvTheme.Unity(pal.Ink);
        Color dim = AvTheme.Unity(pal.InkDim);
        Color muted = AvTheme.Unity(pal.InkMuted);
        Color ready = AvTheme.Unity(pal.Ready);
        Color caution = AvTheme.Unity(pal.Caution);
        Color danger = AvTheme.Unity(pal.Danger);
        Color info = AvTheme.Unity(pal.Info);
        Color friendly = AvTheme.Unity(pal.RoleFriendly);
        Color hostile = AvTheme.Unity(pal.RoleHostile);

        Color accent = ResolveRole(in pal, spec.AccentRole, AvInk.Select);
        Color primary = ResolveRole(in pal, spec.PrimaryRole, AvInk.Key);
        Color cautionColor = ResolveRole(in pal, spec.CautionRole, caution);
        Color dangerColor = ResolveRole(in pal, spec.DangerRole, danger);

        return new CockpitThemePalette(
            ground, surface, raised, inert,
            hairline, frame, ink, dim, muted,
            accent, primary, ready, cautionColor, dangerColor,
            info, friendly, hostile);
    }

    public static Color ResolveRole(in AvPalette pal, string role, Color fallback)
    {
        if (!string.IsNullOrEmpty(role) && pal.TryRole(role, out Rgba resolved))
            return AvTheme.Unity(resolved);
        return AvStyleHost.FuiColor(role, fallback);
    }
}

/// <summary>
/// Statically cached procedural scanline and vignette textures (zero bundle bloat).
/// </summary>
public static class CockpitScreenTextures
{
    private static Texture2D scanlineTex;
    private static Texture2D vignetteTex;

    public static Texture2D ScanlineTexture
    {
        get
        {
            if (scanlineTex != null) return scanlineTex;
            scanlineTex = new Texture2D(1, 4, TextureFormat.RGBA32, false)
            {
                name = "AircraftUi_Scanline",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
                hideFlags = HideFlags.HideAndDontSave
            };
            scanlineTex.SetPixel(0, 0, Color.black.WithAlpha(0.32f));
            scanlineTex.SetPixel(0, 1, Color.black.WithAlpha(0.04f));
            scanlineTex.SetPixel(0, 2, Color.white.WithAlpha(0.02f));
            scanlineTex.SetPixel(0, 3, Color.black.WithAlpha(0.06f));
            scanlineTex.Apply(false, true);
            return scanlineTex;
        }
    }

    public static Texture2D VignetteTexture
    {
        get
        {
            if (vignetteTex != null) return vignetteTex;
            const int size = 128;
            vignetteTex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "AircraftUi_Vignette",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size * 2f - 1f;
                    float dist = Mathf.Sqrt(nx * nx * 0.92f + ny * ny * 1.08f);
                    float a = Mathf.Clamp01((dist - 0.58f) / 0.72f);
                    a = a * a * 0.52f;
                    vignetteTex.SetPixel(x, y, Color.black.WithAlpha(a));
                }
            }
            vignetteTex.Apply(false, true);
            return vignetteTex;
        }
    }

    public static void DisposeAll()
    {
        if (scanlineTex != null)
        {
            UnityEngine.Object.Destroy(scanlineTex);
            scanlineTex = null;
        }
        if (vignetteTex != null)
        {
            UnityEngine.Object.Destroy(vignetteTex);
            vignetteTex = null;
        }
    }
}

/// <summary>
/// Shared helper primitives for standardized animated cockpit UI construction.
/// </summary>
public static class AircraftCockpitUiKit
{
    public static Color WithAlpha(Color c, float a) => c.WithAlpha(Mathf.Clamp01(a));

    public static void Place(RectTransform rt, LayoutRect r) => AvLay.Place(rt, r.X, r.Y, r.W, r.H);

    public static TextMeshProUGUI MakeLabel(
        RectTransform parent,
        string name,
        AvTextRole role,
        string text,
        Color color,
        TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft,
        bool wrap = false)
    {
        TextMeshProUGUI t = AvText.Make(parent, name, role, text, align, wrap);
        t.color = color;
        t.raycastTarget = false;
        return t;
    }

    /// <summary>
    /// Builds a complete chamfered cockpit screen shell with header, content, optional telemetry rail,
    /// footer annunciators + softkeys, corner registration brackets, scanline sweep, and vignette.
    /// </summary>
    public static CockpitShellView BuildScreenShell(
        RectTransform parent,
        string name,
        float width,
        float height,
        in CockpitThemeSpec spec,
        string pageTitle,
        string callsign = null,
        string[] softkeys = null,
        float railFraction = -1f)
    {
        CockpitCanvasLayout layout = CockpitCanvasLayout.Compute(width, height, in spec, railFraction);
        CockpitThemePalette palette = CockpitThemePalette.Resolve(in spec);

        RectTransform root = AvLay.Child(parent, name);
        AvLay.Place(root, 0f, 0f, layout.Canvas.W, layout.Canvas.H);

        // Outer glass ground and tactical chamfered frame
        AvFrame ground = AvFrame.Add(root, "Ground", default);
        ground.TacticalCut = Mathf.Clamp(spec.BracketLength * 0.7f, 4f, 10f);
        ground.Stroke = 1.2f;
        ground.Shade = 0.045f;
        ground.Paint(palette.Ground, palette.Frame.WithAlpha(0.75f));
        AvLay.Fill(ground.rectTransform);

        // Corner registration brackets
        CornerBracketsGraphic brackets = CornerBracketsGraphic.Create(root, "Brackets", spec.BracketLength, 1.8f, palette.Accent.WithAlpha(0.85f));
        AvLay.Fill(brackets.rectTransform, 2f);

        // Header strip
        RectTransform headerRt = AvLay.Child(root, "Header");
        Place(headerRt, layout.Header);

        AvFrame headerBg = AvFrame.Add(headerRt, "HeaderBg", default);
        headerBg.Stroke = 1f;
        headerBg.SetLeftBar(3f, palette.Accent);
        headerBg.SetTopSpecular(palette.Primary.WithAlpha(0.28f));
        headerBg.Paint(palette.Surface.WithAlpha(0.92f), palette.Hairline);
        AvLay.Fill(headerBg.rectTransform);

        float pad = Mathf.Max(6f, spec.GridPad * 0.75f);
        float tagW = Mathf.Min(110f, layout.Header.W * 0.28f);
        string tagText = string.IsNullOrEmpty(callsign) ? spec.AirframeTag : callsign;
        TextMeshProUGUI tagLabel = MakeLabel(headerRt, "Tag", AvTextRole.Micro, tagText, palette.Accent);
        AvText.Fit(tagLabel, false);
        AvLay.Place(tagLabel.rectTransform, pad + 3f, 0f, tagW, layout.Header.H);

        float statusW = Mathf.Min(118f, layout.Header.W * 0.28f);
        float dotSize = 8f;
        Image statusDot = AvLay.Solid(headerRt, "StatusDot", palette.Ready);
        AvLay.Place(statusDot.rectTransform, layout.Header.W - statusW - dotSize - pad - 4f, (layout.Header.H - dotSize) * 0.5f, dotSize, dotSize);

        TextMeshProUGUI busLabel = MakeLabel(headerRt, "BusStatus", AvTextRole.DataSmall, "BUS OK", palette.Dim, TextAlignmentOptions.MidlineRight);
        AvText.Fit(busLabel, false);
        AvLay.Place(busLabel.rectTransform, layout.Header.W - statusW - pad, 0f, statusW, layout.Header.H);

        float titleX = pad + tagW + 10f;
        float titleW = Mathf.Max(40f, layout.Header.W - titleX - statusW - dotSize - pad - 12f);
        TextMeshProUGUI titleLabel = MakeLabel(headerRt, "Title", AvTextRole.Head, pageTitle ?? "", palette.Ink, TextAlignmentOptions.Center);
        AvText.Fit(titleLabel, false);
        AvLay.Place(titleLabel.rectTransform, titleX, 0f, titleW, layout.Header.H);

        // Content container
        RectTransform contentRt = AvLay.Child(root, "Content");
        Place(contentRt, layout.Content);

        // Optional telemetry rail
        RectTransform railRt = null;
        if (layout.HasRail)
        {
            railRt = AvLay.Child(root, "TelemetryRail");
            Place(railRt, layout.Rail);

            AvFrame railBg = AvFrame.Add(railRt, "RailBg", default);
            railBg.Stroke = 1f;
            railBg.Recessed = true;
            railBg.SetLeftBar(2f, palette.Hairline);
            railBg.Paint(palette.Inert.WithAlpha(0.75f), palette.Hairline.WithAlpha(0.7f));
            AvLay.Fill(railBg.rectTransform);
        }

        // Footer annunciator + softkey strip
        RectTransform footerRt = AvLay.Child(root, "Footer");
        Place(footerRt, layout.Footer);

        AvFrame footerBg = AvFrame.Add(footerRt, "FooterBg", default);
        footerBg.Stroke = 1f;
        footerBg.Paint(palette.Surface.WithAlpha(0.92f), palette.Hairline);
        AvLay.Fill(footerBg.rectTransform);

        const int pillCount = 3;
        float pillH = Mathf.Max(16f, layout.Footer.H - 8f);
        float pillY = (layout.Footer.H - pillH) * 0.5f;
        float pillW = Mathf.Clamp(layout.Footer.W * 0.11f, 44f, 64f);
        float pillGap = 4f;

        var cautionPillBg = AvLay.Solid(footerRt, "CautionPill", palette.Inert);
        AvLay.Place(cautionPillBg.rectTransform, 6f, pillY, pillW, pillH);
        var cautionPillTxt = MakeLabel(footerRt, "CautionText", AvTextRole.Micro, "CAUT", palette.Muted, TextAlignmentOptions.Center);
        AvText.Fit(cautionPillTxt, false);
        AvLay.Place(cautionPillTxt.rectTransform, 6f, pillY, pillW, pillH);

        float warnX = 6f + pillW + pillGap;
        var dangerPillBg = AvLay.Solid(footerRt, "DangerPill", palette.Inert);
        AvLay.Place(dangerPillBg.rectTransform, warnX, pillY, pillW, pillH);
        var dangerPillTxt = MakeLabel(footerRt, "DangerText", AvTextRole.Micro, "WARN", palette.Muted, TextAlignmentOptions.Center);
        AvText.Fit(dangerPillTxt, false);
        AvLay.Place(dangerPillTxt.rectTransform, warnX, pillY, pillW, pillH);

        float ackX = warnX + pillW + pillGap;
        var ackPillBg = AvLay.Solid(footerRt, "AckPill", palette.Inert);
        AvLay.Place(ackPillBg.rectTransform, ackX, pillY, pillW * 0.85f, pillH);
        var ackPillTxt = MakeLabel(footerRt, "AckText", AvTextRole.Micro, "ACK", palette.Muted, TextAlignmentOptions.Center);
        AvText.Fit(ackPillTxt, false);
        AvLay.Place(ackPillTxt.rectTransform, ackX, pillY, pillW * 0.85f, pillH);

        float keysStartX = ackX + pillW * 0.85f + 10f;
        float keysTotalW = Mathf.Max(0f, layout.Footer.W - keysStartX - 6f);
        int keyCount = softkeys != null ? Math.Min(softkeys.Length, 6) : 0;
        bool showSoftkeys = keyCount > 0 && keysTotalW > 30f;
        var keyLabels = showSoftkeys ? new TextMeshProUGUI[keyCount] : Array.Empty<TextMeshProUGUI>();
        var keyBars = showSoftkeys ? new Image[keyCount] : Array.Empty<Image>();

        if (showSoftkeys)
        {
            float keyW = (keysTotalW - (keyCount - 1) * 4f) / keyCount;
            for (int i = 0; i < keyCount; i++)
            {
                float kx = keysStartX + i * (keyW + 4f);
                Image bar = AvLay.Solid(footerRt, "SoftkeyBar_" + i, palette.Hairline);
                AvLay.Place(bar.rectTransform, kx, layout.Footer.H - 4f, keyW, 2f);
                keyBars[i] = bar;

                TextMeshProUGUI kl = MakeLabel(footerRt, "Softkey_" + i, AvTextRole.Micro, softkeys[i] ?? "", palette.Dim, TextAlignmentOptions.Center);
                AvText.Fit(kl, false);
                AvLay.Place(kl.rectTransform, kx, 2f, keyW, layout.Footer.H - 6f);
                keyLabels[i] = kl;
            }
        }
        _ = pillCount;

        // Ambient scanline & rolling refresh beam overlay
        ScanlineSweepOverlay scanlines = ScanlineSweepOverlay.Create(root, "Scanlines", layout.Canvas.H, spec.ScanlinePeriod, spec.ScanlineAlpha, palette.Primary);

        // Soft radial vignette
        var vigGo = new GameObject("Vignette", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
        var vigRt = (RectTransform)vigGo.transform;
        vigRt.SetParent(root, false);
        AvLay.Fill(vigRt);
        var vigImg = vigGo.GetComponent<RawImage>();
        vigImg.texture = CockpitScreenTextures.VignetteTexture;
        vigImg.color = Color.white.WithAlpha(0.75f);
        vigImg.raycastTarget = false;

        return new CockpitShellView(
            root, ground, brackets, headerRt, contentRt, railRt, footerRt,
            tagLabel, titleLabel, busLabel, statusDot,
            cautionPillBg, cautionPillTxt, dangerPillBg, dangerPillTxt, ackPillBg, ackPillTxt,
            keyLabels, keyBars, scanlines, layout, palette, spec);
    }

    public static void EmitQuad(VertexHelper vh, float x0, float y0, float x1, float y1, Color c0, Color c1, Color c2, Color c3)
    {
        int i = vh.currentVertCount;
        vh.AddVert(new Vector3(x0, y0), c0, Vector4.zero);
        vh.AddVert(new Vector3(x0, y1), c1, Vector4.zero);
        vh.AddVert(new Vector3(x1, y1), c2, Vector4.zero);
        vh.AddVert(new Vector3(x1, y0), c3, Vector4.zero);
        vh.AddTriangle(i, i + 1, i + 2);
        vh.AddTriangle(i, i + 2, i + 3);
    }

    public static void EmitQuad(VertexHelper vh, float x0, float y0, float x1, float y1, Color c) =>
        EmitQuad(vh, x0, y0, x1, y1, c, c, c, c);

    public static void EmitLine(VertexHelper vh, Vector2 a, Vector2 b, float thickness, Color c)
    {
        Vector2 d = b - a;
        float len = d.magnitude;
        if (len < 0.001f) return;
        float half = thickness * 0.5f;
        Vector2 n = new Vector2(-d.y / len * half, d.x / len * half);
        int i = vh.currentVertCount;
        vh.AddVert(new Vector3(a.x + n.x, a.y + n.y), c, Vector4.zero);
        vh.AddVert(new Vector3(b.x + n.x, b.y + n.y), c, Vector4.zero);
        vh.AddVert(new Vector3(b.x - n.x, b.y - n.y), c, Vector4.zero);
        vh.AddVert(new Vector3(a.x - n.x, a.y - n.y), c, Vector4.zero);
        vh.AddTriangle(i, i + 1, i + 2);
        vh.AddTriangle(i, i + 2, i + 3);
    }

    public static void EmitArc(
        VertexHelper vh,
        Vector2 center,
        float innerR,
        float outerR,
        float startRad,
        float endRad,
        int segments,
        Color startColor,
        Color endColor)
    {
        if (segments < 1 || outerR <= innerR || Mathf.Abs(endRad - startRad) < 0.0005f) return;
        int baseIdx = vh.currentVertCount;
        for (int i = 0; i <= segments; i++)
        {
            float t = i / (float)segments;
            float ang = Mathf.Lerp(startRad, endRad, t);
            float cs = Mathf.Cos(ang);
            float sn = Mathf.Sin(ang);
            Color col = Color.Lerp(startColor, endColor, t);
            vh.AddVert(new Vector3(center.x + cs * innerR, center.y + sn * innerR), col, Vector4.zero);
            vh.AddVert(new Vector3(center.x + cs * outerR, center.y + sn * outerR), col, Vector4.zero);
        }
        for (int i = 0; i < segments; i++)
        {
            int a = baseIdx + i * 2;
            vh.AddTriangle(a, a + 1, a + 3);
            vh.AddTriangle(a, a + 3, a + 2);
        }
    }

    /// <summary>A station mark the donor's stores page does not have, drawn like its <paramref name="style"/> mark.</summary>
    internal static PylonIndicator.PylonElementSet NewStationMarker(Image profile, Image style, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        Image marker = go.GetComponent<Image>();
        go.layer = style != null ? style.gameObject.layer : (profile != null ? profile.gameObject.layer : 0);
        Transform parent = style != null ? style.transform.parent : (profile != null ? profile.rectTransform : null);
        if (parent != null) marker.rectTransform.SetParent(parent, false);
        if (style != null)
        {
            marker.rectTransform.anchorMin = style.rectTransform.anchorMin;
            marker.rectTransform.anchorMax = style.rectTransform.anchorMax;
            marker.rectTransform.pivot = style.rectTransform.pivot;
            marker.sprite = style.sprite;
            marker.type = style.type;
            marker.color = style.color;
            marker.material = style.material;
        }
        marker.raycastTarget = false;
        return new PylonIndicator.PylonElementSet { pylonImages = new[] { marker }, pylonTexts = Array.Empty<TextMeshProUGUI>() };
    }

    /// <summary>The stores page colours mark i from the hardpoints numbered i (unnumbered, every mark stays grey). It
    /// reads its mark array unchecked, so no set past the last of <paramref name="marks"/> is numbered.</summary>
    internal static void NumberStations(HardpointSet[] sets, int marks)
    {
        if (sets == null) return;
        for (int i = 0; i < sets.Length && i < marks; i++)
        {
            if (sets[i] == null || sets[i].hardpoints == null) continue;
            foreach (Hardpoint point in sets[i].hardpoints)
                if (point != null) point.HardpointIndex = i;
        }
    }

    internal static float Daylight()
    {
        LevelInfo level = LevelInfo.i;
        if (level == null || level.sun == null) return 1f;
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.06f, 0.22f, -level.sun.transform.forward.y));
    }

    internal static Transform MotionPivot(Transform visual, Aircraft aircraft, string name, Vector3 pivotOffset, string offsetSuffix = "_Offset")
    {
        Transform offset = new GameObject(name + offsetSuffix).transform;
        offset.SetParent(visual.parent, false);
        offset.SetPositionAndRotation(visual.position + pivotOffset, aircraft.transform.rotation);
        Transform motion = new GameObject(name).transform;
        motion.SetParent(offset, false);
        visual.SetParent(motion, true);
        return motion;
    }

    internal static void BindWarning(Aircraft aircraft, Renderer lamp, int cockpitLayer = -1, string terrainSinkName = null)
    {
        if (lamp == null) return;
        CockpitWarningLights[] warnings = aircraft.GetComponentsInChildren<CockpitWarningLights>(true);
        CockpitWarningLights warning = warnings.Length > 0 ? warnings[0] : lamp.gameObject.AddComponent<CockpitWarningLights>();
        for (int i = 1; i < warnings.Length; i++)
            if (warnings[i] != null) Object.DestroyImmediate(warnings[i]);
        warning.aircraft = aircraft;
        warning.lightRenderers = new[] { lamp };
        if (!string.IsNullOrEmpty(terrainSinkName))
        {
            var terrainSink = new GameObject(terrainSinkName);
            if (cockpitLayer >= 0) terrainSink.layer = cockpitLayer;
            terrainSink.transform.SetParent(lamp.transform, false);
            MeshRenderer sinkRen = terrainSink.AddComponent<MeshRenderer>();
            sinkRen.shadowCastingMode = ShadowCastingMode.Off;
            sinkRen.receiveShadows = false;
            sinkRen.enabled = false;
            warning.terrainWarningRenderer = sinkRen;
        }
        if (cockpitLayer >= 0) lamp.gameObject.layer = cockpitLayer;
        lamp.enabled = false;
    }

    internal static Transform ResolveNode(Dictionary<string, Transform> nodes, string primary, string fallback = null)
    {
        if (nodes != null && !string.IsNullOrEmpty(primary) && nodes.TryGetValue(primary, out Transform a) && a != null) return a;
        if (nodes != null && !string.IsNullOrEmpty(fallback) && nodes.TryGetValue(fallback, out Transform b) && b != null) return b;
        return null;
    }

    internal static Renderer FindRenderer(Dictionary<string, Transform> nodes, string key) =>
        nodes != null && nodes.TryGetValue(key, out Transform tf) && tf != null ? tf.GetComponent<Renderer>() : null;

    internal static void AddRenderer(Dictionary<string, Transform> nodes, string key, List<Renderer> dest)
    {
        Renderer r = FindRenderer(nodes, key);
        if (r != null) dest.Add(r);
    }

    internal static UnitPart ResolvePart(Dictionary<string, Transform> nodes, string primary, string fallback = null, Aircraft fallbackAircraft = null)
    {
        if (nodes != null && !string.IsNullOrEmpty(primary) && nodes.TryGetValue(primary, out Transform p) && p != null)
        {
            UnitPart part = p.GetComponentInParent<UnitPart>(true);
            if (part != null) return part;
        }
        if (nodes != null && !string.IsNullOrEmpty(fallback) && nodes.TryGetValue(fallback, out Transform f) && f != null)
        {
            UnitPart part = f.GetComponentInParent<UnitPart>(true);
            if (part != null) return part;
        }
        return fallbackAircraft != null ? fallbackAircraft.GetComponent<UnitPart>() : null;
    }

    internal static void SetLayerRecursive(GameObject root, int layer)
    {
        if (root != null) SetLayerRecursive(root.transform, layer);
    }

    internal static void SetLayerRecursive(Transform root, int layer)
    {
        if (root == null) return;
        root.gameObject.layer = layer;
        for (int i = 0; i < root.childCount; i++)
            SetLayerRecursive(root.GetChild(i), layer);
    }

    internal static Canvas CreateWorldCanvas(string name, Transform host, float widthPx, float heightPx, float worldWidthM, int layer, out RectTransform rt)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas)) { layer = layer };
        rt = (RectTransform)go.transform;
        rt.SetParent(host, false);
        rt.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        rt.sizeDelta = new Vector2(widthPx, heightPx);
        rt.localScale = Vector3.one * (worldWidthM / widthPx);
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.pixelPerfect = false;
        canvas.enabled = false;
        return canvas;
    }

    internal static Canvas CreatePanelCanvas(
        Transform anchor,
        string name,
        float canvasW,
        float canvasH,
        float standOffM,
        int layer,
        int sortingOrder,
        bool useAverageZ = false,
        float fallbackPanelH = 0.18f)
    {
        if (anchor == null) return null;
        Quaternion orientation = Quaternion.identity;
        Vector3 localCenter = Vector3.zero;
        float panelW = 0.28f;
        float panelH = fallbackPanelH;

        if (anchor.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null && filter.sharedMesh.isReadable)
        {
            Vector3[] normals = filter.sharedMesh.normals;
            Vector3[] verts = filter.sharedMesh.vertices;
            if (normals != null && normals.Length > 0 && verts != null && verts.Length > 0)
            {
                Vector3 faceNormal;
                if (useAverageZ)
                {
                    faceNormal = normals[0];
                }
                else
                {
                    faceNormal = Vector3.zero;
                    for (int i = 0; i < normals.Length; i++)
                        if (normals[i].z < -0.15f) faceNormal += normals[i];
                    if (faceNormal.sqrMagnitude < 1e-4f) faceNormal = normals[0];
                    if (faceNormal.sqrMagnitude < 1e-4f) faceNormal = Vector3.back;
                    faceNormal.Normalize();
                }
                orientation = Quaternion.LookRotation(-faceNormal, Vector3.up);
                Quaternion inv = Quaternion.Inverse(orientation);
                Vector3 first = inv * verts[0];
                float minX = first.x, maxX = first.x, minY = first.y, maxY = first.y, minZ = first.z, sumZ = 0f;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 p = inv * verts[i];
                    if (p.x < minX) minX = p.x;
                    if (p.x > maxX) maxX = p.x;
                    if (p.y < minY) minY = p.y;
                    if (p.y > maxY) maxY = p.y;
                    if (p.z < minZ) minZ = p.z;
                    sumZ += p.z;
                }
                float refZ = useAverageZ ? (sumZ / verts.Length) : minZ;
                localCenter = orientation * new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, refZ - standOffM);
                panelW = Mathf.Max(0.06f, maxX - minX);
                panelH = Mathf.Max(0.06f, maxY - minY);
            }
        }
        else
        {
            localCenter = orientation * (Vector3.back * standOffM);
        }

        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas)) { layer = layer };
        var rt = (RectTransform)go.transform;
        rt.SetParent(anchor, false);
        rt.SetLocalPositionAndRotation(localCenter, orientation);
        rt.sizeDelta = new Vector2(canvasW, canvasH);
        rt.localScale = new Vector3(panelW / canvasW, panelH / canvasH, 1f);

        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.pixelPerfect = false;
        canvas.sortingOrder = sortingOrder;
        return canvas;
    }

    internal static Transform CreatePanelHost(
        string name,
        Transform panel,
        Transform aircraftRoot,
        int layer,
        float normalOffset,
        Transform parallel = null,
        bool useUvUp = false)
    {
        var host = new GameObject(name) { layer = layer };
        host.transform.SetParent(panel, false);
        MeshFilter mf = panel.GetComponent<MeshFilter>();
        Mesh mesh = mf != null ? mf.sharedMesh : null;
        Vector3[] normals = mesh != null && mesh.isReadable ? mesh.normals : null;
        Vector3 dirToPilot = normals != null && normals.Length > 0
            ? panel.TransformDirection(normals[0])
            : (parallel != null ? -parallel.forward : -panel.forward);
        if (Vector3.Dot(dirToPilot, aircraftRoot.forward) > 0f) dirToPilot = -dirToPilot;
        Vector3 up = useUvUp ? ResolveGlassUvUp(panel, mesh, aircraftRoot.up) : aircraftRoot.up;
        host.transform.rotation = Quaternion.LookRotation(-dirToPilot, up);
        Vector3 center = mesh != null ? panel.TransformPoint(mesh.bounds.center) : panel.position;
        host.transform.position = center + dirToPilot.normalized * normalOffset;
        return host.transform;
    }

    internal static Transform CreateAngledPanelHost(
        string name,
        Transform panel,
        Transform aircraftRoot,
        float yawDeg,
        float tiltDeg,
        float normalOffset,
        int layer)
    {
        if (!panel.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) return null;
        float yaw = yawDeg * Mathf.Deg2Rad;
        float tilt = tiltDeg * Mathf.Deg2Rad;
        float ct = Mathf.Cos(tilt), st = Mathf.Sin(tilt);
        float cy = Mathf.Cos(yaw), sy = Mathf.Sin(yaw);

        Vector3 dirToPilot = aircraftRoot.TransformDirection(new Vector3(sy * ct, st, -cy * ct)).normalized;
        Vector3 panelUp = aircraftRoot.TransformDirection(new Vector3(-sy * st, ct, cy * st)).normalized;

        var host = new GameObject(name) { layer = layer };
        host.transform.SetParent(panel, false);
        host.transform.position = panel.TransformPoint(mf.sharedMesh.bounds.center) + dirToPilot * normalOffset;
        host.transform.rotation = Quaternion.LookRotation(-dirToPilot, panelUp);
        return host.transform;
    }

    private static Vector3 ResolveGlassUvUp(Transform panel, Mesh mesh, Vector3 fallback)
    {
        if (mesh == null || !mesh.isReadable) return fallback;
        Vector3[] v = mesh.vertices;
        Vector2[] uv = mesh.uv;
        if (v.Length == 0 || uv.Length != v.Length) return fallback;
        Vector3 top = Vector3.zero, bottom = Vector3.zero;
        float wt = 0f, wb = 0f;
        for (int i = 0; i < v.Length; i++)
        {
            top += v[i] * uv[i].y;
            bottom += v[i] * (1f - uv[i].y);
            wt += uv[i].y;
            wb += 1f - uv[i].y;
        }
        if (wt < 1e-4f || wb < 1e-4f) return fallback;
        Vector3 up = panel.TransformDirection(top / wt - bottom / wb);
        return up.sqrMagnitude > 1e-10f ? up : fallback;
    }

    internal static Image MakePill(
        RectTransform parent,
        string name,
        float x,
        float y,
        float w,
        float h,
        Color fill,
        out TextMeshProUGUI label,
        string text,
        Color textColor,
        float textPad = 0f)
    {
        Image bg = AvLay.Solid(parent, name, fill);
        AvLay.Place(bg.rectTransform, x, y, w, h);
        label = MakeLabel(bg.rectTransform, "Text", AvTextRole.DataStrong, text, textColor, TextAlignmentOptions.Center);
        AvText.Fit(label, false);
        if (textPad > 0f) AvLay.Fill(label.rectTransform, textPad);
        else AvLay.Fill(label.rectTransform);
        return bg;
    }

    internal static TextMeshProUGUI MakeStatCell(
        RectTransform parent,
        string name,
        float x,
        float y,
        float w,
        float h,
        string title,
        string initial,
        Color fill,
        Color stroke,
        Color dimColor,
        Color inkColor,
        float padX = 8f,
        bool stretchValue = false)
    {
        AvFrame cell = AvFrame.Add(parent, name, default);
        cell.TacticalCut = 4f;
        cell.Stroke = 1f;
        cell.Paint(fill, stroke);
        AvLay.Place(cell.rectTransform, x, y, w, h);

        TextMeshProUGUI hdr = MakeLabel(cell.rectTransform, "Hdr", AvTextRole.Micro, title, dimColor);
        AvText.Fit(hdr, false);
        AvLay.Place(hdr.rectTransform, padX, 4f, w - padX * 2f, 15f);

        TextMeshProUGUI val = MakeLabel(cell.rectTransform, "Val", AvTextRole.DataStrong, initial, inkColor);
        AvText.Fit(val, false);
        if (stretchValue)
            AvLay.Place(val.rectTransform, padX, 20f, w - padX * 2f, Mathf.Max(18f, h - 24f));
        else
            AvLay.Place(val.rectTransform, padX, h - 22f, w - padX * 2f, 18f);
        return val;
    }

    internal static void BindGearLampsFromMounts(
        Dictionary<string, Transform> nodes,
        out LandingGear[] legs,
        out Renderer[] gearLamps)
    {
        legs = new LandingGear[3];
        gearLamps = new Renderer[3];
        BindSingle(nodes, 0, "LG_Front_Mount", "Cockpit_GearLock_F", legs, gearLamps);
        BindSingle(nodes, 1, "LG_Main_Mount_L", "Cockpit_GearLock_L", legs, gearLamps);
        BindSingle(nodes, 2, "LG_Main_Mount_R", "Cockpit_GearLock_R", legs, gearLamps);
    }

    private static void BindSingle(
        Dictionary<string, Transform> nodes,
        int index,
        string mountKey,
        string lampKey,
        LandingGear[] legs,
        Renderer[] gearLamps)
    {
        if (nodes == null) return;
        if (!string.IsNullOrEmpty(mountKey) && nodes.TryGetValue(mountKey, out Transform mount) && mount != null)
            legs[index] = mount.GetComponentInChildren<LandingGear>(true);
        if (!nodes.TryGetValue(lampKey, out Transform lamp) || lamp == null) return;
        gearLamps[index] = lamp.GetComponent<Renderer>();
        if (gearLamps[index] != null) gearLamps[index].forceRenderingOff = true;
    }

    internal static void UpdateGearLockLamps(
        Aircraft aircraft,
        bool powered,
        LandingGear[] legs,
        Renderer[] gearLamps,
        bool bootLedOverride = false,
        int bootLedLit = 0,
        float bootLedWave = 0f)
    {
        if (aircraft == null || gearLamps == null) return;
        if (bootLedOverride)
        {
            int activeWave = Mathf.FloorToInt(Mathf.Repeat(bootLedWave, 1f) * 3f);
            for (int i = 0; i < gearLamps.Length; i++)
            {
                Renderer lamp = gearLamps[i];
                if (lamp == null) continue;
                bool lit = powered && (i < bootLedLit || i == activeWave);
                if (lamp.forceRenderingOff == lit) lamp.forceRenderingOff = !lit;
            }
            return;
        }

        bool down = powered && aircraft.gearState == LandingGear.GearState.LockedExtended;
        for (int i = 0; i < gearLamps.Length; i++)
        {
            Renderer lamp = gearLamps[i];
            if (lamp == null) continue;
            LandingGear leg = legs != null && i < legs.Length ? legs[i] : null;
            bool lit = down && leg != null && leg.isActiveAndEnabled && leg.foldAmount <= 0.01f;
            if (lamp.forceRenderingOff == lit) lamp.forceRenderingOff = !lit;
        }
    }

    internal static StatusDisplay RefitMapAndStatusDisplay(
        Aircraft aircraft,
        AircraftParameters parameters,
        Sprite mapIcon,
        Sprite diagram,
        string statusPrefabName,
        bool setFriendlyHostile = false)
    {
        if (aircraft == null) return null;
        UnitDefinition def = ((Unit)aircraft).definition;
        if (mapIcon != null && def != null)
        {
            if (setFriendlyHostile)
            {
                def.friendlyIcon = mapIcon;
                def.hostileIcon = mapIcon;
            }
            def.mapIcon = mapIcon;
            def.mapOrient = true;
        }
        if (parameters == null || parameters.StatusDisplay == null || parameters.StatusDisplay.name == statusPrefabName)
            return null;

        GameObject prefab = Object.Instantiate(parameters.StatusDisplay, aircraft.transform.parent);
        prefab.name = statusPrefabName;
        StatusDisplay status = prefab.GetComponent<StatusDisplay>();
        if (status != null)
        {
            Image background = status.aircraftBackground;
            if (background != null && diagram != null)
            {
                background.sprite = diagram;
                background.type = Image.Type.Simple;
                background.preserveAspect = true;
                background.raycastTarget = false;
                background.color = Color.white;
            }
            List<PartStatusDisplay> oldParts = status.statusDisplays;
            if (oldParts != null)
            {
                var seen = new HashSet<Image>();
                for (int i = 0; i < oldParts.Count; i++)
                {
                    Image img = oldParts[i] != null ? oldParts[i].partImage : null;
                    if (img == null || img == background || !seen.Add(img)) continue;
                    Object.DestroyImmediate(img.gameObject);
                }
                status.statusDisplays = new List<PartStatusDisplay>();
            }
        }
        parameters.StatusDisplay = prefab;
        return status;
    }

    internal static void RefitPylonPositions(
        PylonIndicator indicator,
        Image profile,
        int count,
        Vector2[] positions,
        Vector2 markerSize,
        Vector2 overflowPos,
        string markerNamePrefix,
        bool moveTexts = false,
        bool capToDonorCount = false)
    {
        if (indicator == null || indicator.pylonElementSets == null) return;
        PylonIndicator.PylonElementSet[] oldSets = indicator.pylonElementSets;
        int targetCount = capToDonorCount ? Mathf.Min(count, oldSets.Length) : count;
        if (targetCount < 0) targetCount = 0;

        Image markerStyle = null;
        for (int i = oldSets.Length - 1; i >= 0; i--)
        {
            if (oldSets[i] != null && oldSets[i].pylonImages != null && oldSets[i].pylonImages.Length > 0 && oldSets[i].pylonImages[0] != null)
            {
                markerStyle = oldSets[i].pylonImages[0];
                break;
            }
        }

        var kept = new PylonIndicator.PylonElementSet[targetCount];
        for (int i = 0; i < targetCount; i++)
        {
            Vector2 pos = positions != null && i < positions.Length ? positions[i] : overflowPos;
            PylonIndicator.PylonElementSet set = i < oldSets.Length && oldSets[i] != null && oldSets[i].pylonImages != null && oldSets[i].pylonImages.Length > 0
                ? oldSets[i]
                : NewStationMarker(profile, markerStyle, markerNamePrefix + (i + 1));
            if (set.pylonTexts == null) set.pylonTexts = Array.Empty<TextMeshProUGUI>();
            kept[i] = set;

            Image[] imgs = set.pylonImages;
            if (imgs != null)
            {
                for (int m = 0; m < imgs.Length; m++)
                {
                    if (imgs[m] == null) continue;
                    imgs[m].rectTransform.anchoredPosition = pos;
                    imgs[m].rectTransform.sizeDelta = markerSize;
                }
            }
            if (moveTexts && set.pylonTexts != null)
            {
                for (int m = 0; m < set.pylonTexts.Length; m++)
                    if (set.pylonTexts[m] != null) set.pylonTexts[m].rectTransform.anchoredPosition = pos;
            }
        }
        for (int i = targetCount; i < oldSets.Length; i++)
        {
            if (oldSets[i] == null) continue;
            Image[] imgs = oldSets[i].pylonImages;
            if (imgs != null)
                for (int m = 0; m < imgs.Length; m++)
                    if (imgs[m] != null) imgs[m].gameObject.SetActive(false);
            TextMeshProUGUI[] txts = oldSets[i].pylonTexts;
            if (txts != null)
                for (int m = 0; m < txts.Length; m++)
                    if (txts[m] != null) txts[m].gameObject.SetActive(false);
        }
        indicator.pylonElementSets = kept;
    }
}

internal sealed class WindowlessCockpitNightLights : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Light[] lights;
    [SerializeField] private Renderer visiblePanel;

    internal void Bind(Aircraft ac, UnitPart part, Renderer panel, Light[] floodLights)
    {
        aircraft = ac;
        cockpitPart = part;
        visiblePanel = panel;
        lights = floodLights;
        Apply(false);
    }

    private void LateUpdate()
    {
        if (aircraft == null || lights == null || lights.Length == 0) return;
        bool insideVisible = visiblePanel != null && visiblePanel.enabled && visiblePanel.gameObject.activeInHierarchy;
        bool powered = !aircraft.disabled && aircraft.Ignition && cockpitPart != null && !cockpitPart.IsDetached();
        Apply(insideVisible && powered);
    }

    private void Apply(bool on)
    {
        float target = on ? Mathf.Lerp(0.20f, 0.62f, AircraftCockpitUiKit.Daylight()) : 0f;
        for (int i = 0; i < lights.Length; i++)
        {
            Light light = lights[i];
            if (light == null) continue;
            if (on && Mathf.Abs(light.intensity - target) > 0.002f) light.intensity = target;
            if (light.enabled != on) light.enabled = on;
        }
    }
}

internal abstract class AirframeTacticalVectorBase : MonoBehaviour
{
    [SerializeField] protected TextMeshProUGUI label;
    private string caption;

    internal abstract void Bind(Aircraft aircraft);
    protected abstract bool TryBuildCaption(ref string cachedCaption);

    internal void RefreshCaption()
    {
        if (label == null || !label.isActiveAndEnabled) return;
        if (!TryBuildCaption(ref caption)) return;
        if (label.text != caption) label.text = caption;
    }
}

/// <summary>
/// Handle to a standardized cockpit screen shell produced by BuildScreenShell.
/// </summary>
public sealed class CockpitShellView
{
    public readonly RectTransform Root;
    public readonly AvFrame Ground;
    public readonly CornerBracketsGraphic Brackets;
    public readonly RectTransform Header;
    public readonly RectTransform Content;
    public readonly RectTransform Rail;
    public readonly RectTransform Footer;
    public readonly CockpitCanvasLayout Layout;
    public readonly CockpitThemePalette Palette;
    public readonly CockpitThemeSpec Spec;

    private readonly TextMeshProUGUI tagLabel;
    private readonly TextMeshProUGUI titleLabel;
    private readonly TextMeshProUGUI busLabel;
    private readonly Image statusDot;
    private readonly Image cautionPillBg;
    private readonly TextMeshProUGUI cautionPillTxt;
    private readonly Image dangerPillBg;
    private readonly TextMeshProUGUI dangerPillTxt;
    private readonly Image ackPillBg;
    private readonly TextMeshProUGUI ackPillTxt;
    private readonly TextMeshProUGUI[] softkeyLabels;
    private readonly Image[] softkeyBars;
    private readonly ScanlineSweepOverlay scanlines;
    private Color statusBaseColor;
    private float statusExternalAlpha = 1f;
    private int lastStatusAlphaBucket = -1;
    private float ambientPhase;

    internal CockpitShellView(
        RectTransform root,
        AvFrame ground,
        CornerBracketsGraphic brackets,
        RectTransform header,
        RectTransform content,
        RectTransform rail,
        RectTransform footer,
        TextMeshProUGUI tagLabel,
        TextMeshProUGUI titleLabel,
        TextMeshProUGUI busLabel,
        Image statusDot,
        Image cautionPillBg,
        TextMeshProUGUI cautionPillTxt,
        Image dangerPillBg,
        TextMeshProUGUI dangerPillTxt,
        Image ackPillBg,
        TextMeshProUGUI ackPillTxt,
        TextMeshProUGUI[] softkeyLabels,
        Image[] softkeyBars,
        ScanlineSweepOverlay scanlines,
        CockpitCanvasLayout layout,
        CockpitThemePalette palette,
        CockpitThemeSpec spec)
    {
        Root = root;
        Ground = ground;
        Brackets = brackets;
        Header = header;
        Content = content;
        Rail = rail;
        Footer = footer;
        this.tagLabel = tagLabel;
        this.titleLabel = titleLabel;
        this.busLabel = busLabel;
        this.statusDot = statusDot;
        this.cautionPillBg = cautionPillBg;
        this.cautionPillTxt = cautionPillTxt;
        this.dangerPillBg = dangerPillBg;
        this.dangerPillTxt = dangerPillTxt;
        this.ackPillBg = ackPillBg;
        this.ackPillTxt = ackPillTxt;
        this.softkeyLabels = softkeyLabels;
        this.softkeyBars = softkeyBars;
        this.scanlines = scanlines;
        statusBaseColor = palette.Ready;
        Layout = layout;
        Palette = palette;
        Spec = spec;
    }

    public void SetPageTitle(string title) => AvBind.Text(titleLabel, title ?? "");

    public void SetTag(string tag) => AvBind.Text(tagLabel, tag ?? "");

    public void SetHeaderStatus(string busText, AlertSeverity severity, float pulseAlpha01 = 1f)
    {
        AvBind.Text(busLabel, busText ?? "");
        if (statusDot != null)
        {
            statusBaseColor = Palette.ForSeverity(severity);
            statusExternalAlpha = Mathf.Clamp01(0.45f + 0.55f * pulseAlpha01);
            int bucket = Mathf.RoundToInt(statusExternalAlpha * 40f);
            lastStatusAlphaBucket = bucket;
            statusDot.color = statusBaseColor.WithAlpha(bucket / 40f);
        }
    }

    public void SetAnnunciators(bool caution, bool danger, bool acknowledged)
    {
        if (cautionPillBg != null && cautionPillTxt != null)
        {
            cautionPillBg.color = caution ? Palette.Caution.WithAlpha(acknowledged ? 0.35f : 0.88f) : Palette.Inert;
            cautionPillTxt.color = caution && !acknowledged ? Palette.Ground : (caution ? Palette.Caution : Palette.Muted);
        }
        if (dangerPillBg != null && dangerPillTxt != null)
        {
            dangerPillBg.color = danger ? Palette.Danger.WithAlpha(acknowledged ? 0.40f : 0.92f) : Palette.Inert;
            dangerPillTxt.color = danger && !acknowledged ? Palette.Ground : (danger ? Palette.Danger : Palette.Muted);
        }
        if (ackPillBg != null && ackPillTxt != null)
        {
            bool showAck = (caution || danger) && acknowledged;
            ackPillBg.color = showAck ? Palette.Info.WithAlpha(0.32f) : Palette.Inert;
            ackPillTxt.color = showAck ? Palette.Info : Palette.Muted;
        }
    }

    public void SetSoftkey(int index, string label, bool active = false)
    {
        if (softkeyLabels == null || softkeyBars == null || index < 0 || index >= softkeyLabels.Length || index >= softkeyBars.Length) return;
        TextMeshProUGUI lbl = softkeyLabels[index];
        if (lbl != null)
        {
            AvBind.Text(lbl, label ?? "");
            lbl.color = active ? Palette.Ink : Palette.Dim;
        }
        Image bar = softkeyBars[index];
        if (bar != null)
            bar.color = active ? Palette.Accent : Palette.Hairline;
    }

    public void StepAmbient(float dt)
    {
        scanlines?.Step(dt);
        if (statusDot != null && dt > 0f && !AvMotion.ReducedMotion)
        {
            ambientPhase += dt * 2.1f;
            if (ambientPhase > AircraftUiEase.TwoPi) ambientPhase -= AircraftUiEase.TwoPi;
            float wave = 0.72f + 0.28f * Mathf.Sin(ambientPhase);
            int bucket = Mathf.RoundToInt(statusExternalAlpha * wave * 40f);
            if (bucket != lastStatusAlphaBucket)
            {
                lastStatusAlphaBucket = bucket;
                statusDot.color = statusBaseColor.WithAlpha(bucket / 40f);
            }
        }
    }
}

/// <summary>
/// Crisp zero-alloc four-corner registration brackets with micro ticks.
/// </summary>
public sealed class CornerBracketsGraphic : MaskableGraphic
{
    public float ArmLength = 10f;
    public float Thickness = 1.6f;

    public static CornerBracketsGraphic Create(RectTransform parent, string name, float armLength, float thickness, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(CornerBracketsGraphic));
        go.transform.SetParent(parent, false);
        var g = go.GetComponent<CornerBracketsGraphic>();
        g.ArmLength = armLength;
        g.Thickness = thickness;
        g.color = color;
        g.raycastTarget = false;
        return g;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 4f || r.height <= 4f) return;
        float len = Mathf.Min(ArmLength, Mathf.Min(r.width, r.height) * 0.35f);
        float t = Mathf.Max(1f, Thickness);
        Color c = color;

        // Top-left
        AircraftCockpitUiKit.EmitQuad(vh, r.xMin, r.yMax - t, r.xMin + len, r.yMax, c);
        AircraftCockpitUiKit.EmitQuad(vh, r.xMin, r.yMax - len, r.xMin + t, r.yMax - t, c);
        // Top-right
        AircraftCockpitUiKit.EmitQuad(vh, r.xMax - len, r.yMax - t, r.xMax, r.yMax, c);
        AircraftCockpitUiKit.EmitQuad(vh, r.xMax - t, r.yMax - len, r.xMax, r.yMax - t, c);
        // Bottom-left
        AircraftCockpitUiKit.EmitQuad(vh, r.xMin, r.yMin, r.xMin + len, r.yMin + t, c);
        AircraftCockpitUiKit.EmitQuad(vh, r.xMin, r.yMin + t, r.xMin + t, r.yMin + len, c);
        // Bottom-right
        AircraftCockpitUiKit.EmitQuad(vh, r.xMax - len, r.yMin, r.xMax, r.yMin + t, c);
        AircraftCockpitUiKit.EmitQuad(vh, r.xMax - t, r.yMin + t, r.xMax, r.yMin + len, c);
    }
}

/// <summary>
/// Subtle animated CRT/OLED scanline pattern + rolling refresh bar. Zero-alloc UV scroll.
/// </summary>
public sealed class ScanlineSweepOverlay
{
    private readonly Image beam;
    private readonly float period;
    private readonly float height;
    private float phase01;

    private ScanlineSweepOverlay(Image beam, float height, float period)
    {
        this.beam = beam;
        this.height = Mathf.Max(64f, height);
        this.period = Mathf.Max(1.5f, period);
    }

    public static ScanlineSweepOverlay Create(RectTransform parent, string name, float height, float period, float alpha, Color beamTint)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        AvLay.Fill(rt);
        var raw = go.GetComponent<RawImage>();
        raw.texture = CockpitScreenTextures.ScanlineTexture;
        raw.color = Color.white.WithAlpha(Mathf.Clamp01(alpha));
        raw.uvRect = new Rect(0f, 0f, 1f, Mathf.Max(24f, height / 4f));
        raw.raycastTarget = false;

        Image sweepBeam = AvLay.Solid(rt, "SweepBeam", beamTint.WithAlpha(Mathf.Clamp01(alpha * 0.85f)));
        sweepBeam.rectTransform.anchorMin = new Vector2(0f, 1f);
        sweepBeam.rectTransform.anchorMax = new Vector2(1f, 1f);
        sweepBeam.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        sweepBeam.rectTransform.sizeDelta = new Vector2(0f, 10f);
        sweepBeam.rectTransform.anchoredPosition = Vector2.zero;

        return new ScanlineSweepOverlay(sweepBeam, height, period);
    }

    public void Step(float dt)
    {
        if (AvMotion.ReducedMotion)
        {
            if (beam != null && beam.enabled) beam.enabled = false;
            return;
        }
        if (beam != null && !beam.enabled) beam.enabled = true;
        if (dt <= 0f) return;
        phase01 = AircraftUiEase.Wrap01(phase01 + dt / period);
        if (beam != null)
            beam.rectTransform.anchoredPosition = new Vector2(0f, -phase01 * height);
    }
}

/// <summary>
/// Zero-alloc spring-smoothed bar gauge with peak-hold tick marker, segmented ticks,
/// warning/redline band tinting, and optional glowing ThrustRibbon variant.
/// </summary>
public sealed class AnimatedBarGauge : MaskableGraphic
{
    public GaugeMotionState Motion = new GaugeMotionState(0f);
    public bool Vertical;
    public bool ThrustRibbon;
    public int Segments = 12;
    public float SegmentGap = 2f;
    public float WarningStart01 = 0.72f;
    public float DangerStart01 = 0.88f;
    public bool ShowPeakMarker = true;
    public Color TrackColor;
    public Color FillColor;
    public Color CautionColor;
    public Color DangerColor;
    public Color PeakColor;
    public float Omega = 14f;
    public float Zeta = 0.88f;

    public static AnimatedBarGauge Create(RectTransform parent, string name, in CockpitThemePalette palette, bool thrustRibbon = false, bool vertical = false)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(AnimatedBarGauge));
        go.transform.SetParent(parent, false);
        var g = go.GetComponent<AnimatedBarGauge>();
        g.TrackColor = palette.Inert.WithAlpha(0.9f);
        g.FillColor = thrustRibbon ? palette.Accent : palette.Primary;
        g.CautionColor = palette.Caution;
        g.DangerColor = palette.Danger;
        g.PeakColor = palette.Ink;
        g.ThrustRibbon = thrustRibbon;
        g.Vertical = vertical;
        g.raycastTarget = false;
        return g;
    }

    public void Snap(float value01)
    {
        Motion.Snap(value01);
        SetVerticesDirty();
    }

    public void Step(float target01, float dt)
    {
        float prevVal = Motion.Value01;
        float prevPeak = Motion.Peak01;
        if (AvMotion.ReducedMotion) Motion.Snap(target01);
        else Motion.Step(target01, dt, Omega, Zeta);
        if (Mathf.Abs(Motion.Value01 - prevVal) > 0.0008f || Mathf.Abs(Motion.Peak01 - prevPeak) > 0.0008f)
            SetVerticesDirty();
    }

    private Color BandColor(float pos01)
    {
        if (pos01 >= DangerStart01) return DangerColor;
        if (pos01 >= WarningStart01) return Color.Lerp(FillColor, CautionColor, Mathf.InverseLerp(WarningStart01, DangerStart01, pos01));
        return FillColor;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 1f || r.height <= 1f) return;

        float val = Motion.Value01;
        float peak = Motion.Peak01;

        if (ThrustRibbon)
        {
            // Continuous ribbon with glowing edge tip + faint outer bloom
            AircraftCockpitUiKit.EmitQuad(vh, r.xMin, r.yMin, r.xMax, r.yMax, TrackColor);
            if (val > 0.002f)
            {
                Color endCol = BandColor(val);
                if (!Vertical)
                {
                    float fx = r.xMin + r.width * val;
                    AircraftCockpitUiKit.EmitQuad(vh, r.xMin, r.yMin, fx, r.yMax, FillColor.WithAlpha(0.75f), FillColor.WithAlpha(0.75f), endCol, endCol);
                    float tipW = Mathf.Min(8f, fx - r.xMin);
                    AircraftCockpitUiKit.EmitQuad(vh, fx - tipW, r.yMin - 1f, fx + 1f, r.yMax + 1f, PeakColor.WithAlpha(0f), PeakColor.WithAlpha(0f), PeakColor.WithAlpha(0.9f), PeakColor.WithAlpha(0.9f));
                }
                else
                {
                    float fy = r.yMin + r.height * val;
                    AircraftCockpitUiKit.EmitQuad(vh, r.xMin, r.yMin, r.xMax, fy, FillColor.WithAlpha(0.75f), endCol, endCol, FillColor.WithAlpha(0.75f));
                    float tipH = Mathf.Min(8f, fy - r.yMin);
                    AircraftCockpitUiKit.EmitQuad(vh, r.xMin - 1f, fy - tipH, r.xMax + 1f, fy + 1f, PeakColor.WithAlpha(0f), PeakColor.WithAlpha(0.9f), PeakColor.WithAlpha(0.9f), PeakColor.WithAlpha(0f));
                }
            }
        }
        else
        {
            int count = Mathf.Max(2, Segments);
            float gap = Mathf.Max(0.5f, SegmentGap);
            float span = Vertical ? r.height : r.width;
            float cell = (span - gap * (count - 1)) / count;
            for (int i = 0; i < count; i++)
            {
                float segMid = (i + 0.5f) / count;
                float segStart = i / (float)count;
                float fillAmt = Mathf.Clamp01((val - segStart) * count);
                Color col = fillAmt > 0.01f ? Color.Lerp(TrackColor, BandColor(segMid), fillAmt) : TrackColor;

                if (!Vertical)
                {
                    float x0 = r.xMin + i * (cell + gap);
                    AircraftCockpitUiKit.EmitQuad(vh, x0, r.yMin, x0 + cell, r.yMax, col);
                }
                else
                {
                    float y0 = r.yMin + i * (cell + gap);
                    AircraftCockpitUiKit.EmitQuad(vh, r.xMin, y0, r.xMax, y0 + cell, col);
                }
            }
        }

        if (ShowPeakMarker && peak > 0.005f)
        {
            Color pc = peak >= DangerStart01 ? DangerColor : PeakColor;
            if (!Vertical)
            {
                float px = Mathf.Lerp(r.xMin + 1f, r.xMax - 1f, peak);
                AircraftCockpitUiKit.EmitQuad(vh, px - 1f, r.yMin - 2f, px + 1f, r.yMax + 2f, pc);
            }
            else
            {
                float py = Mathf.Lerp(r.yMin + 1f, r.yMax - 1f, peak);
                AircraftCockpitUiKit.EmitQuad(vh, r.xMin - 2f, py - 1f, r.xMax + 2f, py + 1f, pc);
            }
        }
    }
}

/// <summary>
/// Zero-alloc vector arc dial with swept fill, eased spring needle, trailing glow arc,
/// redline band, and peak-hold marker.
/// </summary>
public sealed class AnimatedArcGauge : MaskableGraphic
{
    public GaugeMotionState Motion = new GaugeMotionState(0f);
    public float StartAngleDeg = 210f;
    public float SweepAngleDeg = -240f;
    public float Thickness = 7f;
    public float WarningStart01 = 0.72f;
    public float DangerStart01 = 0.88f;
    public int ArcSegments = 36;
    public Color TrackColor;
    public Color FillColor;
    public Color CautionColor;
    public Color DangerColor;
    public Color NeedleColor;
    public float Omega = 13f;
    public float Zeta = 0.85f;

    public static AnimatedArcGauge Create(RectTransform parent, string name, in CockpitThemePalette palette)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(AnimatedArcGauge));
        go.transform.SetParent(parent, false);
        var g = go.GetComponent<AnimatedArcGauge>();
        g.TrackColor = palette.Inert.WithAlpha(0.9f);
        g.FillColor = palette.Accent;
        g.CautionColor = palette.Caution;
        g.DangerColor = palette.Danger;
        g.NeedleColor = palette.Ink;
        g.raycastTarget = false;
        return g;
    }

    public void Snap(float value01)
    {
        Motion.Snap(value01);
        SetVerticesDirty();
    }

    public void Step(float target01, float dt)
    {
        float prevVal = Motion.Value01;
        float prevPeak = Motion.Peak01;
        if (AvMotion.ReducedMotion) Motion.Snap(target01);
        else Motion.Step(target01, dt, Omega, Zeta);
        if (Mathf.Abs(Motion.Value01 - prevVal) > 0.0008f || Mathf.Abs(Motion.Peak01 - prevPeak) > 0.0008f)
            SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        float radius = Mathf.Min(r.width, r.height) * 0.5f - 2f;
        if (radius <= 6f) return;

        Vector2 center = r.center;
        float t = Mathf.Clamp(Thickness, 2f, radius * 0.4f);
        float outerR = radius;
        float innerR = radius - t;
        float startRad = StartAngleDeg * Mathf.Deg2Rad;
        float totalRad = SweepAngleDeg * Mathf.Deg2Rad;
        float endRad = startRad + totalRad;
        int segs = Mathf.Clamp(ArcSegments, 12, 64);

        // Background track
        AircraftCockpitUiKit.EmitArc(vh, center, innerR, outerR, startRad, endRad, segs, TrackColor, TrackColor);

        // Warning & danger redline outer rim
        float warnRad = startRad + totalRad * AircraftUiEase.Clamp01(WarningStart01);
        float dangerRad = startRad + totalRad * AircraftUiEase.Clamp01(DangerStart01);
        AircraftCockpitUiKit.EmitArc(vh, center, outerR + 1f, outerR + 3f, warnRad, dangerRad, 8, CautionColor.WithAlpha(0.75f), CautionColor.WithAlpha(0.75f));
        AircraftCockpitUiKit.EmitArc(vh, center, outerR + 1f, outerR + 3f, dangerRad, endRad, 8, DangerColor.WithAlpha(0.95f), DangerColor.WithAlpha(0.95f));

        // Swept fill + trailing glow halo
        float val = Motion.Value01;
        float valRad = startRad + totalRad * val;
        if (val > 0.005f)
        {
            Color endCol = val >= DangerStart01 ? DangerColor : (val >= WarningStart01 ? CautionColor : FillColor);
            AircraftCockpitUiKit.EmitArc(vh, center, innerR, outerR, startRad, valRad, Mathf.Max(4, Mathf.RoundToInt(segs * val)), FillColor.WithAlpha(0.55f), endCol);

            // Subtle trailing glow arc just behind the needle
            float glowStart = Mathf.Max(0f, val - 0.16f);
            float glowRad = startRad + totalRad * glowStart;
            AircraftCockpitUiKit.EmitArc(vh, center, innerR - 3f, innerR, glowRad, valRad, 8, endCol.WithAlpha(0f), endCol.WithAlpha(0.45f));
        }

        // Peak hold tick
        float peak = Motion.Peak01;
        if (peak > 0.005f)
        {
            float pRad = startRad + totalRad * peak;
            Vector2 dir = new Vector2(Mathf.Cos(pRad), Mathf.Sin(pRad));
            Color pc = peak >= DangerStart01 ? DangerColor : NeedleColor.WithAlpha(0.85f);
            AircraftCockpitUiKit.EmitLine(vh, center + dir * (innerR - 3f), center + dir * (outerR + 3f), 1.8f, pc);
        }

        // Crisp spring needle
        Vector2 nDir = new Vector2(Mathf.Cos(valRad), Mathf.Sin(valRad));
        AircraftCockpitUiKit.EmitLine(vh, center + nDir * (radius * 0.25f), center + nDir * (outerR + 1f), 2.2f, NeedleColor);
    }
}

/// <summary>
/// Zero-alloc rotating phosphor radar/threat sweep with range rings, azimuth ticks,
/// multi-slice trail falloff, and fixed-capacity pulsing contact/lock brackets.
/// </summary>
public sealed class AnimatedRadarSweep : MaskableGraphic
{
    public const int MaxBlips = 16;

    public struct Blip
    {
        public float Bearing01;
        public float Range01;
        public AlertSeverity Severity;
        public bool LockBracket;
        public bool Active;
    }

    public SweepRingState Sweep = new SweepRingState(0.55f);
    public int RangeRings = 3;
    public int AzimuthTicks = 12;
    public float TrailSpan01 = 0.28f;
    public Color RingColor;
    public Color SweepColor;
    public Color FriendlyColor;
    public Color CautionColor;
    public Color DangerColor;

    private readonly Blip[] blips = new Blip[MaxBlips];
    private float pulsePhase;

    public static AnimatedRadarSweep Create(RectTransform parent, string name, in CockpitThemePalette palette, float cyclesPerSecond = 0.55f)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(AnimatedRadarSweep));
        go.transform.SetParent(parent, false);
        var g = go.GetComponent<AnimatedRadarSweep>();
        g.Sweep = new SweepRingState(cyclesPerSecond);
        g.RingColor = palette.Hairline.WithAlpha(0.65f);
        g.SweepColor = palette.Primary;
        g.FriendlyColor = palette.Friendly;
        g.CautionColor = palette.Caution;
        g.DangerColor = palette.Danger;
        g.raycastTarget = false;
        return g;
    }

    public void SetBlip(int index, float bearing01, float range01, AlertSeverity severity, bool lockBracket = false)
    {
        if (index < 0 || index >= MaxBlips) return;
        blips[index] = new Blip
        {
            Bearing01 = AircraftUiEase.Wrap01(bearing01),
            Range01 = AircraftUiEase.Clamp01(range01),
            Severity = severity,
            LockBracket = lockBracket,
            Active = true
        };
        SetVerticesDirty();
    }

    public void ClearBlip(int index)
    {
        if (index < 0 || index >= MaxBlips) return;
        blips[index].Active = false;
        SetVerticesDirty();
    }

    public void ClearAllBlips()
    {
        Array.Clear(blips, 0, blips.Length);
        SetVerticesDirty();
    }

    public void Step(float dt)
    {
        if (dt <= 0f || AvMotion.ReducedMotion) return;
        Sweep.Step(dt);
        pulsePhase += dt * 4.2f;
        if (pulsePhase > AircraftUiEase.TwoPi) pulsePhase -= AircraftUiEase.TwoPi;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        float radius = Mathf.Min(r.width, r.height) * 0.5f - 2f;
        if (radius <= 10f) return;
        Vector2 c = r.center;

        // Concentric range rings
        int rings = Mathf.Clamp(RangeRings, 1, 6);
        for (int i = 1; i <= rings; i++)
        {
            float rr = radius * (i / (float)rings);
            float thick = i == rings ? 1.4f : 1.0f;
            AircraftCockpitUiKit.EmitArc(vh, c, rr - thick, rr, 0f, AircraftUiEase.TwoPi, 40, RingColor, RingColor);
        }

        // Crosshair axes
        AircraftCockpitUiKit.EmitLine(vh, new Vector2(c.x - radius, c.y), new Vector2(c.x + radius, c.y), 1f, RingColor.WithAlpha(RingColor.a * 0.55f));
        AircraftCockpitUiKit.EmitLine(vh, new Vector2(c.x, c.y - radius), new Vector2(c.x, c.y + radius), 1f, RingColor.WithAlpha(RingColor.a * 0.55f));

        // Azimuth ticks
        int ticks = Mathf.Clamp(AzimuthTicks, 4, 36);
        for (int i = 0; i < ticks; i++)
        {
            float ang = i / (float)ticks * AircraftUiEase.TwoPi;
            Vector2 d = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
            float inner = (i % 3 == 0) ? radius - 7f : radius - 4f;
            AircraftCockpitUiKit.EmitLine(vh, c + d * inner, c + d * radius, 1.2f, RingColor);
        }

        // Rotating sweep wedge (clockwise from 12 o'clock)
        if (!AvMotion.ReducedMotion)
        {
            const int slices = 14;
            float headRad = (0.25f - Sweep.Phase01) * AircraftUiEase.TwoPi;
            float spanRad = TrailSpan01 * AircraftUiEase.TwoPi;
            for (int i = 0; i < slices; i++)
            {
                float t0 = i / (float)slices;
                float t1 = (i + 1) / (float)slices;
                float a0 = headRad + spanRad * t0;
                float a1 = headRad + spanRad * t1;
                float alpha0 = (1f - t0) * (1f - t0) * 0.28f;
                float alpha1 = (1f - t1) * (1f - t1) * 0.28f;
                Vector2 p0 = c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * radius;
                Vector2 p1 = c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * radius;
                int v = vh.currentVertCount;
                vh.AddVert(c, SweepColor.WithAlpha(alpha0 * 0.45f), Vector4.zero);
                vh.AddVert(p0, SweepColor.WithAlpha(alpha0), Vector4.zero);
                vh.AddVert(p1, SweepColor.WithAlpha(alpha1), Vector4.zero);
                vh.AddTriangle(v, v + 1, v + 2);
            }

            Vector2 beamEnd = c + new Vector2(Mathf.Cos(headRad), Mathf.Sin(headRad)) * radius;
            AircraftCockpitUiKit.EmitLine(vh, c, beamEnd, 1.8f, SweepColor.WithAlpha(0.95f));
        }

        // Pulsing contact blips and lock brackets
        float lockPulse = AvMotion.ReducedMotion ? 1f : (0.72f + 0.28f * Mathf.Sin(pulsePhase));
        for (int i = 0; i < MaxBlips; i++)
        {
            if (!blips[i].Active) continue;
            Blip b = blips[i];
            float angRad = (0.25f - b.Bearing01) * AircraftUiEase.TwoPi;
            Vector2 pos = c + new Vector2(Mathf.Cos(angRad), Mathf.Sin(angRad)) * (b.Range01 * radius * 0.92f);
            float echo = AvMotion.ReducedMotion ? 0.9f : Mathf.Max(0.28f, Sweep.EchoAlpha(b.Bearing01));
            Color col = b.Severity == AlertSeverity.Danger ? DangerColor : (b.Severity == AlertSeverity.Caution ? CautionColor : FriendlyColor);

            float sz = b.LockBracket ? 3.5f : 2.6f;
            AircraftCockpitUiKit.EmitQuad(vh, pos.x - sz, pos.y - sz, pos.x + sz, pos.y + sz, col.WithAlpha(echo));

            if (b.LockBracket)
            {
                float bs = 7.5f + 1.5f * lockPulse;
                float arm = 3.5f;
                Color bc = col.WithAlpha(Mathf.Clamp01(echo * lockPulse + 0.2f));
                // Four tiny diamond/corner lock ticks
                AircraftCockpitUiKit.EmitLine(vh, new Vector2(pos.x - bs, pos.y + bs), new Vector2(pos.x - bs + arm, pos.y + bs), 1.4f, bc);
                AircraftCockpitUiKit.EmitLine(vh, new Vector2(pos.x - bs, pos.y + bs), new Vector2(pos.x - bs, pos.y + bs - arm), 1.4f, bc);
                AircraftCockpitUiKit.EmitLine(vh, new Vector2(pos.x + bs, pos.y + bs), new Vector2(pos.x + bs - arm, pos.y + bs), 1.4f, bc);
                AircraftCockpitUiKit.EmitLine(vh, new Vector2(pos.x + bs, pos.y + bs), new Vector2(pos.x + bs, pos.y + bs - arm), 1.4f, bc);
                AircraftCockpitUiKit.EmitLine(vh, new Vector2(pos.x - bs, pos.y - bs), new Vector2(pos.x - bs + arm, pos.y - bs), 1.4f, bc);
                AircraftCockpitUiKit.EmitLine(vh, new Vector2(pos.x - bs, pos.y - bs), new Vector2(pos.x - bs, pos.y - bs + arm), 1.4f, bc);
                AircraftCockpitUiKit.EmitLine(vh, new Vector2(pos.x + bs, pos.y - bs), new Vector2(pos.x + bs - arm, pos.y - bs), 1.4f, bc);
                AircraftCockpitUiKit.EmitLine(vh, new Vector2(pos.x + bs, pos.y - bs), new Vector2(pos.x + bs, pos.y - bs + arm), 1.4f, bc);
            }
        }
    }
}

/// <summary>
/// Reusable zero-alloc vector synoptic graphic supporting glowing halos, animated flow chevrons,
/// pivoting vector nozzles / tilt-ducts / rotor nacelles, bay-door travel bars, and RCS pulses.
/// Coordinates are normalized [0..1] across the RectTransform rect.
/// </summary>
public sealed class AnimatedSynopticGraphic : MaskableGraphic
{
    public const int MaxLines = 48;
    public const int MaxHalos = 8;
    public const int MaxChevrons = 8;
    public const int MaxNozzles = 6;
    public const int MaxBayDoors = 6;
    public const int MaxRcsPulses = 4;

    private struct LineItem { public Vector2 A, B; public float Thickness; public Color Color; public bool Active; }
    private struct HaloItem { public Vector2 Center; public float Radius, PulseSpeed, Intensity; public Color Color; public bool Active; }
    private struct ChevronItem { public Vector2 A, B; public float Speed, Size; public int Count; public Color Color; public bool Active; }
    private struct NozzleItem { public Vector2 Pivot; public float Length, Width, AngleDeg, Power01; public Color Color; public bool Active; }
    private struct BayDoorItem { public Vector2 Origin; public float Length, Thickness, Open01; public bool Mirror; public Color Color; public bool Active; }
    private struct RcsItem { public Vector2 Center; public float BaseRadius, Rcs01; public Color Color; public bool Active; }

    private readonly LineItem[] lines = new LineItem[MaxLines];
    private readonly HaloItem[] halos = new HaloItem[MaxHalos];
    private readonly ChevronItem[] chevrons = new ChevronItem[MaxChevrons];
    private readonly NozzleItem[] nozzles = new NozzleItem[MaxNozzles];
    private readonly BayDoorItem[] bayDoors = new BayDoorItem[MaxBayDoors];
    private readonly RcsItem[] rcsPulses = new RcsItem[MaxRcsPulses];

    private float time;
    private bool dirty;

    public static AnimatedSynopticGraphic Create(RectTransform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(AnimatedSynopticGraphic));
        go.transform.SetParent(parent, false);
        var g = go.GetComponent<AnimatedSynopticGraphic>();
        g.raycastTarget = false;
        return g;
    }

    public void ClearAll()
    {
        Array.Clear(lines, 0, lines.Length);
        Array.Clear(halos, 0, halos.Length);
        Array.Clear(chevrons, 0, chevrons.Length);
        Array.Clear(nozzles, 0, nozzles.Length);
        Array.Clear(bayDoors, 0, bayDoors.Length);
        Array.Clear(rcsPulses, 0, rcsPulses.Length);
        SetVerticesDirty();
    }

    public void SetLine(int i, Vector2 a01, Vector2 b01, float thickness, Color color)
    {
        if (i < 0 || i >= MaxLines) return;
        lines[i] = new LineItem { A = a01, B = b01, Thickness = thickness, Color = color, Active = true };
        dirty = true;
    }

    public void SetGlowHalo(int i, Vector2 center01, float radiusPx, float pulseSpeed, float intensity, Color color)
    {
        if (i < 0 || i >= MaxHalos) return;
        halos[i] = new HaloItem { Center = center01, Radius = radiusPx, PulseSpeed = pulseSpeed, Intensity = intensity, Color = color, Active = true };
        dirty = true;
    }

    public void SetFlowChevron(int i, Vector2 a01, Vector2 b01, float speed, Color color, int count = 3, float sizePx = 6f)
    {
        if (i < 0 || i >= MaxChevrons) return;
        chevrons[i] = new ChevronItem { A = a01, B = b01, Speed = speed, Color = color, Count = Mathf.Clamp(count, 1, 8), Size = sizePx, Active = true };
        dirty = true;
    }

    public void SetVectorNozzle(int i, Vector2 pivot01, float lengthPx, float widthPx, float angleDeg, float power01, Color color)
    {
        if (i < 0 || i >= MaxNozzles) return;
        nozzles[i] = new NozzleItem { Pivot = pivot01, Length = lengthPx, Width = widthPx, AngleDeg = angleDeg, Power01 = AircraftUiEase.Clamp01(power01), Color = color, Active = true };
        dirty = true;
    }

    public void SetBayDoor(int i, Vector2 origin01, float lengthPx, float thicknessPx, float open01, bool mirror, Color color)
    {
        if (i < 0 || i >= MaxBayDoors) return;
        bayDoors[i] = new BayDoorItem { Origin = origin01, Length = lengthPx, Thickness = thicknessPx, Open01 = AircraftUiEase.Clamp01(open01), Mirror = mirror, Color = color, Active = true };
        dirty = true;
    }

    public void SetRcsPulse(int i, Vector2 center01, float baseRadiusPx, float rcs01, Color color)
    {
        if (i < 0 || i >= MaxRcsPulses) return;
        rcsPulses[i] = new RcsItem { Center = center01, BaseRadius = baseRadiusPx, Rcs01 = AircraftUiEase.Clamp01(rcs01), Color = color, Active = true };
        dirty = true;
    }

    public void Step(float dt)
    {
        if (dt > 0f && !AvMotion.ReducedMotion)
        {
            time += dt;
            dirty = true;
        }
        if (dirty)
        {
            dirty = false;
            SetVerticesDirty();
        }
    }

    private static Vector2 Map(Rect r, Vector2 p01) =>
        new Vector2(r.xMin + p01.x * r.width, r.yMin + p01.y * r.height);

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 4f || r.height <= 4f) return;

        // 1. Stealth-signature RCS expanding pulses
        for (int i = 0; i < MaxRcsPulses; i++)
        {
            if (!rcsPulses[i].Active) continue;
            RcsItem s = rcsPulses[i];
            Vector2 c = Map(r, s.Center);
            for (int ring = 0; ring < 2; ring++)
            {
                float p = AvMotion.ReducedMotion ? (0.35f + ring * 0.35f) : AircraftUiEase.Wrap01(time * 0.55f + ring * 0.5f);
                float rad = s.BaseRadius * (0.45f + p * (0.55f + 0.85f * s.Rcs01));
                float a = (1f - p) * (0.28f + 0.55f * s.Rcs01);
                AircraftCockpitUiKit.EmitArc(vh, c, Mathf.Max(1f, rad - 1.5f), rad, 0f, AircraftUiEase.TwoPi, 28, s.Color.WithAlpha(a), s.Color.WithAlpha(a));
            }
        }

        // 2. Pulsing glow halos
        for (int i = 0; i < MaxHalos; i++)
        {
            if (!halos[i].Active) continue;
            HaloItem h = halos[i];
            Vector2 c = Map(r, h.Center);
            float pulse = AvMotion.ReducedMotion ? 0.7f : (0.55f + 0.45f * Mathf.Sin(time * h.PulseSpeed));
            float outer = h.Radius * (0.9f + 0.18f * pulse);
            float inner = outer * 0.35f;
            float a = Mathf.Clamp01(h.Intensity * pulse);
            AircraftCockpitUiKit.EmitArc(vh, c, inner, outer, 0f, AircraftUiEase.TwoPi, 20, h.Color.WithAlpha(a * 0.45f), h.Color.WithAlpha(0f));
        }

        // 3. Structural wireframe lines
        for (int i = 0; i < MaxLines; i++)
        {
            if (!lines[i].Active) continue;
            LineItem ln = lines[i];
            AircraftCockpitUiKit.EmitLine(vh, Map(r, ln.A), Map(r, ln.B), ln.Thickness, ln.Color);
        }

        // 4. Animated flow chevrons / thrust arrows
        for (int i = 0; i < MaxChevrons; i++)
        {
            if (!chevrons[i].Active) continue;
            ChevronItem ch = chevrons[i];
            Vector2 a = Map(r, ch.A);
            Vector2 b = Map(r, ch.B);
            Vector2 delta = b - a;
            float len = delta.magnitude;
            if (len < 2f) continue;
            Vector2 dir = delta / len;
            Vector2 perp = new Vector2(-dir.y, dir.x);
            for (int k = 0; k < ch.Count; k++)
            {
                float t = AvMotion.ReducedMotion
                    ? (k + 0.5f) / ch.Count
                    : AircraftUiEase.Wrap01(time * ch.Speed + k / (float)ch.Count);
                Vector2 tip = a + dir * (t * len);
                Vector2 back = tip - dir * ch.Size;
                float fade = Mathf.Sin(t * AircraftUiEase.Pi);
                Color col = ch.Color.WithAlpha(ch.Color.a * Mathf.Clamp01(fade * 1.15f));
                AircraftCockpitUiKit.EmitLine(vh, back + perp * (ch.Size * 0.65f), tip, 1.8f, col);
                AircraftCockpitUiKit.EmitLine(vh, back - perp * (ch.Size * 0.65f), tip, 1.8f, col);
            }
        }

        // 5. Pivoting vector nozzles / tilt-duct / rotor-nacelle indicators
        for (int i = 0; i < MaxNozzles; i++)
        {
            if (!nozzles[i].Active) continue;
            NozzleItem n = nozzles[i];
            Vector2 pivot = Map(r, n.Pivot);
            float rad = (n.AngleDeg - 90f) * Mathf.Deg2Rad;
            Vector2 dir = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            Vector2 tip = pivot + dir * n.Length;
            AircraftCockpitUiKit.EmitLine(vh, pivot, tip, n.Width, n.Color);
            if (n.Power01 > 0.04f)
            {
                float flicker = AvMotion.ReducedMotion ? 1f : (0.90f + 0.14f * Mathf.Sin(time * 24f + i * 2.1f));
                float plumeLen = n.Length * (0.4f + 1.1f * n.Power01) * flicker;
                AircraftCockpitUiKit.EmitLine(vh, tip, tip + dir * plumeLen, n.Width * 0.65f, n.Color.WithAlpha(0.72f * n.Power01));
                AircraftCockpitUiKit.EmitLine(vh, tip, tip + dir * (plumeLen * 0.55f), n.Width * 0.32f, n.Color.WithAlpha(0.95f * n.Power01));
            }
        }

        // 6. Bay-door open/close travel bars
        for (int i = 0; i < MaxBayDoors; i++)
        {
            if (!bayDoors[i].Active) continue;
            BayDoorItem d = bayDoors[i];
            Vector2 origin = Map(r, d.Origin);
            float swingDeg = d.Open01 * 78f * (d.Mirror ? -1f : 1f);
            float rad = (d.Mirror ? 180f + swingDeg : swingDeg) * Mathf.Deg2Rad;
            Vector2 end = origin + new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * d.Length;
            AircraftCockpitUiKit.EmitLine(vh, origin, end, d.Thickness, d.Color);
            // Tiny hinge latch dot
            AircraftCockpitUiKit.EmitQuad(vh, origin.x - 2f, origin.y - 2f, origin.x + 2f, origin.y + 2f, d.Color);
        }
    }
}

/// <summary>
/// Zero-alloc cockpit page transition FX overlay (slide, horizontal iris, vertical wipe)
/// with a glowing cyan/amber leading edge beam.
/// </summary>
public sealed class PageTransitionOverlay : MaskableGraphic
{
    public PageTransitionState State;
    public Color ScrimColor;
    public Color BeamColor;

    public static PageTransitionOverlay Create(RectTransform parent, string name, in CockpitThemePalette palette)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(PageTransitionOverlay));
        go.transform.SetParent(parent, false);
        var g = go.GetComponent<PageTransitionOverlay>();
        g.ScrimColor = palette.Ground;
        g.BeamColor = palette.Accent;
        g.raycastTarget = false;
        AvLay.Fill(g.rectTransform);
        return g;
    }

    public void Trigger(PageTransitionKind kind, int fromPage, int toPage, float duration = 0.28f)
    {
        if (AvMotion.ReducedMotion)
        {
            State.Complete();
            SetVerticesDirty();
            return;
        }
        State.Trigger(kind, fromPage, toPage, duration);
        SetVerticesDirty();
    }

    public bool Step(float dt)
    {
        bool wasActive = State.Active;
        bool active = State.Step(dt);
        if (wasActive || active)
            SetVerticesDirty();
        return active;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (!State.Active || State.Kind == PageTransitionKind.None) return;
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 1f || r.height <= 1f) return;

        float clip = State.IncomingClip01;
        float beamAlpha = State.BeamAlpha;
        float scrimAlpha = Mathf.Clamp01(beamAlpha * 0.72f);
        Color sc = ScrimColor.WithAlpha(scrimAlpha);
        Color bc = BeamColor.WithAlpha(beamAlpha);

        switch (State.Kind)
        {
            case PageTransitionKind.SlideLeft:
            {
                float x = Mathf.Lerp(r.xMax, r.xMin, clip);
                AircraftCockpitUiKit.EmitQuad(vh, x - 18f, r.yMin, x, r.yMax, sc.WithAlpha(0f), sc.WithAlpha(0f), sc, sc);
                AircraftCockpitUiKit.EmitQuad(vh, x - 1.5f, r.yMin, x + 1.5f, r.yMax, bc);
                break;
            }
            case PageTransitionKind.SlideRight:
            {
                float x = Mathf.Lerp(r.xMin, r.xMax, clip);
                AircraftCockpitUiKit.EmitQuad(vh, x, r.yMin, x + 18f, r.yMax, sc, sc, sc.WithAlpha(0f), sc.WithAlpha(0f));
                AircraftCockpitUiKit.EmitQuad(vh, x - 1.5f, r.yMin, x + 1.5f, r.yMax, bc);
                break;
            }
            case PageTransitionKind.HorizontalIris:
            {
                float half = (r.width * 0.5f) * (1f - clip);
                float cx = r.center.x;
                AircraftCockpitUiKit.EmitQuad(vh, cx - half, r.yMin, cx + half, r.yMax, sc);
                AircraftCockpitUiKit.EmitQuad(vh, cx - half - 1.5f, r.yMin, cx - half + 1.5f, r.yMax, bc);
                AircraftCockpitUiKit.EmitQuad(vh, cx + half - 1.5f, r.yMin, cx + half + 1.5f, r.yMax, bc);
                break;
            }
            case PageTransitionKind.VerticalWipe:
            {
                float y = Mathf.Lerp(r.yMax, r.yMin, clip);
                AircraftCockpitUiKit.EmitQuad(vh, r.xMin, r.yMin, r.xMax, y, sc);
                AircraftCockpitUiKit.EmitQuad(vh, r.xMin, y - 1.5f, r.xMax, y + 1.5f, bc);
                break;
            }
        }
    }
}

/// <summary>
/// Master-caution / danger breathing glow &amp; border flash driver backed by AlertPulseState.
/// </summary>
public sealed class AlertPulseDriver
{
    public AlertPulseState State;
    private readonly AvFrame targetFrame;
    private readonly Graphic glowGraphic;
    private readonly Color baseStroke;
    private readonly Color cautionColor;
    private readonly Color dangerColor;

    public AlertPulseDriver(AvFrame targetFrame, Graphic glowGraphic, in CockpitThemePalette palette)
    {
        this.targetFrame = targetFrame;
        this.glowGraphic = glowGraphic;
        baseStroke = palette.Frame.WithAlpha(0.75f);
        cautionColor = palette.Caution;
        dangerColor = palette.Danger;
    }

    public void SetSeverity(AlertSeverity severity) => State.SetSeverity(severity);

    public void Acknowledge() => State.Acknowledge();

    public void Clear()
    {
        State.Clear();
        Apply();
    }

    public void Step(float dt)
    {
        if (State.Severity != AlertSeverity.Nominal)
            State.Step(dt);
        Apply();
    }

    private void Apply()
    {
        if (State.Severity == AlertSeverity.Nominal)
        {
            if (targetFrame != null) targetFrame.Paint(targetFrame.FillColor, baseStroke);
            if (glowGraphic != null) glowGraphic.color = glowGraphic.color.WithAlpha(0f);
            return;
        }

        Color sevColor = State.Severity == AlertSeverity.Danger ? dangerColor : cautionColor;
        float borderA = AvMotion.ReducedMotion ? (State.Acknowledged ? 0.45f : 0.85f) : State.BorderAlpha;
        float glowA = AvMotion.ReducedMotion ? 0.12f : State.GlowAlpha * 0.28f;

        if (targetFrame != null)
            targetFrame.Paint(targetFrame.FillColor, Color.Lerp(baseStroke, sevColor, borderA));
        if (glowGraphic != null)
            glowGraphic.color = sevColor.WithAlpha(glowA);
    }
}

/// <summary>
/// Brief deterministic horizontal scanline tear + brightness shimmer on hit/jamming.
/// Zero-alloc decay via EmiGlitchState.
/// </summary>
public sealed class EmiGlitchOverlay : MaskableGraphic
{
    public const int BandCount = 8;

    public EmiGlitchState State;
    public Color TintColor;
    public Color AccentColor;

    public static EmiGlitchOverlay Create(RectTransform parent, string name, in CockpitThemePalette palette)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(EmiGlitchOverlay));
        go.transform.SetParent(parent, false);
        var g = go.GetComponent<EmiGlitchOverlay>();
        g.TintColor = palette.Ink;
        g.AccentColor = palette.Accent;
        g.raycastTarget = false;
        AvLay.Fill(g.rectTransform);
        return g;
    }

    public void TriggerGlitch(float intensity, float duration, uint seed = 0)
    {
        State.Trigger(intensity, duration, seed);
        SetVerticesDirty();
    }

    public void Clear()
    {
        State.Clear();
        SetVerticesDirty();
    }

    public bool Step(float dt)
    {
        bool wasActive = State.Active;
        bool active = State.Step(dt);
        if (wasActive || active)
            SetVerticesDirty();
        return active;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (!State.Active) return;
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 1f || r.height <= 1f) return;

        float env = State.Envelope;
        if (AvMotion.ReducedMotion)
        {
            AircraftCockpitUiKit.EmitQuad(vh, r.xMin, r.yMin, r.xMax, r.yMax, TintColor.WithAlpha(env * 0.14f));
            return;
        }

        // Subtle global brightness shimmer
        float shimmer = Mathf.Clamp01((State.FlickerMultiplier - 0.85f) * 0.25f) * env;
        if (shimmer > 0.005f)
            AircraftCockpitUiKit.EmitQuad(vh, r.xMin, r.yMin, r.xMax, r.yMax, TintColor.WithAlpha(shimmer));

        // Horizontal tear bands
        for (int i = 0; i < BandCount; i++)
        {
            State.SampleBandOffset(i, BandCount, out float y01, out float h01, out float xShiftNorm, out float bright);
            if (bright < 0.05f || h01 <= 0.001f) continue;

            float y0 = r.yMin + y01 * r.height;
            float y1 = Mathf.Min(r.yMax, y0 + h01 * r.height);
            float dx = xShiftNorm * r.width;
            Color bandCol = (i & 1) == 0 ? AccentColor.WithAlpha(bright * 0.34f) : TintColor.WithAlpha(bright * 0.24f);
            AircraftCockpitUiKit.EmitQuad(vh, r.xMin + dx, y0, r.xMax + dx, y1, bandCol);
        }
    }
}
