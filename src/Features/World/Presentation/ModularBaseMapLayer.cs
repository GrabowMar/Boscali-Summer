using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.World.Runtime;

namespace BoscaliSummer.Features.World.Presentation;

internal sealed class ModularBaseMapLayer : TacticalMapLayerBase, ISceneService
{
    private const float PollIntervalS = 0.45f, PointerIntervalS = 0.1f, PointerReachPx = 16f;

    private static readonly Rgba FriendlyColor = new Rgba(0.24f, 0.78f, 1.00f, 0.95f);
    private static readonly Rgba HostileColor = new Rgba(1.00f, 0.38f, 0.24f, 0.95f);
    private static readonly Rgba NeutralColor = new Rgba(0.76f, 0.78f, 0.80f, 0.88f);
    private static readonly Rgba RuinColor = new Rgba(0.38f, 0.36f, 0.34f, 0.65f);
    private static readonly Rgba BarBack = new Rgba(0.06f, 0.08f, 0.10f, 0.85f);
    private static readonly Rgba IntegrityFill = new Rgba(0.30f, 0.92f, 0.56f, 0.95f);
    private static readonly Rgba ReserveFill = new Rgba(0.98f, 0.78f, 0.24f, 0.95f);
    private static readonly Rgba ExhaustedFill = new Rgba(0.92f, 0.24f, 0.20f, 0.95f);

    private float nextPoll;
    private int lastHash;
    private int dataRevision;
    private TacticalMapViewport drawnOn;
    private float drawnScale, nextPointer;
    private int underPointer = -1;

    protected override string LayerObjectName => "Boscali Modular Bases Map Layer";
    protected override int VectorCapacity => 4096;
    protected override bool AllowInReliefProjection => true;
    protected override bool LastSibling => true;
    protected override int MaxCallouts => 24;

    protected override int DataRevision
    {
        get
        {
            float now = Time.unscaledTime;
            if (now >= nextPoll)
            {
                nextPoll = now + PollIntervalS;
                int h = ComputeHash();
                if (h != lastHash)
                {
                    lastHash = h;
                    dataRevision++;
                }
            }
            if (now >= nextPointer)
            {
                nextPointer = now + PointerIntervalS;
                int under = FindUnderPointer();
                if (under != underPointer)
                {
                    underPointer = under;
                    dataRevision++;
                }
            }
            return dataRevision;
        }
    }

    protected override bool ShouldDisplay(in TacticalMapViewport viewport) =>
        ModularBaseState.Available &&
        ModularBaseState.Count > 0 &&
        ModularBaseService.Active != null &&
        ModularBaseService.Active.isActiveAndEnabled &&
        ModularBaseService.Active.OverlayEnabled;

    public override void ResetForScene()
    {
        nextPoll = 0f;
        lastHash = 0;
        dataRevision = 0;
        drawnOn = default;
        drawnScale = nextPointer = 0f;
        underPointer = -1;
        base.ResetForScene();
    }

