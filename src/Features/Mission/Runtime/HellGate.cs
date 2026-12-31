using System;
using System.Collections.Generic;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.Rendering;
using Random = UnityEngine.Random;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

// shortcut: The Aperture remains single-player only; add Mirage FoldNet state sync when multiplayer pocket-dimension travel is requested
internal static class HellGate
{
    internal const string Name = "THE APERTURE";
    internal const string SealedMessage = "THE FOLD IS SEALED · SHATTER ALL THREE ANCHORS TO ESCAPE";

    private const float OrdersSeconds = 15f, FeedSeconds = 1f, SightRange = 6500f, AirSight = 14000f, MarchRange = 30000f, BaseRange = 45000f;
    private const float MaxWvrMissileRangeM = 12000f;
    private static readonly float[] SiteTurns = { 0f, 25f, -25f, 50f, -50f, 90f, -90f, 180f };
    private static readonly float[] SiteDistances = { 7000f, 9000f, 5000f, 11000f, 13000f };

    private enum StriderIntent : byte { None, ClaimBase, EngageGround, HuntPlayer }

    private struct StriderOrderState
    {
        public StriderIntent Intent;
        public GlobalPosition Goal;
        public float LockedUntil;
    }

    private static readonly List<Unit> Army = new List<Unit>(HellRules.MaxAlive);
    private static readonly List<Unit> Air = new List<Unit>(HellRules.MaxAir);
    private static readonly List<Unit> OuterPylonUnits = new List<Unit>(HellRules.OuterPylons);
    private static readonly List<GameObject> OuterPylonVisuals = new List<GameObject>(HellRules.OuterPylons);
    private static readonly Dictionary<Unit, StriderOrderState> StriderOrders = new Dictionary<Unit, StriderOrderState>(HellRules.MaxAlive);
    private static readonly HashSet<Unit> DepartingScratch = new HashSet<Unit>();

    private static VehicleDefinition cachedGroundDonor;
    private static AircraftDefinition cachedAirDonor;
    private static VehicleDefinition cachedPylonDonor;
    private static Loadout cachedWvrLoadout;
    private static AircraftDefinition cachedWvrOwner;

    private static HellPortal portal;
    private static int pendingGround, pendingAir;
    private static float nextWave, nextStream, nextOrders, nextFeed;
    private static bool faltered;
    private static int serial;
    private static int lastReportedPylons = -1;

    private static int cachedSiteFrame = -1;
    private static Aircraft cachedSiteHost;
    private static bool cachedSiteValid;
    private static Vector3 cachedSiteGround, cachedSiteToward;

    internal static event Action Defeated;

    public static int Waves, Spawned, SpawnedAir, Entered, Falters;
    internal static float OpenedAt { get; private set; }
    public static bool WasDefeated;

    public static bool Alive => portal != null && portal.Alive;
    public static HellPortal Portal => Alive ? portal : null;
    internal static IReadOnlyList<Unit> Pylons => OuterPylonUnits;
    internal static IReadOnlyList<Unit> GroundUnits => Army;
    internal static IReadOnlyList<Unit> AirUnits => Air;

    internal static int OuterPylonsAlive
    {
        get
        {
            int count = 0;
            for (int i = 0; i < OuterPylonUnits.Count; i++)
                if (OuterPylonUnits[i] != null && !OuterPylonUnits[i].disabled) count++;
            return count;
        }
    }

    internal static int ResonanceTier => HellRules.ResonanceTier(OuterPylonsAlive, HellTerritory.Count);

    public static string CannotSpawn()
    {
        if (!GameAccess.IsServer()) return "HOST ONLY";
        if (HellDimension.Inside) return SealedMessage;
        if (GhostSide.RemoteClients()) return Name + ": SINGLE PLAYER ONLY FOR NOW";
        if (!GameAccess.TryGetLiveLocalAircraft(out Aircraft host, allowEjected: true)) return Name + ": GET AIRBORNE FIRST";
        if (FindGroundDonor() == null) return Name + ": NO GROUND DONOR";
        return Site(host, out _, out _) ? null : Name + ": NO LAND IN REACH";
    }

