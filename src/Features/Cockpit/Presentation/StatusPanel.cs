using System;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Runtime;
using TMPro;
using Unity.Collections;
using UnityEngine.UI;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The part of the HUD board that builds its canvases under the game's top right weapon panel, measures the screen, places
/// the board clear of native blocks and tears it all down.
/// </summary>
internal sealed partial class StatusPanel
{
    private const int ShellQuads = 1800, StatusQuads = 200, BodyQuads = 2000, OverlayQuads = 250, FrameQuads = 8, StoresQuads = 3200;

    private sealed class ScopeSurface
    {
        public RectTransform Rect;
        public CanvasGroup Group;
        public AvVector Vector;
        public ScopeCanvas Canvas;
    }

    private sealed class PageSurface
    {
        public RectTransform Scope;
        public CanvasGroup Group;
        public ScopeSurface Body, Overlay, Frame;
    }

    private sealed class CornerLayer
    {
        public RectTransform Root;
        public CanvasGroup Group;
        public ScopeSurface Surface;
    }

    private RectTransform dock, capRect;
    private Canvas rootCanvas;
    private RectTransform canvasRect;
    private RectTransform root;
    private CanvasGroup rootGroup, shellGroup;
    private AvVector shellVector;
    private ScopeCanvas shellCanvas;
    private ScopeSurface stores, status, airframe;
    private RectTransform airframeArtRect;
    private NativeStatusDisplay nativeStatus;
    private DamageState airframeDamage;
    private bool airframeDamaged;
    private readonly PageSurface[] pageSurfaces = new PageSurface[ScopeLayout.MaxSlots];
    private TMP_FontAsset font;
    private Material fontMaterial;
    private NativeCorner corner;

    private float unit = 1f, baseUnit = 1f;
    private float screenRight, screenTop, screenW, screenH;
    private float instrumentInset;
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
        Build(panelRect, weaponStatus != null ? weaponStatus.nameText : null);
        TakeArtMaterial(weaponStatus);

