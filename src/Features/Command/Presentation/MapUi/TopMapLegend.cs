using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

/// <summary>
/// Small, completely background-less horizontal legend centered along the top edge of the maximized map.
/// Dynamically concise for Tactical, Logistics, or OPS across both 3D relief and 2D flat viewports.
/// </summary>
internal static class TopMapLegend
{
    private const string RootName = "NOAvionics.TopMapLegend";
    private const float RowH = 18f, SwatchW = 14f, SwatchGap = 5f, ItemGap = 14f, TopMargin = 6f, FlatMapTopMargin = 24f;
    private const int MaxItems = 5;

    internal const float ReservedHeight = RowH + TopMargin;

    private enum ModeKind : byte { Tactical = 0, Logistics = 1, Ops = 2, WarTactical = 3 }
    private enum SwatchKind : byte
    {
        FriendlyBank,
        HostileBank,
        Contested,
        FrontLine,
        Pressure,
        WarFront,
        WarGroup,
        WarAirPkg,
        WarOffensive,
        WarSupply,
        LogisticsSite,
        LogisticsDepot,
        LogisticsRoute,
        LogisticsConvoy,
        OpsSpace,
        OpsCyber,
        OpsSof,
        OpsFires,
        OpsFob,
    }

    private struct ItemSpec
    {
        public SwatchKind Swatch;
        public string Label;
    }

    private static readonly ItemSpec[] TacticalItems =
    {
        new ItemSpec { Swatch = SwatchKind.FriendlyBank, Label = MfdStrings.Map.Friendly },
        new ItemSpec { Swatch = SwatchKind.HostileBank, Label = MfdStrings.Map.HostileLabel },
        new ItemSpec { Swatch = SwatchKind.Contested, Label = MfdStrings.Map.Contested },
        new ItemSpec { Swatch = SwatchKind.FrontLine, Label = MfdStrings.Map.FrontLine },
        new ItemSpec { Swatch = SwatchKind.Pressure, Label = MfdStrings.Map.HighPressure },
    };

    private static readonly ItemSpec[] WarTacticalItems =
    {
        new ItemSpec { Swatch = SwatchKind.WarFront, Label = "FRONTLINE" },
        new ItemSpec { Swatch = SwatchKind.WarGroup, Label = "BATTLE GROUP" },
        new ItemSpec { Swatch = SwatchKind.WarAirPkg, Label = "AIR PACKAGE" },
        new ItemSpec { Swatch = SwatchKind.WarOffensive, Label = "OFFENSIVE" },
        new ItemSpec { Swatch = SwatchKind.WarSupply, Label = "SUPPLY LINE" },
    };

    private static readonly ItemSpec[] LogisticsItems =
    {
        new ItemSpec { Swatch = SwatchKind.LogisticsSite, Label = "SITE" },
        new ItemSpec { Swatch = SwatchKind.LogisticsDepot, Label = "DEPOT" },
        new ItemSpec { Swatch = SwatchKind.LogisticsRoute, Label = "ROUTE" },
        new ItemSpec { Swatch = SwatchKind.LogisticsConvoy, Label = "CONVOY" },
    };

    private static readonly ItemSpec[] OpsItems =
    {
        new ItemSpec { Swatch = SwatchKind.OpsSpace, Label = "SPACE" },
        new ItemSpec { Swatch = SwatchKind.OpsCyber, Label = "CYBER" },
        new ItemSpec { Swatch = SwatchKind.OpsSof, Label = "SOF" },
        new ItemSpec { Swatch = SwatchKind.OpsFires, Label = "FIRES" },
        new ItemSpec { Swatch = SwatchKind.OpsFob, Label = "FOB" },
    };

    private static readonly Color32 ShadowInk = new Color32(8, 12, 16, 225);

    private static RectTransform root;
    private static LegendGraphic swatches;
    private static readonly TMP_Text[] shadows = new TMP_Text[MaxItems];
    private static readonly TMP_Text[] labels = new TMP_Text[MaxItems];
    private static readonly SwatchKind[] activeSwatches = new SwatchKind[MaxItems];
    private static readonly Vector2[] swatchOrigins = new Vector2[MaxItems];
    private static int activeCount;

    private static ModeKind currentMode = ModeKind.Tactical;
    private static bool hasBuiltMode;
    private static bool supportTabOpen;
    private static bool subscribedTab;
    private static int lastStyleGen = -1;
    private static Rect lastMapRect;
    private static float lastScale = -1f;
    private static bool lastRelief;

