using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Theater.Visuals;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Shows the local pilot the LZ marker with range on the HUD, marker smoke on the ground, DROP NOW or OUT OF GLIDE calls,
/// and friendly paratroopers in the air on HUD and map.
/// </summary>
[DefaultExecutionOrder(1001)]
internal sealed class LandingZoneCue : MonoBehaviour, ISceneService
{
    private const float DisplaySeconds = 5f;
    private const float RemindSeconds = 15f;
    private const int MaxStickMarkers = 4;

    private struct StickCaptionCache
    {
        public int Count;
        public HaloPhase Phase;
        public int RangeStep;
        public bool Metric;
        public string Caption;
    }

    private float nextRead;
    private bool? haloIn, gliderIn;
    private float haloInsideAt, gliderInsideAt;
    private Aircraft seenAircraft;
    private float seenX, seenY, seenZ;
    private bool seen;
    private GlobalPosition landing;
    private readonly HudMarkerCanvas canvas = new HudMarkerCanvas();
    private GameObject smoke;
    private LandingZoneMarker hudMarker;
    private string hudCaption = "LZ";
    private int lastLzDistStep = int.MinValue;
    private bool lastLzMetric;
    private float lzRange;
    private readonly List<AirAssaultVisuals.HaloStickSnapshot> activeSticks = new List<AirAssaultVisuals.HaloStickSnapshot>(MaxStickMarkers);
    private readonly List<LandingZoneMarker> stickHudMarkers = new List<LandingZoneMarker>(MaxStickMarkers);
    private readonly StickCaptionCache[] stickHudCaptions = new StickCaptionCache[MaxStickMarkers];
    private readonly StickCaptionCache[] stickMapCaptions = new StickCaptionCache[MaxStickMarkers];
    private RectTransform stickMapRoot;
    private AvVector stickTracks;
    private readonly List<LandingZoneMarker> stickMapMarkers = new List<LandingZoneMarker>(MaxStickMarkers);

    public void ResetForScene()
    {
        nextRead = 0f;
        Forget();
        canvas.Clear();
        hudMarker = null;
        activeSticks.Clear();
        stickHudMarkers.Clear();
        Array.Clear(stickHudCaptions, 0, stickHudCaptions.Length);
        Array.Clear(stickMapCaptions, 0, stickMapCaptions.Length);
        if (stickMapRoot != null) Destroy(stickMapRoot.gameObject);
        stickMapRoot = null;
        stickTracks = null;
        stickMapMarkers.Clear();
    }

    private void Forget()
    {
        haloIn = gliderIn = null;
        seenAircraft = null;
        seen = false;
        lastLzDistStep = int.MinValue;
        hudMarker?.SetVisible(false);
        if (smoke != null) Destroy(smoke);
        smoke = null;
    }

    private void OnEnable() => HudLayer.Paint += OnPaint;

    private void OnDisable()
    {
        HudLayer.Paint -= OnPaint;
        ResetForScene();
    }
    private void OnDestroy() => ResetForScene();

