using System.Collections.Generic;
using System.Globalization;
using System;
using TMPro;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Presentation;

namespace BoscaliSummer.Features.Support.Presentation.Space;

// The SPACE front on the in-game map (relief and flat). Own satellites and hostile sectors always; while the OPS SPACE tab
// is shown (desk.Active) also, bottom to top: pad ring, own pads, enemy pads, link lines, ghosts, tracks + footprints,
// aims, hostile sectors, ASAT marks and the downlink look (SpaceMapDraw.cs). The plot frame stays fixed to the viewport.
// Left-click selects (desk.FocusSlot/FocusHostile/FocusPad); dragging a satellite or its link line onto an own pad calls
// desk.RehomeDrop. Right-click belongs to the tab (SupportManager.ArmLocalPick).
[DefaultExecutionOrder(101)]
internal sealed partial class SpaceMapLayer : MonoBehaviour, ISceneService
{
    private const int Slots = SpaceDesk.Slots, Pads = SpaceDesk.Pads, Marks = Slots * 2, RingPoints = 48, MaxBases = 32, MaxGhosts = 3;
    private const float PullSeconds = 0.25f, ClickPx = 20f, DragPx = 8f;

    // The live layer for sim hooks; set on Awake, cleared on destroy (statics outlive modules).
    internal static SpaceMapLayer Active { get; private set; }

    private SupportManager manager;
    private SpaceFeedController feed;
    private SpaceDesk desk;
    private Func<bool> downlinkOpen;

    private RectTransform root;
    private AvVector overlay, drag;
    private readonly RectTransform[] marks = new RectTransform[Marks];
    private readonly AvVector[] icons = new AvVector[Marks];
    private readonly TMP_Text[] labels = new TMP_Text[Marks];
    private readonly byte[] iconLook = new byte[Marks];
    private readonly int[] labelKey = new int[Marks];
    private readonly float[] labelWidth = new float[Marks];
    private readonly bool[] markShown = new bool[Marks];
    private readonly float[] markX = new float[Marks], markY = new float[Marks];

    // pulled data
    private OpsStateData ops;
    private readonly GeoBird[] geo = new GeoBird[Marks];      // 0..8 own slots, 9..17 hostile sectors
    private readonly bool[] present = new bool[Marks], darkMark = new bool[Marks];
    private readonly int[] trackIds = new int[Slots];
    private int alive, dark, launching;
    private int padCap = SpaceProgression.MaxPads, satsPerPad = SpaceMarks.PerPad;
    private readonly OpsSiteRow[] pads = new OpsSiteRow[Pads];
    private readonly bool[] padRow = new bool[Pads];
    private readonly OpsSiteRow[] enemyPads = new OpsSiteRow[OpsWire.MaxEnemySites];
    private int enemyPadCount, padsPresent, padsLive, padsUp, padsPlaced, padsBuilding;
    private readonly float[] baseX = new float[MaxBases], baseZ = new float[MaxBases];
    private int baseCount;
    private bool ring;
    private readonly float[] ghostX = new float[MaxGhosts], ghostZ = new float[MaxGhosts], ghostShare = new float[MaxGhosts], padShare = new float[Pads];
    private readonly int[] ghostPad = new int[MaxGhosts];
    private int ghostCount;
    private bool active, look;
    private float lookU, lookV, lookKm, lookAspect = 1f;
    private float now, nextPull, width = 1000f, height = 1000f;

    // rebuild keys
    private bool dirty = true;
    private float builtScale, builtFactor, scaleNow = 1f;
    private int builtRevision = int.MinValue;
    private bool builtProjected;

    // own pad marker positions in root space (valid while padShown), for clicks and drops
    private readonly float[] padMx = new float[Pads], padMy = new float[Pads];
    private readonly bool[] padShown = new bool[Pads];

    private bool pressed, dragging;
    private int dragSlot = -1, probeSlot = -1;
    private Vector2 pressAt;

    private static readonly Color Own = RoomInk.Rgb(0x61CFC6), Foe = RoomInk.Rgb(0xEB746F),
        FocusInk = RoomInk.Rgb(0xF2B75C), PlotText = RoomInk.Rgb(0xDED8C9),
        MutedInk = RoomInk.Rgb(0x9BA8A5), PlotPlate = RoomInk.Rgb(0x111921, 0.94f),
        PlotRule = RoomInk.Rgb(0x73684F), CorridorInk = RoomInk.Rgb(0xB6A1D4);

#if !PUBLIC_RELEASE
    internal SpaceDesk Desk => desk;
    internal int ShownMarks { get { int n = 0; for (int i = 0; i < Marks; i++) if (markShown[i]) n++; return n; } }
    internal bool RootShown => root != null && root.gameObject.activeInHierarchy;
    internal bool RingShown => active && ring;
#endif

    public void Configure(SupportManager manager, SpaceFeedController feed, SpaceDesk desk, Func<bool> downlinkOpen)
    {
        this.manager = manager; this.feed = feed; this.desk = desk; this.downlinkOpen = downlinkOpen;
        dirty = true;
    }

    private void Awake() { Active = this; MapControlRects.DragProbe = ProbeDrag; }

    private void OnEnable() { Active = this; MapControlRects.DragProbe = ProbeDrag; }

    public void ResetForScene()
    {
        if (root != null) Destroy(root.gameObject);
        ResetPlot();
        root = null; overlay = drag = fx = null;
        Array.Clear(marks, 0, Marks); Array.Clear(icons, 0, Marks); Array.Clear(labels, 0, Marks); Array.Clear(notes, 0, notes.Length);
        Array.Clear(present, 0, Marks); Array.Clear(markShown, 0, Marks); Array.Clear(trackIds, 0, Slots);
        Array.Clear(padRow, 0, Pads); Array.Clear(padShown, 0, Pads);
        ClearLabels();
        ops = null; enemyPadCount = baseCount = ghostCount = 0; alive = dark = launching = 0;
        nextPull = 0f; active = false; dirty = true; pressed = dragging = false; dragSlot = -1;
    }

