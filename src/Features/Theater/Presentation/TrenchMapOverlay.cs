using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Theater.Domain;
using BoscaliSummer.Features.Theater.Runtime;

namespace BoscaliSummer.Features.Theater.Presentation;

/// <summary>
/// Draws the trench lines on the tactical map, with teeth towards the enemy: blue for friendly, red for hostile, amber
/// while suppressed, grey when overrun and empty.
/// </summary>
[DefaultExecutionOrder(101)]
internal sealed class TrenchMapOverlay : TacticalMapLayerBase, ISceneService
{
    private const float FireHalfWidth = 1.7f;
    private const float RearHalfWidth = 1.0f;
    private const float LinkHalfWidth = 0.8f;
    private const float UnderExtra = 1.0f;
    private const float ToothSpacingPixels = 13f;
    private const float ToothLengthPixels = 6.5f;
    private const float ToothHalfWidthPixels = 1.1f;
    private const float MarkHalfSizePixels = 1.7f;
    private const float StepPixels = 2f;
    private const int MaximumSegments = 640;
    private const int MaximumSegmentsPerStroke = 200;
    private const int MaximumQuads = 3800;

    private static readonly Rgba Under = new Rgba(5f / 255f, 8f / 255f, 12f / 255f, 160f / 255f);
    private static readonly Rgba FriendlyInk = new Rgba(88f / 255f, 200f / 255f, 1f, 235f / 255f);
    private static readonly Rgba HostileInk = new Rgba(1f, 74f / 255f, 61f / 255f, 235f / 255f);
    private static readonly Rgba SuppressedInk = new Rgba(1f, 176f / 255f, 46f / 255f, 235f / 255f);
    private static readonly Rgba NeutralizedInk = new Rgba(150f / 255f, 150f / 255f, 150f / 255f, 190f / 255f);

    private TrenchesSettings settings;
    private TrenchManager trenchManager;
    private int linesRevision;
    private bool cachedEnabled;
    private bool cachedShowOnMap;

    protected override string LayerObjectName => "TrenchMapLayer";
    protected override int VectorCapacity => 4096;
    protected override bool AllowInReliefProjection => true;
    protected override int MaxCallouts => 0;

