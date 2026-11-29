using System;
using System.Collections.Generic;
using TMPro;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    // Satellites on the in-game map (relief and flat): own birds and hostile coarse tracks always; tracks, footprints,
    // uplink sites, collections, desk aim/preview and the downlink look only while the OPS SPACE tab is shown.
    [DefaultExecutionOrder(101)]
    internal sealed class SpaceMapLayer : MonoBehaviour, ISceneService
    {
        private const int Birds = 3, Marks = Birds * 2, RingPoints = 48, MaxSites = 8;
        private const float PullSeconds = 0.25f, ClickPx = 20f, DragPx = 6f;
        private readonly string[] hostileTags = { "", "", "" };

        private SupportManager manager;
        private SpaceFeedController feed;
        private SpaceDesk desk;
        private Func<bool> downlinkOpen;

        private RectTransform root;
        private AvVector overlay;
        private readonly RectTransform[] marks = new RectTransform[Marks];
        private readonly AvVector[] icons = new AvVector[Marks];
        private readonly TMP_Text[] labels = new TMP_Text[Marks];
        private readonly bool[] iconSelected = new bool[Marks];
        private readonly bool[] markShown = new bool[Marks];

        // pulled data
        private readonly GeoBird[] geo = new GeoBird[Marks];      // 0..2 own, 3..5 hostile
        private readonly bool[] present = new bool[Marks];
        private readonly int[] trackIds = new int[Birds];
        private readonly float[] siteX = new float[MaxSites], siteZ = new float[MaxSites];
        private readonly bool[] siteOwn = new bool[MaxSites], siteLive = new bool[MaxSites];
        private readonly OrbitCollection[] collections = new OrbitCollection[OrbitCollection.SensorCount];
        private int siteCount;
        private bool active, look;
        private float lookU, lookV, lookKm, lookAspect = 1f;
        private float now, nextPull, width = 1000f, height = 1000f;

        // rebuild keys
        private bool dirty = true;
        private float builtScale, builtFactor;
        private int builtRevision = int.MinValue;
        private bool builtProjected;

        private readonly float[] tx = new float[SpaceMarks.TrackSamples + 1], tz = new float[SpaceMarks.TrackSamples + 1];
        private readonly bool[] tLink = new bool[SpaceMarks.TrackSamples + 1];
        private readonly float[] rx = new float[RingPoints], rz = new float[RingPoints];

        private bool pressed;
        private Vector2 pressAt;

        private static Color Own => RoomInk.Ice;
        private static Color Foe => AvInk.Hostile;

#if !PUBLIC_RELEASE
        internal SpaceDesk Desk => desk;
        internal int ShownMarks { get { int n = 0; for (int i = 0; i < Marks; i++) if (markShown[i]) n++; return n; } }
        internal bool RootShown => root != null && root.gameObject.activeInHierarchy;
#endif

        public void Configure(SupportManager manager, SpaceFeedController feed, SpaceDesk desk, Func<bool> downlinkOpen)
        {
            this.manager = manager; this.feed = feed; this.desk = desk; this.downlinkOpen = downlinkOpen;
            dirty = true;
        }

        public void ResetForScene()
        {
            if (root != null) Destroy(root.gameObject);
            root = null; overlay = null;
            Array.Clear(marks, 0, Marks); Array.Clear(icons, 0, Marks); Array.Clear(labels, 0, Marks);
            Array.Clear(present, 0, Marks); Array.Clear(markShown, 0, Marks);
            for (int i = 0; i < Birds; i++) trackIds[i] = 0;
            siteCount = 0; nextPull = 0f; dirty = true; pressed = false;
        }

        private void OnDestroy() => ResetForScene();

        private void LateUpdate()
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (manager == null || map == null || map.mapImage == null || !DynamicMap.mapMaximized || !Live())
            {
                if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
                pressed = false;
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
            if (!float.IsFinite(factor) || factor <= 0f || !float.IsFinite(scale) || scale < .001f) { root.gameObject.SetActive(false); return; }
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
            Clicks(map);
        }

        // The click must land on the visible map viewport and not on a floating window (downlink pop-up) over it.
        private static bool OverMap(DynamicMap map, Vector2 p)
        {
            RectTransform bg = map.mapBackground != null ? map.mapBackground.rectTransform : null;
            if (bg == null || MapControlRects.Contains(p) || GameplayUI.GameIsPaused || !Application.isFocused) return false;
            Canvas c = bg.GetComponentInParent<Canvas>();
            Camera cam = c != null && c.renderMode != RenderMode.ScreenSpaceOverlay ? c.worldCamera : null;
            return RectTransformUtility.RectangleContainsScreenPoint(bg, p, cam);
        }

        private bool Live() => manager.OpsMirror.Known && manager.OpsMirror.State.Active &&
            GameManager.GetLocalPlayer(out Player player) && player != null && player.HQ != null;

        private void Pull()
        {
            now = SupportManager.MissionNow();
            MapFrame frame = FrontController.Frame();
            width = frame.W; height = frame.H;
            OpsStateData ops = manager.OpsMirror.State;
            FactionHQ hq = GameManager.GetLocalPlayer(out Player player) && player != null ? player.HQ : null;
            for (int k = 0; k < Birds; k++)
            {
                bool lost = (ops.BirdsDown(now) & ops.BirdsLaunched & (1 << k)) != 0;
                present[k] = !lost && hq != null && manager.HasSpaceBird(hq, (BirdKind)k);
                geo[k] = ops.KindGeo((BirdKind)k, now);
                int foe = ops.EnemyKindSlot((BirdKind)k);
                int id = foe < 0 ? 0 : ops.EnemyTrackIds[foe];
                present[Birds + k] = id > 0;
                geo[Birds + k] = foe < 0 ? default : ops.Geo[OpsWire.SlotCount + foe];
                if (id != trackIds[k]) { trackIds[k] = id; hostileTags[k] = id > 0 ? "T" + id : ""; }
            }
            active = desk != null && desk.Active;
            siteCount = 0;
            if (active)
            {
                IReadOnlyList<OpsSiteRow> own = manager.OpsMirror.Sites;
                for (int i = 0; i < own.Count && siteCount < MaxSites; i++)
                {
                    if (own[i].State == SiteState.Building) continue; // not placed yet: the row carries no position
                    siteX[siteCount] = own[i].X; siteZ[siteCount] = own[i].Z; siteOwn[siteCount] = true; siteLive[siteCount] = own[i].State == SiteState.Up || own[i].State == SiteState.Damaged; siteCount++;
                }
                List<CyberNodeRow> foe = manager.CyberMirror.Known ? manager.CyberMirror.State.Nodes : null;
                for (int i = 0; foe != null && i < foe.Count && siteCount < MaxSites; i++)
                {
                    if (foe[i].Kind != NodeKind.Uplink) continue;
                    siteX[siteCount] = foe[i].X; siteZ[siteCount] = foe[i].Z; siteOwn[siteCount] = false; siteLive[siteCount] = true; siteCount++;
                }
                for (int k = 0; k < collections.Length; k++) { int s = ops.KindSlot((BirdKind)k, now); collections[k] = s < 0 ? default : ops.Slots[s].Pass; }
            }
            SpaceFeedView fv = feed != null ? feed.View : null;
            look = active && downlinkOpen != null && downlinkOpen() && fv != null && fv.HasLook;
            if (look) { lookU = fv.LookU; lookV = fv.LookV; lookKm = fv.LookKm; lookAspect = Mathf.Max(0.1f, fv.ImageAspect); }
            dirty = true;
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
            overlay = AvVector.Create(root, "Space tracks", 2048);
            for (int i = 0; i < Marks; i++)
            {
                RectTransform m = AvLay.Child(root, i < Birds ? "Bird " + i : "Hostile " + (i - Birds));
                m.anchorMin = m.anchorMax = m.pivot = new Vector2(.5f, .5f);
                m.sizeDelta = Vector2.zero;
                icons[i] = AvVector.Create(m, "Icon", 64);
                TMP_Text label = AvText.Make(m, "Callsign", AvTextRole.DataSmall, i < Birds ? FrontViews.BirdCallsign(i) : "", TextAlignmentOptions.Top);
                label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(.5f, .5f);
                label.rectTransform.pivot = new Vector2(.5f, 1f);
                label.rectTransform.sizeDelta = new Vector2(120f, 18f);
                label.rectTransform.anchoredPosition = new Vector2(0f, -12f);
                label.color = i < Birds ? Own : Foe;
                label.raycastTarget = false;
                labels[i] = label;
                marks[i] = m;
                iconSelected[i] = true;     // forces the first icon draw
                DrawIcon(i, false);
                m.gameObject.SetActive(false);
            }
        }

        private void DrawIcon(int i, bool selected)
        {
            if (iconSelected[i] == selected && icons[i].Buffer.Count > 0) return;
            iconSelected[i] = selected;
            AvQuadBuffer b = icons[i].Buffer;
            b.Clear();
            Rgba ink = (i < Birds ? Own : Foe).ToRgba();
            if (i < Birds) { AvStrokes.Ring(b, 0f, 0f, 6f, 16, 1.6f, ink); AvStrokes.Fill(b, -2f, -2f, 4f, 4f, ink); }
            else AvStrokes.Diamond(b, 0f, 0f, 7f, 1.6f, ink);
            if (selected) AvStrokes.Bracket(b, -12f, -12f, 24f, 24f, 5f, 1.4f, ink);
            icons[i].Commit();
        }

        private void PlaceMarks(float factor, float scale, IMapProjection projection)
        {
            float inverse = 1f / scale, live = SupportManager.MissionNow();
            for (int i = 0; i < Marks; i++)
            {
                bool show = present[i];
                float x = 0f, z = 0f, mx = 0f, my = 0f;
                if (show && i < Birds) show = SpaceMarks.SubPoint(geo[i], live, width, height, out x, out z);
                else if (show) { geo[i].Project(now, out float u, out float v); x = SpaceMarks.X(u, width); z = SpaceMarks.Z(v, height); }
                show = show && Project(x, z, factor, projection, out mx, out my);
                if (show != markShown[i]) { markShown[i] = show; marks[i].gameObject.SetActive(show); }
                if (!show) continue;
                marks[i].anchoredPosition = new Vector2(mx, my);
                marks[i].localScale = new Vector3(inverse, inverse, 1f);
                if (i >= Birds) AvText.Set(labels[i], hostileTags[i - Birds]);
                DrawIcon(i, desk != null && (i < Birds ? desk.Bird == i : desk.Hostile != 0 && desk.Hostile == trackIds[i - Birds]));
            }
        }

        private void DrawOverlay(float factor, float scale, IMapProjection projection)
        {
            AvQuadBuffer b = overlay.Buffer;
            b.Clear();
            if (active)
            {
                float px = 1f / scale;
                Rgba telemetry = RoomInk.Telemetry.ToRgba();
                for (int k = 0; k < Birds; k++)
                {
                    if (!present[k] || !geo[k].Orbital) continue;
                    bool selected = desk.Bird == k;
                    Rgba ink = Own.ToRgba();
                    int n = SpaceMarks.Track(geo[k], now, width, height, tx, tz, tLink);
                    float pmx = 0f, pmy = 0f;
                    bool prevOk = false;
                    for (int i = 0; i < n; i++)
                    {
                        bool ok = Project(tx[i], tz[i], factor, projection, out float mx, out float my);
                        if (ok && prevOk && tLink[i])
                            AvStrokes.Line(b, pmx, pmy, mx, my, (selected ? 2f : 1.1f) * px,
                                ink.WithAlpha(i <= SpaceMarks.PastSamples ? 0.23f : selected ? 0.82f : 0.4f));
                        pmx = mx; pmy = my; prevOk = ok;
                    }
                    if (SpaceMarks.SubPoint(geo[k], now, width, height, out float sx, out float sz))
                    {
                        SpaceMarks.Ring(sx, sz, (BirdKind)k, geo[k].Bus, width, rx, rz);
                        PolyRing(b, factor, projection, 1.2f * px, ink.WithAlpha(selected ? 0.7f : 0.35f));
                    }
                }
                for (int i = 0; i < siteCount; i++)
                {
                    if (!Project(siteX[i], siteZ[i], factor, projection, out float mx, out float my)) continue;
                    Rgba ink = (siteOwn[i] ? Own : Foe).ToRgba().WithAlpha(siteLive[i] ? 1f : 0.4f);
                    AvStrokes.Bracket(b, mx - 7f * px, my - 7f * px, 14f * px, 14f * px, 4f * px, 1.5f * px, ink);
                    AvStrokes.Cross(b, mx, my, 3f * px, 1.2f * px, ink);
                }
                for (int k = 0; k < collections.Length; k++)
                {
                    OrbitCollection c = collections[k];
                    if (c.Status != OrbitCollection.Queued || c.At < now) continue;
                    if (Project(SpaceMarks.X(c.U, width), SpaceMarks.Z(c.V, height), factor, projection, out float mx, out float my))
                        AvStrokes.Diamond(b, mx, my, 7f * px, 1.6f * px, telemetry);
                }
                if (desk.HasAim && Project(SpaceMarks.X(desk.AimU, width), SpaceMarks.Z(desk.AimV, height), factor, projection, out float ax, out float ay))
                {
                    AvStrokes.DashedRing(b, ax, ay, 14f * px, 12, 0.6f, 1.6f * px, telemetry);
                    AvStrokes.Cross(b, ax, ay, 4f * px, 1.2f * px, telemetry);
                }
                if (desk.HasPreview && Project(SpaceMarks.X(desk.PreviewU, width), SpaceMarks.Z(desk.PreviewV, height), factor, projection, out float qx, out float qy))
                {
                    AvStrokes.Ring(b, qx, qy, 9f * px, 20, 1.6f * px, telemetry);
                    AvStrokes.Cross(b, qx, qy, 13f * px, 1f * px, telemetry);
                }
                if (desk.HasLaunch && Project(SpaceMarks.X(desk.LaunchU, width), SpaceMarks.Z(desk.LaunchV, height), factor, projection, out float lx, out float ly))
                {
                    AvStrokes.Diamond(b, lx, ly, 11f * px, 1.6f * px, telemetry);
                    AvStrokes.Cross(b, lx, ly, 6f * px, 1f * px, telemetry);
                }
                if (look) DrawLook(b, factor, projection, px, telemetry);
            }
            overlay.Commit();
        }

        private void DrawLook(AvQuadBuffer b, float factor, IMapProjection projection, float px, Rgba ink)
        {
            float cx = SpaceMarks.X(lookU, width), cz = SpaceMarks.Z(lookV, height);
            float hw = lookKm * 500f, hh = lookKm * 500f / lookAspect;
            rx[0] = cx - hw; rz[0] = cz - hh; rx[1] = cx + hw; rz[1] = cz - hh;
            rx[2] = cx + hw; rz[2] = cz + hh; rx[3] = cx - hw; rz[3] = cz + hh;
            float lx = 0f, ly = 0f;
            for (int i = 0; i <= 4; i++)
            {
                if (!Project(rx[i % 4], rz[i % 4], factor, projection, out float mx, out float my)) return;
                if (i > 0) AvStrokes.Line(b, lx, ly, mx, my, 1.8f * px, ink);
                lx = mx; ly = my;
            }
            if (Project(cx, cz, factor, projection, out float ox, out float oy)) AvStrokes.Cross(b, ox, oy, 4f * px, 1f * px, ink.WithAlpha(0.6f));
        }

        private void PolyRing(AvQuadBuffer b, float factor, IMapProjection projection, float w, Rgba ink)
        {
            float fx = 0f, fy = 0f, lx = 0f, ly = 0f;
            bool first = false, last = false;
            for (int i = 0; i < RingPoints; i++)
            {
                bool ok = Project(rx[i], rz[i], factor, projection, out float mx, out float my);
                if (i == 0) { first = ok; fx = mx; fy = my; }
                else if (ok && last) AvStrokes.Line(b, lx, ly, mx, my, w, ink);
                lx = mx; ly = my; last = ok;
            }
            if (first && last) AvStrokes.Line(b, lx, ly, fx, fy, w, ink);
        }

        private void Clicks(DynamicMap map)
        {
            if (Input.GetMouseButtonDown(0)) { pressed = OverMap(map, Input.mousePosition); pressAt = Input.mousePosition; }
            if (!Input.GetMouseButtonUp(0) || !pressed) return;
            pressed = false;
            Vector2 mouse = Input.mousePosition;
            if ((mouse - pressAt).sqrMagnitude >= DragPx * DragPx || MapPicker.IsBusy || desk == null || !OverMap(map, mouse)) return;
            int best = -1;
            float bestSq = ClickPx * ClickPx;
            for (int i = 0; i < Marks; i++)
            {
                if (!markShown[i]) continue;
                float d = ((Vector2)marks[i].position - mouse).sqrMagnitude;
                if (d < bestSq) { bestSq = d; best = i; }
            }
            if (best < 0) return;
            if (best < Birds) desk.FocusBird?.Invoke(best);
            else desk.FocusHostile?.Invoke(trackIds[best - Birds]);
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
