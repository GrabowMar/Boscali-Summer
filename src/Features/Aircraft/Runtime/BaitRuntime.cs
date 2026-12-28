using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Flies the BAIT CHUTE parachute decoys on the host: sinking with wind and sway, spotting enemy vehicles, ships and
/// buildings in sight, and removal near the ground or after the hang time.
/// </summary>
internal static class BaitChuteRegistry
{
    internal sealed class Entry
    {
        public Missile Missile;
        public Unit Launcher;
        public float NextSpotAt;
        public float Seed;
    }

    private static readonly List<Entry> Active = new List<Entry>();
    private static readonly Dictionary<Missile, Entry> ByMissile = new Dictionary<Missile, Entry>();
    private static readonly List<Unit> SpotScratch = new List<Unit>();

    internal static IReadOnlyList<Entry> Live => Active;

    internal static void Clear()
    {
        foreach (Entry entry in Active)
            if (entry.Missile != null) entry.Missile.onDisableUnit -= OnDisabled;
        Active.Clear();
        ByMissile.Clear();
        SpotScratch.Clear();
    }

    internal static void Init(Missile missile)
    {
        if (missile == null || !missile.IsServer || ByMissile.ContainsKey(missile)) return;
        missile.RCS = BaitRules.ChuteRcs;
        missile.SetTarget(null);
        missile.SetThrottle(0f);
        missile.SetTangible(true);
        var entry = new Entry
        {
            Missile = missile,
            Launcher = missile.owner,
            NextSpotAt = Time.timeSinceLevelLoad + 1f,
            Seed = unchecked((uint)missile.GetInstanceID()) % 997 / 997f,
        };
        Active.Add(entry);
        ByMissile[missile] = entry;
        missile.onDisableUnit += OnDisabled;
    }

    private static void OnDisabled(Unit unit)
    {
        if (unit != null) unit.onDisableUnit -= OnDisabled;
        if (unit is Missile m && ByMissile.TryGetValue(m, out Entry entry))
        {
            ByMissile.Remove(m);
            Active.Remove(entry);
        }
    }

    internal static void Tick(Missile missile)
    {
        if (missile == null || missile.disabled || !missile.IsServer) return;
        if (!ByMissile.TryGetValue(missile, out Entry entry))
        {
            Init(missile);
            if (!ByMissile.TryGetValue(missile, out entry)) return;
        }
        float age = missile.timeSinceSpawn;
        if (age >= BaitRules.ChuteHangSeconds)
        {
            VanguardFlight.RemoveQuietly(missile);
            return;
        }
        missile.RCS = BaitRules.ChuteRcs;
        if (missile.rb != null)
        {
            float sway = Mathf.Sin(age * 1.4f + entry.Seed * 6.283185f) * 1.6f;
            Vector3 wind = NetworkSceneSingleton<LevelInfo>.i != null
                ? NetworkSceneSingleton<LevelInfo>.i.GetWind(missile.GlobalPosition()) * 0.35f
                : Vector3.zero;
            Vector3 desired = new Vector3(wind.x + sway, -BaitRules.ChuteSinkSpeed, wind.z - sway * 0.6f);
            float blend = 1f - Mathf.Exp(-Time.fixedDeltaTime * 3.5f);
            missile.rb.linearVelocity = Vector3.Lerp(missile.rb.linearVelocity, desired, blend);
            missile.rb.angularVelocity = Vector3.zero;
            missile.rb.MoveRotation(Quaternion.LookRotation(Vector3.forward, Vector3.up));
        }

        float now = Time.timeSinceLevelLoad;
        if (now >= entry.NextSpotAt)
        {
            entry.NextSpotAt = now + BaitRules.ChuteSpotInterval;
            PassiveSpot(missile);
        }
    }

    internal static void SlowCheck(Missile missile)
    {
        if (missile == null || missile.disabled || !missile.IsServer) return;
        if (missile.timeSinceSpawn >= BaitRules.ChuteHangSeconds ||
            (missile.timeSinceSpawn > 2f && missile.radarAlt <= 2.5f))
            VanguardFlight.RemoveQuietly(missile);
    }