    private void OnDestroy()
    {
        if (Active == this) Active = null;
        if (MapControlRects.DragProbe != null && ReferenceEquals(MapControlRects.DragProbe.Target, this)) MapControlRects.DragProbe = null;
        ResetForScene();
    }

    private void LateUpdate()
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (manager == null || map == null || map.mapImage == null || !DynamicMap.mapMaximized || !Live())
        {
            if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
            HidePlot();
            EndDrag();
            return;
        }
        if (root == null) Build();
        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        if (root.parent != map.mapImage.transform)
        {
            root.SetParent(map.mapImage.transform, false);
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(.5f, .5f);
            root.anchoredPosition = Vector2.zero;
            dirty = true;
        }
        root.SetAsLastSibling();
        float factor = map.mapDisplayFactor, scale = Mathf.Abs(root.lossyScale.x);
        if (!float.IsFinite(factor) || factor <= 0f || !float.IsFinite(scale) || scale < .001f)
        {
            root.gameObject.SetActive(false);
            HidePlot();
            EndDrag();
            return;
        }
        scaleNow = scale;
        bool projected = CommandOverlayState.MapProjection.IsActive;

        if (Time.unscaledTime >= nextPull || active != (desk != null && desk.Active))
        {
            nextPull = Time.unscaledTime + PullSeconds;
            Pull();
        }
        int revision = projected ? CommandOverlayState.MapProjection.Revision : 0;
        if (dirty || factor != builtFactor || revision != builtRevision || projected != builtProjected ||
            Mathf.Abs(scale - builtScale) > builtScale * 0.02f)
        {
            dirty = false; builtFactor = factor; builtRevision = revision; builtProjected = projected; builtScale = scale;
            DrawOverlay(factor, scale, projected);
        }
        PlaceMarks(factor, scale, projected);
        DrawFx(factor, scale, projected);
        DrawPlot(map, projected);
        Pointer(map);
    }

    // The click must land on the visible map viewport and not on a floating window (downlink pop-up) over it.
    private static bool OverMap(DynamicMap map, Vector2 p)
    {
        RectTransform bg = map.mapBackground != null ? map.mapBackground.rectTransform : null;
        if (bg == null || MapControlRects.OverRects(p) || GameplayUI.GameIsPaused || !Application.isFocused) return false;
        return RectTransformUtility.RectangleContainsScreenPoint(bg, p, CameraOf(bg));
    }

    private static Camera CameraOf(RectTransform t)
    {
        Canvas c = t.GetComponentInParent<Canvas>();
        return c != null && c.renderMode != RenderMode.ScreenSpaceOverlay ? c.worldCamera : null;
    }

    private bool Live() => manager.OpsMirror.Known && manager.OpsMirror.State.Active &&
        GameManager.GetLocalPlayer(out Player player) && player != null && player.HQ != null;

    private void Pull()
    {
        now = SupportManager.MissionNow();
        MapFrame frame = FrontController.Frame();
        width = frame.W; height = frame.H;
        ops = manager.OpsMirror.State;
        alive = ops.AliveMask; dark = ops.DarkMask; launching = ops.LaunchingMask;
        for (int i = 0; i < Slots; i++)
        {
            present[i] = (alive & (1 << i)) != 0;
            darkMark[i] = (dark & (1 << i)) != 0 || (present[i] && ops.Slots[i].DarkAt <= now);
            geo[i] = present[i] ? ops.Geo[i] : default;
            int id = ops.EnemyTrackIds[i];
            present[Slots + i] = id > 0;
            darkMark[Slots + i] = id > 0 && (ops.EnemyLive & (1 << i)) == 0;
            geo[Slots + i] = id > 0 ? ops.Geo[OpsWire.SlotCount + i] : default;
            trackIds[i] = id;
        }
        active = desk != null && desk.Active;
        PullPads();
        SpaceFeedView fv = feed != null ? feed.View : null;
        look = active && downlinkOpen != null && downlinkOpen() && fv != null && fv.HasLook;
        if (look) { lookU = fv.LookU; lookV = fv.LookV; lookKm = fv.LookKm; lookAspect = Mathf.Max(0.1f, fv.ImageAspect); }
        dirty = true;
    }

    private void PullPads()
    {
        Array.Clear(padRow, 0, Pads);
        padsPresent = padsLive = padsUp = padsPlaced = padsBuilding = 0;
        padCap = ops != null && ops.PadCap > 0 ? SpaceProgression.HostPadCap(ops.PadCap) : SpaceProgression.MaxPads;
        satsPerPad = ops != null && ops.SatsPerPad > 0 ? SpaceProgression.HostSatsPerPad(ops.SatsPerPad) : SpaceMarks.PerPad;
        IReadOnlyList<OpsSiteRow> own = manager.OpsMirror.Sites;
        for (int i = 0; i < own.Count; i++)
        {
            int p = own[i].Slot;
            if (p >= Pads) continue;
            pads[p] = own[i]; padRow[p] = true; padsPresent |= 1 << p;
            if (own[i].State == SiteState.Up || own[i].State == SiteState.Damaged) padsLive |= 1 << p;
            if (own[i].State == SiteState.Up) padsUp |= 1 << p;
            if (own[i].State == SiteState.Building || own[i].State == SiteState.Rebuilding) padsBuilding |= 1 << p;
            if (own[i].State != SiteState.Building) padsPlaced |= 1 << p; // a first build carries no host position yet
        }
        enemyPadCount = 0;
        for (int i = 0; i < ops.EnemySites.Count && enemyPadCount < enemyPads.Length; i++) enemyPads[enemyPadCount++] = ops.EnemySites[i];
        ring = desk != null && SpaceMarks.ShowPadRing(desk.Pick == SpacePick.Pad, padsPresent, padsLive, padsBuilding, alive | launching, padCap, satsPerPad);
        baseCount = 0;
        if (active && ring) ReadBases();

        // Pad builds: a picked spot with no placed pad yet is a ghost; a placed rebuild shows its pie on the pad.
        ghostCount = 0;
        Array.Clear(padShare, 0, Pads);
        FrontMirror fm = manager.FrontMirror;
        if (!active || !fm.Known) return;
        List<FrontQueueRow> queue = fm.State.Fronts[(int)Front.Space].Queue;
        for (int i = 0; i < queue.Count; i++)
        {
            FrontQueueRow q = queue[i];
            if (q.Id != ProgrammeId.UplinkSite || q.Slot < 0 || q.Slot >= Pads) continue;
            bool building = i == 0 && q.Percent >= 100 && !q.Waiting;
            float share = SpaceMarks.BuildShare(building, q.Percent, q.BuildLeft, q.Priority ? SpaceProgression.RebuildSeconds : SpaceProgression.PadSeconds(q.Slot));
            if ((padsPlaced & (1 << q.Slot)) != 0) padShare[q.Slot] = Mathf.Max(padShare[q.Slot], share);
            else if (q.HasPoint && ghostCount < MaxGhosts) { ghostX[ghostCount] = q.X; ghostZ[ghostCount] = q.Z; ghostShare[ghostCount] = share; ghostPad[ghostCount++] = q.Slot; }
        }
    }

    // Held airbases (not ships) the pad ring is drawn round; same read as FrontController.ReadAirbases.
    private void ReadBases()
    {
        FactionHQ mine = GameManager.GetLocalPlayer(out Player player) && player != null ? player.HQ : null;
        if (mine == null || FactionRegistry.airbaseLookup == null) return;
        int examined = 0;
        foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
        {
            if (++examined > 128 || baseCount >= MaxBases) break;
            try
            {
                if (a == null || a.AttachedAirbase || a.UnitDestroyed() || a.CurrentHQ != mine) continue;
                GlobalPosition p = (a.center != null ? a.center : a.transform).GlobalPosition();
                baseX[baseCount] = p.x; baseZ[baseCount] = p.z; baseCount++;
            }
            catch (Exception ex) { ModLog.WarnOnce("Support.SpaceMapLayer.ReadBases", ex); }
        }
    }

    private void Build()
    {
        var go = new GameObject("Boscali Space Map Layer", typeof(RectTransform));
        root = (RectTransform)go.transform;
        root.sizeDelta = Vector2.zero;
        root.SetParent(transform, false);
        CanvasGroup group = go.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        overlay = AvVector.Create(root, "Space overlay", 8192);
        fx = AvVector.Create(root, "Space fx", 2048);
        drag = AvVector.Create(root, "Rehome drag", 128);
        for (int i = 0; i < Marks; i++)
        {
            RectTransform m = AvLay.Child(root, i < Slots ? "Sat " + i : "Hostile " + (i - Slots));
            m.anchorMin = m.anchorMax = m.pivot = new Vector2(.5f, .5f);
            m.sizeDelta = Vector2.zero;
            icons[i] = AvVector.Create(m, "Icon", 64);
            labels[i] = MapLabel(m, "Callsign", i < Slots ? Own : Foe);
            labels[i].alignment = TextAlignmentOptions.MidlineLeft;
            labels[i].rectTransform.pivot = new Vector2(0f, .5f);
            labels[i].rectTransform.anchoredPosition = new Vector2(27f, 0f);
            marks[i] = m;
            iconLook[i] = 255;      // forces the first icon draw
            labelKey[i] = -1;
            m.gameObject.SetActive(false);
        }
        BuildLabels();
    }

    private static TMP_Text MapLabel(RectTransform parent, string name, Color ink)
    {
        TMP_Text label = AvText.Make(parent, name, AvTextRole.DataSmall, "", TextAlignmentOptions.Top);
        label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(.5f, .5f);
        label.rectTransform.pivot = new Vector2(.5f, 1f);
        label.rectTransform.sizeDelta = new Vector2(160f, 18f);
        label.color = ink;
        label.raycastTarget = false;
        return label;
    }

    // look: bit 0 selected, bit 1 dark, bits 2-3 payload; redrawn on a look or label-width change
    private void DrawIcon(int i, bool selected, bool unlit)
    {
        int kind = i < Slots && ops != null ? (int)ops.Slots[i].Kind & 3 : 0;
        byte want = (byte)((selected ? 1 : 0) | (unlit ? 2 : 0) | (kind << 2));
        if (iconLook[i] == want) return;
        iconLook[i] = want;
        AvQuadBuffer b = icons[i].Buffer;
        b.Clear();
        Color trackInk = unlit ? MutedInk : i < Slots ? Own : Foe;
        Rgba ink = trackInk.ToRgba(), tagInk = (selected ? FocusInk : trackInk).ToRgba();
        float labelEnd = 32f + labelWidth[i];
        AvStrokes.Fill(b, 23f, -8f, labelEnd - 23f, 16f, PlotPlate.ToRgba());
        AvStrokes.Line(b, 23f, -8f, labelEnd, -8f, 1f, tagInk.WithAlpha(selected ? 0.8f : 0.36f));
        AvStrokes.Line(b, 15f, 0f, 21f, 0f, 1f, tagInk.WithAlpha(0.7f));
        labels[i].color = selected ? FocusInk : unlit ? MutedInk : PlotText;

        if (i < Slots) Satellite(b, (BirdKind)kind, unlit, ink, 1f);
        else
        {
            AvStrokes.Diamond(b, 0f, 0f, 11f, 1.5f, ink);
            AvStrokes.Cross(b, 0f, 0f, 3f, 1.1f, ink.WithAlpha(0.8f));
        }
        if (selected) AvStrokes.Bracket(b, -19f, -15f, 38f, 30f, 6f, 1.7f, tagInk);
        icons[i].Commit();
    }

    // Bus with two solar wings; the payload shows under it: RADAR dish, OPTICAL lens, KINETIC rod. k scales it.
    private static void Satellite(AvQuadBuffer b, BirdKind kind, bool unlit, Rgba ink, float k)
    {
        Rgba wing = ink.WithAlpha(unlit ? 0.18f : 0.42f);
        for (int side = -1; side <= 1; side += 2)
        {
            float x0 = (side < 0 ? -14f : 5f) * k, ww = 9f * k, h = 3f * k;
            AvStrokes.Fill(b, x0, -h, ww, 2f * h, wing);
            AvStrokes.Line(b, x0, -h, x0 + ww, -h, 0.9f, ink);
            AvStrokes.Line(b, x0, h, x0 + ww, h, 0.9f, ink);
            AvStrokes.Line(b, x0 + ww / 3f, -h, x0 + ww / 3f, h, 0.7f, ink.WithAlpha(0.6f));
            AvStrokes.Line(b, x0 + ww * 2f / 3f, -h, x0 + ww * 2f / 3f, h, 0.7f, ink.WithAlpha(0.6f));
        }
        AvStrokes.Line(b, -5f * k, 0f, -3.5f * k, 0f, 1.2f, ink);
        AvStrokes.Line(b, 3.5f * k, 0f, 5f * k, 0f, 1.2f, ink);
        float c = 3.5f * k;
        if (unlit) { AvStrokes.Bracket(b, -c, -c, 2f * c, 2f * c, 2f * c, 1.2f, ink); return; }
        AvStrokes.Fill(b, -c, -c, 2f * c, 2f * c, ink);
        switch (kind)
        {
            case BirdKind.Radar: AvStrokes.Arc(b, 0f, -9f * k, 5f * k, 40f, 140f, 6, 1.6f, ink); break;
            case BirdKind.Kinetic: AvStrokes.Line(b, 0f, -c, 0f, -9f * k, 2f, AvInk.Hostile.ToRgba()); break;
            default: AvStrokes.Ring(b, 0f, -6f * k, 1.8f * k, 8, 1.4f, ink); break;
        }
    }

    private void PlaceMarks(float factor, float scale, bool projected)
    {
        float inverse = 1f / scale, live = SupportManager.MissionNow();
        for (int i = 0; i < Marks; i++)
        {
            bool show = present[i];
            float x = 0f, z = 0f, mx = 0f, my = 0f;
            if (show && i < Slots) show = SpaceMarks.SubPoint(geo[i], live, width, height, out x, out z);
            else if (show) { geo[i].Project(now, out float u, out float v); x = SpaceMarks.X(u, width); z = SpaceMarks.Z(v, height); }
            show = show && Project(x, z, factor, projected, out mx, out my);
            if (show != markShown[i]) { markShown[i] = show; marks[i].gameObject.SetActive(show); }
            if (!show) continue;
            groundX[i] = mx; groundY[i] = my; groundWX[i] = x; groundWZ[i] = z;
            my += LiftOf(geo[i]) * inverse; // the bird rides above its ground point
            markX[i] = mx; markY[i] = my;
            marks[i].anchoredPosition = new Vector2(mx, my);
            marks[i].localScale = new Vector3(inverse, inverse, 1f);
            MarkLabel(i);
            DrawIcon(i, desk != null && (i < Slots ? desk.Slot == i : desk.Hostile != 0 && desk.Hostile == trackIds[i - Slots]), darkMark[i]);
        }
    }

    // Callsign strings are built only when the slot's kind/serial or the track id changes.
    private void MarkLabel(int i)
    {
        int key = i < Slots ? (ops.Slots[i].Loadout & 3) | (ops.Slots[i].Serial << 2) : trackIds[i - Slots];
        if (key == labelKey[i]) return;
        labelKey[i] = key;
        AvText.Set(labels[i], i < Slots ? SpaceProgression.SatName(ops.Slots[i].Kind, ops.Slots[i].Serial) : "TRK T" + key);
        labelWidth[i] = AvText.Width(labels[i]);
        iconLook[i] = 255; // the plate follows the label width
    }

    // ---- pointer: left-click selects, a drag from a satellite (icon or link line) onto an own pad re-homes it ----

    private void Pointer(DynamicMap map)
    {
        Vector2 mouse = Input.mousePosition;
        if (Input.GetMouseButtonDown(0))
        {
            bool claimed = MapControlRects.DragClaimed; // runs ProbeDrag once this frame if the map has not asked yet
            pressed = OverMap(map, mouse) && !PickerBusy() && desk != null;
            pressAt = mouse;
            dragging = false;
            dragSlot = pressed && claimed ? probeSlot : -1;
        }
        if (pressed && dragSlot >= 0 && !dragging && (mouse - pressAt).sqrMagnitude >= DragPx * DragPx) dragging = true;
        if (dragging) DrawDrag(mouse);
        if (!Input.GetMouseButtonUp(0) || !pressed) return;
        pressed = false;
        bool wasDrag = dragging;
        int slot = dragSlot;
        dragging = false; dragSlot = -1;
        if (wasDrag) ClearDrag();
        if (PickerBusy() || desk == null || !OverMap(map, mouse) || !Local(mouse, out Vector2 local)) return;
        if (wasDrag)
        {
            int pad = desk.Active ? HitPad(local) : -1;
            if (DropOk(slot, pad)) desk.RehomeDrop?.Invoke(slot, pad);
            return;
        }
        if ((mouse - pressAt).sqrMagnitude >= DragPx * DragPx) return;     // a map pan, not a click
        float reach = ClickPx / scaleNow, best = reach * reach;
        int hit = -1;
        for (int i = 0; i < Marks; i++)
        {
            if (!markShown[i]) continue;
            float d = Sq(markX[i] - local.x, markY[i] - local.y);
            if (d < best) { best = d; hit = i; }
        }
        int padHit = active ? HitPad(local) : -1;
        if (padHit >= 0 && Sq(padMx[padHit] - local.x, padMy[padHit] - local.y) < best) { desk.FocusPad?.Invoke(padHit); return; }
        if (hit < 0) return;
        if (hit < Slots) desk.FocusSlot?.Invoke(hit);
        else desk.FocusHostile?.Invoke(trackIds[hit - Slots]);
    }

    private static bool PickerBusy() => MapPicker.IsBusy;

    // MapControlRects.DragProbe: at left press, claim the drag when it starts on an own satellite or its link line, so
    // the map does not pan or box-select under the re-home drag. Uses last frame's marker positions.
    private bool ProbeDrag(Vector2 mouse)
    {
        probeSlot = -1;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (desk == null || !desk.Active || root == null || !root.gameObject.activeInHierarchy || map == null ||
            !OverMap(map, mouse) || PickerBusy() || !Local(mouse, out Vector2 at)) return false;
        int slot = HitSatellite(at, links: true);
        if (slot < 0 || (alive & (1 << slot)) == 0) return false;
        probeSlot = slot;
        return true;
    }

    // A re-home drop needs another live pad with room (the host no-ops on the home pad and refuses a full one).
    private bool DropOk(int slot, int pad) =>
        slot >= 0 && pad >= 0 && pad != SpaceFleet.Home(slot) && (alive & (1 << slot)) != 0 &&
        (padsLive & (1 << pad)) != 0 &&
        SpaceMarks.Load(pad, alive | launching) < SpaceProgression.SatsForTier(Math.Max(1, (int)pads[pad].Tier), satsPerPad);

    private void EndDrag()
    {
        if (dragging) ClearDrag();
        pressed = dragging = false; dragSlot = -1;
    }

    private bool Local(Vector2 screen, out Vector2 local) =>
        RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, CameraOf(root), out local);

    private static float Sq(float x, float y) => x * x + y * y;

    /// <summary>Nearest own satellite whose icon (or, with links, link line) is under the pointer; -1 none.</summary>
    private int HitSatellite(Vector2 at, bool links)
    {
        float reach = ClickPx / scaleNow, best = reach;
        int hit = -1;
        for (int i = 0; i < Slots; i++)
        {
            if (!markShown[i]) continue;
            float d = Mathf.Sqrt(Sq(markX[i] - at.x, markY[i] - at.y));
            int home = SpaceFleet.Home(i);
            if (links && padShown[home] && LinkOf(i) != LinkStyle.None)
                d = Mathf.Min(d, SpaceMarks.SegmentDistance(at.x, at.y, markX[i], markY[i], padMx[home], padMy[home]));
            if (d < best) { best = d; hit = i; }
        }
        return hit;
    }

    private int HitPad(Vector2 at)
    {
        float reach = 1.5f * ClickPx / scaleNow, best = reach * reach;
        int hit = -1;
        for (int p = 0; p < Pads; p++)
        {
            if (!padShown[p]) continue;
            float d = Sq(padMx[p] - at.x, padMy[p] - at.y);
            if (d < best) { best = d; hit = p; }
        }
        return hit;
    }

    private LinkStyle LinkOf(int slot) =>
        ops == null || (alive & (1 << slot)) == 0 ? LinkStyle.None : SpaceMarks.Link(darkMark[slot], ops.Slots[slot].DarkAt, ops.Slots[slot].HandoverUntil, now);

    private void DrawDrag(Vector2 mouse)
    {
        AvQuadBuffer b = drag.Buffer;
        b.Clear();
        if (Local(mouse, out Vector2 at) && dragSlot >= 0 && markShown[dragSlot])
        {
            float px = 1f / scaleNow;
            int pad = HitPad(at);
            bool ok = DropOk(dragSlot, pad);
            Rgba ink = (ok ? RoomInk.PadRing : RoomInk.Telemetry).ToRgba();
            if (ok) AvStrokes.Ring(b, padMx[pad], padMy[pad], 16f * px, 20, 2f * px, ink); // ring first: the target cue is never cut
            Dashed(b, markX[dragSlot], markY[dragSlot], at.x, at.y, 6f * px, 4f * px, 1.6f * px, ink);
        }
        drag.Commit();
    }

    private void ClearDrag()
    {
        if (drag == null) return;
        drag.Buffer.Clear();
        drag.Commit();
    }

    private static bool Project(float x, float z, float factor, bool projected, out float mapX, out float mapY)
    {
        if (projected) return CommandOverlayState.MapProjection.TryProject(x, z, out mapX, out mapY);
        mapX = x * factor;
        mapY = z * factor;
        return float.IsFinite(mapX) && float.IsFinite(mapY);
    }
}

