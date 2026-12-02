using System;
using System.Collections.Generic;
using TMPro;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    // The SPACE front on the in-game map (relief and flat). Own satellites and hostile sectors always; while the OPS SPACE tab
    // is shown (desk.Active) also, bottom to top: pad ring, own pads, enemy pads, link lines, ghosts, tracks + footprints,
    // aims, hostile sectors, ASAT marks and the downlink look (SpaceMapDraw.cs). The pick banner rides the map's top edge.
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

        private RectTransform banner, legend;
        private AvVector bannerPlate, legendPlate;
        private TMP_Text bannerText, legendText;
        private string bannerShown = "";

        // pulled data
        private OpsStateData ops;
        private readonly GeoBird[] geo = new GeoBird[Marks];      // 0..8 own slots, 9..17 hostile sectors
        private readonly bool[] present = new bool[Marks], darkMark = new bool[Marks];
        private readonly int[] trackIds = new int[Slots];
        private int alive, dark, launching;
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

        private static Color Own => RoomInk.Ice;
        private static Color Foe => AvInk.Hostile;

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
            if (banner != null) Destroy(banner.gameObject);
            root = null; overlay = drag = fx = null; banner = null; bannerPlate = null; bannerText = null; bannerShown = "";
            Array.Clear(marks, 0, Marks); Array.Clear(icons, 0, Marks); Array.Clear(labels, 0, Marks); Array.Clear(notes, 0, notes.Length);
            Array.Clear(present, 0, Marks); Array.Clear(markShown, 0, Marks); Array.Clear(trackIds, 0, Slots);
            Array.Clear(padRow, 0, Pads); Array.Clear(padShown, 0, Pads);
            ClearLabels();
            ops = null; enemyPadCount = baseCount = ghostCount = 0; alive = dark = launching = 0;
            nextPull = 0f; dirty = true; pressed = dragging = false; dragSlot = -1;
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
                if (banner != null && banner.gameObject.activeSelf) banner.gameObject.SetActive(false);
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
            if (!float.IsFinite(factor) || factor <= 0f || !float.IsFinite(scale) || scale < .001f) { root.gameObject.SetActive(false); EndDrag(); return; }
            scaleNow = scale;
            IMapProjection projection = ModuleServices.TryGet(out IMapProjection p) && p.IsActive ? p : null;

            if (Time.unscaledTime >= nextPull) { nextPull = Time.unscaledTime + PullSeconds; Pull(); }
            int revision = projection != null ? projection.Revision : 0;
            if (dirty || factor != builtFactor || revision != builtRevision || (projection != null) != builtProjected ||
                Mathf.Abs(scale - builtScale) > builtScale * 0.02f)
            {
                dirty = false; builtFactor = factor; builtRevision = revision; builtProjected = projection != null; builtScale = scale;
                DrawOverlay(factor, scale, projection);
            }
            PlaceMarks(factor, scale, projection);
            DrawFx(factor, scale, projection);
            Banner(map);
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
            ring = desk != null && SpaceMarks.ShowPadRing(desk.Pick == SpacePick.Pad, padsPresent, padsLive, padsBuilding, alive | launching);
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
                catch (Exception) { }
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
                labels[i].rectTransform.anchoredPosition = new Vector2(0f, -16f);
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
            Rgba ink = (unlit ? RoomInk.DarkSat : i < Slots ? RoomInk.ForKind((BirdKind)kind) : Foe).ToRgba();
            float w = Mathf.Max(24f, labelWidth[i] + 10f);
            // callsign plate under the label: dark slab, accent bar on the left
            AvStrokes.Fill(b, -w * 0.5f, -30f, w, 14f, RoomInk.Plate.ToRgba().WithAlpha(0.72f));
            AvStrokes.Fill(b, -w * 0.5f, -30f, 2f, 14f, ink);
            if (i < Slots) Satellite(b, (BirdKind)kind, unlit, ink, 1.4f);
            else
            {
                AvStrokes.Diamond(b, 0f, 0f, 8f, 1.8f, ink);
                AvStrokes.Line(b, -18f, 0f, -8f, 0f, 1.4f, ink.WithAlpha(0.7f));
                AvStrokes.Line(b, 8f, 0f, 18f, 0f, 1.4f, ink.WithAlpha(0.7f));
            }
            if (selected) AvStrokes.Bracket(b, -23f, -13f, 46f, 26f, 6f, 1.6f, ink);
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

        private void PlaceMarks(float factor, float scale, IMapProjection projection)
        {
            float inverse = 1f / scale, live = SupportManager.MissionNow();
            for (int i = 0; i < Marks; i++)
            {
                bool show = present[i];
                float x = 0f, z = 0f, mx = 0f, my = 0f;
                if (show && i < Slots) show = SpaceMarks.SubPoint(geo[i], live, width, height, out x, out z);
                else if (show) { geo[i].Project(now, out float u, out float v); x = SpaceMarks.X(u, width); z = SpaceMarks.Z(v, height); }
                show = show && Project(x, z, factor, projection, out mx, out my);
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

        private void Banner(DynamicMap map)
        {
            Legend(map);
            string text = desk != null && desk.Active ? desk.Banner ?? "" : "";
            RectTransform viewport = map.mapBackground != null ? map.mapBackground.rectTransform : null;
            if (text.Length == 0 || viewport == null)
            {
                if (banner != null && banner.gameObject.activeSelf) banner.gameObject.SetActive(false);
                return;
            }
            if (banner == null)
            {
                var go = new GameObject("Boscali Space Pick Banner", typeof(RectTransform));
                banner = (RectTransform)go.transform;
                CanvasGroup group = go.AddComponent<CanvasGroup>();
                group.blocksRaycasts = false;
                group.interactable = false;
                bannerPlate = AvVector.Create(banner, "Plate", 8);
                bannerText = AvText.Make(banner, "Text", AvTextRole.Label, "", TextAlignmentOptions.Center);
                bannerText.rectTransform.anchorMin = bannerText.rectTransform.anchorMax = bannerText.rectTransform.pivot = new Vector2(.5f, .5f);
                bannerText.rectTransform.sizeDelta = new Vector2(640f, 24f);
                bannerText.color = RoomInk.Telemetry;
                bannerText.raycastTarget = false;
                bannerShown = "";
            }
            if (banner.parent != viewport)
            {
                banner.SetParent(viewport, false);
                banner.anchorMin = banner.anchorMax = banner.pivot = new Vector2(.5f, 1f);
                banner.anchoredPosition = new Vector2(0f, -10f);
                banner.sizeDelta = new Vector2(640f, 26f);
            }
            if (!banner.gameObject.activeSelf) banner.gameObject.SetActive(true);
            banner.SetAsLastSibling();
            if (string.Equals(text, bannerShown, StringComparison.Ordinal)) return;
            bannerShown = text;
            AvText.Set(bannerText, text);
            float w = Mathf.Min(640f, AvText.Width(bannerText) + 24f);
            AvQuadBuffer b = bannerPlate.Buffer;
            b.Clear();
            AvStrokes.Fill(b, -w * 0.5f, -13f, w, 26f, RoomInk.Plate.ToRgba());
            AvStrokes.Line(b, -w * 0.5f, -13f, w * 0.5f, -13f, 1.5f, RoomInk.Telemetry.ToRgba());
            bannerPlate.Commit();
        }

        private void Legend(DynamicMap map)
        {
            RectTransform viewport = map.mapBackground != null ? map.mapBackground.rectTransform : null;
            if (!active || viewport == null)
            {
                if (legend != null && legend.gameObject.activeSelf) legend.gameObject.SetActive(false);
                return;
            }
            if (legend == null)
            {
                var go = new GameObject("Boscali Space Legend", typeof(RectTransform));
                legend = (RectTransform)go.transform;
                CanvasGroup cg = go.AddComponent<CanvasGroup>();
                cg.blocksRaycasts = false;
                cg.interactable = false;
                legendPlate = AvVector.Create(legend, "Plate", 24);
                legendText = AvText.Make(legend, "Text", AvTextRole.Micro, "", TextAlignmentOptions.Left);
                legendText.rectTransform.anchorMin = legendText.rectTransform.anchorMax = new Vector2(0f, 0.5f);
                legendText.rectTransform.pivot = new Vector2(0f, 0.5f);
                legendText.rectTransform.anchoredPosition = new Vector2(10f, 0f);
                legendText.rectTransform.sizeDelta = new Vector2(360f, 18f);
                legendText.color = RoomInk.Engrave;
                legendText.raycastTarget = false;
                AvText.Set(legendText, "   OPT     RDR     KIN     ASAT     55KM CORRIDOR");
                AvQuadBuffer lb = legendPlate.Buffer;
                lb.Clear();
                AvStrokes.Fill(lb, 0f, -11f, 312f, 22f, RoomInk.TagPlate.ToRgba());
                AvStrokes.Line(lb, 0f, -11f, 312f, -11f, 1.2f, RoomInk.Bezel.ToRgba().WithAlpha(0.75f));
                AvStrokes.Line(lb, 0f, 11f, 312f, 11f, 0.8f, RoomInk.Bezel.ToRgba().WithAlpha(0.6f));
                AvStrokes.Fill(lb, 8f, -3f, 6f, 6f, RoomInk.OpticalInk.ToRgba());
                AvStrokes.Fill(lb, 54f, -3f, 6f, 6f, RoomInk.RadarInk.ToRgba());
                AvStrokes.Fill(lb, 102f, -3f, 6f, 6f, RoomInk.KineticInk.ToRgba());
                AvStrokes.Fill(lb, 148f, -3f, 6f, 6f, RoomInk.AsatInk.ToRgba());
                AvStrokes.Fill(lb, 198f, -3f, 6f, 6f, RoomInk.CorridorInk.ToRgba());
                legendPlate.Commit();
            }
            if (legend.parent != viewport)
            {
                legend.SetParent(viewport, false);
                legend.anchorMin = legend.anchorMax = legend.pivot = new Vector2(0f, 0f);
                legend.anchoredPosition = new Vector2(10f, 10f);
                legend.sizeDelta = new Vector2(312f, 22f);
            }
            if (!legend.gameObject.activeSelf) legend.gameObject.SetActive(true);
            legend.SetAsLastSibling();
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
            (padsLive & (1 << pad)) != 0 && SpaceMarks.Load(pad, alive | launching) < SpaceMarks.PerPad;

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

        private static bool Project(float x, float z, float factor, IMapProjection projection, out float mapX, out float mapY)
        {
            if (projection != null) return projection.TryProject(x, z, out mapX, out mapY);
            mapX = x * factor;
            mapY = z * factor;
            return float.IsFinite(mapX) && float.IsFinite(mapY);
        }
    }
}