    // A base shows its name only under the pointer: the map carries no standing texts.
    private int FindUnderPointer()
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (drawnScale <= 0f || map == null || !DynamicMap.mapMaximized || !map.TryGetCursorCoordinates(out GlobalPosition pointer) ||
            !drawnOn.TryProject(pointer.x, pointer.z, out float mx, out float my)) return -1;
        IReadOnlyList<ModularBaseView> bases = ModularBaseState.Snapshot();
        float reach = PointerReachPx * drawnScale;
        for (int i = 0; bases != null && i < bases.Count; i++)
            if (drawnOn.TryProject(bases[i].X, bases[i].Z, out float x, out float y) && Mathf.Abs(x - mx) <= reach && Mathf.Abs(y - my) <= reach)
                return i;
        return -1;
    }

    protected override void Populate(in TacticalMapViewport viewport, AvQuadBuffer buffer, float inverseScalePx)
    {
        IReadOnlyList<ModularBaseView> bases = ModularBaseState.Snapshot();
        if (bases == null || bases.Count == 0) return;

        float s = inverseScalePx;
        drawnOn = viewport;
        drawnScale = s;
        for (int i = 0; i < bases.Count; i++)
        {
            ModularBaseView b = bases[i];
            if (!viewport.TryProject(b.X, b.Z, out float px, out float py)) continue;

            Rgba main = b.Destroyed ? RuinColor
                : b.Side == 1 ? FriendlyColor
                : b.Side == 2 ? HostileColor
                : NeutralColor;

            // Subtle strategic slowdown aura for standing bastions.
            if (!b.Destroyed && b.ActiveModules > 0 && b.SlowdownRadiusM > 0f)
                viewport.DrawWorldRing(buffer, b.X, b.Z, b.SlowdownRadiusM, 1.1f * s, main.WithAlpha(0.18f), 32);

            float r = (6f + b.Tier * 1.6f) * s;
            float stroke = (b.Destroyed ? 1.3f : 2.0f) * s;

            // Bastion diamond silhouette.
            AvStrokes.Line(buffer, px, py + r, px + r, py, stroke, main);
            AvStrokes.Line(buffer, px + r, py, px, py - r, stroke, main);
            AvStrokes.Line(buffer, px, py - r, px - r, py, stroke, main);
            AvStrokes.Line(buffer, px - r, py, px, py + r, stroke, main);

            if (b.Destroyed)
            {
                AvStrokes.Line(buffer, px - r * 0.55f, py - r * 0.55f, px + r * 0.55f, py + r * 0.55f, 1.4f * s, RuinColor);
                AvStrokes.Line(buffer, px - r * 0.55f, py + r * 0.55f, px + r * 0.55f, py - r * 0.55f, 1.4f * s, RuinColor);
                if (i == underPointer) AddCallout(px + r + 4f * s, py, s, b.Name + " [RUIN]", RuinColor);
                continue;
            }

            // Tier I / II / III pips above the bastion icon.
            int pips = b.Tier < 1 ? 1 : (b.Tier > 3 ? 3 : b.Tier);
            float pipGap = 4.6f * s;
            float pipStart = px - (pips - 1) * 0.5f * pipGap;
            float pipY = py + r + 4.5f * s;
            for (int p = 0; p < pips; p++)
            {
                float x = pipStart + p * pipGap;
                AvStrokes.Line(buffer, x - 1.5f * s, pipY, x + 1.5f * s, pipY, 2.4f * s, main);
            }

            // Structural integrity bar + fatigue cap tick mark.
            float bw = 26f * s;
            float bx = px - bw * 0.5f;
            float intY = py - r - 5f * s;
            AvStrokes.Line(buffer, bx, intY, bx + bw, intY, 3.0f * s, BarBack);
            AvStrokes.Line(buffer, bx, intY, bx + bw * Mathf.Clamp01(b.Integrity01), intY, 2.0f * s, IntegrityFill);
            float capX = bx + bw * Mathf.Clamp01(b.StructuralCap01);
            AvStrokes.Line(buffer, capX, intY - 2.0f * s, capX, intY + 2.0f * s, 1.2f * s, main);

            // Finite repair reserve indicator bar below integrity bar.
            float resY = intY - 4.2f * s;
            Rgba resColor = b.RepairExhausted ? ExhaustedFill : ReserveFill;
            AvStrokes.Line(buffer, bx, resY, bx + bw, resY, 2.4f * s, BarBack);
            float resW = b.RepairExhausted ? bw : bw * Mathf.Clamp01(b.RepairReserve01);
            if (resW > 0.2f * s)
                AvStrokes.Line(buffer, bx, resY, bx + resW, resY, 1.6f * s, resColor);

            string coreTag = !b.CoreAlive ? " [Core down]" : string.Empty;
            if (i == underPointer) AddCallout(px + r + 4f * s, py, s, "T" + pips + " " + b.Name + coreTag, main);
        }
    }

    private static int ComputeHash()
    {
        IReadOnlyList<ModularBaseView> bases = ModularBaseState.Snapshot();
        if (bases == null) return 0;
        unchecked
        {
            int h = bases.Count * 397;
            for (int i = 0; i < bases.Count; i++)
            {
                ModularBaseView b = bases[i];
                h = h * 31 + b.Tier;
                h = h * 31 + b.Side;
                h = h * 31 + (b.Destroyed ? 1 : 0);
                h = h * 31 + (b.RepairExhausted ? 2 : 0);
                h = h * 31 + Mathf.RoundToInt(b.Integrity01 * 50f);
                h = h * 31 + Mathf.RoundToInt(b.RepairReserve01 * 50f);
                h = h * 31 + Mathf.RoundToInt(b.StructuralCap01 * 50f);
            }
            return h;
        }
    }
}