    protected override int DataRevision
    {
        get
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            int hqId = map != null && map.HQ != null ? map.HQ.GetInstanceID() : 0;
            int count = trenchManager != null ? trenchManager.DisplayLines.Count : 0;
            return unchecked((linesRevision * 397) ^ (hqId * 17) ^ count);
        }
    }

    public void Configure(TrenchesSettings config, TrenchManager manager)
    {
        if (settings != null)
        {
            settings.Enabled.SettingChanged -= HandleSettingsChanged;
            settings.ShowOnTacticalMap.SettingChanged -= HandleSettingsChanged;
        }
        if (trenchManager != null)
            trenchManager.OnLinesChanged -= HandleLinesChanged;
        settings = config;
        trenchManager = manager;
        if (settings != null)
        {
            settings.Enabled.SettingChanged += HandleSettingsChanged;
            settings.ShowOnTacticalMap.SettingChanged += HandleSettingsChanged;
        }
        RefreshCachedSettings();
        if (trenchManager != null)
            trenchManager.OnLinesChanged += HandleLinesChanged;
        linesRevision++;
        MarkDirty();
    }

    protected override void OnDestroy()
    {
        if (settings != null)
        {
            settings.Enabled.SettingChanged -= HandleSettingsChanged;
            settings.ShowOnTacticalMap.SettingChanged -= HandleSettingsChanged;
        }
        if (trenchManager != null)
            trenchManager.OnLinesChanged -= HandleLinesChanged;
        base.OnDestroy();
    }

    private void HandleSettingsChanged(object sender, System.EventArgs e)
    {
        RefreshCachedSettings();
        MarkDirty();
    }

    private void RefreshCachedSettings()
    {
        cachedEnabled = settings != null && settings.Enabled.Value;
        cachedShowOnMap = settings != null && settings.ShowOnTacticalMap.Value;
    }

    private void HandleLinesChanged()
    {
        linesRevision++;
        MarkDirty();
    }

    protected override bool ShouldDisplay(in TacticalMapViewport viewport) =>
        cachedEnabled &&
        cachedShowOnMap &&
        MissionProfile.AllowsModule("trenches") &&
        trenchManager != null &&
        trenchManager.DisplayLines.Count > 0 &&
        SceneSingleton<DynamicMap>.i != null;

    protected override void Populate(in TacticalMapViewport viewport, AvQuadBuffer buf, float pixel)
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || trenchManager == null) return;

        IReadOnlyList<TrenchLine> lines = trenchManager.DisplayLines;
        float step = Mathf.Max(pixel * StepPixels, Measure(lines, in viewport) / MaximumSegments);
        FactionHQ viewerHq = map.HQ;
        string viewerHqName = viewerHq != null ? viewerHq.name : null;

        for (int i = 0; i < lines.Count; i++)
        {
            TrenchLine line = lines[i];
            if (line == null || line.Curve == null) continue;

            Rgba ink = InkFor(line, viewerHq, viewerHqName);
            Rgba rear = ink.WithAlpha(150f / 255f);

            Stroke(buf, in viewport, line.Curve, step, pixel, FireHalfWidth, ink);
            Teeth(buf, in viewport, line.Curve, line.Threat, pixel, ink);
            Stroke(buf, in viewport, line.Support, step, pixel, RearHalfWidth, rear);
            Stroke(buf, in viewport, line.Redoubt, step, pixel, RearHalfWidth, rear);
            StrokeAll(buf, in viewport, line.Links, step, pixel, LinkHalfWidth, rear);
            StrokeAll(buf, in viewport, line.Spurs, step, pixel, LinkHalfWidth, rear);
            Marks(buf, in viewport, line, pixel, ink);
            States(buf, in viewport, line, pixel, ink);

            if (buf.Count > MaximumQuads) return;
        }
    }

    private static Rgba InkFor(TrenchLine line, FactionHQ viewerHq, string viewerHqName)
    {
        if (line.Overrun && line.DefenderCount <= 0) return NeutralizedInk;
        if (line.Suppressed) return SuppressedInk;
        if (line.OwnerHq != null) return line.OwnerHq == viewerHq ? FriendlyInk : HostileInk;
        if (viewerHqName != null && line.OwnerHash != 0 && line.OwnerHash == TrenchWire.OwnerHashFor(viewerHqName))
            return FriendlyInk;
        return HostileInk;
    }

    private static float Measure(IReadOnlyList<TrenchLine> lines, in TacticalMapViewport vp)
    {
        float total = 0f;
        for (int i = 0; i < lines.Count; i++)
        {
            TrenchLine line = lines[i];
            if (line == null) continue;
            total += Length(line.Curve, in vp);
            total += Length(line.Support, in vp);
            total += Length(line.Redoubt, in vp);
            total += LengthAll(line.Links, in vp);
            total += LengthAll(line.Spurs, in vp);
        }
        return total;
    }

    private static float Length(Vector3[] path, in TacticalMapViewport vp)
    {
        if (path == null || path.Length < 2) return 0f;
        float total = 0f;
        bool hasPrev = vp.TryProject(path[0].x, path[0].z, out float px, out float py);
        for (int i = 1; i < path.Length; i++)
        {
            bool ok = vp.TryProject(path[i].x, path[i].z, out float cx, out float cy);
            if (hasPrev && ok)
            {
                float dx = cx - px, dy = cy - py;
                total += Mathf.Sqrt(dx * dx + dy * dy);
            }
            hasPrev = ok;
            px = cx;
            py = cy;
        }
        return total;
    }

    private static float LengthAll(Vector3[][] traces, in TacticalMapViewport vp)
    {
        if (traces == null) return 0f;
        float total = 0f;
        for (int t = 0; t < traces.Length; t++) total += Length(traces[t], in vp);
        return total;
    }

    private static void Marks(AvQuadBuffer buf, in TacticalMapViewport vp, TrenchLine line, float pixel, Rgba ink)
    {
        int budget = Mathf.Clamp(line.DefenderCount, 0, TrenchTraceMath.DefenderBudget(line.Stage));
        if (budget <= 0) return;
        Vector3[] nodes = line.Nodes;
        if (nodes != null && nodes.Length > 0)
        {
            for (int slot = 0; slot < budget; slot++)
                Mark(buf, in vp, nodes, TrenchTraceMath.NodeFraction(slot, budget), pixel, ink);
        }
        else
        {
            Mark(buf, in vp, line.Anchors, 0.15f, pixel, ink);
            Mark(buf, in vp, line.Anchors, 0.5f, pixel, ink);
            Mark(buf, in vp, line.Anchors, 0.85f, pixel, ink);
        }
    }

    private static void Mark(AvQuadBuffer buf, in TacticalMapViewport vp, Vector3[] anchors, float fraction, float pixel, Rgba ink)
    {
        if (anchors == null || anchors.Length == 0) return;
        Vector3 anchor = anchors[Mathf.Clamp(Mathf.RoundToInt(fraction * (anchors.Length - 1)), 0, anchors.Length - 1)];
        if (!vp.TryProject(anchor.x, anchor.z, out float cx, out float cy)) return;
        float half = MarkHalfSizePixels * pixel;
        AvStrokes.Fill(buf, cx - half, cy - half, half * 2f, half * 2f, ink);
    }

    private static void States(AvQuadBuffer buf, in TacticalMapViewport vp, TrenchLine line, float pixel, Rgba ink)
    {
        if (!vp.TryProject(line.Center.x, line.Center.z, out float ax, out float ay)) return;
        if (line.Overrun && line.DefenderCount <= 0)
        {
            float arm = 4f * pixel;
            float w = 2.4f * pixel;
            AvStrokes.Line(buf, ax - arm, ay - arm, ax + arm, ay + arm, w, ink);
            AvStrokes.Line(buf, ax - arm, ay + arm, ax + arm, ay - arm, w, ink);
            return;
        }
        float tickW = 2f * pixel;
        for (int tick = 0; tick < (int)line.Stage; tick++)
        {
            float x = ax + (tick - 2) * 3f * pixel;
            AvStrokes.Line(buf, x, ay + 6f * pixel, x, ay + 9f * pixel, tickW, ink);
        }
    }

    private static void StrokeAll(AvQuadBuffer buf, in TacticalMapViewport vp, Vector3[][] traces, float step,
        float pixel, float halfWidthPixels, Rgba ink)
    {
        if (traces == null) return;
        for (int t = 0; t < traces.Length; t++)
            Stroke(buf, in vp, traces[t], step, pixel, halfWidthPixels, ink);
    }

    private static void Stroke(AvQuadBuffer buf, in TacticalMapViewport vp, Vector3[] path, float step,
        float pixel, float halfWidthPixels, Rgba ink)
    {
        if (path == null || path.Length < 2) return;
        if (!vp.TryProject(path[0].x, path[0].z, out float ax, out float ay)) return;
        float stepSq = step * step;
        float width = halfWidthPixels * 2f * pixel;
        float underWidth = (halfWidthPixels + UnderExtra) * 2f * pixel;
        int segments = 0;
        for (int i = 1; i < path.Length; i++)
        {
            if (!vp.TryProject(path[i].x, path[i].z, out float hx, out float hy)) continue;
            float dx = hx - ax, dy = hy - ay;
            if (i < path.Length - 1 && dx * dx + dy * dy < stepSq) continue;

            AvStrokes.Line(buf, ax, ay, hx, hy, underWidth, Under);
            AvStrokes.Line(buf, ax, ay, hx, hy, width, ink);
            ax = hx;
            ay = hy;
            if (++segments >= MaximumSegmentsPerStroke) return;
        }
    }

    private static void Teeth(AvQuadBuffer buf, in TacticalMapViewport vp, Vector3[] path, Vector3[] threat,
        float pixel, Rgba ink)
    {
        if (path == null || path.Length < 2) return;
        float spacing = ToothSpacingPixels * pixel;
        float sinceTooth = spacing;
        float toothLen = ToothLengthPixels * pixel;
        float toothW = ToothHalfWidthPixels * 2f * pixel;
        int teeth = 0;
        for (int i = 0; i + 1 < path.Length && teeth < MaximumSegmentsPerStroke; i++)
        {
            if (!vp.TryProject(path[i].x, path[i].z, out float ax, out float ay) ||
                !vp.TryProject(path[i + 1].x, path[i + 1].z, out float bx, out float by))
                continue;
            float dx = bx - ax, dy = by - ay;
            float length = Mathf.Sqrt(dx * dx + dy * dy);
            if (length < 1e-4f) continue;

            sinceTooth += length;
            if (sinceTooth < spacing) continue;
            sinceTooth = 0f;

            Vector2 side = new Vector2(-dy, dx) / length;
            Vector2 enemy = ThreatAt(threat, i);
            if (enemy.sqrMagnitude > 1e-6f && Vector2.Dot(side, enemy) < 0f) side = -side;
            AvStrokes.Line(buf, bx, by, bx + side.x * toothLen, by + side.y * toothLen, toothW, ink);
            teeth++;
        }
    }

    private static Vector2 ThreatAt(Vector3[] threat, int index)
    {
        if (threat == null || threat.Length == 0) return Vector2.zero;
        Vector3 direction = threat[Mathf.Min(index, threat.Length - 1)];
        return new Vector2(direction.x, direction.z);
    }
}