        corner?.Dispose();
        corner = new NativeCorner();
        corner.Find(hud, panelRect, root);
        FindCorners();
    }

    private void Build(RectTransform panelRect, TextMeshProUGUI nameLabel)
    {
        dock = panelRect;
        ChargeIndicator charge = dock.GetComponentInChildren<ChargeIndicator>(true);
        capRect = charge != null ? charge.transform as RectTransform : null;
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
        Canvas panelCanvas = rootObject.GetComponent<Canvas>();
        if (rootCanvas != null)
        {
            panelCanvas.overrideSorting = true;
            panelCanvas.sortingOrder = rootCanvas.sortingOrder + 2;
        }

        rootGroup = rootObject.AddComponent<CanvasGroup>();
        rootGroup.interactable = rootGroup.blocksRaycasts = false;
        rootGroup.ignoreParentGroups = true;

        BuildShade();
        shellVector = AvVector.CreateHud(root, "Shell", ShellQuads);
        RectTransform shellWords = Holder(root, "ShellWords");
        shellCanvas = new ScopeCanvas(shellVector.Buffer, new ScopeText(shellWords, font, fontMaterial), "scope.shell");
        shellGroup = HudUi.QuietGroup(shellWords.gameObject);

        stores = MakeSurface(root, "Stores", StoresQuads, "scope.stores", mask: false, quiet: true);
        for (int i = 0; i < pageSurfaces.Length; i++) pageSurfaces[i] = BuildPageSurface(i);
        status = MakeSurface(root, "Status", StatusQuads, "scope.status", mask: true, quiet: true);
        // The damaged airframe draws its title rule and all eight bracket strokes together.
        airframe = MakeSurface(root, "Airframe", FrameQuads + 1, "scope.airframe", mask: true, quiet: true);
        AvLay.Nest(airframe.Rect, false);
        airframeArtRect = Pinned(airframe.Rect, "Art", true);
        nativeStatus = new NativeStatusDisplay();

        BuildBoard();
    }

    private ScopeSurface MakeSurface(RectTransform parent, string name, int quads, string canvasName, bool mask, bool withText = true, bool quiet = false)
    {
        RectTransform rect = Pinned(parent, name, mask);
        CanvasGroup group = quiet ? HudUi.QuietGroup(rect.gameObject) : null;
        AvVector vector = AvVector.CreateHud(rect, "Strokes", quads);
        ScopeText text = withText ? new ScopeText(Holder(rect, "Words"), font, fontMaterial) : null;
        return new ScopeSurface
        {
            Rect = rect,
            Group = group,
            Vector = vector,
            Canvas = new ScopeCanvas(vector.Buffer, text, canvasName),
        };
    }

    private PageSurface BuildPageSurface(int slot)
    {
        string suffix = slot == 0 ? "" : slot.ToString();
        RectTransform scope = Pinned(root, slot == 0 ? "Scope" : "Scope" + (slot + 1), true);
        AvLay.Nest(scope, false);
        var s = new PageSurface
        {
            Scope = scope,
            Group = HudUi.QuietGroup(scope.gameObject),
            Body = MakeSurface(scope, "Page", BodyQuads, "scope.page" + suffix, mask: true),
            Overlay = MakeSurface(scope, "Overlay", OverlayQuads, "scope.overlay" + suffix, mask: false),
            Frame = MakeSurface(scope, "Frame", FrameQuads, "scope.frame" + suffix, mask: false, withText: false),
        };
        if (slot > 0) AvLay.Show(s.Scope, false);
        return s;
    }

    private CornerLayer MakeCornerLayer(string rootName, string surfaceName, int quads, string canvasName)
    {
        RectTransform cornerRoot = CornerRoot(rootName);
        CanvasGroup group = HudUi.QuietGroup(cornerRoot.gameObject);
        group.ignoreParentGroups = true;
        ScopeSurface surface = MakeSurface(cornerRoot, surfaceName, quads, canvasName, mask: false);
        // Own canvas for the words: in one canvas the batcher sometimes drew the plate strokes over them (Vanilla+ cue text read dark olive).
        AvLay.Nest((RectTransform)surface.Rect.Find("Words"), false);
        return new CornerLayer
        {
            Root = cornerRoot,
            Group = group,
            Surface = surface,
        };
    }

    private static RectTransform Holder(RectTransform parent, string name)
    {
        RectTransform rect = AvLay.Child(parent, name);
        AvLay.Fill(rect);
        return rect;
    }

    private static RectTransform Pinned(RectTransform parent, string name, bool mask)
    {
        RectTransform rect = AvLay.Child(parent, name);
        if (mask) rect.gameObject.AddComponent<RectMask2D>();
        return rect;
    }

    private void PlaceOnGrid(RectTransform rect, float x, float y, float w, float h)
    {
        Vector2 position = new Vector2(Mathf.Round(x / pixel) * pixel, -Mathf.Round(y / pixel) * pixel), size = new Vector2(w, h);
        if (rect.anchoredPosition != position) rect.anchoredPosition = position;
        if (rect.sizeDelta != size) rect.sizeDelta = size;
    }

    private void MeasureScreen()
    {
        float scale = 1f;
        if (canvasRect == null)
        {
            Rect bounds = dock.rect;
            screenRight = bounds.xMax;
            screenTop = bounds.yMax;
            screenW = bounds.width;
            screenH = bounds.height;
        }
        else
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
        float inset = HudFraming.Inset(screenW, screenH, TacBoardState.Span);
        if (inset != instrumentInset)
        {
            instrumentInset = inset;
            PlaceCornerRoots();
        }
        unit = baseUnit * Mathf.Clamp(Options.Scale, BoardOptions.ScaleMin, BoardOptions.ScaleMax);

        // Vanilla+ hangs the board under the game's weapon block; the Default bar replaces that block unless it cannot draw it.
        underNative = !HudLooks.Default || !allow.ShowStores || headerFault || (corner != null && corner.Uncovered(header.HasWeapon, header.HasCap));
    }

    private void PlaceBoard(in BoardGeometry geo, float holdHeight, out float fromTop)
    {
        ScopeLayout.Anchor(screenW, screenH, baseUnit, unit, 0f, 0f, geo.Width, holdHeight, out float fromRight, out fromTop);
        fromRight += instrumentInset;
        boxFromRight = fromRight;
        cornerX = screenRight - fromRight;
        cornerY = screenTop - fromTop;
        if (underNative)
        {
            cornerY = Mathf.Min(cornerY, NativeBlockBottom());
            fromTop = screenTop - cornerY;
        }
    }

    private float NativeBlockBottom()
    {
        float bottom = dock.rect.yMin;
        if (capRect != null && capRect.gameObject.activeInHierarchy)
        {
            capRect.GetWorldCorners(corners);
            bottom = Mathf.Min(bottom, dock.InverseTransformPoint(corners[0]).y);
        }
        return bottom - 6f * baseUnit;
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
        AvLay.Show(airframe?.Rect, false);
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
        swayShift = rootBase = boardShift = default;
        header.Clear();
        if (root != null) UnityEngine.Object.Destroy(root.gameObject);
        root = null;
        rootGroup = shellGroup = null;
        shellVector = null;
        shellCanvas = null;
        dock = capRect = null;
        rootCanvas = null;
        canvasRect = null;
        stores = null; status = airframe = null;
        airframeArtRect = null;
        artPool?.Clear();
        artPool = null;
        artParent = null;
        Array.Clear(pageSurfaces, 0, pageSurfaces.Length);
        StoreIcons.Clear();
        DestroyShade();
        DestroyBoard();
    }
}