    private static void PassiveSpot(Missile chute)
    {
        FactionHQ hq = chute.NetworkHQ;
        if (hq == null) return;
        GlobalPosition pos = chute.GlobalPosition();
        Vector3 eye = chute.transform.position;
        BattlefieldGrid.GetUnitsInRangeNonAlloc(pos, BaitRules.ChuteSpotRadius, SpotScratch);
        for (int i = 0; i < SpotScratch.Count; i++)
        {
            Unit unit = SpotScratch[i];
            if (unit == null || unit.disabled || unit.NetworkHQ == null || unit.NetworkHQ == hq) continue;
            if (!(unit is GroundVehicle || unit is Ship || unit is Building)) continue;
            if (!FastMath.InRange(unit.GlobalPosition(), pos, BaitRules.ChuteSpotRadius)) continue;
            if (!unit.LineOfSight(eye, 1000f)) continue;
            hq.RpcUpdateTrackingInfo(unit.persistentID);
        }
    }
}

/// <summary>
/// Animates the ADM-160X Bait and its parachute decoys on each player's screen: the opening canopy, its strobe light, and
/// emitter blisters glowing by the decoy mode.
/// </summary>
internal sealed class BaitVisuals : MonoBehaviour
{
    private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
    private static readonly Color PassiveGlow = new Color(0.18f, 0.22f, 0.25f);
    private static readonly Color FighterGlow = new Color(1.4f, 0.85f, 0.2f);
    private static readonly Color HeavyGlow = new Color(1.9f, 0.35f, 0.15f);
    private static readonly Color ChuteStrobe = new Color(1.0f, 0.72f, 0.24f);

    private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
    private Missile missile;
    private bool isChute;
    private Renderer[] blisters;
    private Transform canopy;
    private Vector3 canopyFullScale = Vector3.one;
    private Light strobe;

    internal static void Attach(Missile missile)
    {
        if (missile == null || missile.definition == null || GameManager.IsHeadless) return;
        VanguardRole role = VanguardKeys.RoleOf(missile.definition.jsonKey);
        if (role != VanguardRole.Decoy && role != VanguardRole.BaitChute) return;
        if (missile.GetComponent<BaitVisuals>() != null) return;
        var vis = missile.gameObject.AddComponent<BaitVisuals>();
        vis.missile = missile;
        vis.isChute = role == VanguardRole.BaitChute;
        vis.Bind();
    }

    private void Bind()
    {
        Transform visual = missile.transform.Find("VanguardVisual");
        if (isChute)
        {
            if (visual != null)
            {
                canopy = StoreArt.Joint(visual, "Canopy");
                if (canopy != null)
                {
                    canopyFullScale = canopy.localScale;
                    canopy.localScale = canopyFullScale * 0.1f;
                }
            }
            var lampGo = new GameObject("BaitChuteStrobe");
            lampGo.transform.SetParent(missile.transform, false);
            strobe = lampGo.AddComponent<Light>();
            strobe.type = LightType.Point;
            strobe.color = ChuteStrobe;
            strobe.range = 28f;
            strobe.intensity = 3.5f;
            strobe.shadows = LightShadows.None;
            return;
        }

        if (visual == null) return;
        var found = new List<Renderer>();
        foreach (Renderer r in visual.GetComponentsInChildren<Renderer>(true))
            if (r != null && r.name.StartsWith("Blister", StringComparison.Ordinal)) found.Add(r);
        blisters = found.ToArray();
    }

    private void Update()
    {
        if (missile == null || missile.disabled)
        {
            if (strobe != null) strobe.enabled = false;
            enabled = false;
            return;
        }
        float age = missile.timeSinceSpawn;
        if (isChute)
        {
            if (canopy != null)
            {
                float open = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age / 0.8f));
                canopy.localScale = canopyFullScale * Mathf.Lerp(0.1f, 1f, open);
            }
            if (strobe != null)
            {
                float phase = Mathf.Repeat(age * 2.2f, 1f);
                strobe.intensity = phase < 0.18f ? 4.5f : 0.6f;
            }
            return;
        }

        if (blisters == null || blisters.Length == 0) return;
        BaitDrfmMode mode = MaldxService.ModeOf(missile);
        float pulse = mode == BaitDrfmMode.Passive ? 0.25f : 0.65f + 0.55f * Mathf.Sin(age * (mode == BaitDrfmMode.Heavy ? 14f : 8f));
        Color tint = mode == BaitDrfmMode.Heavy ? HeavyGlow : mode == BaitDrfmMode.Fighter ? FighterGlow : PassiveGlow;
        VfxBuild.SetPropertyColor(blisters, block, EmissionColor, tint * pulse);
    }
}
