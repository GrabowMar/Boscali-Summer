using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Multiplayer.Domain;
using BoscaliSummer.Features.Multiplayer.Runtime;

namespace BoscaliSummer.Features.Multiplayer.Presentation;

/// <summary>
/// Draws the newest map pings and position calls as markers with name and range in the cockpit view, your own pings too,
/// pinned to the screen edge when they are out of sight.
/// </summary>
internal sealed class CommsCockpitMarkers : ITickRunner, ISceneService
{
    private const int MaxMarkers = 6;
    private const float EdgeMarginX = 150f;
    private const float EdgeMarginY = 120f;
    private const float ContentSeconds = 0.25f;
    private const float CaptionWidth = 260f, CaptionHeight = 44f, CaptionGap = 6f;

    private CommsSettings settings;
    private CommsService manager;
    private bool enabledSetting;
    private bool cockpitPingMarkersSetting;
    private bool moduleAllowed;
    private bool subscribed;
    private readonly HudMarkerCanvas canvas = new HudMarkerCanvas();
    private Marker[] markers;
    private readonly List<CommsItem> pings = new List<CommsItem>(16);
    private readonly Rect[] captions = new Rect[MaxMarkers];
    private readonly Vector2[] positions = new Vector2[MaxMarkers];
    private readonly float[] bearings = new float[MaxMarkers];
    private readonly bool[] projected = new bool[MaxMarkers], pinned = new bool[MaxMarkers];
    private float nextContent;
    private bool wanted;
    private Vector3 self;

    public void Configure(CommsSettings config, CommsService owner)
    {
        Unsubscribe();
        settings = config;
        manager = owner;
        RefreshCached();
    }

    private void Subscribe()
    {
        if (subscribed) return;
        if (settings != null)
        {
            settings.Enabled.SettingChanged += OnSettingChanged;
            settings.CockpitPingMarkers.SettingChanged += OnSettingChanged;
        }
        MissionProfile.Changed += OnProfileChanged;
        subscribed = true;
        RefreshCached();
    }

    private void Unsubscribe()
    {
        if (!subscribed) return;
        if (settings != null)
        {
            settings.Enabled.SettingChanged -= OnSettingChanged;
            settings.CockpitPingMarkers.SettingChanged -= OnSettingChanged;
        }
        MissionProfile.Changed -= OnProfileChanged;
        subscribed = false;
    }

    private void OnSettingChanged(object sender, EventArgs e) => RefreshCached();
    private void OnProfileChanged() => moduleAllowed = MissionProfile.AllowsModule("comms");

    private void RefreshCached()
    {
        enabledSetting = settings != null && settings.Enabled.Value;
        cockpitPingMarkersSetting = settings != null && settings.CockpitPingMarkers.Value;
        moduleAllowed = MissionProfile.AllowsModule("comms");
    }

    public void ResetForScene()
    {
        canvas.Clear();
        markers = null;
        pings.Clear();
        nextContent = 0f;
    }

    public void Enable()
    {
        Subscribe();
        HudLayer.Paint += OnPaint;
    }

    public void Disable()
    {
        HudLayer.Paint -= OnPaint;
        Unsubscribe();
        ResetForScene();
    }

    private static bool InCockpitView()
    {
        CameraStateManager camState = SceneSingleton<CameraStateManager>.i;
        return camState != null && camState.currentState == camState.cockpitState;
    }

    public void Tick(float dt)
    {
        if (settings == null || manager == null || !enabledSetting ||
            !cockpitPingMarkersSetting || !moduleAllowed ||
            !InCockpitView() || !CockpitOverlayGate.Open() ||
            !GameAccess.TryGetLiveLocalAircraft(out Aircraft aircraft, allowEjected: true))
        {
            Hide();
            return;
        }

        if (Time.unscaledTime >= nextContent)
        {
            nextContent = Time.unscaledTime + ContentSeconds;
            Collect();
        }
        if (pings.Count == 0)
        {
            Hide();
            return;
        }

        CameraStateManager camState = SceneSingleton<CameraStateManager>.i;
        Camera camera = camState != null ? camState.mainCamera : Camera.main;
        if (camera == null)
        {
            Hide();
            return;
        }
        bool layer = HudLayer.Enabled && HudLayer.Ensure();
        if (canvas.Root != null && layer != canvas.InLayer) ResetForScene();
        if (canvas.Root == null) Build(layer);
        if (canvas.Root == null) return;

        self = aircraft.transform.position.ToGlobalPosition().AsVector3();
        wanted = true;
        if (!canvas.InLayer) Render(camera, default);
    }