internal struct BoardLook
{
    public float Stores, Shell, Page, Wing, Airframe;

    public float Log, Cue, Comms;

    public float All;

    /// <summary>Start-up growth out of the screen centre: Fly for the board, CueFly for the cue column and route card (1 = in place).</summary>
    public float Fly, CueFly;

    public static BoardLook Rest => new BoardLook
    {
        Stores = 1f, Shell = 1f, Page = 1f, Wing = 1f, Airframe = 1f, Log = 1f, Cue = 1f, Comms = 1f, All = 1f, Fly = 1f, CueFly = 1f,
    };
}

/// <summary>
/// The part of the HUD board that applies start-up fading and grows the board, cue column and route card out of the screen
/// centre when the HUD starts up.
/// </summary>
internal sealed partial class StatusPanel
{
    private float fly = 1f, cueFly = 1f;

    public void ApplyLook(in BoardLook look)
    {
        Set(rootGroup, look.All);
        Set(stores?.Group, look.Stores);
        Set(shellGroup, look.Shell);
        if (shellVector != null && shellVector.canvasRenderer.GetAlpha() != look.Shell) shellVector.canvasRenderer.SetAlpha(look.Shell);
        Set(pageSurfaces[0]?.Group, look.Page);
        Set(status?.Group, look.Shell);
        Set(airframe?.Group, look.Airframe);
        for (int i = 1; i < pageSurfaces.Length; i++) Set(pageSurfaces[i]?.Group, look.Wing);
        Set(logLayer?.Group, look.Log * look.All);
        Set(cueLayer?.Group, look.Cue * look.All);
        Set(routeLayer?.Group, look.Cue * look.All);
        Set(cornerLayer?.Group, look.Comms * look.All);
        if (look.Fly != fly)
        {
            fly = look.Fly;
            PlaceRoot();
        }
        if (look.CueFly != cueFly)
        {
            cueFly = look.CueFly;
            PlaceCornerRoots();
        }
    }

    private static void Set(CanvasGroup group, float alpha) => AvBind.Alpha(group, alpha);

    private static float FlyScale(float reveal) => reveal >= 1f ? 1f : Mathf.Lerp(HudBootRules.StartScale, 1f, reveal);

    // Scales the board about the screen centre, the way the game's start-up grows each helmet app out of the HUD centre.
    private void PlaceRoot()
    {
        if (root == null || dock == null) return;
        Vector2 at = rootBase + boardShift;
        float s = FlyScale(fly);
        if (s < 1f)
        {
            Rect d = dock.rect;
            var centre = new Vector2(screenRight - screenW * 0.5f - d.xMin, screenTop - screenH * 0.5f - d.yMin);
            at = centre + (at - centre) * s;
        }
        if (root.anchoredPosition != at) root.anchoredPosition = at;
        Grow(root, s);
    }