    public static string Spawn()
    {
        string why = CannotSpawn();
        if (why != null) return why;
        if (Alive) Close(false, playFx: false);
        GameManager.GetLocalAircraft(out Aircraft host);
        if (!Site(host, out Vector3 ground, out Vector3 toward)) return Name + ": NO LAND IN REACH";
        if (HellSide.Side.Ensure() == null) return Name + ": NO FOLD SIDE";

        HellDimension.Reset();
        OpenedAt = Time.time;
        portal = HellPortal.Spawn(ground, Quaternion.LookRotation(toward, Vector3.up),
            HellRules.PortalRadius, HellRules.ApertureAltitudeAgl);
        portal.Shockwave();

        Waves = Spawned = SpawnedAir = Entered = Falters = 0;
        pendingGround = pendingAir = 0;
        WasDefeated = faltered = false;
        StriderOrders.Clear();
        nextWave = Time.time + HellRules.FirstWaveSeconds;
        nextStream = nextOrders = nextFeed = 0f;

        SpawnOuterPylons(ground, toward);
        lastReportedPylons = OuterPylonsAlive;
        portal.SetResonance(HellRules.ResonanceNormalized(ResonanceTier));

        FallenAce.Announce("THE APERTURE IS OPEN · RESONANCE TIER " + ResonanceTier);
        FallenAce.Announce("DESTROY OUTER RESONANCE PYLONS TO WEAKEN THE FOLD · FLY THROUGH TO BREACH");
        Plugin.Logger.LogInfo("[Spooktober] THE APERTURE opened " +
            (Vector3.Distance(ground, host.transform.position) / 1000f).ToString("0.0") +
            " km out at " + HellRules.ApertureAltitudeAgl.ToString("0") + "m AGL, " +
            OuterPylonUnits.Count + " Outer Resonance Pylons.");
        return Name + ": BREACH OPEN";
    }

    public static string Dismiss()
    {
        if (!Alive) return "NO BOSS";
        if (HellDimension.Inside) return SealedMessage;
        Close(false, playFx: false);
        return Name + " DISMISSED";
    }

    public static void Enter()
    {
        if (!Alive || HellDimension.Inside) return;
        if (HellDimension.Enter(portal, ResonanceTier))
        {
            Entered++;
            Plugin.Logger.LogInfo("[Spooktober] THE APERTURE: crossed into The Fold (tier " + ResonanceTier + ").");
        }
    }

    internal static bool TryReadHud(out string title, out string detail, out float bar, out HudTone tone)
    {
        if (!Alive)
        {
            title = null;
            detail = null;
            bar = -1f;
            tone = HudTone.Info;
            return false;
        }
        int remaining = Mathf.Max(0, HellRules.Anchors - HellDimension.Broken);
        bar = Mathf.Clamp01(remaining / (float)HellRules.Anchors);
        if (HellDimension.Inside)
        {
            float disturb = HellAtmosphere.AnomalyDisturbance;
            string rawTitle = "THE FOLD";
            title = disturb > 0.14f
                ? SpookText.Glitch(rawTitle, (int)(Time.unscaledTime * 8f), disturb * 0.35f)
                : rawTitle;
            if (HellDimension.Collapsing)
            {
                detail = "REALITY UNRAVELING";
                tone = HudTone.Warning;
            }
            else if (HellDimension.AnomalyTelegraphActive)
            {
                detail = "PULSE CHARGING · HIDE OR CLIMB · " + remaining + " / " + HellRules.Anchors;
                tone = HudTone.Warning;
            }
            else
            {
                detail = "SEALED · T" + HellDimension.ResonanceTier + " · " + remaining + " / " + HellRules.Anchors + " ANCHORS";
                tone = disturb > 0.35f ? HudTone.Warning : HudTone.Info;
            }
        }
        else
        {
            title = Name;
            int tier = ResonanceTier;
            int pylons = OuterPylonsAlive;
            int held = HellTerritory.Count;
            detail = "PULSE " + Mathf.Max(1, Waves) +
                " · T" + tier +
                " · " + pylons + "/" + HellRules.OuterPylons + " PYLONS" +
                (held > 0 ? " · " + held + " BLEED" : "");
            tone = tier >= 3 ? HudTone.Warning : tier == 2 ? HudTone.Caution : HudTone.Info;
        }
        return true;
    }

