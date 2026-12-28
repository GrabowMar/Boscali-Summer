using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Theater.Runtime;

namespace BoscaliSummer.Features.Theater.Presentation;

/// <summary>
/// Draws occupied buildings and rooftop strongpoints as diamonds on the tactical map, green for friendly and red for
/// spotted enemy ones, pulsing yellow during a breach.
/// </summary>
[DefaultExecutionOrder(1002)]
internal sealed class UrbanSiegeMapLayer : TacticalMapLayerBase, ISceneService
{
    private const float PollInterval = 0.25f;

    private readonly List<StrongpointPip> pipBuffer = new List<StrongpointPip>(96);
    private float nextPoll;
    private ulong lastPolledHash;
    private int lastHqId;
    private bool hasBreaching;

    protected override string LayerObjectName => "Boscali Strongpoints Map Layer";
    protected override int VectorCapacity => 512;
    protected override bool AllowInReliefProjection => true;
    protected override float AnimatedRedrawIntervalSeconds => 0.15f;
    protected override int MaxCallouts => 0;
    protected override int DataRevision => (int)(lastPolledHash ^ (lastPolledHash >> 32));

    public override void ResetForScene()
    {
        base.ResetForScene();
        nextPoll = 0f;
        lastPolledHash = 0UL;
        lastHqId = 0;
        hasBreaching = false;
        pipBuffer.Clear();
    }

    protected override bool ShouldDisplay(in TacticalMapViewport viewport)
    {
        if (!MissionProfile.AllowsModule("urban-combat"))
            return false;

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null)
            return false;

        int hqId = map.HQ != null ? map.HQ.GetInstanceID() : 0;
        float now = Time.unscaledTime;
        if (now >= nextPoll || hqId != lastHqId)
        {
            nextPoll = now + PollInterval;
            lastHqId = hqId;
            pipBuffer.Clear();
            if (BaseDefenseAlarmService.Active != null)
                BaseDefenseAlarmService.Active.CopyVisibleStrongpoints(map.HQ, pipBuffer);
            UpdatePollHash();
        }

        return pipBuffer.Count > 0;
    }

    protected override void Populate(in TacticalMapViewport viewport, AvQuadBuffer buf, float px)
    {
        float r = 6f * px;
        float w = 1.8f * px;

        for (int i = 0; i < pipBuffer.Count; i++)
        {
            StrongpointPip pip = pipBuffer[i];
            if (!pip.IsSpotted || pip.IsBreaching) continue;
            if (!viewport.TryProject(pip.Position.x, pip.Position.z, out float cx, out float cy)) continue;

            Rgba color = pip.IsFriendly
                ? (pip.DamageStage >= 2 ? new Rgba(0.35f, 0.72f, 0.65f, 0.85f) : new Rgba(0.32f, 0.92f, 0.65f, 0.92f))
                : (pip.DamageStage >= 2 ? new Rgba(0.95f, 0.52f, 0.25f, 0.9f) : new Rgba(1f, 0.30f, 0.26f, 0.95f));

            AvStrokes.Diamond(buf, cx, cy, r, w, color);
        }

        if (!hasBreaching) return;

        HasAnimatedContent = true;
        float r2 = r * 1.55f;
        float pulse = 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 6f);
        var inner = new Rgba(1f, 0.78f, 0.22f, pulse);
        var ring = new Rgba(1f, 0.85f, 0.35f, pulse * 0.75f);

        for (int i = 0; i < pipBuffer.Count; i++)
        {
            StrongpointPip pip = pipBuffer[i];
            if (!pip.IsSpotted || !pip.IsBreaching) continue;
            if (!viewport.TryProject(pip.Position.x, pip.Position.z, out float cx, out float cy)) continue;

            AvStrokes.Diamond(buf, cx, cy, r, w, inner);
            AvStrokes.Diamond(buf, cx, cy, r2, w * 0.8f, ring);
        }
    }

    private void UpdatePollHash()
    {
        ulong hash = 14695981039346656037UL;
        bool breaching = false;
        for (int i = 0; i < pipBuffer.Count; i++)
        {
            StrongpointPip pip = pipBuffer[i];
            if (!pip.IsSpotted) continue;
            if (pip.IsBreaching) breaching = true;
            hash = MixHash(hash, pip.Position.x);
            hash = MixHash(hash, pip.Position.z);
            hash = MixHash(hash, pip.IsFriendly ? 1UL : 0UL);
            hash = MixHash(hash, (ulong)(uint)pip.DamageStage);
            hash = MixHash(hash, pip.IsBreaching ? 1UL : 0UL);
        }
        hasBreaching = breaching;
        lastPolledHash = hash;
    }

    private static ulong MixHash(ulong h, float value) =>
        MixHash(h, (ulong)(uint)Mathf.RoundToInt(value * 10f));

    private static ulong MixHash(ulong h, ulong v) =>
        (h ^ v) * 1099511628211UL;
}
