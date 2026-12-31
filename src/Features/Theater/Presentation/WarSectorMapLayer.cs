using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Theater.Presentation;

/// <summary>
/// Streamlined Strategic Sector map overlay (<c>FlatMapPlace =&gt; 5</c>):
///   1. Chaikin-smoothed outer sector frontier lines (0.6 Hz contested pulse; static under ReducedMotion).
///   2. Active order vector line ONLY for marching or selected friendly Army Groups + hover ghost preview.
///   3. Vector anchor emblems (Airfield diamond + runway bar, Fortress hex bastion, gold cash-tier pips) + Plant/General pips.
///   4. NATO Army Group pill markers (hit-tested cleanly by SectorMapController) + hover bracket.
///   5. Tiered overview/zoomed-in 24px iconic callout plates.
/// Ground faction tint &amp; contested hex grids are painted once off-thread by ComMapOverlay via SectorControlCache.
/// Zero offensive arrow soup, zero battle flares, zero objective shields/reticles, zero floating toolbar.
/// </summary>
[DefaultExecutionOrder(1002)]
internal sealed class WarSectorMapLayer : TacticalMapLayerBase, ISceneService
{
    private const float OverviewZoomFlat = 1.35f;
    private const float OverviewZoomRelief = 1.50f;
    private const float DetailZoomThreshold = 0.030f;
    private const float BadgeHeightPx = 24f;
    private const int MaxSectorBadges = 20;

    private static readonly Rgba NeutralColor = new Rgba(0.66f, 0.72f, 0.78f, 0.90f);
    private static readonly Rgba FriendlyColor = new Rgba(0.20f, 0.62f, 0.98f, 0.95f);
    private static readonly Rgba HostileColor = new Rgba(0.95f, 0.28f, 0.24f, 0.95f);
    private static readonly Rgba ExtraFactionColor = new Rgba(0.96f, 0.72f, 0.22f, 0.95f);
    private static readonly Rgba CasingColor = new Rgba(0.03f, 0.05f, 0.08f, 0.88f);
    private static readonly Rgba CoreColor = new Rgba(0.96f, 0.98f, 1.00f, 0.95f);
    private static readonly Rgba CautionColor = new Rgba(0.96f, 0.78f, 0.26f, 0.95f);
    private static readonly Rgba ReadyColor = new Rgba(0.28f, 0.90f, 0.54f, 0.95f);
    private static readonly Rgba DangerColor = new Rgba(0.96f, 0.30f, 0.25f, 0.96f);

    private sealed class SectorBadge
    {
        public RectTransform Root;
        public AvFrame Frame;
        public TMP_Text Icon;
        public TMP_Text Label;
        public AvGaugeGraphic Bar;
        public bool Active;
        public int SectorId;
        public float WorldX;
        public float WorldZ;
        public float WidthPx;
    }

    internal static WarSectorMapLayer Active { get; private set; }
    internal int ActiveBadgeCount => activeBadges;
    internal int VisibleEmblemCount => visibleEmblems;

    private readonly Dictionary<int, int> sectorIndexById = new Dictionary<int, int>(24);
    private readonly CounterStack counters = new CounterStack();
    private readonly List<int> badgeOrderScratch = new List<int>(24);
    private readonly List<int> badgePriorityScratch = new List<int>(24);

    private RectTransform badgeRoot;
    private SectorBadge[] badges;
    private int activeBadges;
    private int visibleEmblems;
    private bool hookedOverlay;
    private int selectionBump;
    private (int Rev, int TopoRev, int Selected, int Hovered, byte Side, bool Zoomed) lastBadgeKey;

    // Bit-packed digit segments for stacked group counters.
    private static readonly byte[] DigitStrokes = { 0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F };

    protected override string LayerObjectName => "BoscaliSectorMapLayer";
    protected override int VectorCapacity => 8192;
    protected override bool LastSibling => false;
    protected override int FlatMapPlace => 5;
    protected override bool AllowInReliefProjection => true;
    protected override int MaxCallouts => 0; // Uses dedicated 24px badge pool instead of base 18px callouts.
    protected override float AnimatedRedrawIntervalSeconds => 0.10f;
    protected override float ZoomDebounceSeconds => 0f;
    protected override float ZoomScaleThreshold => 0.004f;

    protected override int DataRevision
    {
        get
        {
            unchecked
            {
                int h = WarState.Revision;
                h = h * 31 + WarState.TopologyRevision;
                h = h * 31 + WarState.CountersRevision;
                h = h * 31 + CommandOverlayState.SelectedSectorId;
                h = h * 31 + CommandOverlayState.HoveredSectorId;
                h = h * 31 + CommandOverlayState.HoveredGroupId;
                h = h * 31 + CommandOverlayState.SelectedGroupIds.Count;
                h = h * 31 + selectionBump;
                h = h * 31 + (CommandOverlayState.WarLayerEnabled ? 1 : 0);
                h = h * 31 + (AvMotion.ReducedMotion ? 2 : 0);
                return h;
            }
        }
    }

    private void OnEnable()
    {
        Active = this;
        if (hookedOverlay) return;
        hookedOverlay = true;
        CommandOverlayState.StrSelectionChanged += OnOverlayChanged;
        CommandOverlayState.StrHoverChanged += OnOverlayChanged;
        CommandOverlayState.WarLayersChanged += OnOverlayChanged;
    }

    private void OnDisable()
    {
        if (ReferenceEquals(Active, this)) Active = null;
        if (!hookedOverlay) return;
        hookedOverlay = false;
        CommandOverlayState.StrSelectionChanged -= OnOverlayChanged;
        CommandOverlayState.StrHoverChanged -= OnOverlayChanged;
        CommandOverlayState.WarLayersChanged -= OnOverlayChanged;
    }

    private void OnOverlayChanged()
    {
        selectionBump++;
        MarkDirty();
    }

    protected override bool ShouldDisplay(in TacticalMapViewport viewport) =>
        WarState.Available && CommandOverlayState.WarLayerEnabled;

    protected override void OnLayerHidden()
    {
        HideBadges();
    }