    private void Update()
    {
        if (Time.unscaledTime < nextRead) return;
        nextRead = Time.unscaledTime + 0.25f;

        if (Application.isBatchMode || !MissionProfile.AllowsModule("urban-combat")) { Forget(); return; }
        bool hasAircraft = GameManager.GetLocalAircraft(out Aircraft me) && me != null && !me.disabled && !me.HasEjected();
        if (hasAircraft) RefreshStickCaptions(me);
        if (!LandingZoneState.TryGetLocal(out GlobalPosition zone)) { Forget(); return; }
        if (!hasAircraft) { Forget(); return; }

        if (!seen || seenAircraft != me || seenX != zone.x || seenY != zone.y || seenZ != zone.z)
        {
            seen = true;
            seenAircraft = me;
            seenX = zone.x;
            seenY = zone.y;
            seenZ = zone.z;
            haloIn = gliderIn = null;
            if (smoke != null) Destroy(smoke);
            smoke = null;
        }
        landing = zone;
        if (smoke == null) smoke = LandingSmoke.Mark(zone.AsVector3());
        Vector3 self = me.GlobalPosition().AsVector3();
        float dist = new Vector2(zone.x - self.x, zone.z - self.z).magnitude;
        lzRange = dist;
        bool metric = VanillaHudStyle.Metric;
        int distStep = Mathf.RoundToInt(dist / (metric ? 100f : 185.2f));
        if (distStep != lastLzDistStep || metric != lastLzMetric)
        {
            lastLzDistStep = distStep;
            lastLzMetric = metric;
            hudCaption = "LZ  " + (metric ? Km(dist) :
                (dist / 1852f).ToString("0.0", CultureInfo.InvariantCulture) + " NM");
        }

        bool halo = false, glider = false;
        if (me.weaponStations != null) foreach (WeaponStation station in me.weaponStations)
        {
            if (station == null) continue;
            foreach (Weapon weapon in station.Weapons)
            {
                if (!(CargoStationRead.Mount(weapon) is WeaponMount mount) || mount.jsonKey == null) continue;
                if (weapon is MountedTroops && mount.jsonKey == AirAssaultController.HaloMountKey && weapon.ammo > 0) halo = true;
                else if (mount.jsonKey.StartsWith("VG_Hamilcar", System.StringComparison.Ordinal) && weapon.ammo > 0) glider = true;
            }
        }
        if (!halo) haloIn = null;
        if (!glider) gliderIn = null;
        if (!halo && !glider) return;

        float agl = Mathf.Max(0f, self.y - zone.y - HaloGlidePlan.ExitDrop);
        if (halo)
        {
            float reach = LandingZoneReach.Halo(agl);
            bool inside = LandingZoneReach.InWindow(dist, reach);
            if (ShouldAnnounce(ref haloIn, ref haloInsideAt, inside))
                Report(inside
                    ? $"HALO ▸ LZ {Km(dist)} · DROP NOW"
                    : $"HALO ▸ LZ {Km(dist)} · OUT OF GLIDE (MAX {Km(reach)})");
        }
        if (glider)
        {
            float reach = LandingZoneReach.Glider(agl);
            bool inside = LandingZoneReach.InWindow(dist, reach);
            if (ShouldAnnounce(ref gliderIn, ref gliderInsideAt, inside))
                Report(inside
                    ? $"HAMILCAR ▸ LZ {Km(dist)} · RELEASE NOW"
                    : $"HAMILCAR ▸ LZ {Km(dist)} · OUT OF GLIDE (MAX {Km(reach)})");
        }
    }

    private void RefreshStickCaptions(Aircraft me)
    {
        AirAssaultVisuals.CopyActiveHaloSticks(activeSticks);
        GlobalPosition myPos = me.GlobalPosition();
        FactionHQ myHq = me.NetworkHQ;
        bool metric = VanillaHudStyle.Metric;
        int shown = 0;
        for (int i = 0; i < activeSticks.Count && shown < MaxStickMarkers; i++)
        {
            AirAssaultVisuals.HaloStickSnapshot snap = activeSticks[i];
            if (myHq != null && snap.Faction != null && snap.Faction != myHq) continue;
            float range = FastMath.Distance(snap.Centroid, myPos);
            int rangeStep = snap.Phase == HaloPhase.Landed ? -1 : Mathf.RoundToInt(range / 100f);
            ref StickCaptionCache entry = ref stickHudCaptions[shown];
            if (entry.Caption == null || entry.Count != snap.Count || entry.Phase != snap.Phase ||
                entry.RangeStep != rangeStep || entry.Metric != metric)
            {
                entry.Count = snap.Count;
                entry.Phase = snap.Phase;
                entry.RangeStep = rangeStep;
                entry.Metric = metric;
                entry.Caption = LandingZoneMarkerMath.StickCaption(snap.Count, snap.Phase, range, metric, true);
            }
            shown++;
        }
    }

    private static bool InCockpitView()
    {
        CameraStateManager camState = SceneSingleton<CameraStateManager>.i;
        return camState != null && camState.currentState == camState.cockpitState;
    }

    private static void ClampDirection(Vector3 direction, bool projected, float halfW, float halfH, out float dirX, out float dirY)
    {
        if (!projected && direction.z <= 0f)
        {
            float horiz = Mathf.Sqrt(direction.x * direction.x + direction.z * direction.z);
            float side = direction.x >= 0f ? 1f : -1f;
            float maxY = halfW > 1e-3f ? horiz * (halfH / halfW) : horiz;
            dirX = side * Mathf.Max(horiz, 1e-3f);
            dirY = Mathf.Clamp(direction.y, -maxY, maxY);
            return;
        }
        dirX = direction.x;
        dirY = direction.y;
    }

    private void LateUpdate()
    {
        if (!HudLayer.Enabled) Cue(default, false);
        UpdateMapSticks();
    }

    private void OnPaint(HudView view)
    {
        if (HudLayer.Enabled && view.Valid) Cue(view, true);
    }