internal sealed partial class SpaceMapLayer
{
    private const float PlotInset = 12f, LegendBottom = 44f, LegendCell = 81f, LegendRow = 18f;
    private static readonly string[] LegendNames = { "OWN", "PAD", "HOSTILE", "TRACK", "FOOTPRINT", "ASAT", "CORRIDOR" };

    private RectTransform plot, plotHead, plotLegend, plotPick, quickBar;
    private AvVector plotEdge, plotSwatches;
    private TMP_Text plotTitle, plotMode, plotDetail, plotInstruction, quickLabel;
    private readonly TMP_Text[] plotKeys = new TMP_Text[LegendNames.Length];
    private readonly AvControl[] quickBtns = new AvControl[3];
    private readonly System.Action[] quickActs = new System.Action[3];
    private bool quickRegistered;
    private Vector2 plotBounds, plotTheatre;
    private (int Slot, int Pad, int Track, int Serial) plotFocus = (-2, -2, -1, -1);

    private void DrawPlot(DynamicMap map, bool relief)
    {
        RectTransform viewport = map.mapBackground != null ? map.mapBackground.rectTransform : null;
        if (!active || viewport == null || viewport.rect.width < 144f || viewport.rect.height < 116f)
        {
            HidePlot();
            return;
        }
        if (plot == null) BuildPlot(viewport);
        if (plot.parent != viewport) plot.SetParent(viewport, false);
        if (!plot.gameObject.activeSelf) plot.gameObject.SetActive(true);
        Vector2 bounds = viewport.rect.size;
        if (plotBounds != bounds) LayoutPlot(bounds);

        AvText.Set(plotMode, relief ? "RELIEF" : "PLAN");
        UpdatePlotDetail();
        UpdateQuickBar(bounds);
        string instruction = desk.Banner ?? "";
        bool picking = instruction.Length > 0;
        if (plotPick.gameObject.activeSelf != picking) plotPick.gameObject.SetActive(picking);
        if (picking) AvText.Set(plotInstruction, instruction);
    }

