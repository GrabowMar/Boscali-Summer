using System;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Hud.Domain.Scope;
using BoscaliSummer.Features.Cockpit.Hud.Domain;
using BoscaliSummer.Features.Cockpit.Hud.Presentation.Scope;
using BoscaliSummer.Features.Cockpit.Hud.Runtime;
using TMPro;
using Unity.Collections;
using UnityEngine.UI;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Hud.Presentation;

internal sealed partial class StatusPanel
{
    private const int ShellQuads = 1800, PageQuads = 6000, OverlayQuads = 1200, FrameQuads = 300, StoresQuads = 3200;


    private RectTransform dock;
    private Canvas rootCanvas;
    private RectTransform canvasRect;
    private RectTransform root;

    internal Transform Root => root;
    internal RectTransform PageRect => pageRect;
    private CanvasGroup rootGroup;
    private RectTransform scopeRect, pageRect, overlayRect, frameRect, storesRect, statusRect, airframeRect, airframeArtRect;
    private AvVector shellVector, pageVector, overlayVector, frameVector, storesVector, statusVector, airframeVector;
    private ScopeText shellText, pageText, overlayText, storesText, statusText, airframeText;
    private ScopeCanvas shellCanvas, pageCanvas, overlayCanvas, frameCanvas, storesCanvas, statusCanvas, airframeCanvas;
    private NativeStatusDisplay nativeStatus;
    private DamageState airframeDamage;
    private bool airframeDamaged;
    private sealed class PageSurface
    {
        public RectTransform Scope, Body, Overlay, Frame;
        public CanvasGroup Group;
        public AvVector BodyVector, OverlayVector, FrameVector;
        public ScopeCanvas BodyCanvas, OverlayCanvas, FrameCanvas;
    }
    private readonly PageSurface[] pageSurfaces = new PageSurface[ScopeLayout.MaxSlots];
    private TMP_FontAsset font;
    private Material fontMaterial;
    private NativeCorner corner;

    private float unit = 1f, baseUnit = 1f;

    private float screenRight, screenTop, screenW, screenH;

    private float cornerX, cornerY;

    private bool underNative;

    private readonly Vector3[] corners = new Vector3[4];

    public Action<string, HudTone, string, string> Notice;

    public BoardOptions Options = BoardOptions.Default;

    public bool Ensure()
    {
        if (root != null && dock != null) return true;
        root = null;
        dock = null;

        if (!NativeRefs.HudCanvas(out CombatHUD hud, out Canvas hudCanvas)) return false;

        GameObject panelObject = hud.topRightPanel;
        RectTransform panelRect = panelObject != null ? panelObject.transform as RectTransform : null;
        if (panelRect == null || panelRect.GetComponentInParent<Canvas>() != hudCanvas) return false;

        Build(hud, panelRect);
        return root != null;
    }

    private void Build(CombatHUD hud, RectTransform panelRect)
    {
        WeaponStatus weaponStatus = hud.weaponStatus;
        Build(panelRect,
            weaponStatus != null ? weaponStatus.nameText : null);
        TakeArtMaterial(weaponStatus);

        corner?.Dispose();
        corner = new NativeCorner();
        corner.Find(hud, panelRect, root);
        FindCorners();
    }