    private void Cue(HudView view, bool layer)
    {
        AirAssaultVisuals.CopyActiveHaloSticks(activeSticks);
        CombatHUD nativeHud = SceneSingleton<CombatHUD>.i;
        Aircraft me = nativeHud != null ? nativeHud.aircraft : null;
        if ((!seen && activeSticks.Count == 0) || !InCockpitView() || !CockpitOverlayGate.Open() || nativeHud == null || me == null || me.disabled)
        {
            HideHudMarkers();
            return;
        }
        Camera camera = layer ? view.Cam : SceneSingleton<CameraStateManager>.i != null
            ? SceneSingleton<CameraStateManager>.i.mainCamera : Camera.main;
        if (camera == null) { HideHudMarkers(); return; }
        if (canvas.Root != null && canvas.InLayer != layer)
        {
            canvas.Clear();
            hudMarker = null;
            stickHudMarkers.Clear();
        }
        if (canvas.Root == null)
        {
            canvas.Create("Boscali Landing Zone HUD", transform, layer);
            hudMarker = new LandingZoneMarker(canvas.Root, "Landing zone HUD fix", true);
        }
        if (layer) canvas.FitToLayer(view);

        float halfW = canvas.Root.rect.width * .5f - 150f;
        float halfH = canvas.Root.rect.height * .5f - 110f;

        if (seen && me == seenAircraft)
        {
            Vector3 world = landing.ToLocalPosition();
            bool projected = canvas.Project(camera, view, world, out Vector2 point);
            Vector3 direction = camera.transform.InverseTransformPoint(world);
            ClampDirection(direction, projected, halfW, halfH, out float dirX, out float dirY);
            if (LandingZoneMarkerMath.Place(point.x, point.y, projected, dirX, dirY,
                halfW, halfH, out float x, out float y, out float bearing, out bool pinned))
            {
                Rgba ink = HudInk.Range(VanillaHudStyle.Colours.AllClear.ToRgba(), lzRange);
                hudMarker.Show(new Vector2(x, y), hudCaption, new Color(ink.R, ink.G, ink.B, ink.A), pinned, bearing);
            }
            else hudMarker.SetVisible(false);
        }
        else hudMarker?.SetVisible(false);

        int shown = 0;
        GlobalPosition myPos = me.GlobalPosition();
        FactionHQ myHq = me.NetworkHQ;
        for (int i = 0; i < activeSticks.Count && shown < MaxStickMarkers; i++)
        {
            AirAssaultVisuals.HaloStickSnapshot snap = activeSticks[i];
            if (myHq != null && snap.Faction != null && snap.Faction != myHq) continue;
            Vector3 world = snap.Centroid.ToLocalPosition();
            bool projected = canvas.Project(camera, view, world, out Vector2 point);
            Vector3 direction = camera.transform.InverseTransformPoint(world);
            ClampDirection(direction, projected, halfW, halfH, out float dirX, out float dirY);
            if (!LandingZoneMarkerMath.Place(point.x, point.y, projected, dirX, dirY,
                halfW, halfH, out float x, out float y, out float bearing, out bool pinned)) continue;

            while (stickHudMarkers.Count <= shown)
                stickHudMarkers.Add(new LandingZoneMarker(canvas.Root, "Paratrooper stick HUD " + stickHudMarkers.Count, true));
            float range = FastMath.Distance(snap.Centroid, myPos);
            Rgba baseInk = snap.Phase == HaloPhase.Deploy ? VanillaHudStyle.Caution.ToRgba()
                : snap.Phase == HaloPhase.Landed ? VanillaHudStyle.Colours.AllClear.ToRgba()
                : VanillaHudStyle.InkHi.ToRgba();
            Rgba ink = HudInk.Range(baseInk, range);
            string caption = stickHudCaptions[shown].Caption ?? string.Empty;
            stickHudMarkers[shown].Show(new Vector2(x, y), caption, new Color(ink.R, ink.G, ink.B, ink.A), pinned, bearing);
            shown++;
        }
        for (int i = shown; i < stickHudMarkers.Count; i++) stickHudMarkers[i].SetVisible(false);
    }

    private void HideHudMarkers()
    {
        hudMarker?.SetVisible(false);
        for (int i = 0; i < stickHudMarkers.Count; i++) stickHudMarkers[i].SetVisible(false);
    }

    private void UpdateMapSticks()
    {
        if (Application.isBatchMode)
        {
            if (stickMapRoot != null) stickMapRoot.gameObject.SetActive(false);
            return;
        }
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.mapImage == null || !DynamicMap.mapMaximized)
        {
            if (stickMapRoot != null && stickMapRoot.gameObject.activeSelf) stickMapRoot.gameObject.SetActive(false);
            return;
        }
        AirAssaultVisuals.CopyActiveHaloSticks(activeSticks);
        if (activeSticks.Count == 0)
        {
            if (stickMapRoot != null && stickMapRoot.gameObject.activeSelf) stickMapRoot.gameObject.SetActive(false);
            return;
        }