    internal static bool Shown => root != null && root.gameObject.activeInHierarchy;

    internal static void Sync(Canvas canvas, Rect mapArea, bool reliefDrawing)
    {
        if (canvas == null || !DynamicMap.mapMaximized || StrMapToolbar.Visible || mapArea.width < 160f || mapArea.height < 80f)
        {
            Hide();
            return;
        }

        EnsureTabHook();
        if (root == null || root.parent != canvas.transform) Build((RectTransform)canvas.transform);
        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);

        ModeKind nextMode = ResolveMode(reliefDrawing);
        float scale = MfdLayout.ChartTextScale(canvas);
        bool modeChanged = !hasBuiltMode || nextMode != currentMode;
        bool styleChanged = lastStyleGen != AvStyleHost.FuiGeneration;
        bool rectChanged = mapArea != lastMapRect || !Mathf.Approximately(scale, lastScale) || reliefDrawing != lastRelief;

        if (modeChanged)
        {
            currentMode = nextMode;
            hasBuiltMode = true;
            ApplyMode(nextMode);
        }
        if (styleChanged)
        {
            lastStyleGen = AvStyleHost.FuiGeneration;
            RestyleLabels();
        }
        if (modeChanged || rectChanged)
        {
            lastMapRect = mapArea;
            lastScale = scale;
            lastRelief = reliefDrawing;
            LayoutLegend(mapArea, scale, reliefDrawing);
        }