    private void Build(RectTransform panelRect, TextMeshProUGUI nameLabel)
    {
        dock = panelRect;
        Canvas canvas = dock.GetComponentInParent<Canvas>();
        rootCanvas = canvas != null ? canvas.rootCanvas : null;
        canvasRect = rootCanvas != null ? rootCanvas.transform as RectTransform : null;

        font = nameLabel != null ? nameLabel.font : null;
        if (font == null) font = AvType.Face(AvFace.Mono);
        fontMaterial = VanillaHudStyle.Glow(nameLabel != null ? nameLabel.fontSharedMaterial : null);
        LeftHudStack.Font = font;
        LeftHudStack.FontMaterial = fontMaterial;

        var rootObject = new GameObject("BoscaliStatusPanel", typeof(RectTransform), typeof(Canvas));
        root = (RectTransform)rootObject.transform;
        root.SetParent(dock, false);

        root.anchorMin = root.anchorMax = Vector2.zero;
        root.pivot = new Vector2(1f, 1f);

        rootGroup = rootObject.AddComponent<CanvasGroup>();
        rootGroup.ignoreParentGroups = true;

        BuildShade();
        shellVector = AvVector.Create(root, "Shell", ShellQuads, HudGlow.Stroke, HudGlow.Alpha);
        RectTransform shellWords = Holder(root, "ShellWords");
        shellText = new ScopeText(shellWords, font, fontMaterial);
        shellCanvas = new ScopeCanvas(shellVector.Buffer, shellText, "scope.shell");
        shellGroup = Quiet(shellWords.gameObject);

        storesRect = Pinned(root, "Stores", false);
        storesGroup = Quiet(storesRect.gameObject);
        storesVector = AvVector.Create(storesRect, "Strokes", StoresQuads, HudGlow.Stroke, HudGlow.Alpha);
        storesText = new ScopeText(Holder(storesRect, "Words"), font, fontMaterial);
        storesCanvas = new ScopeCanvas(storesVector.Buffer, storesText, "scope.stores");

        scopeRect = Pinned(root, "Scope", true);
        scopeGroup = Quiet(scopeRect.gameObject);
        pageRect = Pinned(scopeRect, "Page", true);
        pageVector = AvVector.Create(pageRect, "Strokes", PageQuads, HudGlow.Stroke, HudGlow.Alpha);
        pageText = new ScopeText(Holder(pageRect, "Words"), font, fontMaterial);
        pageCanvas = new ScopeCanvas(pageVector.Buffer, pageText, "scope.page");
        overlayRect = Pinned(scopeRect, "Overlay", false);
        overlayVector = AvVector.Create(overlayRect, "Strokes", OverlayQuads, HudGlow.Stroke, HudGlow.Alpha);
        overlayText = new ScopeText(Holder(overlayRect, "Words"), font, fontMaterial);
        overlayCanvas = new ScopeCanvas(overlayVector.Buffer, overlayText, "scope.overlay");
        frameRect = Pinned(scopeRect, "Frame", false);
        frameVector = AvVector.Create(frameRect, "Strokes", FrameQuads, HudGlow.Stroke, HudGlow.Alpha);
        frameCanvas = new ScopeCanvas(frameVector.Buffer, null, "scope.frame");
        pageSurfaces[0] = new PageSurface
        {
            Scope = scopeRect, Body = pageRect, Overlay = overlayRect, Frame = frameRect,
            BodyVector = pageVector, OverlayVector = overlayVector, FrameVector = frameVector,
            BodyCanvas = pageCanvas, OverlayCanvas = overlayCanvas, FrameCanvas = frameCanvas,
        };
        for (int i = 1; i < pageSurfaces.Length; i++) pageSurfaces[i] = BuildPageSurface(i);

        statusRect = Pinned(root, "Status", true);
        statusGroup = Quiet(statusRect.gameObject);
        statusVector = AvVector.Create(statusRect, "Strokes", PageQuads, HudGlow.Stroke, HudGlow.Alpha);
        statusText = new ScopeText(Holder(statusRect, "Words"), font, fontMaterial);
        statusCanvas = new ScopeCanvas(statusVector.Buffer, statusText, "scope.status");

        airframeRect = Pinned(root, "Airframe", true);
        airframeGroup = Quiet(airframeRect.gameObject);
        airframeVector = AvVector.Create(airframeRect, "Strokes", FrameQuads, HudGlow.Stroke, HudGlow.Alpha);
        airframeText = new ScopeText(Holder(airframeRect, "Words"), font, fontMaterial);
        airframeCanvas = new ScopeCanvas(airframeVector.Buffer, airframeText, "scope.airframe");
        airframeArtRect = Pinned(airframeRect, "Art", true);
        nativeStatus = new NativeStatusDisplay();

        BuildBoard();
    }