    internal static void Close(bool defeated, bool playFx = true)
    {
        HellDimension.Clear(true);
        HellTerritory.Clear();

        DepartingScratch.Clear();
        if (UnitRegistry.allUnits != null)
        {
            for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
            {
                Unit unit = UnitRegistry.allUnits[i];
                if (unit != null && !(unit is Building) && HellSide.Side.Owns(unit.NetworkHQ)) DepartingScratch.Add(unit);
            }
        }
        CollectOwned(DepartingScratch, Army);
        CollectOwned(DepartingScratch, Air);
        CollectOwned(DepartingScratch, OuterPylonUnits);

        var networkManager = GameAccess.NetworkManagerOrNull;
        Mirage.ServerObjectManager objects = networkManager != null ? networkManager.ServerObjectManager : null;
        int bursts = 0;
        foreach (Unit unit in DepartingScratch)
        {
            if (unit == null || unit.Identity == null || unit.Identity.NetId == 0) continue;
            if (playFx && bursts < 8)
            {
                HellDimension.SpawnPhaseBurst(unit.transform.position, gold: false);
                bursts++;
            }
            if (unit is Aircraft aircraft && aircraft.pilots != null)
            {
                for (int p = 0; p < aircraft.pilots.Length; p++)
                {
                    Pilot pilot = aircraft.pilots[p];
                    if (pilot == null) continue;
                    try { pilot.SwitchState(null); }
                    catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] Fold stop pilot " + unit.name + ": " + e.Message); }
                }
            }
            try { if (objects != null) objects.Destroy(unit.Identity, !unit.Identity.IsSceneObject); }
            catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] Fold despawn " + unit.name + ": " + e.Message); }
        }
        DepartingScratch.Clear();

        DestroyPylonVisuals();
        Army.Clear();
        Air.Clear();
        OuterPylonUnits.Clear();
        StriderOrders.Clear();
        pendingGround = pendingAir = 0;
        lastReportedPylons = -1;
        HellArmy.Clear();

        if (portal != null && portal.Alive)
        {
            if (defeated && playFx)
            {
                HellDimension.SpawnPhaseBurst(portal.Root.transform.position, gold: true);
                FoldAudio.PlayShatter(1f);
            }
            portal.Close(playFx);
        }
        portal = null;
        HellSide.Side.Forget();
        cachedSiteFrame = -1;
        cachedSiteHost = null;

        if (!defeated) return;
        WasDefeated = true;
        FallenAce.Announce("THE APERTURE HAS COLLAPSED");
        try { Defeated?.Invoke(); }
        catch (Exception e) { Plugin.Logger.LogError("[Spooktober] Aperture defeat listener: " + e); }
    }

    private static void CollectOwned(HashSet<Unit> into, List<Unit> source)
    {
        for (int i = 0; i < source.Count; i++)
        {
            Unit unit = source[i];
            if (unit != null && HellSide.Side.Owns(unit.NetworkHQ)) into.Add(unit);
        }
    }

    internal static void Forget()
    {
        HellDimension.Clear(false);
        HellAtmosphere.Clear();
        HellTerritory.Clear(false);
        HellArmy.Clear();
        HellSide.Side.Forget();
        DestroyPylonVisuals();
        if (portal != null && portal.Alive) portal.Close(playFx: false);
        portal = null;
        Army.Clear();
        Air.Clear();
        OuterPylonUnits.Clear();
        StriderOrders.Clear();
        cachedGroundDonor = null;
        cachedAirDonor = null;
        cachedPylonDonor = null;
        cachedWvrLoadout = null;
        cachedWvrOwner = null;
        DepartingScratch.Clear();
        Waves = Spawned = SpawnedAir = Entered = Falters = 0;
        pendingGround = pendingAir = 0;
        lastReportedPylons = -1;
        WasDefeated = faltered = false;
        OpenedAt = nextWave = nextStream = nextOrders = nextFeed = 0f;
        cachedSiteFrame = -1;
        cachedSiteHost = null;
    }

    internal static void Frame(float now, float dt)
    {
        if (!Alive) return;
        HellDimension.Frame(now, dt);
        if (!Alive) return;
        HellArmy.Frame(now, dt);
        HellAtmosphere.Frame();

        // Pause overworld portal, territory, pylon, and breach-pulse loops while the pilot is sealed inside The Fold.
        if (!HellDimension.Inside)
        {
            HellTerritory.Frame(now);
            SyncOuterPylons(now);
            portal.Frame(now, OuterPylonUnits);
            Prune(Army);
            Prune(Air);

            if (Waves > 0 && Army.Count == 0 && Air.Count == 0 && pendingGround == 0 && pendingAir == 0 && !faltered)
            {
                faltered = true;
                Falters++;
                nextWave += HellRules.FalterSeconds;
                FallenAce.Announce("THE APERTURE FALTERS");
            }
            if (now >= nextWave)
            {
                nextWave = now + HellRules.PulseDelay(Waves, OuterPylonsAlive, HellTerritory.Count, HellDimension.Broken);
                BreachPulse();
            }
            if ((pendingGround > 0 || pendingAir > 0) && now >= nextStream)
            {
                nextStream = now + HellRules.StreamSeconds;
                if (pendingGround > 0)
                {
                    pendingGround--;
                    EmitGroundStrider();
                }
                else
                {
                    pendingAir--;
                    EmitAirShard();
                }
            }
            if (now >= nextOrders)
            {
                nextOrders = now + OrdersSeconds;
                for (int i = 0; i < Army.Count; i++) March(Army[i], now);
            }
            if (now >= nextFeed)
            {
                nextFeed = now + FeedSeconds;
                Feed();
            }
            FlyThrough();
        }
    }

    private static void SyncOuterPylons(float now)
    {
        int alive = 0;
        for (int i = 0; i < OuterPylonUnits.Count; i++)
        {
            Unit pylon = OuterPylonUnits[i];
            bool ok = pylon != null && !pylon.disabled;
            if (ok) alive++;
            if (i < OuterPylonVisuals.Count && OuterPylonVisuals[i] != null)
            {
                GameObject vis = OuterPylonVisuals[i];
                if (vis.activeSelf != ok)
                {
                    vis.SetActive(ok);
                    if (!ok)
                    {
                        HellDimension.SpawnPhaseBurst(vis.transform.position + Vector3.up * 26f, gold: true);
                        FoldAudio.PlayShatter(0.95f);
                    }
                }
                else if (ok)
                {
                    vis.transform.localRotation = Quaternion.Euler(0f, (now * 10f + i * 120f) % 360f, 0f);
                }
            }
        }

        if (lastReportedPylons >= 0 && alive < lastReportedPylons)
        {
            int tier = ResonanceTier;
            portal?.SetResonance(HellRules.ResonanceNormalized(tier));
            FallenAce.Announce("RESONANCE PYLON SHATTERED · RESONANCE TIER " + tier + " (" + alive + "/" + HellRules.OuterPylons + " REMAIN)");
        }
        lastReportedPylons = alive;
        portal?.SetResonance(HellRules.ResonanceNormalized(ResonanceTier));
    }

    private static void Prune(List<Unit> list)
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            Unit u = list[i];
            if (u == null || u.disabled || !HellSide.Side.Owns(u.NetworkHQ))
            {
                if (u != null) StriderOrders.Remove(u);
                list.RemoveAt(i);
            }
        }
    }

    private static void BreachPulse()
    {
        int pylons = OuterPylonsAlive;
        int held = HellTerritory.Count;
        int broken = HellDimension.Broken;
        int tier = HellRules.ResonanceTier(pylons, held);

        int ground = HellRules.PulseGroundToSpawn(Waves, Army.Count + pendingGround, pylons, held, broken);
        int air = HellRules.PulseAirToSpawn(Waves, Air.Count + pendingAir, pylons, held, broken);
        if (ground + air == 0) return;

        pendingGround += ground;
        pendingAir += air;

        FallenAce.Announce(HellRules.Banner(Waves, tier));
        Waves++;
        faltered = false;
        portal.SetScale(HellRules.GateScale(Waves));
        portal.Shockwave();
        FoldAudio.PlayCrossing(0.45f);
    }

    private static void EmitGroundStrider()
    {
        FactionHQ foldHq = HellSide.Side.HQ;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        VehicleDefinition def = FindGroundDonor();
        if (foldHq == null || spawner == null || def == null || portal == null) return;

        Transform gate = portal.Root.transform;
        Vector3 forward = MissionUnitOps.Flat(gate.forward);
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Quaternion facing = Quaternion.LookRotation(forward, Vector3.up);
        Vector3 foot = portal.GroundAnchor;
        Vector3 want = foot + 0.75f * Random.Range(-portal.Radius, portal.Radius) * right +
            forward * (portal.Radius * portal.Scale + Random.Range(45f, 110f));
        Vector3 at = GroundPlacement.TryPlace(def, want, facing, out Vector3 free) ? free : Ground(want);

        string unique = "FOLD:STRIDER:" + ++serial;
        try
        {
            Unit unit = spawner.SpawnVehicle(def.unitPrefab, at.ToGlobalPosition(), facing, Vector3.zero, foldHq, unique, 1f, true, null);
            if (unit == null) return;
            // shortcut: 0.35 stopped syncing Unit.unitName, so only the host shows this label; send it over NetHub if clients need it.
            unit.unitName = HellRules.GroundUnitName;
            Army.Add(unit);
            Spawned++;
            HellArmy.Enlist(unit);
            March(unit, Time.time);
            HellDimension.SpawnPhaseBurst(unit.transform.position + Vector3.up * 3f, gold: false);
        }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] Null Strider spawn " + unique + ": " + e.Message); }
    }

    private static void EmitAirShard()
    {
        FactionHQ foldHq = HellSide.Side.HQ;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        AircraftDefinition flyer = FindAirDonor();
        if (foldHq == null || spawner == null || flyer == null || portal == null) return;

        Transform gate = portal.Root.transform;
        Vector3 forward = MissionUnitOps.Flat(gate.forward);
        Quaternion facing = Quaternion.LookRotation(forward, Vector3.up);
        float speed = MissionUnitOps.CruiseSpeed(flyer);
        Vector3 at = gate.position + forward * (portal.Radius * portal.Scale + 40f) + Vector3.up * Random.Range(-15f, 45f);
        Loadout wvrLoadout = BuildWvrLoadout(flyer);

        string unique = "FOLD:SHARD:" + ++serial;
        try
        {
            Unit unit = spawner.SpawnAircraft(null, flyer.unitPrefab, wvrLoadout, 1f, default,
                at.ToGlobalPosition(), facing, forward * speed, null, foldHq, unique, 1f, 1f);
            if (unit == null) return;
            unit.unitName = HellRules.AirUnitName;
            MissionUnitOps.WakeAi((Aircraft)unit);
            Air.Add(unit);
            Spawned++;
            SpawnedAir++;
            HellArmy.Enlist(unit);
            HellDimension.SpawnPhaseBurst(at, gold: false);
        }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] Rift Shard spawn " + unique + ": " + e.Message); }
    }

    private static void SpawnOuterPylons(Vector3 ground, Vector3 toward)
    {
        FactionHQ foldHq = HellSide.Side.HQ;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        VehicleDefinition def = FindPylonDonor();
        if (foldHq == null || spawner == null || def == null) return;

        OuterPylonUnits.Clear();
        DestroyPylonVisuals();
        Material[] mats = SpookAssets.OverworldSurfaceMaterials;
        Material obsMat = mats != null && mats.Length > 0 ? mats[0] : null;
        Material glowMat = mats != null && mats.Length > 2 && mats[2] != null ? mats[2] : (mats != null && mats.Length > 1 ? mats[1] : obsMat);

        for (int i = 0; i < HellRules.OuterPylons; i++)
        {
            Vector3 outward = Quaternion.Euler(0f, 30f + i * (360f / HellRules.OuterPylons), 0f) * toward;
            Quaternion facing = Quaternion.LookRotation(outward, Vector3.up);
            Vector3 want = ground + outward * HellRules.OuterPylonRing;
            Vector3 at = GroundPlacement.TryPlace(def, want, facing, out Vector3 free) ? free : Ground(want);
            try
            {
                GroundVehicle pylon = spawner.SpawnVehicle(def.unitPrefab, at.ToGlobalPosition(), facing, Vector3.zero, foldHq,
                    "FOLD:OUTER-PYLON:" + (i + 1) + ":" + ++serial, 1f, true, null);
                if (pylon == null) continue;
                pylon.unitName = "RESONANCE PYLON " + (i + 1);
                pylon.SetHoldPosition(true);
                OuterPylonUnits.Add(pylon);
                HellArmy.HideStockVisuals(pylon);

                if (Datum.origin != null)
                {
                    var vis = new GameObject("OuterPylonVisual_" + i, typeof(MeshFilter), typeof(MeshRenderer));
                    vis.transform.SetParent(Datum.origin, false);
                    vis.transform.position = at;
                    vis.transform.localScale = Vector3.one * 34f;
                    vis.GetComponent<MeshFilter>().sharedMesh = FoldMeshKit.OuterPylon;
                    MeshRenderer mr = vis.GetComponent<MeshRenderer>();
                    if (obsMat != null) mr.sharedMaterials = new[] { obsMat, glowMat };
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    OuterPylonVisuals.Add(vis);
                }
            }
            catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] Outer Resonance Pylon spawn: " + e.Message); }
        }
    }

    private static void DestroyPylonVisuals()
    {
        for (int i = 0; i < OuterPylonVisuals.Count; i++)
            if (OuterPylonVisuals[i] != null) UnityEngine.Object.Destroy(OuterPylonVisuals[i]);
        OuterPylonVisuals.Clear();
    }

    // Clean FSM order driver for Null Striders with minimum hold hysteresis so units never flicker between goals.
    private static void March(Unit unit, float now)
    {
        if (!(unit is GroundVehicle vehicle) || vehicle.disabled || vehicle.UnitCommand == null) return;
        StriderOrders.TryGetValue(unit, out StriderOrderState state);

        Vector3 at = unit.transform.position;
        if (state.Intent != StriderIntent.None && now < state.LockedUntil)
        {
            Vector3 currentGoal = state.Goal.ToLocalPosition();
            if ((currentGoal - at).sqrMagnitude > 220f * 220f)
                return;
        }

        StriderIntent nextIntent = StriderIntent.None;
        GlobalPosition goal = default;
        float nearest = BaseRange;

        foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
        {
            if (airbase == null || airbase.center == null || airbase.CurrentHQ == null || HellSide.Side.Owns(airbase.CurrentHQ)) continue;
            Vector3 abPos = airbase.center.position;
            float distance = Vector3.Distance(abPos, at);
            if (distance >= nearest) continue;
            if (Ground((at + abPos) * 0.5f).y <= Datum.LocalSeaY - 2f) continue;
            nearest = distance;
            goal = abPos.ToGlobalPosition();
            nextIntent = StriderIntent.ClaimBase;
        }

        if (nextIntent == StriderIntent.None && UnitRegistry.allUnits != null)
        {
            nearest = MarchRange;
            for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
            {
                Unit other = UnitRegistry.allUnits[i];
                if (!Enemy(other) || other is Aircraft || other is PilotDismounted) continue;
                float distance = Vector3.Distance(other.transform.position, at);
                if (distance >= nearest) continue;
                nearest = distance;
                goal = other.GlobalPosition();
                nextIntent = StriderIntent.EngageGround;
            }
        }

        if (nextIntent == StriderIntent.None && GameManager.GetLocalAircraft(out Aircraft host) && host != null)
        {
            goal = Ground(host.transform.position).ToGlobalPosition();
            nextIntent = StriderIntent.HuntPlayer;
        }

        if (nextIntent == StriderIntent.None) return;

        StriderOrders[unit] = new StriderOrderState
        {
            Intent = nextIntent,
            Goal = goal,
            LockedUntil = now + 24f
        };
        vehicle.SetHoldPosition(false);
        vehicle.UnitCommand.SetDestination(goal, true);
    }

    private static void Feed()
    {
        FactionHQ foldHq = HellSide.Side.HQ;
        if (foldHq == null) return;
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (hq == null || hq == foldHq) continue;
            FeedList(hq, Army);
            FeedList(hq, Air);
            FeedList(hq, OuterPylonUnits);
        }
        if (GhostSide.Side.HQ != null)
        {
            FeedList(GhostSide.Side.HQ, Army);
            FeedList(GhostSide.Side.HQ, Air);
            FeedList(GhostSide.Side.HQ, OuterPylonUnits);
        }
        if (UnitRegistry.allUnits == null) return;
        for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
        {
            Unit other = UnitRegistry.allUnits[i];
            if (!Enemy(other)) continue;
            Vector3 there = other.transform.position;
            if (Near(Army, there, SightRange) || Near(OuterPylonUnits, there, SightRange) || Near(Air, there, AirSight))
                MissionUnitOps.FeedTracking(foldHq, other);
        }
    }

    private static void FeedList(FactionHQ hq, List<Unit> list)
    {
        for (int i = 0; i < list.Count; i++) MissionUnitOps.FeedTracking(hq, list[i]);
    }

    private static bool Near(List<Unit> units, Vector3 there, float range)
    {
        float rangeSq = range * range;
        for (int i = 0; i < units.Count; i++)
        {
            Unit unit = units[i];
            if (unit != null && (unit.transform.position - there).sqrMagnitude < rangeSq) return true;
        }
        return false;
    }

    private static bool Enemy(Unit unit) => unit != null && !unit.disabled && HellSide.IsHostile(unit.NetworkHQ);

    private static void FlyThrough()
    {
        if (!GameAccess.TryGetLiveLocalAircraft(out Aircraft host, allowEjected: true)) return;
        Transform gate = portal.Root.transform;
        Vector3 rel = host.transform.position - gate.position;
        float across = new Vector2(rel.x, rel.z).magnitude;
        if (HellRules.EnteredRift(rel.y, across, portal.Radius * portal.Scale)) Enter();
    }

    /// <summary>Strips 40 km BVR/radar missiles, bombs, and nuclear stores from Rift Shard donors, keeping only guns and short-range WVR missiles.</summary>
    internal static Loadout BuildWvrLoadout(AircraftDefinition flyer)
    {
        if (flyer == null) return null;
        if (cachedWvrOwner == flyer && cachedWvrLoadout != null) return cachedWvrLoadout;

        Loadout preset = flyer.aircraftParameters != null ? flyer.aircraftParameters.DefaultPlayerLoadout : null;
        if (preset == null) MissionUnitOps.DefaultLoadout(flyer, out preset, out _);
        if (preset == null || preset.mounts == null) return null;

        var mounts = new List<Loadout.Mount>(preset.mounts.Count);
        for (int i = 0; i < preset.mounts.Count; i++)
        {
            Loadout.Mount mount = preset.mounts[i];
            WeaponInfo info = mount.WeaponMount != null ? mount.WeaponMount.info : null;
            if (info == null)
            {
                mounts.Add(Loadout.Mount.Empty);
                continue;
            }
            bool keepGun = info.gun;
            bool keepWvr = info.missile &&
                !info.overHorizon &&
                !info.nuclear &&
                !info.strategic &&
                !info.bomb &&
                !info.glideBomb &&
                !info.laserGuided &&
                info.targetRequirements.maxRange <= MaxWvrMissileRangeM;
            mounts.Add(keepGun || keepWvr ? mount : Loadout.Mount.Empty);
        }

        cachedWvrOwner = flyer;
        cachedWvrLoadout = new Loadout(mounts);
        return cachedWvrLoadout;
    }

    internal static VehicleDefinition FindGroundDonor()
    {
        if (cachedGroundDonor != null) return cachedGroundDonor;
        cachedGroundDonor = FindFirstVehicle(HellRules.GroundDonorKeys);
        return cachedGroundDonor;
    }

    internal static VehicleDefinition FindPylonDonor()
    {
        if (cachedPylonDonor != null) return cachedPylonDonor;
        cachedPylonDonor = FindFirstVehicle(HellRules.PylonDonorKeys);
        return cachedPylonDonor;
    }

    internal static AircraftDefinition FindAirDonor()
    {
        if (cachedAirDonor != null) return cachedAirDonor;
        Encyclopedia book = Encyclopedia.i;
        if (book == null || book.aircraft == null) return null;

        AircraftDefinition fallback = null;
        string[] hints = HellRules.AirDonorHints;
        for (int h = 0; h < hints.Length; h++)
        {
            string hint = hints[h];
            foreach (AircraftDefinition def in book.aircraft)
            {
                if (def == null || def.unitPrefab == null || def.unitName == null) continue;
                if (def.unitName.Contains(hint, StringComparison.OrdinalIgnoreCase))
                {
                    cachedAirDonor = def;
                    return cachedAirDonor;
                }
                if (fallback == null && def.aircraftParameters != null && def.aircraftParameters.takeoffSpeed > 20f)
                    fallback = def;
            }
        }
        cachedAirDonor = fallback;
        return cachedAirDonor;
    }

    private static VehicleDefinition FindFirstVehicle(string[] keys)
    {
        Encyclopedia book = Encyclopedia.i;
        if (book == null || book.vehicles == null || keys == null) return null;
        for (int k = 0; k < keys.Length; k++)
        {
            string key = keys[k];
            foreach (VehicleDefinition def in book.vehicles)
                if (def != null && def.unitPrefab != null && string.Equals(def.jsonKey, key, StringComparison.OrdinalIgnoreCase))
                    return def;
        }
        return null;
    }

    private static bool Site(Aircraft host, out Vector3 ground, out Vector3 toward)
    {
        if (cachedSiteFrame == Time.frameCount && cachedSiteHost == host)
        {
            ground = cachedSiteGround;
            toward = cachedSiteToward;
            return cachedSiteValid;
        }

        cachedSiteFrame = Time.frameCount;
        cachedSiteHost = host;
        Vector3 from = host.transform.position;
        Vector3 ahead = MissionUnitOps.Flat(host.transform.forward);
        for (int t = 0; t < SiteTurns.Length; t++)
        {
            Quaternion rot = Quaternion.Euler(0f, SiteTurns[t], 0f);
            for (int d = 0; d < SiteDistances.Length; d++)
            {
                Vector3 probe = from + rot * ahead * SiteDistances[d];
                if (!GroundPlacement.DryGround(Ground(probe) + Vector3.up * 2f, out ground)) continue;
                if (GroundPlacement.ObstructsAirfield(ground, HellRules.PortalRadius + 60f)) continue;
                toward = MissionUnitOps.Flat(from - ground);
                cachedSiteGround = ground;
                cachedSiteToward = toward;
                cachedSiteValid = true;
                return true;
            }
        }
        ground = toward = default;
        cachedSiteGround = cachedSiteToward = default;
        cachedSiteValid = false;
        return false;
    }

    private static Vector3 Ground(Vector3 at)
    {
        var origin = new Vector3(at.x, Datum.LocalSeaY + 9000f, at.z);
        for (int i = 0; i < 4 && Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 18000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore); i++)
        {
            if (!HellDimension.IsSurface(hit.collider))
                return hit.point.y > Datum.LocalSeaY ? hit.point : new Vector3(at.x, Datum.LocalSeaY, at.z);
            origin = hit.point + Vector3.down;
        }
        return new Vector3(at.x, Datum.LocalSeaY, at.z);
    }
}

internal sealed class HellGateDirector : ITickRunner, ISceneService
{
    public void ResetForScene() => HellGate.Forget();

    internal static void Dispose()
    {
        HellGate.Close(false, playFx: false);
        HellAtmosphere.Clear();
    }

    public void Tick(float dt)
    {
        if (!HellGate.Alive)
        {
            HellAtmosphere.Fade();
            return;
        }
        if (!GameAccess.IsServer()) return;
        if (GhostSide.RemoteClients())
        {
            HellGate.Close(false, playFx: false);
            Plugin.Logger.LogWarning("[Spooktober] THE APERTURE closed: a remote player joined (single player only for now).");
            FallenAce.Announce("THE APERTURE CLOSED: A PLAYER JOINED");
            return;
        }
        try { HellGate.Frame(Time.time, dt); }
        catch (Exception e)
        {
            Plugin.Logger.LogError("[Spooktober] THE APERTURE director: " + e);
            HellGate.Close(false, playFx: false);
            FallenAce.Announce("THE APERTURE COLLAPSED");
        }
    }
}