    private void BuildPlot(RectTransform viewport)
    {
        plot = AvLay.Child(viewport, "Orbital plot chrome");
        AvLay.Fill(plot);
        CanvasGroup group = plot.gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        plotEdge = AvVector.Create(plot, "Chart border", 64);

        plotHead = PlotPanel("Plot heading", PlotRule);
        plotTitle = PlotLabel(plotHead, "ORBITAL PLOT", AvTextRole.Title, PlotText);
        plotTitle.overflowMode = TextOverflowModes.Overflow;
        plotMode = PlotLabel(plotHead, "", AvTextRole.DataSmall, FocusInk, TextAlignmentOptions.MidlineRight);
        plotDetail = PlotLabel(plotHead, "", AvTextRole.DataSmall, MutedInk);
        AvText.Fit(plotDetail, false);

        plotLegend = PlotPanel("Plot key", PlotRule);
        plotSwatches = AvVector.Create(plotLegend, "Symbols", 80);
        for (int i = 0; i < LegendNames.Length; i++)
            plotKeys[i] = PlotLabel(plotLegend, LegendNames[i], AvTextRole.Micro, PlotText);

        plotPick = PlotPanel("Map pick", FocusInk);
        plotInstruction = PlotLabel(plotPick, "", AvTextRole.DataStrong, FocusInk);
        AvText.Fit(plotInstruction, false);
        plotPick.gameObject.SetActive(false);

        quickBar = PlotPanel("Quick action bar", FocusInk);
        CanvasGroup qg = quickBar.gameObject.AddComponent<CanvasGroup>();
        qg.ignoreParentGroups = true;
        qg.interactable = true;
        qg.blocksRaycasts = true;
        quickLabel = PlotLabel(quickBar, "", AvTextRole.DataSmall, FocusInk);
        for (int i = 0; i < quickBtns.Length; i++)
        {
            int idx = i;
            quickBtns[i] = AvControl.Make(quickBar, new AvControl.Spec("", () => quickActs[idx]?.Invoke(), AvButtonStyle.Default));
            quickBtns[i].Accent = FocusInk;
            quickBtns[i].SingleLine();
        }
        quickBar.gameObject.SetActive(false);
        quickRegistered = false;

        plotBounds = Vector2.zero;
        plotTheatre = Vector2.zero;
        plotFocus = (-2, -2, -1, -1);
    }