    private PageSurface BuildPageSurface(int slot)
    {
        var s = new PageSurface();
        s.Scope = Pinned(root, "Scope" + (slot + 1), true);
        s.Group = Quiet(s.Scope.gameObject);
        s.Body = Pinned(s.Scope, "Page", true);
        s.BodyVector = AvVector.Create(s.Body, "Strokes", PageQuads, HudGlow.Stroke, HudGlow.Alpha);
        s.BodyCanvas = new ScopeCanvas(s.BodyVector.Buffer, new ScopeText(Holder(s.Body, "Words"), font, fontMaterial), "scope.page" + slot);
        s.Overlay = Pinned(s.Scope, "Overlay", false);
        s.OverlayVector = AvVector.Create(s.Overlay, "Strokes", OverlayQuads, HudGlow.Stroke, HudGlow.Alpha);
        s.OverlayCanvas = new ScopeCanvas(s.OverlayVector.Buffer, new ScopeText(Holder(s.Overlay, "Words"), font, fontMaterial), "scope.overlay" + slot);
        s.Frame = Pinned(s.Scope, "Frame", false);
        s.FrameVector = AvVector.Create(s.Frame, "Strokes", FrameQuads, HudGlow.Stroke, HudGlow.Alpha);
        s.FrameCanvas = new ScopeCanvas(s.FrameVector.Buffer, null, "scope.frame" + slot);
        Show(s.Scope, false);
        return s;
    }

    private static RectTransform Holder(RectTransform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }

    private static RectTransform Pinned(RectTransform parent, string name, bool mask)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        if (mask) go.AddComponent<RectMask2D>();
        return rect;
    }

    private void PlaceOnGrid(RectTransform rect, float x, float y, float w, float h)
    {
        Vector2 position = new Vector2(Mathf.Round(x / pixel) * pixel, -Mathf.Round(y / pixel) * pixel), size = new Vector2(w, h);
        if (rect.anchoredPosition != position) rect.anchoredPosition = position;
        if (rect.sizeDelta != size) rect.sizeDelta = size;
    }

    private static void Show(Component c, bool on)
    {
        GameObject target = c != null ? c.gameObject : null;
        if (target != null && target.activeSelf != on) target.SetActive(on);
    }

    private void MeasureScreen()
    {
        float scale = 1f;
        screenRight = dock.rect.xMax;
        screenTop = dock.rect.yMax;
        screenW = dock.rect.width;
        screenH = dock.rect.height;
        if (canvasRect != null)
        {
            canvasRect.GetWorldCorners(corners);
            Vector3 bottomLeft = dock.InverseTransformPoint(corners[0]), topRight = dock.InverseTransformPoint(corners[2]), bottomRight = dock.InverseTransformPoint(corners[3]);
            screenRight = topRight.x;
            screenTop = topRight.y;
            screenW = Mathf.Abs(topRight.x - bottomLeft.x);
            screenH = Mathf.Abs(topRight.y - bottomRight.y);
            scale = screenH / pixel / 1080f;
        }
        baseUnit = Mathf.Max(scale, ScopeLayout.MinScale) * pixel;
        unit = baseUnit * Mathf.Clamp(Options.Scale, BoardOptions.ScaleMin, BoardOptions.ScaleMax);

        underNative = !allow.ShowStores || headerFault || (corner != null && corner.Uncovered(header.HasWeapon, header.HasCap));
    }

    private void PlaceBoard(in BoardGeometry geo, float holdHeight, out float fromTop)
    {
        ScopeLayout.Anchor(screenW, screenH, baseUnit, unit, 0f, 0f, geo.Width, holdHeight, out float fromRight, out fromTop);
        boxFromRight = fromRight;
        cornerX = screenRight - fromRight;
        cornerY = screenTop - fromTop;
        if (underNative)
        {
            cornerY = Mathf.Min(cornerY, dock.rect.yMin);
            fromTop = screenTop - cornerY;
        }
    }

    public void Hide()
    {
        HideBoard();
        StandDownCorners();
    }

    private void HideBoard()
    {
        corner?.Release();
        nativeStatus?.Release();
        Show(airframeRect, false);
        BoardBox = default;
        rwrOpen = false;
        wingPainted = false;
        paintedValid = false;
        ClearHeader();
        if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
    }

    public void Destroy()
    {
        corner?.Dispose();
        corner = null;
        nativeStatus?.Dispose();
        nativeStatus = null;
        DestroyCorners();
        BoardBox = default;
        airframeDamage = default;
        airframeDamaged = false;
        swayShift = rootBase = boardShift = boardTearShift = default;
        header.Clear();
        if (root != null) UnityEngine.Object.Destroy(root.gameObject);
        root = null;
        rootGroup = storesGroup = shellGroup = scopeGroup = statusGroup = airframeGroup = null;
        dock = null;
        rootCanvas = null;
        canvasRect = null;
        scopeRect = pageRect = overlayRect = frameRect = storesRect = statusRect = airframeRect = airframeArtRect = null;
        shellVector = pageVector = overlayVector = frameVector = storesVector = statusVector = airframeVector = null;
        shellText = pageText = overlayText = storesText = statusText = airframeText = null;
        shellCanvas = pageCanvas = overlayCanvas = frameCanvas = storesCanvas = statusCanvas = airframeCanvas = null;
        Array.Clear(pageSurfaces, 0, pageSurfaces.Length);
        StoreIcons.Clear();
        DestroyShade();
        DestroyBoard();
    }
}

