using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The edge of the enemy SAM cover our side knows of, on the flat map and the relief: a solid line for radar SAMs, a dashed
/// one for heat seekers, faded towards the side where they reach. Overlapping sites share one edge.
/// </summary>
[DefaultExecutionOrder(101)]
internal sealed class SamCoverOverlay : TacticalMapLayerBase, ISceneService
{
    private const byte RadarSams = ThreatPictureLimits.RadarConeMask;
    private const byte HeatSeekers = 1 << (int)AirDefenceKind.IrSam;
    private const float StepRad = Mathf.PI / 48f;
    private const float FadePx = 8f;

    private static readonly Rgba Ink = new Rgba(1f, 0.56f, 0.72f, 0.92f);
    private static readonly Rgba Fade = new Rgba(1f, 0.40f, 0.62f, 0.16f);

    private readonly AirDefenceRing[] rings = new AirDefenceRing[ThreatPictureLimits.MaximumRings];
    private readonly List<RingArc> arcs = new List<RingArc>(64);
    private CommandSettings settings;
    private int observer;

    protected override string LayerObjectName => "BoscaliSamCover";
    protected override bool LastSibling => false;
    protected override int FlatMapPlace => 2;
    protected override bool AllowInReliefProjection => true;
    protected override int MaxCallouts => 0;
    protected override int VectorCapacity => 8192;
    protected override int DataRevision =>
        ThreatPictureService.Active != null
            ? unchecked(ThreatPictureService.Active.AirDefenceRevision(observer) * 397 ^ observer)
            : 0;

    public void Configure(CommandSettings config) => settings = config;

    protected override bool ShouldDisplay(in TacticalMapViewport viewport)
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (settings == null || !settings.Enabled.Value || !settings.ThreatHeat.Value || !MissionProfile.AllowsModule("command") ||
            (viewport.ProjectionActive && viewport.ReliefMode != (byte)SatelliteMode.Tactical) ||
            map == null || map.HQ == null || ThreatPictureService.Active == null) return false;
        observer = map.HQ.GetInstanceID();
        return true;
    }

    protected override void Populate(in TacticalMapViewport viewport, AvQuadBuffer buffer, float px)
    {
        int count = ThreatPictureService.Active.CopyAirDefence(observer, rings);
        Draw(in viewport, buffer, px, count, RadarSams, dashed: false);
        Draw(in viewport, buffer, px, count, HeatSeekers, dashed: true);
    }

    private void Draw(in TacticalMapViewport viewport, AvQuadBuffer buffer, float px, int count, byte kinds, bool dashed)
    {
        RingGeometry.Outline(rings, count, kinds, arcs);
        Rgba gone = Fade.WithAlpha(0f);
        for (int a = 0; a < arcs.Count && !buffer.Overflowed; a++)
        {
            RingArc arc = arcs[a];
            AirDefenceRing ring = rings[arc.Ring];
            float along = 0f;
            int steps = Mathf.Max(1, Mathf.CeilToInt((arc.To - arc.From) / StepRad));
            bool had = false;
            float lastX = 0f, lastY = 0f;
            for (int s = 0; s <= steps; s++)
            {
                float angle = Mathf.Lerp(arc.From, arc.To, s / (float)steps);
                bool has = viewport.TryProject(ring.X + Mathf.Cos(angle) * ring.MaxRange, ring.Z + Mathf.Sin(angle) * ring.MaxRange, out float x, out float y);
                float dx = x - lastX, dy = y - lastY, length = Mathf.Sqrt(dx * dx + dy * dy);
                if (had && has && length > 1e-4f)
                {
                    // The arcs run counter-clockwise, so the ground they cover is on the left.
                    float inX = -dy / length * FadePx * px, inY = dx / length * FadePx * px;
                    buffer.Add(lastX, lastY, x, y, x + inX, y + inY, lastX + inX, lastY + inY, Fade, Fade, gone, gone);
                    if (dashed) AvStrokes.DashedLine(buffer, lastX, lastY, x, y, 7f * px, 5f * px, 1.5f * px, Ink, along);
                    else AvStrokes.Line(buffer, lastX, lastY, x, y, 1.8f * px, Ink);
                    along += length;
                }
                had = has;
                lastX = x; lastY = y;
            }
        }
    }
}