        if (stickMapRoot == null)
        {
            var rootGo = new GameObject("Boscali Paratroopers Map Layer", typeof(RectTransform));
            stickMapRoot = (RectTransform)rootGo.transform;
            stickMapRoot.sizeDelta = Vector2.zero;
            stickMapRoot.SetParent(map.mapImage.transform, false);
            stickMapRoot.anchorMin = stickMapRoot.anchorMax = stickMapRoot.pivot = new Vector2(.5f, .5f);
            stickMapRoot.anchoredPosition = Vector2.zero;
            CanvasGroup group = rootGo.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
            stickTracks = AvVector.Create(stickMapRoot, "Paratrooper glide tracks", 64);
        }

        stickMapRoot.gameObject.SetActive(true);
        if (stickMapRoot.parent != map.mapImage.transform)
        {
            stickMapRoot.SetParent(map.mapImage.transform, false);
            stickMapRoot.anchorMin = stickMapRoot.anchorMax = stickMapRoot.pivot = new Vector2(.5f, .5f);
            stickMapRoot.anchoredPosition = Vector2.zero;
        }
        stickMapRoot.SetAsLastSibling();

        float factor = map.mapDisplayFactor;
        float screenScale = Mathf.Abs(stickMapRoot.lossyScale.x);
        if (!float.IsFinite(factor) || factor <= 0f || !float.IsFinite(screenScale) || screenScale < .001f)
        {
            stickMapRoot.gameObject.SetActive(false);
            return;
        }

        bool projected = CommandOverlayState.MapProjection.IsActive;
        FactionHQ mapHq = map.HQ;
        AvQuadBuffer buf = stickTracks.Buffer;
        buf.Clear();

        int shown = 0;
        float invScale = 1f / screenScale;
        for (int i = 0; i < activeSticks.Count && shown < MaxStickMarkers; i++)
        {
            AirAssaultVisuals.HaloStickSnapshot snap = activeSticks[i];
            if (mapHq != null && snap.Faction != null && snap.Faction != mapHq) continue;
            float cx = snap.Centroid.x * factor, cy = snap.Centroid.z * factor;
            if (projected && !CommandOverlayState.MapProjection.TryProject(snap.Centroid.x, snap.Centroid.z, out cx, out cy)) continue;

            while (stickMapMarkers.Count <= shown)
                stickMapMarkers.Add(new LandingZoneMarker(stickMapRoot, "Paratrooper stick map " + stickMapMarkers.Count, false));

            LandingZoneMarker marker = stickMapMarkers[shown];
            marker.Root.localScale = Vector3.one * invScale;
            bool underCanopyOrDown = snap.Phase >= HaloPhase.Deploy;
            Color tint = underCanopyOrDown ? new Color(0.45f, 1f, 0.62f, 0.95f) : new Color(0.35f, 0.88f, 1f, 0.95f);
            ref StickCaptionCache mapCap = ref stickMapCaptions[shown];
            if (mapCap.Caption == null || mapCap.Count != snap.Count || mapCap.Phase != snap.Phase)
            {
                mapCap.Count = snap.Count;
                mapCap.Phase = snap.Phase;
                mapCap.Caption = LandingZoneMarkerMath.StickCaption(snap.Count, snap.Phase, 0f, true, false);
            }
            marker.Show(new Vector2(cx, cy), mapCap.Caption, tint, false, 0f);

            if (snap.Phase < HaloPhase.Landed)
            {
                float lx = snap.Landing.x * factor, ly = snap.Landing.z * factor;
                if (!projected || CommandOverlayState.MapProjection.TryProject(snap.Landing.x, snap.Landing.z, out lx, out ly))
                {
                    var trackInk = new Rgba(tint.r, tint.g, tint.b, 0.55f);
                    AvStrokes.Line(buf, cx, cy, lx, ly, 1.5f * invScale, trackInk);
                    float tick = 5f * invScale;
                    AvStrokes.Line(buf, lx - tick, ly - tick, lx + tick, ly + tick, 1.4f * invScale, trackInk);
                    AvStrokes.Line(buf, lx - tick, ly + tick, lx + tick, ly - tick, 1.4f * invScale, trackInk);
                }
            }
            shown++;
        }

        for (int i = shown; i < stickMapMarkers.Count; i++) stickMapMarkers[i].SetVisible(false);
        stickTracks.Commit();
    }

    private static bool ShouldAnnounce(ref bool? state, ref float insideAt, bool inside)
    {
        float now = Time.unscaledTime;
        if (state != inside)
        {
            state = inside;
            if (inside) insideAt = now;
            return true;
        }
        if (inside && now - insideAt >= RemindSeconds)
        {
            insideAt = now;
            return true;
        }
        return false;
    }

    private static void Report(string text)
    {
        AircraftActionsReport report = SceneSingleton<AircraftActionsReport>.i;
        if (report != null) report.ReportText(text, DisplaySeconds);
    }

    private static string Km(float metres) => (metres / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " KM";
}