internal struct BoardLook
{
    public float Stores, Shell, Page, Wing;

    public float Log, Cue, Comms;

    public float All;

    public static BoardLook Rest => new BoardLook { Stores = 1f, Shell = 1f, Page = 1f, Wing = 1f, Log = 1f, Cue = 1f, Comms = 1f, All = 1f };
}

internal sealed partial class StatusPanel
{
    private CanvasGroup routeGroup, cornerGroup, storesGroup, shellGroup, scopeGroup, statusGroup, airframeGroup;

    private static CanvasGroup Quiet(GameObject go)
    {
        CanvasGroup group = go.AddComponent<CanvasGroup>();
        group.interactable = group.blocksRaycasts = false;
        return group;
    }

    public void ApplyLook(in BoardLook look)
    {
        Set(rootGroup, look.All);
        Set(storesGroup, look.Stores);
        Set(shellGroup, look.Shell);
        if (shellVector != null && shellVector.canvasRenderer.GetAlpha() != look.Shell) shellVector.canvasRenderer.SetAlpha(look.Shell);
        Set(scopeGroup, look.Page);
        Set(statusGroup, look.Page);
        Set(airframeGroup, look.Page);
        for (int i = 1; i < pageSurfaces.Length; i++) if (pageSurfaces[i] != null) Set(pageSurfaces[i].Group, look.Wing);
        Set(logGroup, look.Log * look.All);
        Set(cueGroup, look.Cue * look.All);
        Set(routeGroup, look.Cue * look.All);
        Set(cornerGroup, look.Comms * look.All);
    }

    private static void Set(CanvasGroup group, float alpha)
    {
        if (group != null && group.alpha != alpha) group.alpha = alpha;
    }
}

internal sealed partial class StatusPanel
{
    private static readonly Color ShadeColor = HudSprites.ShadeTint;

    private RectTransform shadeRect;
    private Image shadeBand;
    private Vector2 shadeBandBase;
    private RawImage shadeField;
    private Texture2D fieldTexture;

    private BoardGeometry fieldFor;

    private byte[] fieldBytes;

    private void BuildShade()
    {
        shadeRect = Pinned(root, "Shade", false);
        shadeRect.gameObject.AddComponent<VisorGlitchExempt>();
        CanvasGroup group = shadeRect.gameObject.AddComponent<CanvasGroup>();
        group.ignoreParentGroups = true;
        group.interactable = group.blocksRaycasts = false;
        shadeBand = ShadeChild<Image>(shadeRect, "SunBand");
        shadeBand.sprite = HudSprites.SunBand(0f);
        shadeBand.type = Image.Type.Sliced;
        shadeField = ShadeChild<RawImage>(shadeRect, "CloudField");
        shadeField.texture = fieldTexture;
    }