    private static void Grow(Transform block, float s)
    {
        // Exact: Unity's vector == takes 0.99999 for one and would skip the last step with its redraw.
        if (block.localScale.x == s) return;
        block.localScale = new Vector3(s, s, 1f);
        if (s < 1f) return;
        // A word keeps the sharpness of the scale it was built at: one built while its block was tiny is a solid box.
        foreach (TMP_Text word in block.GetComponentsInChildren<TMP_Text>(true))
        {
            word.havePropertiesChanged = true;
            word.SetVerticesDirty();
        }
    }
}

/// <summary>The part of the HUD board that lays the soft dark shade and sun band behind it, so text stays readable against bright sky and cloud.</summary>
internal sealed partial class StatusPanel
{
    private static readonly Color ShadeColor = HudSprites.ShadeTint;

    private RectTransform shadeRect;
    private Image shadeBand;
    private Vector2 shadeBandBase;
    private Image shadeField;

    private void BuildShade()
    {
        shadeRect = Pinned(root, "Shade", false);
        AvLay.Nest(shadeRect, false);
        CanvasGroup group = HudUi.QuietGroup(shadeRect.gameObject);
        group.ignoreParentGroups = true;
        shadeBand = ShadeChild<Image>(shadeRect, "SunBand");
        shadeBand.sprite = HudSprites.SunBand(0f);
        shadeBand.type = Image.Type.Sliced;
        shadeField = ShadeChild<Image>(shadeRect, "CloudField");
        shadeField.sprite = HudSprites.Feather;
        shadeField.type = Image.Type.Sliced;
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
        AvLay.Show(shadeRect, on);
        if (!on) return;

        BoardRect area = new BoardRect(0f, 0f, geo.Width, geo.Height);
        if (area.Present)
        {
            PlaceBox(shadeField.rectTransform, area);
            AvBind.Color(shadeField, new Color(ShadeColor.r, ShadeColor.g, ShadeColor.b, ScopeLayout.CloudAlpha * strength));
        }
        AvLay.Show(shadeField, area.Present);

        float margin = ScopeLayout.Margin * baseUnit / unit;
        bool fadedTop = fromTop > (ScopeLayout.Margin + 0.5f) * baseUnit;
        AvLay.Show(shadeBand, true);
        Sprite sprite = HudSprites.SunBand(fadedTop ? ScopeLayout.BandFadeTop / ScopeLayout.BandHeight : 0f);
        if (shadeBand.sprite != sprite) shadeBand.sprite = sprite;
        float bx = -ScopeLayout.BandRamp * unit, by = -ScopeLayout.Margin * baseUnit;
        shadeBandBase = new Vector2(Mathf.Round(bx / pixel) * pixel, -Mathf.Round(by / pixel) * pixel);
        Vector2 bandPos = shadeBandBase - new Vector2(0f, swayShift.y);
        Vector2 bandSize = new Vector2(Whole((geo.Width + margin + ScopeLayout.BandRamp * 2f) * unit), Whole(ScopeLayout.BandHeight * unit));
        if (shadeBand.rectTransform.anchoredPosition != bandPos) shadeBand.rectTransform.anchoredPosition = bandPos;
        if (shadeBand.rectTransform.sizeDelta != bandSize) shadeBand.rectTransform.sizeDelta = bandSize;
        float ramp = HudSprites.BandRamp / (ScopeLayout.BandRamp * unit);
        if (shadeBand.pixelsPerUnitMultiplier != ramp) shadeBand.pixelsPerUnitMultiplier = ramp;
        AvBind.Color(shadeBand, new Color(ShadeColor.r, ShadeColor.g, ShadeColor.b, ScopeLayout.BandAlpha * strength));
    }

    private void PlaceBox(RectTransform rect, in BoardRect r) => PlaceBoxAt(rect, r, unit);

    private void PlaceBoxAt(RectTransform rect, in BoardRect r, float u) => PlaceOnGrid(rect, r.X * u, r.Y * u, Whole(r.W * u), Whole(r.H * u));

    private void DestroyShade()
    {
        shadeRect = null;
        shadeBand = null;
        shadeField = null;
    }
}