    private void OnPaint(HudView view)
    {
        if (!canvas.InLayer || !wanted || canvas.Root == null || !view.Valid || !HudLayer.Enabled) return;
        if (!InCockpitView() || !CockpitOverlayGate.Open() || ForeignMods.HudOverlaysYielded)
        {
            Hide();
            return;
        }
        canvas.FitToLayer(view);
        Render(view.Cam, view);
    }

    private void Collect()
    {
        pings.Clear();
        CommsClientState state = manager.State;
        IReadOnlyList<CommsItem> items = state.Board.Items;
        float now = Time.unscaledTime;
        for (int i = items.Count - 1; i >= 0 && pings.Count < MaxMarkers; i--)
        {
            CommsItem item = items[i];
            if (item.Kind != CommsItemKind.Ping || item.Expires <= now || state.IsMuted(item.Author) ||
                !CommsCatalog.ValidPing(item.Style)) continue;

            if (item.IsCall && item.Author == manager.LocalId) continue;
            if (float.IsNaN(item.Height))
                item.Height = TryGroundHeight(item.X, item.Z, out float height) ? height : 0f;
            pings.Add(item);
        }
    }

    private static bool TryGroundHeight(float x, float z, out float height)
    {
        Vector3 local = new GlobalPosition(x, 0f, z).ToLocalPosition();
        Vector3 origin = new Vector3(local.x, Mathf.Max(local.y, Datum.LocalSeaY) + 8000f, local.z);
        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 16000f,
            (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ShipsMask))
        {
            height = (float)hit.point.ToGlobalPosition().y;
            return true;
        }
        height = 0f;
        return false;
    }

    private void Render(Camera camera, HudView view)
    {
        float halfWidth = canvas.Root.rect.width * 0.5f - EdgeMarginX;
        float halfHeight = canvas.Root.rect.height * 0.5f - EdgeMarginY;
        if (halfWidth < 1f || halfHeight < 1f)
        {
            Hide();
            return;
        }

        float now = Time.unscaledTime;
        bool metric = VanillaHudStyle.Metric;
        float minimumFontSize = AvTypeScale.Floor / Mathf.Max(.1f, canvas.Scale);
        int captionCount = 0;

        for (int i = 0; i < markers.Length; i++)
        {
            projected[i] = false;
            if (i >= pings.Count) continue;
            CommsItem ping = pings[i];
            Vector3 target = new GlobalPosition(ping.X, float.IsNaN(ping.Height) ? 0f : ping.Height, ping.Z).ToLocalPosition();
            projected[i] = Project(camera, view, target, halfWidth, halfHeight, out positions[i], out bearings[i], out pinned[i]);
        }
        for (int i = 0; i < markers.Length; i++)
        {
            if (!projected[i])
            {
                markers[i].SetVisible(false);
                continue;
            }
            CommsItem ping = pings[i];
            PingKind kind = CommsCatalog.Pings[ping.Style];
            float range = Scalar.Distance2D(ping.X, ping.Z, self.x, self.z);
            string who = ping.Author == manager.LocalId ? MfdStrings.Comms.You : ping.AuthorName;
            float fade = Mathf.Clamp01((ping.Expires - now) / 5f);
            Color colour = PingColor(ping, kind, manager.LocalFaction);
            colour.a *= fade;
            Rgba ranged = HudInk.Range(colour.ToRgba(), range);
            colour = new Color(ranged.R, ranged.G, ranged.B, ranged.A);
            string code = ping.IsCall && !string.IsNullOrEmpty(ping.Text) ? ping.Text : kind.Code;
            Vector2 at = positions[i];
            Vector2 captionAt = PlaceCaption(at, captionCount);
            captions[captionCount++] = CaptionBounds(captionAt);
            markers[i].Show(at, captionAt - at, kind.Glyph, code, who, range, metric,
                colour, pinned[i], bearings[i], minimumFontSize);
        }
    }

    private Vector2 PlaceCaption(Vector2 at, int count)
    {
        Rect screen = canvas.Root.rect;
        Vector2 desired = new Vector2(Mathf.Clamp(at.x, screen.xMin + CaptionWidth * .5f + 8f,
            screen.xMax - CaptionWidth * .5f - 8f), at.y - 24f);
        Vector2 candidate = desired;
        for (int step = 0; step <= MaxMarkers * 4; step++)
        {
            int row = step <= MaxMarkers * 2 ? step : -(step - MaxMarkers * 2);
            candidate.y = Mathf.Clamp(desired.y - row * (CaptionHeight + CaptionGap),
                screen.yMin + CaptionHeight + 8f, screen.yMax - 8f);
            Rect box = CaptionBounds(candidate);
            box.yMin -= CaptionGap; box.yMax += CaptionGap;
            bool clear = true;
            for (int i = 0; i < projected.Length; i++)
            {
                if (!projected[i]) continue;
                if (box.Overlaps(new Rect(positions[i].x - 18f, positions[i].y - 18f, 36f, 36f)))
                { clear = false; break; }
                if (!pinned[i]) continue;
                Vector2 arrowAt = positions[i] + new Vector2(Mathf.Cos(bearings[i] * Mathf.Deg2Rad), Mathf.Sin(bearings[i] * Mathf.Deg2Rad)) * 26f;
                if (box.Overlaps(new Rect(arrowAt.x - 14f, arrowAt.y - 14f, 28f, 28f)))
                { clear = false; break; }
            }
            for (int i = 0; i < count; i++)
                if (box.Overlaps(captions[i])) { clear = false; break; }
            if (clear) break;
        }
        return candidate;
    }

    private static Rect CaptionBounds(Vector2 top) =>
        new Rect(top.x - CaptionWidth * .5f, top.y - CaptionHeight, CaptionWidth, CaptionHeight);

    private static Color PingColor(CommsItem ping, in PingKind kind, int localFaction)
    {
        VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
        if (ping.Faction != localFaction) return palette.Warning;
        switch (kind.Glyph)
        {
            case "defend":
            case "rally":
                return palette.AllClear;
            case "mark":
            case "help":
            case "spike":
                return palette.Warning;
            case "enemy":
            case "sam":
            case "attack":
                return palette.Alert;
            default:
                return CommsMesh.Tone(kind.Tone);
        }
    }

    private bool Project(Camera camera, HudView hud, Vector3 world, float halfWidth, float halfHeight,
        out Vector2 at, out float bearing, out bool clamped)
    {
        at = Vector2.zero;
        bearing = 0f;
        clamped = false;
        bool front = canvas.Project(camera, hud, world, out Vector2 local);
        if (front && Mathf.Abs(local.x) <= halfWidth && Mathf.Abs(local.y) <= halfHeight)
        {
            at = local;
            return true;
        }

        Vector2 flat;
        if (front)
        {
            flat = local;
        }
        else
        {
            Vector3 direction = camera.transform.InverseTransformPoint(world);
            if (direction.z <= 0f)
            {
                // Keep behind-camera markers continuously clamped to left/right edges by azimuth.
                float horiz = Mathf.Sqrt(direction.x * direction.x + direction.z * direction.z);
                float side = direction.x >= 0f ? 1f : -1f;
                float maxY = halfWidth > 1e-3f ? horiz * (halfHeight / halfWidth) : horiz;
                flat = new Vector2(side * Mathf.Max(horiz, 1e-3f), Mathf.Clamp(direction.y, -maxY, maxY));
            }
            else
            {
                flat = (Vector2)direction;
            }
        }
        if (flat.sqrMagnitude < 1e-6f) flat = Vector2.right;
        flat.Normalize();
        float scale = Mathf.Min(
            Mathf.Abs(flat.x) > 1e-5f ? halfWidth / Mathf.Abs(flat.x) : float.MaxValue,
            Mathf.Abs(flat.y) > 1e-5f ? halfHeight / Mathf.Abs(flat.y) : float.MaxValue);
        if (float.IsInfinity(scale) || scale > 1e6f) return false;
        at = flat * scale;
        bearing = Mathf.Atan2(flat.y, flat.x) * Mathf.Rad2Deg;
        clamped = true;
        return true;
    }

    private void Hide()
    {
        wanted = false;
        if (markers == null) return;
        for (int i = 0; i < markers.Length; i++) markers[i].SetVisible(false);
    }

    private void Build(bool layer)
    {
        canvas.Create("Boscali Comms Markers", null, layer);
        bool nativeStyle = VanillaHudStyle.TryCockpit(out VanillaHudStyle.CockpitStyle style);
        TMP_FontAsset font = nativeStyle ? style.Font : AvType.VanillaFallback;
        markers = new Marker[MaxMarkers];
        for (int i = 0; i < markers.Length; i++) markers[i] = new Marker(canvas.Root, font, nativeStyle ? style.FontMaterial : null);
    }

    private sealed class Marker
    {
        private readonly RectTransform root;
        private readonly CommsGlyphGraphic glyph;
        private readonly CommsGlyphGraphic arrow;
        private readonly Image leader, captionBack;
        private readonly TMP_Text label;
        private readonly float fontSize;
        private string text, textCode, textWho;
        private bool textMetric;
        private long textStep = long.MinValue;

        private static long DistanceStep(float metres, bool metric)
        {
            if (float.IsNaN(metres) || float.IsInfinity(metres)) return -1;
            if (metric)
            {
                if (metres < 1000f) return Step(metres);
                return metres < 100000f ? 1000000L + Step(metres / 100f) : 2000000L + Step(metres / 1000f);
            }
            float nm = metres / 1852f;
            return nm < 100f ? 3000000L + Step(nm * 10f) : 4000000L + Step(nm);
        }

        private static long Step(float v) => (long)System.Math.Round(v, MidpointRounding.AwayFromZero);

        public Marker(RectTransform parent, TMP_FontAsset font, Material fontMaterial)
        {
            var go = new GameObject("CommsMarker", typeof(RectTransform));
            root = (RectTransform)go.transform;
            root.SetParent(parent, false);
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
            root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = new Vector2(24f, 24f);

            leader = AvLay.Solid(parent, "Caption leader", Color.clear);
            leader.raycastTarget = false;
            leader.rectTransform.anchorMin = leader.rectTransform.anchorMax = leader.rectTransform.pivot = new Vector2(.5f, .5f);
            leader.rectTransform.SetAsFirstSibling();
            leader.enabled = false;
            glyph = Glyph(root, "Glyph", 24f);
            arrow = Glyph(root, "Arrow", 18f);

            captionBack = AvLay.Solid(root, "Caption backing", Color.clear);
            captionBack.raycastTarget = false;
            captionBack.enabled = false;
            captionBack.rectTransform.anchorMin = captionBack.rectTransform.anchorMax = new Vector2(.5f, .5f);
            captionBack.rectTransform.pivot = new Vector2(.5f, 1f);
            captionBack.rectTransform.sizeDelta = new Vector2(CaptionWidth, CaptionHeight);

            var labelGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            var labelRect = (RectTransform)labelGo.transform;
            labelRect.SetParent(root, false);
            labelRect.anchorMin = labelRect.anchorMax = new Vector2(0.5f, 0.5f);
            labelRect.pivot = new Vector2(0.5f, 1f);
            labelRect.sizeDelta = new Vector2(CaptionWidth - 12f, CaptionHeight - 4f);
            labelRect.anchoredPosition = new Vector2(0f, -15f);
            label = labelGo.GetComponent<TextMeshProUGUI>();
            AvType.Apply(label, AvTextRole.Data);
            fontSize = label.fontSize;
            if (font != null) label.font = font;
            if (fontMaterial != null) label.fontSharedMaterial = fontMaterial;
            label.alignment = TextAlignmentOptions.Top;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.richText = false;
            label.raycastTarget = false;
            go.SetActive(false);
        }

        public void Show(Vector2 at, Vector2 captionOffset, string kind, string code, string who, float range, bool metric, Color colour, bool clamped, float bearing, float minimumFontSize)
        {
            AvBind.Active(root, true);
            if (root.anchoredPosition != at) root.anchoredPosition = at;
            if (captionBack.rectTransform.anchoredPosition != captionOffset) captionBack.rectTransform.anchoredPosition = captionOffset;
            Vector2 labelPos = captionOffset + new Vector2(0f, -2f);
            if (label.rectTransform.anchoredPosition != labelPos) label.rectTransform.anchoredPosition = labelPos;
            bool moved = (captionOffset - new Vector2(0f, -24f)).sqrMagnitude > 4f;
            if (leader.enabled != moved) leader.enabled = moved;
            if (moved)
            {
                Vector2 start = new Vector2(0f, captionOffset.y > 0f ? 15f : -15f);
                Vector2 end = captionOffset + (captionOffset.y > 0f ? new Vector2(0f, -CaptionHeight) : Vector2.zero);
                Vector2 line = end - start;
                Vector2 leaderPos = at + (start + end) * .5f;
                Vector2 leaderSize = new Vector2(line.magnitude, 1f);
                Quaternion leaderRot = Quaternion.Euler(0f, 0f, Mathf.Atan2(line.y, line.x) * Mathf.Rad2Deg);
                if (leader.rectTransform.anchoredPosition != leaderPos) leader.rectTransform.anchoredPosition = leaderPos;
                if (leader.rectTransform.sizeDelta != leaderSize) leader.rectTransform.sizeDelta = leaderSize;
                if (leader.rectTransform.localRotation != leaderRot) leader.rectTransform.localRotation = leaderRot;
                Color ink = colour; ink.a *= .65f;
                AvBind.Color(leader, ink);
            }
            glyph.Set(kind, colour, 1.4f, underStroke: true);
            AvBind.Active(arrow, clamped);
            if (clamped)
            {
                arrow.Set("arrow", colour, 1.4f, underStroke: true);
                arrow.SetRotation(bearing - 45f);
                Vector2 outward = new Vector2(Mathf.Cos(bearing * Mathf.Deg2Rad), Mathf.Sin(bearing * Mathf.Deg2Rad));
                Vector2 arrowPos = outward * 26f;
                if (arrow.rectTransform.anchoredPosition != arrowPos) arrow.rectTransform.anchoredPosition = arrowPos;
            }
            long step = DistanceStep(range, metric);
            if (text == null || step != textStep || metric != textMetric || textCode != code || textWho != who)
            {
                textStep = step;
                textMetric = metric;
                textCode = code;
                textWho = who;
                text = code + " · " + CommsText.Distance(range, metric) + "\n" + who;
                AvBind.Text(label, text);
            }
            AvBind.Color(label, colour);
            float targetSize = Mathf.Max(fontSize, minimumFontSize);
            if (!Mathf.Approximately(label.fontSize, targetSize)) label.fontSize = targetSize;
        }

        public void SetVisible(bool visible)
        {
            AvBind.Active(root, visible);
            if (!visible && leader.enabled) leader.enabled = false;
        }

        private static CommsGlyphGraphic Glyph(RectTransform parent, string name, float size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(CommsGlyphGraphic));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(size, size);
            CommsGlyphGraphic graphic = go.GetComponent<CommsGlyphGraphic>();
            graphic.raycastTarget = false;
            return graphic;
        }
    }
}