    public override void ResetForScene()
    {
        if (badgeRoot != null) { Destroy(badgeRoot.gameObject); badgeRoot = null; }
        badges = null;
        activeBadges = 0;
        visibleEmblems = 0;
        lastBadgeKey = default;
        sectorIndexById.Clear();
        base.ResetForScene();
    }

    protected override void LateUpdate()
    {
        if (isActiveAndEnabled && Active == null) Active = this;
        base.LateUpdate();
    }

    protected override void Populate(in TacticalMapViewport viewport, AvQuadBuffer buf, float px)
    {
        WarSnapshotView snap = WarState.ViewerSnapshot;
        IReadOnlyList<WarSectorView> sectors = snap.Sectors;
        if (sectors == null || sectors.Count == 0)
        {
            HideBadges();
            return;
        }

        byte localSide = ResolveLocalSide();
        int selectedSectorId = CommandOverlayState.SelectedSectorId;
        int hoveredSectorId = CommandOverlayState.HoveredSectorId;

        RebuildSectorIndex(sectors);

        Rgba pickedColor = AvTheme.Picked.ToRgba();
        bool anyContested = false;
        bool reduced = AvMotion.ReducedMotion;
        float pulse = reduced ? 0.85f : 0.45f + 0.50f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * (2f * Mathf.PI * 0.6f)));

        DrawBorders(in viewport, buf, snap.SectorBorders, sectors, selectedSectorId, hoveredSectorId, localSide, px, pulse, reduced, ref anyContested);
        if (anyContested && !reduced) HasAnimatedContent = true;

        DrawConvoyCorridors(in viewport, buf, snap.SectorLinks, sectors, snap.GameTime, localSide, selectedSectorId, hoveredSectorId, px);
        DrawActiveOrderVectors(in viewport, buf, snap.Groups, sectors, localSide, pickedColor, px);
        DrawHoverGhostOrder(in viewport, buf, snap.Groups, sectors, hoveredSectorId, localSide, px);

        bool showDetails = viewport.DisplayFactor >= DetailZoomThreshold || viewport.ProjectionActive;
        DrawPlants(in viewport, buf, snap.Plants, sectors, selectedSectorId, showDetails, px);
        DrawSectorEmblems(in viewport, buf, sectors, localSide, selectedSectorId, hoveredSectorId, pickedColor, px);
        DrawGenerals(in viewport, buf, snap.Generals, sectors, localSide, selectedSectorId, showDetails, pickedColor, px);
        DrawArmyGroups(in viewport, buf, snap.Groups, sectors, localSide, pickedColor, px);

        DrawSectorBadges(in viewport, sectors, localSide, selectedSectorId, hoveredSectorId, px);
    }

    private void RebuildSectorIndex(IReadOnlyList<WarSectorView> sectors)
    {
        sectorIndexById.Clear();
        for (int i = 0; i < sectors.Count; i++)
            sectorIndexById[sectors[i].Id] = i;
    }

    private void DrawBorders(
        in TacticalMapViewport viewport,
        AvQuadBuffer buf,
        IReadOnlyList<WarSectorBorderEdge> edges,
        IReadOnlyList<WarSectorView> sectors,
        int selectedSectorId,
        int hoveredSectorId,
        byte localSide,
        float px,
        float contestedAlpha,
        bool reduced,
        ref bool anyContested)
    {
        if (edges == null || edges.Count == 0) return;
        Rgba picked = AvTheme.Picked.ToRgba();

        for (int i = 0; i < edges.Count && !buf.Overflowed; i++)
        {
            WarSectorBorderEdge e = edges[i];
            if (!viewport.TryProject(e.Ax, e.Az, out float ax, out float ay) ||
                !viewport.TryProject(e.Bx, e.Bz, out float bx, out float by))
                continue;

            bool hasA = sectorIndexById.TryGetValue(e.SectorA, out int ia);
            bool hasB = sectorIndexById.TryGetValue(e.SectorB, out int ib);
            WarSectorView sa = hasA ? sectors[ia] : default;
            WarSectorView sb = hasB ? sectors[ib] : default;

            bool selected = selectedSectorId > 0 && (e.SectorA == selectedSectorId || e.SectorB == selectedSectorId);
            bool hovered = hoveredSectorId > 0 && (e.SectorA == hoveredSectorId || e.SectorB == hoveredSectorId);
            bool contested = (hasA && sa.IsContested) || (hasB && sb.IsContested);
            bool frontline = hasA && hasB && sa.Owner != sb.Owner;
            if (contested) anyContested = true;

            Rgba lineCol = selected ? picked.WithAlpha(0.98f)
                : hovered ? CoreColor.WithAlpha(0.96f)
                : contested ? CautionColor.WithAlpha(contestedAlpha)
                : frontline ? HostileColor.WithAlpha(0.90f)
                : e.IsCoast ? NeutralColor.WithAlpha(0.36f)
                : SideColor(hasA ? sa.Owner : (byte)0, localSide).WithAlpha(0.24f);

            float width = (selected ? 2.6f : hovered ? 2.6f : contested ? 2.3f : frontline ? 2.3f : 0.85f) * px;
            if (selected)
                AvStrokes.Line(buf, ax, ay, bx, by, 5.2f * px, picked.WithAlpha(0.22f));
            else if (frontline && !contested)
                AvStrokes.Line(buf, ax, ay, bx, by, 5.0f * px, HostileColor.WithAlpha(0.16f));
            if (selected || hovered || frontline || contested)
                AvStrokes.Line(buf, ax, ay, bx, by, width + 1.3f * px, CasingColor.WithAlpha(0.72f));

            if (contested && !reduced)
                AvStrokes.DashedLine(buf, ax, ay, bx, by, 6f * px, 4f * px, width, lineCol);
            else if (contested)
                AvStrokes.DashedLine(buf, ax, ay, bx, by, 5f * px, 3.5f * px, width, lineCol);
            else
                AvStrokes.Line(buf, ax, ay, bx, by, width, lineCol);
        }
    }

    private void DrawHoverGhostOrder(
        in TacticalMapViewport viewport,
        AvQuadBuffer buf,
        WarGroupView[] groups,
        IReadOnlyList<WarSectorView> sectors,
        int hoveredSectorId,
        byte localSide,
        float px)
    {
        if (hoveredSectorId <= 0 || localSide == 0 || groups == null || groups.Length == 0) return;
        IReadOnlyList<int> selIds = CommandOverlayState.SelectedGroupIds;
        if (selIds == null || selIds.Count == 0) return;
        if (!sectorIndexById.TryGetValue(hoveredSectorId, out int sIdx)) return;

        WarSectorView target = sectors[sIdx];
        if (!viewport.TryProject(target.CenterX, target.CenterZ, out float bx, out float by)) return;
        bool ours = target.Owner == localSide;
        Rgba col = ours ? FriendlyColor.WithAlpha(0.82f) : target.Owner == 0 ? CautionColor.WithAlpha(0.85f) : DangerColor.WithAlpha(0.88f);

        for (int i = 0; i < groups.Length && !buf.Overflowed; i++)
        {
            WarGroupView g = groups[i];
            if (g.Side != localSide || g.AliveCount <= 0 || !CommandOverlayState.IsGroupSelected(g.Id)) continue;
            if (!viewport.TryProject(g.X, g.Z, out float ax, out float ay)) continue;
            float dx = bx - ax, dy = by - ay;
            if (dx * dx + dy * dy < 100f * px * px) continue;
            AvStrokes.DashedLine(buf, ax, ay, bx, by, 5f * px, 4f * px, 2.8f * px, CasingColor.WithAlpha(0.65f));
            AvStrokes.DashedLine(buf, ax, ay, bx, by, 5f * px, 4f * px, 1.8f * px, col);
            float deg = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
            AvStrokes.Chevron(buf, bx, by, 7f * px, deg, 1.9f * px, col);
        }
    }

    private void DrawConvoyCorridors(
        in TacticalMapViewport viewport,
        AvQuadBuffer buf,
        IReadOnlyList<WarSectorLinkView> links,
        IReadOnlyList<WarSectorView> sectors,
        float gameTime,
        byte localSide,
        int selectedSectorId,
        int hoveredSectorId,
        float px)
    {
        if (links == null || links.Count == 0) return;
        for (int i = 0; i < links.Count && !buf.Overflowed; i++)
        {
            WarSectorLinkView l = links[i];
            if (!sectorIndexById.TryGetValue(l.SectorA, out int ia) || !sectorIndexById.TryGetValue(l.SectorB, out int ib))
                continue;
            WarSectorView sa = sectors[ia];
            WarSectorView sb = sectors[ib];
            bool interdicted = l.InterdictedUntil > gameTime;
            bool frontline = sa.Owner != sb.Owner;
            bool focused = (selectedSectorId > 0 && (l.SectorA == selectedSectorId || l.SectorB == selectedSectorId)) ||
                           (hoveredSectorId > 0 && (l.SectorA == hoveredSectorId || l.SectorB == hoveredSectorId));
            if (!interdicted && !frontline && !focused) continue;
            bool convoy = l.HasActiveConvoy && (localSide == 0 || l.ActiveConvoySide == 0 || l.ActiveConvoySide == localSide);
            if (!interdicted && !convoy && !focused) continue;
            if (!viewport.TryProject(sa.CenterX, sa.CenterZ, out float ax, out float ay) ||
                !viewport.TryProject(sb.CenterX, sb.CenterZ, out float bx, out float by))
                continue;

            float mx = (ax + bx) * 0.5f;
            float my = (ay + by) * 0.5f;
            if (interdicted)
            {
                AvStrokes.DashedLine(buf, ax, ay, bx, by, 5f * px, 5f * px, 1.3f * px, DangerColor.WithAlpha(0.78f));
                AvStrokes.Cross(buf, mx, my, 4.5f * px, 1.6f * px, CasingColor);
                AvStrokes.Cross(buf, mx, my, 3.6f * px, 1.1f * px, DangerColor);
            }
            else if (convoy)
            {
                AvStrokes.DashedLine(buf, ax, ay, bx, by, 4f * px, 6f * px, 1.0f * px, ReadyColor.WithAlpha(0.45f));
                AvStrokes.Fill(buf, mx - 3.6f * px, my - 2.6f * px, 7.2f * px, 5.2f * px, CasingColor);
                AvStrokes.Fill(buf, mx - 2.8f * px, my - 1.8f * px, 5.6f * px, 3.6f * px, ReadyColor);
            }
            else
            {
                AvStrokes.DashedLine(buf, ax, ay, bx, by, 4f * px, 7f * px, 0.9f * px, NeutralColor.WithAlpha(0.28f));
            }
        }
    }

    private void DrawActiveOrderVectors(
        in TacticalMapViewport viewport,
        AvQuadBuffer buf,
        WarGroupView[] groups,
        IReadOnlyList<WarSectorView> sectors,
        byte localSide,
        Rgba pickedColor,
        float px)
    {
        if (groups == null || groups.Length == 0 || localSide == 0) return;
        for (int i = 0; i < groups.Length && !buf.Overflowed; i++)
        {
            WarGroupView g = groups[i];
            if (g.Side != localSide || g.AliveCount <= 0) continue;
            bool selected = CommandOverlayState.IsGroupSelected(g.Id);
            bool marching = g.Activity >= WarGroupActivity.March;
            if (!selected && !marching) continue;

            float gx = g.X, gz = g.Z;
            float tx = g.DestX, tz = g.DestZ;
            if (!g.HasDestination && g.AssignedSectorId > 0 && sectorIndexById.TryGetValue(g.AssignedSectorId, out int sIdx))
            {
                tx = sectors[sIdx].CenterX;
                tz = sectors[sIdx].CenterZ;
            }
            if ((Mathf.Abs(tx) < 0.01f && Mathf.Abs(tz) < 0.01f) ||
                !viewport.TryProject(gx, gz, out float ax, out float ay) ||
                !viewport.TryProject(tx, tz, out float bx, out float by))
                continue;

            float dx = bx - ax, dy = by - ay;
            float len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len < 8f * px) continue;

            Rgba col = selected ? pickedColor.WithAlpha(0.90f)
                : g.SectorOrder == WarSectorOrderKind.Attack ? HostileColor.WithAlpha(0.68f)
                : FriendlyColor.WithAlpha(0.62f);

            AvStrokes.DashedLine(buf, ax, ay, bx, by, 6f * px, 4f * px, (selected ? 1.8f : 1.3f) * px, col);
            float deg = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
            AvStrokes.Chevron(buf, bx, by, 6.5f * px, deg, (selected ? 1.8f : 1.4f) * px, col);
        }
    }

    private void DrawPlants(
        in TacticalMapViewport viewport,
        AvQuadBuffer buf,
        IReadOnlyList<WarPlantView> plants,
        IReadOnlyList<WarSectorView> sectors,
        int selectedSectorId,
        bool showDetails,
        float px)
    {
        if (plants == null || plants.Count == 0) return;
        for (int i = 0; i < plants.Count && !buf.Overflowed; i++)
        {
            WarPlantView p = plants[i];
            if (!p.Known) continue;
            bool inSelected = false;
            if (selectedSectorId > 0 && sectorIndexById.TryGetValue(selectedSectorId, out int si))
            {
                int[] zids = sectors[si].ZoneIds;
                if (zids != null)
                {
                    for (int k = 0; k < zids.Length; k++)
                        if (zids[k] == p.ZoneId) { inSelected = true; break; }
                }
            }
            if (!showDetails && !inSelected) continue;
            if (!viewport.TryProject(p.X, p.Z, out float cx, out float cy)) continue;

            Rgba col = p.Standing ? ReadyColor.WithAlpha(0.92f) : CautionColor.WithAlpha(0.92f);
            AvStrokes.Diamond(buf, cx, cy, 5.2f * px, 2.2f * px, CasingColor);
            AvStrokes.Diamond(buf, cx, cy, 4.6f * px, 1.4f * px, col);
        }
    }

    private void DrawSectorEmblems(
        in TacticalMapViewport viewport,
        AvQuadBuffer buf,
        IReadOnlyList<WarSectorView> sectors,
        byte localSide,
        int selectedSectorId,
        int hoveredSectorId,
        Rgba pickedColor,
        float px)
    {
        visibleEmblems = 0;
        if (sectors == null || sectors.Count == 0) return;
        float fortOuterR = 8.5f * px;
        float fortInnerR = 4.2f * px;
        float airR = 6.8f * px;
        for (int i = 0; i < sectors.Count && !buf.Overflowed; i++)
        {
            WarSectorView s = sectors[i];
            bool isFort = s.AnchorKind == WarSectorAnchorKind.Fortress;
            float ex = isFort && (Mathf.Abs(s.FortressX) >= 0.01f || Mathf.Abs(s.FortressZ) >= 0.01f) ? s.FortressX : s.CenterX;
            float ez = isFort && (Mathf.Abs(s.FortressX) >= 0.01f || Mathf.Abs(s.FortressZ) >= 0.01f) ? s.FortressZ : s.CenterZ;
            if (!viewport.TryProject(ex, ez, out float cx, out float cy)) continue;
            visibleEmblems++;

            bool selected = s.Id == selectedSectorId;
            bool hovered = s.Id == hoveredSectorId;
            Rgba sideCol = selected ? pickedColor : hovered ? CoreColor : s.IsContested ? CautionColor : SideColor(s.Owner, localSide);

            if (isFort)
            {
                if (s.FortressIntact)
                {
                    AvStrokes.Ring(buf, cx, cy, fortOuterR + 0.5f * px, 6, 2.8f * px, CasingColor);
                    AvStrokes.Ring(buf, cx, cy, fortOuterR, 6, 1.6f * px, sideCol);
                    float ir = fortInnerR * 0.72f;
                    AvStrokes.Fill(buf, cx - ir, cy - ir, ir * 2f, ir * 2f, CoreColor);
                }
                else
                {
                    Rgba breachCol = CautionColor.WithAlpha(0.95f);
                    const int sides = 6;
                    for (int k = 0; k < sides; k++)
                    {
                        float a0 = k * (2f * Mathf.PI / sides);
                        float a1 = (k + 1) * (2f * Mathf.PI / sides);
                        float x0 = cx + Mathf.Cos(a0) * fortOuterR;
                        float y0 = cy + Mathf.Sin(a0) * fortOuterR;
                        float x1 = cx + Mathf.Cos(a1) * fortOuterR;
                        float y1 = cy + Mathf.Sin(a1) * fortOuterR;
                        AvStrokes.DashedLine(buf, x0, y0, x1, y1, 3.2f * px, 2.2f * px, 2.5f * px, CasingColor);
                        AvStrokes.DashedLine(buf, x0, y0, x1, y1, 3.2f * px, 2.2f * px, 1.5f * px, breachCol);
                    }
                }
            }
            else
            {
                AvStrokes.Diamond(buf, cx, cy, airR + 0.4f * px, 2.6f * px, CasingColor);
                AvStrokes.Diamond(buf, cx, cy, airR, 1.45f * px, sideCol);
                AvStrokes.Line(buf, cx - 4.0f * px, cy, cx + 4.0f * px, cy, 1.5f * px, CoreColor);
            }

            // 1/2/3 gold cash-tier pips (<$30M, $30-$79M, >=$80M).
            int pips = s.CashPerMin >= 80 ? 3 : s.CashPerMin >= 30 ? 2 : 1;
            float pipSz = 2.6f * px;
            float pipStep = 4.2f * px;
            float pipY = cy - (isFort ? fortOuterR + 4.2f * px : airR + 4.0f * px);
            float startX = cx - (pips - 1) * pipStep * 0.5f;
            for (int p = 0; p < pips; p++)
            {
                float px0 = startX + p * pipStep;
                AvStrokes.Fill(buf, px0 - pipSz * 0.5f - 0.6f * px, pipY - pipSz * 0.5f - 0.6f * px, pipSz + 1.2f * px, pipSz + 1.2f * px, CasingColor);
                AvStrokes.Fill(buf, px0 - pipSz * 0.5f, pipY - pipSz * 0.5f, pipSz, pipSz, ExtraFactionColor);
            }
        }
    }

    private void DrawGenerals(
        in TacticalMapViewport viewport,
        AvQuadBuffer buf,
        WarGeneralView[] generals,
        IReadOnlyList<WarSectorView> sectors,
        byte localSide,
        int selectedSectorId,
        bool showDetails,
        Rgba pickedColor,
        float px)
    {
        if (generals == null || generals.Length == 0 || localSide == 0) return;
        for (int i = 0; i < generals.Length && !buf.Overflowed; i++)
        {
            WarGeneralView g = generals[i];
            if (!g.IsAlive || g.Side != localSide) continue;
            if (!showDetails && !(selectedSectorId > 0 && g.AttachmentKind == WarGeneralAttachmentKind.Sector && g.AttachmentTargetId == selectedSectorId))
                continue;

            float gx = g.X, gz = g.Z;
            if (Mathf.Abs(gx) < 0.01f && Mathf.Abs(gz) < 0.01f &&
                g.AttachmentKind == WarGeneralAttachmentKind.Sector &&
                sectorIndexById.TryGetValue(g.AttachmentTargetId, out int si))
            {
                gx = sectors[si].CenterX;
                gz = sectors[si].CenterZ;
            }
            if (Mathf.Abs(gx) < 0.01f && Mathf.Abs(gz) < 0.01f) continue;
            if (!viewport.TryProject(gx, gz, out float cx, out float cy)) continue;

            Rgba col = g.IsInTransit ? CautionColor : pickedColor;
            AvStrokes.Diamond(buf, cx, cy, 6.2f * px, 2.2f * px, CasingColor);
            AvStrokes.Diamond(buf, cx, cy, 5.8f * px, 1.3f * px, col);
        }
    }

    private void DrawArmyGroups(
        in TacticalMapViewport viewport,
        AvQuadBuffer buf,
        WarGroupView[] groups,
        IReadOnlyList<WarSectorView> sectors,
        byte localSide,
        Rgba pickedColor,
        float px)
    {
        if (groups == null || groups.Length == 0) return;
        counters.Begin(CounterStack.GapPx * px);

        for (int i = 0; i < groups.Length; i++)
        {
            WarGroupView g = groups[i];
            if (g.AliveCount <= 0) continue;
            if (localSide != 0 && g.Side != localSide && !g.IsSpottedBy(localSide)) continue;

            float wx = g.X, wz = g.Z;
            if (Mathf.Abs(wx) < 0.01f && Mathf.Abs(wz) < 0.01f)
            {
                if (!sectorIndexById.TryGetValue(g.AssignedSectorId, out int si)) continue;
                wx = sectors[si].CenterX;
                wz = sectors[si].CenterZ;
            }
            if (viewport.TryProject(wx, wz, out float cx, out float cy))
                counters.Add(i, g.Side, cx, cy);
        }

        for (int i = 0; i < counters.Count && !buf.Overflowed; i++)
        {
            if (counters[i].Head != i) continue;
            DrawGroupPill(buf, groups, i, localSide, pickedColor, px);
        }
    }

    private void DrawGroupPill(AvQuadBuffer buf, WarGroupView[] groups, int head, byte localSide, Rgba pickedColor, float px)
    {
        WarGroupView first = groups[counters[head].Item];
        float cx = counters[head].X, cy = counters[head].Y;
        float hw = 8.0f * px, hh = 5.5f * px, barH = 2.0f * px;
        bool own = first.Side == localSide;
        bool selected = false;
        bool hovered = false;
        int hoveredGroupId = CommandOverlayState.HoveredGroupId;
        int size = 0, alive = 0, max = 0;

        for (int i = head; i < counters.Count; i++)
        {
            if (counters[i].Head != head) continue;
            WarGroupView m = groups[counters[i].Item];
            size++;
            alive += m.AliveCount;
            max += m.MaxCount;
            if (own && CommandOverlayState.IsGroupSelected(m.Id)) selected = true;
            if (hoveredGroupId > 0 && m.Id == hoveredGroupId) hovered = true;
        }

        Rgba sideCol = SideColor(first.Side, localSide);
        Rgba border = selected ? pickedColor : hovered ? CoreColor : sideCol;
        if (selected) DrawRectOutline(buf, cx, cy, hw + 2.4f * px, hh + 2.4f * px, 1.4f * px, pickedColor);
        if (hovered) AvStrokes.Bracket(buf, cx - hw - 4f * px, cy - hh - 4f * px, (hw + 4f * px) * 2f, (hh + 4f * px) * 2f, 4.5f * px, 1.5f * px, CoreColor);

        AvStrokes.Fill(buf, cx - hw - px, cy - hh - px, (hw + px) * 2f, (hh + px) * 2f, CasingColor);
        AvStrokes.Fill(buf, cx - hw, cy - hh, hw * 2f, hh * 2f, sideCol.WithAlpha(selected ? 0.50f : 0.34f));
        DrawRectOutline(buf, cx, cy, hw, hh, (selected ? 1.5f : 1.15f) * px, border);

        if (size > 1) DrawNumber(buf, size, cx, cy, px, CoreColor);
        else DrawTemplateGlyph(buf, first.Template, cx, cy, hw, hh, px, CoreColor);

        float ratio = max > 0 ? Mathf.Clamp01((float)alive / max) : Mathf.Clamp01(first.Readiness);
        Rgba barCol = ratio >= 0.55f ? ReadyColor : ratio >= 0.25f ? CautionColor : DangerColor;
        float bw = hw * 2f;
        float x0 = cx - hw, y0 = cy - hh - 3.0f * px;
        AvStrokes.Fill(buf, x0 - 0.6f * px, y0 - 0.6f * px, bw + 1.2f * px, barH + 1.2f * px, CasingColor);
        if (ratio > 0.01f) AvStrokes.Fill(buf, x0, y0, bw * ratio, barH, barCol);
    }

    private bool IsZoomedInForBadges(in TacticalMapViewport viewport, float mapPx)
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (!viewport.ProjectionActive)
            return map != null && map.GetZoomLevel() >= OverviewZoomFlat;

        if (map == null || map.mapBackground == null) return lastBadgeKey.Zoomed;
        float viewW = map.mapBackground.rectTransform.rect.width;
        float mapDim = map.mapDimension;
        if (viewW <= 10f || mapDim <= 100f) return lastBadgeKey.Zoomed;

        float refSpan = 10000f;
        if (!viewport.TryProject(-refSpan * 0.5f, 0f, out float ax, out float ay) ||
            !viewport.TryProject(refSpan * 0.5f, 0f, out float bx, out float by))
            return lastBadgeKey.Zoomed;

        float screenScale = 1f / Mathf.Max(mapPx, 1e-4f);
        float pxDist = Mathf.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)) * screenScale;
        float normZoom = (pxDist / refSpan) * (mapDim / viewW);
        return normZoom >= OverviewZoomRelief;
    }

    private void DrawSectorBadges(in TacticalMapViewport viewport, IReadOnlyList<WarSectorView> sectors, byte localSide, int selectedSectorId, int hoveredSectorId, float px)
    {
        EnsureBadgePool();
        if (badgeRoot == null) return;
        bool onReliefHost = SyncBadgeHost(in viewport);
        float badgePx = onReliefHost && Mathf.Abs(badgeRoot.lossyScale.x) > 0.001f ? 1f / Mathf.Abs(badgeRoot.lossyScale.x) : px;

        bool zoomedIn = IsZoomedInForBadges(in viewport, px);
        var styleKey = (WarState.Revision, WarState.TopologyRevision, selectedSectorId, hoveredSectorId, localSide, zoomedIn);
        if (styleKey != lastBadgeKey)
        {
            lastBadgeKey = styleKey;
            RebuildBadgeStyles(sectors, localSide, selectedSectorId, hoveredSectorId, zoomedIn);
        }

        // Orbit/pan fast path: ONLY reproject anchors, cull, and place (zero text/paint/layout churn).
        // On flat 2D map, MapRoot has zero sizeDelta, so cull against mapBackground instead of badgeRoot.rect.
        DynamicMap cullMap = SceneSingleton<DynamicMap>.i;
        RectTransform cullRt = onReliefHost
            ? badgeRoot
            : (cullMap != null && cullMap.mapBackground != null ? cullMap.mapBackground.rectTransform : null);
        bool doCull = cullRt != null && cullRt.rect.width > 10f && cullRt.rect.height > 10f;
        Rect bounds = doCull ? cullRt.rect : default;
        float pad = 48f;
        int shownAny = 0;
        for (int i = 0; i < activeBadges; i++)
        {
            SectorBadge badge = badges[i];
            if (!viewport.TryProject(badge.WorldX, badge.WorldZ, out float lx, out float ly))
            {
                if (badge.Active) { badge.Active = false; AvBind.Active(badge.Root, false); }
                continue;
            }
            float bx = lx, by = ly;
            if (onReliefHost && MapRoot != null)
            {
                Vector3 local = badgeRoot.InverseTransformPoint(MapRoot.TransformPoint(new Vector3(lx, ly, 0f)));
                bx = local.x;
                by = local.y;
            }
            bool inView = true;
            if (doCull)
            {
                float cx = bx, cy = by;
                if (cullRt != badgeRoot && MapRoot != null)
                {
                    Vector3 mapped = cullRt.InverseTransformPoint(MapRoot.TransformPoint(new Vector3(lx, ly, 0f)));
                    cx = mapped.x;
                    cy = mapped.y;
                }
                inView = cx >= bounds.xMin - pad && cx <= bounds.xMax + pad &&
                         cy >= bounds.yMin - pad && cy <= bounds.yMax + pad;
            }
            if (badge.Active != inView)
            {
                badge.Active = inView;
                AvBind.Active(badge.Root, inView);
            }
            if (!inView) continue;
            shownAny++;
            badge.Root.localScale = new Vector3(badgePx, badgePx, 1f);
            badge.Root.anchoredPosition = new Vector2(bx, by + 16f * badgePx);
        }
        AvBind.Active(badgeRoot, shownAny > 0);
    }

    private void RebuildBadgeStyles(IReadOnlyList<WarSectorView> sectors, byte localSide, int selectedSectorId, int hoveredSectorId, bool zoomedIn)
    {
        badgeOrderScratch.Clear();
        badgePriorityScratch.Clear();
        for (int i = 0; i < sectors.Count; i++)
        {
            WarSectorView s = sectors[i];
            int priority = s.Id == selectedSectorId ? 4
                : s.Id == hoveredSectorId ? 3
                : s.IsContested ? 2
                : zoomedIn ? 1 : 0;
            if (priority <= 0) continue;

            // Deterministic insertion sort by (PriorityDesc, IdAsc) - zero allocs, zero LINQ.
            int ins = badgeOrderScratch.Count;
            while (ins > 0)
            {
                int prevPri = badgePriorityScratch[ins - 1];
                int prevIdx = badgeOrderScratch[ins - 1];
                if (priority > prevPri || (priority == prevPri && s.Id < sectors[prevIdx].Id)) ins--;
                else break;
            }
            badgeOrderScratch.Insert(ins, i);
            badgePriorityScratch.Insert(ins, priority);
        }

        activeBadges = Mathf.Min(badgeOrderScratch.Count, MaxSectorBadges);
        for (int i = 0; i < activeBadges; i++)
        {
            WarSectorView s = sectors[badgeOrderScratch[i]];
            SectorBadge badge = badges[i];
            bool selected = s.Id == selectedSectorId;
            bool hovered = s.Id == hoveredSectorId;
            bool cut = s.UnderInterdiction || (s.Owner != 0 && s.Supply01 <= 0.10f);

            Rgba accentRgba = selected ? AvTheme.Picked.ToRgba()
                : hovered ? CoreColor
                : s.IsContested ? CautionColor
                : cut ? DangerColor
                : SideColor(s.Owner, localSide);
            Color accent = AvTheme.Unity(accentRgba.WithAlpha(1f));

            AvIcons.Set(badge.Icon, SectorBadgeIcon(in s), 13f);
            AvBind.Color(badge.Icon, s.AnchorKind == WarSectorAnchorKind.Fortress && !s.FortressIntact ? AvTheme.Unity(CautionColor) : accent);

            string text = BuildBadgeText(in s);
            AvText.Set(badge.Label, text);
            float w = Mathf.Clamp(Mathf.Ceil(AvText.Width(badge.Label)) + 34f, 64f, 224f);
            badge.WidthPx = w;
            badge.SectorId = s.Id;
            badge.WorldX = s.CenterX;
            badge.WorldZ = s.CenterZ;
            badge.Root.sizeDelta = new Vector2(w, BadgeHeightPx);

            badge.Frame.Paint(AvInk.Ground.WithAlpha(hovered || selected ? 0.96f : 0.90f), accent.WithAlpha(hovered || selected ? 1f : 0.80f));
            badge.Frame.SetLeftBar(3f, accent);
            AvBind.Color(badge.Label, AvInk.Ink);

            float barVal = s.IsContested ? Mathf.Clamp01(s.CaptureProgress01) : Mathf.Clamp01(s.Supply01);
            if (Mathf.Abs(badge.Bar.Value - barVal) > 0.004f) badge.Bar.Value = barVal;
            Color barFill = s.IsContested ? AvTheme.Unity(CautionColor)
                : cut ? AvTheme.Unity(DangerColor)
                : AvTheme.Unity(s.Owner == localSide ? ReadyColor : SideColor(s.Owner, localSide));
            badge.Bar.Track = AvInk.Hairline.WithAlpha(0.35f);
            badge.Bar.FillColor = badge.Bar.FillEnd = barFill;
            badge.Bar.SetVerticesDirty();
            AvLay.Place((RectTransform)badge.Bar.transform, 3f, BadgeHeightPx - 3f, Mathf.Max(8f, w - 3f), 3f);
        }

        for (int i = activeBadges; badges != null && i < badges.Length; i++)
        {
            if (badges[i] != null && badges[i].Active)
            {
                badges[i].Active = false;
                AvBind.Active(badges[i].Root, false);
            }
        }
    }

    private static AvIcon SectorBadgeIcon(in WarSectorView s)
    {
        if (s.AnchorKind == WarSectorAnchorKind.Fortress)
            return s.FortressIntact ? AvIcon.ShieldLock : AvIcon.Shield;
        return s.Archetype switch
        {
            WarSectorArchetype.AirHub => AvIcon.Runway,
            WarSectorArchetype.IndustrialHub => AvIcon.BuildingFactory,
            WarSectorArchetype.FuelBasin => AvIcon.Fuel,
            WarSectorArchetype.MunitionsDepot => AvIcon.Bomb,
            WarSectorArchetype.ComponentsPlant => AvIcon.Modules,
            WarSectorArchetype.NuclearComplex => AvIcon.Bolt,
            WarSectorArchetype.LogisticsNexus => AvIcon.Link,
            WarSectorArchetype.FortifiedGate => AvIcon.Shield,
            WarSectorArchetype.CivicCenter => AvIcon.UsersGroup,
            _ => AvIcon.Runway,
        };
    }

    // Place Sector badges directly on mapBackground above NOAvionics.IntelligenceTerrain (which hosts
    // SatelliteContacts icons) while staying strictly below MapContextCard and MFD chrome on maximizedMapCanvas.
    // On the flat 2D map, keep badgeRoot under MapRoot so badges pan and zoom with mapImage.
    private bool SyncBadgeHost(in TacticalMapViewport viewport)
    {
        if (badgeRoot == null || MapRoot == null) return false;
        Transform desiredParent = MapRoot;
        Transform intelLayer = null;
        if (viewport.ProjectionActive)
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            RectTransform bg = map != null && map.mapBackground != null ? map.mapBackground.rectTransform : null;
            if (bg != null)
            {
                Transform cursor = MapRoot;
                while (cursor != null && cursor.parent != bg) cursor = cursor.parent;
                if (cursor != null)
                {
                    desiredParent = bg;
                    intelLayer = cursor;
                }
            }
        }

        if (badgeRoot.parent != desiredParent)
        {
            badgeRoot.SetParent(desiredParent, worldPositionStays: false);
            AvLay.Fill(badgeRoot);
            lastBadgeKey = default;
        }

        if (intelLayer != null)
        {
            int targetIdx = intelLayer.GetSiblingIndex() + 1;
            int maxIdx = desiredParent.childCount - 1;
            int wantIdx = badgeRoot.GetSiblingIndex() < intelLayer.GetSiblingIndex()
                ? Mathf.Clamp(intelLayer.GetSiblingIndex(), 0, maxIdx)
                : Mathf.Clamp(targetIdx, 0, maxIdx);
            if (badgeRoot.GetSiblingIndex() != wantIdx)
                badgeRoot.SetSiblingIndex(wantIdx);
            return true;
        }
        return false;
    }

    private static string BuildBadgeText(in WarSectorView s)
    {
        string name = string.IsNullOrEmpty(s.Name) ? s.Code : s.Name.ToUpperInvariant();
        name = ClipWord(name, 14);
        return s.CashPerMin >= 40
            ? name + "  +$" + s.CashPerMin.ToString(CultureInfo.InvariantCulture) + "M"
            : name;
    }

    private static string ClipWord(string text, int maxLen)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxLen) return text;
        int cut = text.LastIndexOf(' ', maxLen);
        return (cut >= 4 ? text.Substring(0, cut) : text.Substring(0, maxLen)).TrimEnd();
    }

    private void EnsureBadgePool()
    {
        if (badges != null && badgeRoot != null) return;
        badgeRoot = AvLay.Child(MapRoot, "SectorBadges");
        AvLay.Fill(badgeRoot);
        CanvasGroup cg = badgeRoot.gameObject.AddComponent<CanvasGroup>();
        cg.blocksRaycasts = false;
        cg.interactable = false;
        badges = new SectorBadge[MaxSectorBadges];
        for (int i = 0; i < MaxSectorBadges; i++)
        {
            RectTransform rt = AvLay.Child(badgeRoot, "SectorBadge" + i.ToString(CultureInfo.InvariantCulture));
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            AvFrame frame = AvFrame.Add(rt, "Frame", default);
            frame.Radius = 0f;
            frame.TacticalCut = 0f;
            frame.Stroke = 1f;
            AvLay.Fill(frame.rectTransform);

            TMP_Text icon = AvIcons.Make(rt, AvIcon.Runway, 13f, AvInk.Ink);
            icon.raycastTarget = false;
            RectTransform ir = icon.rectTransform;
            ir.anchorMin = ir.anchorMax = new Vector2(0f, 0.5f);
            ir.pivot = new Vector2(0f, 0.5f);
            ir.anchoredPosition = new Vector2(7f, 1f);
            ir.sizeDelta = new Vector2(13f, 13f);

            TMP_Text label = AvText.Make(rt, "Label", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft, false);
            label.raycastTarget = false;
            label.enableAutoSizing = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            RectTransform lr = label.rectTransform;
            lr.anchorMin = Vector2.zero;
            lr.anchorMax = Vector2.one;
            lr.offsetMin = new Vector2(23f, 2f);
            lr.offsetMax = new Vector2(-6f, 0f);

            var barGo = new GameObject("Bar", typeof(RectTransform), typeof(CanvasRenderer));
            barGo.transform.SetParent(rt, false);
            AvGaugeGraphic bar = barGo.AddComponent<AvGaugeGraphic>();
            bar.Shape = AvGaugeShape.Bar;
            bar.raycastTarget = false;

            AvBind.Active(rt, false);
            badges[i] = new SectorBadge { Root = rt, Frame = frame, Icon = icon, Label = label, Bar = bar };
        }
    }

    private void HideBadges()
    {
        activeBadges = 0;
        lastBadgeKey = default;
        if (badgeRoot != null) AvBind.Active(badgeRoot, false);
    }

    private static void DrawTemplateGlyph(AvQuadBuffer buf, WarGroupTemplate template, float cx, float cy, float hw, float hh, float px, Rgba ink)
    {
        float gx = hw * 0.58f, gy = hh * 0.55f, w = 1.1f * px;
        switch (template)
        {
            case WarGroupTemplate.Armor:
                AvStrokes.Ring(buf, cx, cy, gy * 0.85f, 10, w, ink);
                break;
            case WarGroupTemplate.Mechanized:
                AvStrokes.Line(buf, cx - gx, cy - gy, cx + gx, cy + gy, w, ink);
                AvStrokes.Line(buf, cx - gx, cy + gy, cx + gx, cy - gy, w, ink);
                AvStrokes.Ring(buf, cx, cy, gy * 0.60f, 8, w * 0.9f, ink);
                break;
            case WarGroupTemplate.AirDefense:
                AvStrokes.Chevron(buf, cx, cy - gy * 0.1f, 4.4f * px, 90f, w, ink);
                break;
            case WarGroupTemplate.FireSupport:
                AvStrokes.Fill(buf, cx - 1.8f * px, cy - 1.8f * px, 3.6f * px, 3.6f * px, ink);
                break;
            case WarGroupTemplate.AssaultRecon:
                AvStrokes.Line(buf, cx - gx, cy - gy, cx + gx, cy + gy, w, ink);
                break;
            default:
                AvStrokes.Line(buf, cx - gx, cy + gy * 0.35f, cx + gx, cy + gy * 0.35f, w, ink);
                AvStrokes.Line(buf, cx - gx, cy - gy * 0.35f, cx + gx, cy - gy * 0.35f, w, ink);
                break;
        }
    }

    private static void DrawRectOutline(AvQuadBuffer buf, float cx, float cy, float hw, float hh, float width, Rgba color)
    {
        float x0 = cx - hw, x1 = cx + hw, y0 = cy - hh, y1 = cy + hh;
        AvStrokes.Line(buf, x0, y0, x1, y0, width, color);
        AvStrokes.Line(buf, x1, y0, x1, y1, width, color);
        AvStrokes.Line(buf, x1, y1, x0, y1, width, color);
        AvStrokes.Line(buf, x0, y1, x0, y0, width, color);
    }

    private static void DrawNumber(AvQuadBuffer buf, int value, float cx, float cy, float px, Rgba ink)
    {
        if (value > 9)
        {
            DrawDigit(buf, value / 10 % 10, cx - 2.8f * px, cy, px, ink);
            cx += 2.8f * px;
        }
        DrawDigit(buf, value % 10, cx, cy, px, ink);
    }

    private static void DrawDigit(AvQuadBuffer buf, int digit, float cx, float cy, float px, Rgba ink)
    {
        float w = 1.8f * px, h = 3.0f * px, t = 1.15f * px;
        int on = DigitStrokes[digit];
        if ((on & 1) != 0) AvStrokes.Line(buf, cx - w, cy + h, cx + w, cy + h, t, ink);
        if ((on & 2) != 0) AvStrokes.Line(buf, cx + w, cy + h, cx + w, cy, t, ink);
        if ((on & 4) != 0) AvStrokes.Line(buf, cx + w, cy, cx + w, cy - h, t, ink);
        if ((on & 8) != 0) AvStrokes.Line(buf, cx - w, cy - h, cx + w, cy - h, t, ink);
        if ((on & 16) != 0) AvStrokes.Line(buf, cx - w, cy, cx - w, cy - h, t, ink);
        if ((on & 32) != 0) AvStrokes.Line(buf, cx - w, cy + h, cx - w, cy, t, ink);
        if ((on & 64) != 0) AvStrokes.Line(buf, cx - w, cy, cx + w, cy, t, ink);
    }

    private static byte ResolveLocalSide()
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.HQ == null) return 0;
        return GameAccess.TryGetLocalFaction(out FactionHQ own) && map.HQ == own ? WarState.LocalSide : (byte)0;
    }

    private static Rgba SideColor(byte side, byte localSide)
    {
        if (side == 0) return NeutralColor;
        if (localSide != 0) return side == localSide ? FriendlyColor : side <= 2 ? HostileColor : ExtraFactionColor;
        return side switch { 1 => FriendlyColor, 2 => HostileColor, _ => ExtraFactionColor };
    }
}