    private RectTransform PlotPanel(string name, Color edge)
    {
        RectTransform panel = AvLay.Child(plot, name);
        AvFrame frame = AvFrame.Add(panel, "Plate", AvChamfer.All(0f));
        AvLay.Fill(frame.rectTransform);
        frame.Bracket = 7f;
        frame.BracketColor = edge;
        frame.Paint(PlotPlate, edge.WithAlpha(0.7f));
        return panel;
    }

    private static TMP_Text PlotLabel(RectTransform parent, string value, AvTextRole role, Color color,
        TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
    {
        TMP_Text label = AvText.Make(parent, value.Length > 0 ? value : "Readout", role, value, align);
        label.raycastTarget = false;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.color = color;
        return label;
    }

    private void LayoutPlot(Vector2 bounds)
    {
        plotBounds = bounds;
        float available = bounds.x - PlotInset * 2f;
        float headerWidth = Mathf.Min(available, 218f);
        AvLay.Place(plotHead, PlotInset, PlotInset, headerWidth, 54f);
        AvText.Set(plotTitle, headerWidth < 174f ? "PLOT" : "ORBITAL PLOT");
        AvLay.Place(plotTitle, 11f, 3f, headerWidth - 65f, 26f);
        AvLay.Place(plotMode, headerWidth - 63f, 3f, 52f, 26f);
        AvLay.Place(plotDetail, 11f, 28f, headerWidth - 22f, 22f);

        float pickWidth = Mathf.Min(available, 530f);
        AvLay.Place(plotPick, PlotInset, PlotInset + 60f, pickWidth, 32f);
        AvLay.Place(plotInstruction, 10f, 3f, pickWidth - 20f, 26f);

        int columns = Mathf.Clamp(Mathf.FloorToInt((available - 14f) / LegendCell), 1, 2);
        int rows = (LegendNames.Length + columns - 1) / columns;
        float legendHeight = rows * LegendRow + 8f;
        plotLegend.gameObject.SetActive(legendHeight + 110f + LegendBottom < bounds.y);
        AvLay.Place(plotLegend, PlotInset, bounds.y - LegendBottom - legendHeight, columns * LegendCell + 14f, legendHeight);
        AvQuadBuffer keys = plotSwatches.Buffer;
        keys.Clear();
        for (int i = 0; i < LegendNames.Length; i++)
        {
            float x = 9f + i % columns * LegendCell, y = 4f + i / columns * LegendRow;
            AvLay.Place(plotKeys[i], x + 17f, y, LegendCell - 19f, LegendRow);
            LegendSymbol(keys, i, x + 7f, legendHeight - y - LegendRow * 0.5f);
        }
        plotSwatches.Commit();

        AvQuadBuffer edge = plotEdge.Buffer;
        edge.Clear();
        AvStrokes.Bracket(edge, 5f, 5f, bounds.x - 10f, bounds.y - 10f, 22f, 1.2f, FocusInk.ToRgba().WithAlpha(0.65f));
        for (int i = 1; i < 10; i++)
        {
            float x = i * bounds.x / 10f, y = i * bounds.y / 10f;
            float tick = i == 5 ? 7f : 4f;
            Rgba ink = PlotRule.ToRgba().WithAlpha(i == 5 ? 0.9f : 0.52f);
            AvStrokes.Line(edge, x, bounds.y - 5f, x, bounds.y - 5f - tick, 1f, ink);
            AvStrokes.Line(edge, x, 5f, x, 5f + tick, 1f, ink);
            AvStrokes.Line(edge, 5f, y, 5f + tick, y, 1f, ink);
            AvStrokes.Line(edge, bounds.x - 5f, y, bounds.x - 5f - tick, y, 1f, ink);
        }
        plotEdge.Commit();
    }

    private static void LegendSymbol(AvQuadBuffer b, int i, float x, float y)
    {
        Rgba ally = Own.ToRgba(), foe = Foe.ToRgba();
        switch (i)
        {
            case 0:
                AvStrokes.Bracket(b, x - 4f, y - 4f, 8f, 8f, 4f, 1.2f, ally);
                AvStrokes.Line(b, x - 7f, y, x + 7f, y, 1f, ally);
                break;
            case 1: AvStrokes.Chevron(b, x, y, 5f, 90f, 1.4f, ally); break;
            case 2: AvStrokes.Diamond(b, x, y, 5f, 1.3f, foe); break;
            case 3: AvStrokes.DashedLine(b, x - 6f, y, x + 6f, y, 3f, 2f, 1.4f, FocusInk.ToRgba()); break;
            case 4: AvStrokes.Ring(b, x, y, 5f, 12, 1.2f, ally); break;
            case 5:
                AvStrokes.Line(b, x - 4f, y - 4f, x + 4f, y + 4f, 1.4f, foe);
                AvStrokes.Line(b, x - 4f, y + 4f, x + 4f, y - 4f, 1.4f, foe);
                break;
            case 6: AvStrokes.DashedRing(b, x, y, 5f, 6, 0.5f, 1.3f, CorridorInk.ToRgba()); break;
        }
    }

    private void UpdatePlotDetail()
    {
        int slot = desk.Slot;
        bool ownFocus = slot >= 0 && slot < Slots && present[slot];
        OpsSlotRow row = ownFocus ? ops.Slots[slot] : default;
        var selection = (ownFocus ? slot : -1, desk.Pad, desk.Hostile, ownFocus ? (row.Serial << 2) | (int)row.Kind : -1);
        var theatre = new Vector2(width, height);
        if (plotFocus == selection && plotTheatre == theatre) return;
        plotFocus = selection;
        plotTheatre = theatre;
        string scale = (width / 1000f).ToString("0", CultureInfo.InvariantCulture) + " × " +
            (height / 1000f).ToString("0", CultureInfo.InvariantCulture) + " KM";
        string focus = ownFocus ? SpaceProgression.SatName(row.Kind, row.Serial) : desk.Hostile != 0 ? "TRK T" + desk.Hostile :
            desk.Pad >= 0 ? SpaceProgression.PadName(desk.Pad) : "THEATRE";
        AvText.Set(plotDetail, focus + "  /  " + scale);
    }

    private void UpdateQuickBar(Vector2 bounds)
    {
        if (quickBar == null || desk == null || !active || ops == null || bounds.x < 520f)
        {
            SetQuickShown(false);
            return;
        }
        string head = "";
        int n = 0;
        int slot = desk.Slot;
        if (slot >= 0 && slot < Slots && present[slot])
        {
            OpsSlotRow row = ops.Slots[slot];
            head = SpaceProgression.SatName(row.Kind, row.Serial);
            bool ready = !darkMark[slot] && row.BusyUntil <= now && row.RechargeEnd <= now;
            if (row.Kind == BirdKind.Radar)
            {
                SetQuickBtn(n++, "RECON", AvButtonStyle.Primary, ready, () => desk.FireAbility?.Invoke(SupportActionId.Recon), "Arm RECON SWEEP (0 AP) on the map.");
                SetQuickBtn(n++, "OVERWATCH", AvButtonStyle.Default, ready, () => desk.FireAbility?.Invoke(SupportActionId.Overwatch), "Arm GMTI OVERWATCH (0 AP) on the map.");
                SetQuickBtn(n++, "PIP FEED", AvButtonStyle.Default, true, () => desk.OpenPip?.Invoke(slot), "Open compact PIP downlink for " + head + ".");
            }
            else if (row.Kind == BirdKind.Optical)
            {
                SetQuickBtn(n++, "CAMERA", AvButtonStyle.Primary, ready, () => desk.FireAbility?.Invoke(SupportActionId.SatCamera), "Arm LIVE CAMERA (0 AP) on the map.");
                SetQuickBtn(n++, "PIP FEED", AvButtonStyle.Default, true, () => desk.OpenPip?.Invoke(slot), "Open compact PIP downlink for " + head + ".");
            }
            else
            {
                bool armedRounds = ready && row.Rounds > 0;
                SetQuickBtn(n++, "STARFALL", AvButtonStyle.Primary, armedRounds, () => desk.FireAbility?.Invoke(SupportActionId.Starfall), "Arm STARFALL salvo (0 AP) on the map.");
                SetQuickBtn(n++, "ORBITAL ROD", AvButtonStyle.Danger, armedRounds, () => desk.FireAbility?.Invoke(SupportActionId.Artillery), "Arm ORBITAL ROD strike (0 AP) on the map.");
            }
        }
        else if (desk.Pad >= 0 && desk.Pad < Pads && (padsLive & (1 << desk.Pad)) != 0)
        {
            OpsSiteRow padRow = pads[desk.Pad];
            int tier = Mathf.Clamp(padRow.Tier > 0 ? padRow.Tier : 1, 1, SpaceProgression.MaxPadTier);
            head = SpaceProgression.PadName(desk.Pad) + " · T" + tier;
            if (tier < SpaceProgression.MaxPadTier && !padRow.Upgrading)
                SetQuickBtn(n++, "UPGRADE T" + (tier + 1), AvButtonStyle.Primary, true, () => desk.UpgradePad?.Invoke(desk.Pad), "Upgrade " + SpaceProgression.PadName(desk.Pad) + " to Tier " + (tier + 1) + ".");
            SetQuickBtn(n++, "LAUNCH ->", AvButtonStyle.Default, true, () => desk.OpenLaunchFromPad?.Invoke(desk.Pad), "Open 2 · LAUNCH on " + SpaceProgression.PadName(desk.Pad) + ".");
        }
        else if (desk.Hostile > 0)
        {
            head = "TRK T" + desk.Hostile;
            SetQuickBtn(n++, "LAUNCH ASAT", AvButtonStyle.Danger, true, () => desk.InterceptTrack?.Invoke(desk.Hostile), "Stage a pad-launched ASAT interceptor for T" + desk.Hostile + ".");
        }

        if (n == 0)
        {
            SetQuickShown(false);
            return;
        }
        SetQuickShown(true);
        for (int i = n; i < quickBtns.Length; i++) quickBtns[i].Rect.gameObject.SetActive(false);

        AvText.Set(quickLabel, head);
        float labelW = Mathf.Clamp(AvText.Width(quickLabel) + 12f, 64f, 128f);
        float btnW = 98f, gap = 6f;
        float totalW = Mathf.Min(bounds.x - PlotInset * 2f - 230f, 12f + labelW + n * (btnW + gap));
        float barX = Mathf.Max(PlotInset + 226f, (bounds.x - totalW) * 0.5f);
        AvLay.Place(quickBar, barX, PlotInset, totalW, 34f);
        AvLay.Place(quickLabel, 10f, 4f, labelW, 26f);
        float bx = 10f + labelW;
        float eachW = Mathf.Max(64f, (totalW - bx - 8f - (n - 1) * gap) / n);
        for (int i = 0; i < n; i++)
            AvLay.Place(quickBtns[i].Rect, bx + i * (eachW + gap), 4f, eachW, 26f);
    }

    private void SetQuickBtn(int index, string label, AvButtonStyle style, bool enabled, System.Action act, string help)
    {
        AvControl c = quickBtns[index];
        c.Rect.gameObject.SetActive(true);
        c.SetStyle(style);
        OpsKit.Label(c, label);
        OpsKit.Enable(c, enabled);
        c.Help = help;
        quickActs[index] = act;
    }

    private void SetQuickShown(bool show)
    {
        if (quickBar == null) return;
        if (quickBar.gameObject.activeSelf != show) quickBar.gameObject.SetActive(show);
        if (show && !quickRegistered) { MapControlRects.Register(quickBar); quickRegistered = true; }
        else if (!show && quickRegistered) { MapControlRects.Unregister(quickBar); quickRegistered = false; }
    }

    private void HidePlot()
    {
        SetQuickShown(false);
        if (plot != null && plot.gameObject.activeSelf) plot.gameObject.SetActive(false);
    }

    private void ResetPlot()
    {
        SetQuickShown(false);
        if (plot != null) Destroy(plot.gameObject);
        plot = plotHead = plotLegend = plotPick = quickBar = null;
        quickLabel = null;
        System.Array.Clear(quickBtns, 0, quickBtns.Length);
        System.Array.Clear(quickActs, 0, quickActs.Length);
        plotEdge = plotSwatches = null;
        plotTitle = plotMode = plotDetail = plotInstruction = null;
        System.Array.Clear(plotKeys, 0, plotKeys.Length);
    }
}