        AvBind.SiblingLast(root);
    }

    private static void EnsureTabHook()
    {
        if (subscribedTab) return;
        subscribedTab = true;
        SupportMapMode.TabChanged += OnSupportTabChanged;
    }

    private static void OnSupportTabChanged(bool open, WarOpsFamily? family)
    {
        _ = family;
        supportTabOpen = open;
    }

    private static ModeKind ResolveMode(bool reliefDrawing)
    {
        if (reliefDrawing)
        {
            return SatelliteOverlay.Mode switch
            {
                SatelliteMode.Logistics => ModeKind.Logistics,
                SatelliteMode.Ops => ModeKind.Ops,
                _ => WarState.Available ? ModeKind.WarTactical : ModeKind.Tactical,
            };
        }

        if (supportTabOpen || SupportFrontState.ArmedAimPreview.Active)
            return ModeKind.Ops;

        LogisticsMapOverlay log = LogisticsMapOverlay.Active;
        ComMapOverlay com = ComMapOverlay.Active;
        bool hasLogistics = log != null && (log.IndustryVisible || log.SupplyVisible);
        bool hasTactical = WarState.Available
            ? CommandOverlayState.WarLayerEnabled && CommandOverlayState.WarLayerFronts
            : com != null && (com.ControlFieldVisible || com.FrontLineVisible);
        if (hasLogistics && !hasTactical)
            return ModeKind.Logistics;

        return WarState.Available ? ModeKind.WarTactical : ModeKind.Tactical;
    }

    private static void Build(RectTransform layer)
    {
        DestroyRoot();
        root = AvLay.Child(layer, RootName);
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
        root.pivot = new Vector2(0.5f, 1f);
        CanvasGroup cg = root.gameObject.AddComponent<CanvasGroup>();
        cg.blocksRaycasts = false;
        cg.interactable = false;

        var gGo = new GameObject("Swatches", typeof(RectTransform), typeof(CanvasRenderer));
        gGo.transform.SetParent(root, false);
        swatches = gGo.AddComponent<LegendGraphic>();
        swatches.raycastTarget = false;
        AvLay.Fill(swatches.rectTransform);

        for (int i = 0; i < MaxItems; i++)
        {
            TMP_Text sh = AvText.Make(root, "Shadow " + i, AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
            AvText.Size(sh, AvTypeScale.Floor);
            AvText.Fit(sh, false);
            sh.raycastTarget = false;
            sh.richText = false;
            sh.color = ShadowInk;
            shadows[i] = sh;

            TMP_Text lbl = AvText.Make(root, "Label " + i, AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
            AvText.Size(lbl, AvTypeScale.Floor);
            AvText.Fit(lbl, false);
            lbl.raycastTarget = false;
            lbl.richText = false;
            labels[i] = lbl;
        }

        hasBuiltMode = false;
        lastStyleGen = -1;
        lastMapRect = default;
    }

    private static void ApplyMode(ModeKind mode)
    {
        ItemSpec[] specs = mode == ModeKind.Logistics ? LogisticsItems
            : mode == ModeKind.Ops ? OpsItems
            : mode == ModeKind.WarTactical ? WarTacticalItems
            : TacticalItems;
        activeCount = Mathf.Min(specs.Length, MaxItems);
        for (int i = 0; i < MaxItems; i++)
        {
            bool active = i < activeCount;
            AvBind.Active(shadows[i], active);
            AvBind.Active(labels[i], active);
            if (!active) continue;
            activeSwatches[i] = specs[i].Swatch;
            AvText.Set(shadows[i], specs[i].Label);
            AvText.Set(labels[i], specs[i].Label);
        }
    }

    private static void RestyleLabels()
    {
        Color ink = AvInk.Ink;
        for (int i = 0; i < MaxItems; i++)
        {
            if (shadows[i] != null) shadows[i].color = ShadowInk;
            if (labels[i] != null) labels[i].color = ink;
        }
        if (swatches != null) swatches.SetVerticesDirty();
    }

    private static void LayoutLegend(Rect mapArea, float scale, bool reliefDrawing)
    {
        if (root == null) return;
        float x = 0f;
        for (int i = 0; i < activeCount; i++)
        {
            float tw = Mathf.Ceil(AvText.Width(labels[i])) + 2f;
            swatchOrigins[i] = new Vector2(x, -RowH * 0.5f);
            float tx = x + SwatchW + SwatchGap;
            AvLay.Place(shadows[i], tx + 1f, 1f, tw, RowH);
            AvLay.Place(labels[i], tx, 0f, tw, RowH);
            x = tx + tw + (i + 1 < activeCount ? ItemGap : 0f);
        }

        float totalW = Mathf.Max(1f, x);
        root.sizeDelta = new Vector2(totalW, RowH);

        float rightClear = !reliefDrawing ? ReliefMapHud.ViewWidth + 16f : 12f;
        float availW = Mathf.Max(120f, mapArea.width - (reliefDrawing ? 24f : rightClear + 12f));
        float fitScale = Mathf.Min(scale, availW / totalW);
        fitScale = Mathf.Clamp(fitScale, 0.72f, 1.45f);
        root.localScale = new Vector3(fitScale, fitScale, 1f);

        float halfScaledW = totalW * fitScale * 0.5f;
        float centerX = mapArea.x + mapArea.width * 0.5f;
        float minX = mapArea.x + 12f + halfScaledW;
        float maxX = mapArea.x + mapArea.width - rightClear - halfScaledW;
        if (maxX >= minX) centerX = Mathf.Clamp(centerX, minX, maxX);
        else centerX = mapArea.x + Mathf.Max(halfScaledW + 8f, (mapArea.width - rightClear) * 0.5f);

        float topMargin = reliefDrawing ? TopMargin : FlatMapTopMargin;
        root.anchoredPosition = new Vector2(centerX, mapArea.y - topMargin);
        swatches.SetVerticesDirty();
    }

    internal static void Hide()
    {
        if (root != null) AvBind.Active(root, false);
    }

    internal static void Reset()
    {
        if (subscribedTab)
        {
            SupportMapMode.TabChanged -= OnSupportTabChanged;
            subscribedTab = false;
        }
        supportTabOpen = false;
        DestroyRoot();
    }

    private static void DestroyRoot()
    {
        if (root != null)
        {
            root.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(root.gameObject);
        }
        root = null;
        swatches = null;
        Array.Clear(shadows, 0, shadows.Length);
        Array.Clear(labels, 0, labels.Length);
        activeCount = 0;
        hasBuiltMode = false;
        lastStyleGen = -1;
        lastMapRect = default;
        lastScale = -1f;
    }

    private sealed class LegendGraphic : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (activeCount <= 0) return;

            // swatchOrigins are measured from the root's top-left (matching AvLay.Place), while
            // swatches uses a centered pivot via AvLay.Fill; anchor explicitly to rect.xMin/yMax.
            Rect r = rectTransform.rect;
            Vector2 topLeft = new Vector2(r.xMin, r.yMax);

            // Shadow pass first, then crisp foreground vector swatches.
            for (int pass = 0; pass < 2; pass++)
            {
                bool shadow = pass == 0;
                Vector2 off = shadow ? new Vector2(1f, -1f) : Vector2.zero;
                for (int i = 0; i < activeCount; i++)
                    DrawSwatch(vh, topLeft + swatchOrigins[i] + off, activeSwatches[i], shadow);
            }
        }

        private static void DrawSwatch(VertexHelper vh, Vector2 a, SwatchKind kind, bool shadow)
        {
            Vector2 b = a + Vector2.right * SwatchW;
            Vector2 mid = (a + b) * 0.5f;
            switch (kind)
            {
                case SwatchKind.FriendlyBank:
                    SatelliteOverlay.Line(vh, a, b, shadow ? 2.4f : 1.4f, shadow ? ShadowInk : SatelliteInk.FrontInk);
                    SatelliteOverlay.Line(vh, mid + Vector2.up * 3f + Vector2.left * 3.5f, mid + Vector2.up * 3f + Vector2.right * 3.5f,
                        shadow ? 3.2f : 2.0f, shadow ? ShadowInk : SatelliteInk.FriendlyBankInk);
                    break;
                case SwatchKind.HostileBank:
                    SatelliteOverlay.Line(vh, a, b, shadow ? 2.4f : 1.4f, shadow ? ShadowInk : SatelliteInk.FrontInk);
                    Vector2 tip = mid + Vector2.down * 3.8f;
                    SatelliteOverlay.Line(vh, mid + Vector2.left * 3.5f, tip, shadow ? 3.0f : 1.8f, shadow ? ShadowInk : SatelliteInk.HostileBankInk);
                    SatelliteOverlay.Line(vh, tip, mid + Vector2.right * 3.5f, shadow ? 3.0f : 1.8f, shadow ? ShadowInk : SatelliteInk.HostileBankInk);
                    break;
                case SwatchKind.Contested:
                    Color32 contInk = shadow ? ShadowInk : TacticalSectorGrid.SatelliteContestedTint;
                    for (int k = 1; k < 12; k += 4)
                        SatelliteOverlay.Line(vh, a + new Vector2(k, -3f), a + new Vector2(k + 3f, 3f), shadow ? 2.8f : 1.8f, contInk);
                    break;
                case SwatchKind.FrontLine:
                    SatelliteOverlay.Line(vh, a, b, shadow ? 3.2f : 2.0f, shadow ? ShadowInk : SatelliteInk.FrontInk);
                    break;
                case SwatchKind.Pressure:
                    SatelliteOverlay.Line(vh, a, b, shadow ? 4.2f : 3.0f, shadow ? ShadowInk : SatelliteInk.PressureInk);
                    break;
                case SwatchKind.WarFront:
                    SatelliteOverlay.Line(vh, a, b, shadow ? 3.4f : 2.2f, shadow ? ShadowInk : SatelliteInk.FrontInk);
                    break;
                case SwatchKind.WarGroup:
                    DrawBox(vh, mid, 4.0f, shadow ? 2.6f : 1.5f, shadow ? ShadowInk : SatelliteOverlay.Friendly);
                    break;
                case SwatchKind.WarAirPkg:
                    Color32 airInk = shadow ? ShadowInk : (Color32)AvInk.Select;
                    SatelliteOverlay.Line(vh, mid + new Vector2(-4f, -2.5f), mid + new Vector2(0f, 3f), shadow ? 2.8f : 1.7f, airInk);
                    SatelliteOverlay.Line(vh, mid + new Vector2(0f, 3f), mid + new Vector2(4f, -2.5f), shadow ? 2.8f : 1.7f, airInk);
                    break;
                case SwatchKind.WarOffensive:
                    Color32 offInk = shadow ? ShadowInk : SatelliteOverlay.Hostile;
                    SatelliteOverlay.Line(vh, a, b, shadow ? 3.2f : 2.0f, offInk);
                    SatelliteOverlay.Line(vh, b + new Vector2(-4f, 3f), b, shadow ? 2.8f : 1.7f, offInk);
                    SatelliteOverlay.Line(vh, b + new Vector2(-4f, -3f), b, shadow ? 2.8f : 1.7f, offInk);
                    break;
                case SwatchKind.WarSupply:
                    Color32 supplyInk = shadow ? ShadowInk : (Color32)AvInk.Dim;
                    SatelliteOverlay.Line(vh, a, mid + new Vector2(1f, 0f), shadow ? 2.6f : 1.4f, supplyInk);
                    SatelliteOverlay.Line(vh, mid + new Vector2(4f, 0f), b, shadow ? 2.6f : 1.4f, supplyInk);
                    break;
                case SwatchKind.LogisticsSite:
                    Color32 siteInk = shadow ? ShadowInk : SatelliteOverlay.Friendly;
                    DrawBox(vh, mid, 3.6f, shadow ? 2.6f : 1.5f, siteInk);
                    break;
                case SwatchKind.LogisticsDepot:
                    SatelliteOverlay.Diamond(vh, mid, 4.4f, shadow ? 2.6f : 1.5f, shadow ? ShadowInk : SatelliteOverlay.Gold);
                    break;
                case SwatchKind.LogisticsRoute:
                    Color32 routeInk = shadow ? ShadowInk : SatelliteInk.FriendlyBankInk;
                    SatelliteOverlay.Line(vh, a, a + Vector2.right * 4.5f, shadow ? 2.8f : 1.7f, routeInk);
                    SatelliteOverlay.Line(vh, a + Vector2.right * 7f, b, shadow ? 2.8f : 1.7f, routeInk);
                    break;
                case SwatchKind.LogisticsConvoy:
                    Color32 convInk = shadow ? ShadowInk : SatelliteOverlay.Gold;
                    SatelliteOverlay.Line(vh, mid + new Vector2(-3.5f, 3f), mid + new Vector2(2.5f, 0f), shadow ? 2.8f : 1.7f, convInk);
                    SatelliteOverlay.Line(vh, mid + new Vector2(-3.5f, -3f), mid + new Vector2(2.5f, 0f), shadow ? 2.8f : 1.7f, convInk);
                    break;
                case SwatchKind.OpsSpace:
                    Color32 spInk = shadow ? ShadowInk : SatelliteInk.FamilyInk(WarOpsFamily.Space);
                    SatelliteOverlay.Line(vh, a + new Vector2(0f, -2.5f), b + new Vector2(0f, 2.5f), shadow ? 2.4f : 1.4f, spInk);
                    SatelliteOverlay.Diamond(vh, mid, 3.2f, shadow ? 2.6f : 1.5f, spInk);
                    break;
                case SwatchKind.OpsCyber:
                    Color32 cyInk = shadow ? ShadowInk : SatelliteInk.FamilyInk(WarOpsFamily.Cyber);
                    SatelliteOverlay.Diamond(vh, mid, 3.8f, shadow ? 2.6f : 1.5f, cyInk);
                    SatelliteOverlay.Line(vh, mid - Vector2.right * 6f, mid + Vector2.right * 6f, shadow ? 2.2f : 1.2f, cyInk);
                    break;
                case SwatchKind.OpsSof:
                    Color32 sofInk = shadow ? ShadowInk : SatelliteInk.FamilyInk(WarOpsFamily.Sof);
                    SatelliteOverlay.Line(vh, a, a + Vector2.right * 3.8f, shadow ? 2.8f : 1.7f, sofInk);
                    SatelliteOverlay.Line(vh, a + Vector2.right * 5.4f, a + Vector2.right * 9.2f, shadow ? 2.8f : 1.7f, sofInk);
                    SatelliteOverlay.Line(vh, a + Vector2.right * 10.8f, b, shadow ? 2.8f : 1.7f, sofInk);
                    break;
                case SwatchKind.OpsFires:
                    Color32 fireInk = shadow ? ShadowInk : SatelliteInk.FamilyInk(WarOpsFamily.Fires);
                    SatelliteOverlay.Line(vh, mid + new Vector2(-4.5f, 0f), mid + new Vector2(4.5f, 0f), shadow ? 2.8f : 1.6f, fireInk);
                    SatelliteOverlay.Line(vh, mid + new Vector2(0f, -4.5f), mid + new Vector2(0f, 4.5f), shadow ? 2.8f : 1.6f, fireInk);
                    break;
                case SwatchKind.OpsFob:
                    DrawBox(vh, mid, 4.0f, shadow ? 2.6f : 1.6f, shadow ? ShadowInk : SatelliteInk.LandingZoneInk);
                    break;
            }
        }

        private static void DrawBox(VertexHelper vh, Vector2 c, float r, float w, Color32 ink)
        {
            Vector2 tl = c + new Vector2(-r, r), tr = c + new Vector2(r, r);
            Vector2 br = c + new Vector2(r, -r), bl = c + new Vector2(-r, -r);
            SatelliteOverlay.Line(vh, tl, tr, w, ink);
            SatelliteOverlay.Line(vh, tr, br, w, ink);
            SatelliteOverlay.Line(vh, br, bl, w, ink);
            SatelliteOverlay.Line(vh, bl, tl, w, ink);
        }
    }
}