    private static T ShadeChild<T>(RectTransform parent, string name) where T : MaskableGraphic
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(T));
        go.SetActive(false);
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        T graphic = go.GetComponent<T>();
        graphic.raycastTarget = false;
        return graphic;
    }

    private void PaintShade(in BoardGeometry geo, float fromTop)
    {
        float strength = Mathf.Clamp01(Options.Shade);
        bool on = strength > 0.001f;
        Show(shadeRect, on);
        if (!on) return;

        BoardRect area = ShadeField.Area(geo);
        if (area.Present)
        {
            if (fieldTexture == null || !ShadeField.SameBlocks(fieldFor, geo))
            {
                BakeField(geo, area, ref fieldTexture, shadeField, ref fieldBytes);
                fieldFor = geo;
            }
            PlaceBox(shadeField.rectTransform, area);
            var cloud = new Color(ShadeColor.r, ShadeColor.g, ShadeColor.b, ScopeLayout.CloudAlpha * strength);
            if (shadeField.color != cloud) shadeField.color = cloud;
        }
        Show(shadeField, area.Present);

        float margin = ScopeLayout.Margin * baseUnit / unit;
        bool fadedTop = fromTop > (ScopeLayout.Margin + 0.5f) * baseUnit;
        Show(shadeBand, true);
        Sprite sprite = HudSprites.SunBand(fadedTop ? ScopeLayout.BandFadeTop / ScopeLayout.BandHeight : 0f);
        if (shadeBand.sprite != sprite) shadeBand.sprite = sprite;
        PlaceBox(shadeBand.rectTransform, new BoardRect(-ScopeLayout.BandRamp, -ScopeLayout.Margin * baseUnit / unit, geo.Width + margin + ScopeLayout.BandRamp * 2f, ScopeLayout.BandHeight));
        shadeBandBase = shadeBand.rectTransform.anchoredPosition;
        shadeBand.rectTransform.anchoredPosition = shadeBandBase - new Vector2(0f, swayShift.y);
        float ramp = HudSprites.BandRamp / (ScopeLayout.BandRamp * unit);
        if (shadeBand.pixelsPerUnitMultiplier != ramp) shadeBand.pixelsPerUnitMultiplier = ramp;
        var band = new Color(ShadeColor.r, ShadeColor.g, ShadeColor.b, ScopeLayout.BandAlpha * strength);
        if (shadeBand.color != band) shadeBand.color = band;
    }

    private static void BakeField(in BoardGeometry geo, in BoardRect area, ref Texture2D texture, RawImage image, ref byte[] bytes)
    {
        ShadeField.Texels(area, out int w, out int h);
        if (texture == null)
        {
            texture = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "BoscaliHud_CloudField", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            image.texture = texture;
        }
        else if (texture.width != w || texture.height != h) texture.Reinitialize(w, h);
        if (bytes == null || bytes.Length < w * h) bytes = new byte[w * h];
        ShadeField.Bake(geo, area, bytes);
        NativeArray<Color32> texels = texture.GetRawTextureData<Color32>();
        for (int j = 0; j < h; j++)
        {
            int from = (h - 1 - j) * w, to = j * w;
            for (int i = 0; i < w; i++) texels[to + i] = new Color32(255, 255, 255, bytes[from + i]);
        }
        texture.Apply(false, false);
    }

    private void PlaceBox(RectTransform rect, in BoardRect r) => PlaceBoxAt(rect, r, unit);

    private void PlaceBoxAt(RectTransform rect, in BoardRect r, float u) => PlaceOnGrid(rect, r.X * u, r.Y * u, Whole(r.W * u), Whole(r.H * u));

    private void DestroyShade()
    {
        if (fieldTexture != null) UnityEngine.Object.Destroy(fieldTexture);
        fieldTexture = null;
        fieldBytes = null;
        fieldFor = default;
        shadeRect = null;
        shadeBand = null;
        shadeField = null;
    }
}
