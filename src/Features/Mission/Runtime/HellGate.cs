using System;
using System.Collections.Generic;
using NuclearOption.SavedMission;
using UnityEngine;
using Random = UnityEngine.Random;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

// shortcut: Hell's Army remains single-player only; add Mirage HellNet state sync when multiplayer pocket-dimension travel is requested
internal static class HellGate
{
    internal const string Name = "HELL'S ARMY";
    internal const string SealedMessage = "HELL IS SEALED · BREAK THE RIFT ANCHORS TO ESCAPE";
    private const float OrdersSeconds = 15f, FeedSeconds = 1f, SightRange = 6000f, AirSight = 15000f, MarchRange = 30000f, BaseRange = 45000f;
    private static readonly float[] SiteTurns = { 0f, 25f, -25f, 50f, -50f, 90f, -90f, 180f };
    private static readonly float[] SiteDistances = { 7000f, 9000f, 5000f, 11000f, 13000f };

    private static readonly List<Unit> Army = new List<Unit>(), Air = new List<Unit>(), Wardens = new List<Unit>();
    private static readonly Queue<UnitDefinition> PendingGround = new Queue<UnitDefinition>(), PendingAir = new Queue<UnitDefinition>();
    private static readonly List<UnitDefinition> Pool = new List<UnitDefinition>();
    private static readonly Dictionary<string, VehicleDefinition> Known = new Dictionary<string, VehicleDefinition>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, AircraftDefinition> Flyers = new Dictionary<string, AircraftDefinition>(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<Unit> DepartingScratch = new HashSet<Unit>();

    private static HellPortal portal;
    private static float nextWave, nextStream, nextOrders, nextFeed;
    private static bool faltered;
    private static int serial;

    private static int cachedSiteFrame = -1;
    private static global::Aircraft cachedSiteHost;
    private static bool cachedSiteValid;
    private static Vector3 cachedSiteGround, cachedSiteToward;

    internal static event Action Defeated;

    public static int Waves, Spawned, SpawnedAir, Entered, Falters;
    internal static float OpenedAt { get; private set; }
    public static bool WasDefeated;
    public static HellTheme LastTheme;

    public static bool Alive => portal != null && portal.Alive;
    public static HellPortal Portal => Alive ? portal : null;
    public static IReadOnlyList<Unit> Units => Army;
    public static IReadOnlyList<Unit> Aircraft => Air;

    public static string CannotSpawn()
    {
        if (!GameAccess.IsServer()) return "HOST ONLY";
        if (HellDimension.Inside) return SealedMessage;
        if (GhostSide.RemoteClients()) return Name + ": SINGLE PLAYER ONLY FOR NOW";
        if (!GameManager.GetLocalAircraft(out global::Aircraft host) || host == null || host.disabled) return Name + ": GET AIRBORNE FIRST";
        if (Roll(HellTheme.Horde, false).Count == 0) return Name + ": NO VEHICLES";
        return Site(host, out _, out _) ? null : Name + ": NO LAND IN REACH";
    }

    public static string Spawn()
    {
        string why = CannotSpawn();
        if (why != null) return why;
        if (Alive) Close(false, playFx: false);
        GameManager.GetLocalAircraft(out global::Aircraft host);
        if (!Site(host, out Vector3 ground, out Vector3 toward)) return Name + ": NO LAND IN REACH";
        if (HellSide.Side.Ensure() == null) return Name + ": NO HELL SIDE";
        HellDimension.Reset();
        OpenedAt = Time.time;
        portal = HellPortal.Spawn(ground + Vector3.up * 3f, Quaternion.LookRotation(toward, Vector3.up),
            HellRules.PortalRadius);
        portal.Shockwave();
        Waves = Spawned = SpawnedAir = Entered = Falters = 0;
        WasDefeated = faltered = false;
        PendingGround.Clear();
        PendingAir.Clear();
        nextWave = Time.time + HellRules.FirstWaveSeconds;
        nextStream = nextOrders = nextFeed = 0f;
        PostWardens(ground, toward);
        FallenAce.Announce("THE GATE IS OPEN");
        FallenAce.Announce("ONE-WAY RIFT · BREAK ALL THREE ANCHORS TO RETURN");
        Plugin.Logger.LogInfo("[Spooktober] HELL'S ARMY gate opened " + (Vector3.Distance(ground, host.transform.position) / 1000f).ToString("0.0") +
                              " km out, " + Wardens.Count + " wardens.");
        return Name + ": THE GATE IS OPEN";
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
        if (HellDimension.Enter(portal))
        {
            Entered++;
            Plugin.Logger.LogInfo("[Spooktober] HELL'S ARMY: entered the Hell dimension.");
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
            title = "HELL CALDERA";
            detail = HellDimension.Collapsing ? "CALDERA COLLAPSING" : "SEALED · " + remaining + " / " + HellRules.Anchors + " ANCHORS";
            tone = HudTone.Warning;
        }
        else
        {
            title = Name;
            int held = HellTerritory.Count;
            detail = "WAVE " + Mathf.Max(1, Waves) +
                (held > 0 ? " · " + held + (held == 1 ? " BASE" : " BASES") : "") +
                " · " + remaining + " ANCHORS";
            tone = held > 0 ? HudTone.Warning : HudTone.Caution;
        }
        return true;
    }

    internal static void Close(bool defeated, bool playFx = true)
    {
        HellDimension.Clear(true);
        HellAtmosphere.Clear();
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
        CollectOwned(DepartingScratch, Wardens);

        var networkManager = GameAccess.NetworkManagerOrNull;
        Mirage.ServerObjectManager objects = networkManager != null ? networkManager.ServerObjectManager : null;
        int bursts = 0;
        foreach (Unit unit in DepartingScratch)
        {
            if (unit == null || unit.Identity == null || unit.Identity.NetId == 0) continue;
            if (playFx && bursts < 8)
            {
                Burst(unit.transform.position);
                bursts++;
            }
            if (unit is global::Aircraft aircraft && aircraft.pilots != null)
            {
                for (int p = 0; p < aircraft.pilots.Length; p++)
                {
                    Pilot pilot = aircraft.pilots[p];
                    if (pilot == null) continue;
                    try { pilot.SwitchState(null); }
                    catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] HELL'S ARMY stop pilot " + unit.name + ": " + e.Message); }
                }
            }
            try { if (objects != null) objects.Destroy(unit.Identity, !unit.Identity.IsSceneObject); }
            catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] HELL'S ARMY despawn " + unit.name + ": " + e.Message); }
        }
        DepartingScratch.Clear();

        Army.Clear();
        Air.Clear();
        Wardens.Clear();
        PendingGround.Clear();
        PendingAir.Clear();
        HellArmy.Clear();
        if (portal != null && portal.Alive) portal.Close(playFx);
        portal = null;
        HellSide.Side.Forget();
        cachedSiteFrame = -1;
        cachedSiteHost = null;
        if (!defeated) return;
        WasDefeated = true;
        FallenAce.Announce("THE GATE IS SHUT");
        try { Defeated?.Invoke(); }
        catch (Exception e) { Plugin.Logger.LogError("[Spooktober] HELL'S ARMY defeat listener: " + e); }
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
        if (portal != null && portal.Alive) portal.Close(playFx: false);
        portal = null;
        Army.Clear();
        Air.Clear();
        Wardens.Clear();
        PendingGround.Clear();
        PendingAir.Clear();
        Known.Clear();
        Flyers.Clear();
        DepartingScratch.Clear();
        Waves = Spawned = SpawnedAir = Entered = Falters = 0;
        WasDefeated = faltered = false;
        OpenedAt = nextWave = nextStream = nextOrders = nextFeed = 0f;
        cachedSiteFrame = -1;
        cachedSiteHost = null;
    }

    internal static void Frame(float now)
    {
        if (!Alive) return;
        HellDimension.Frame(now);
        if (!Alive) return;
        HellTerritory.Frame(now);
        HellArmy.Frame(now);
        HellAtmosphere.Frame();

        Prune(Army);
        Prune(Air);
        Prune(Wardens);

        if (Waves > 0 && Army.Count == 0 && Air.Count == 0 && PendingGround.Count == 0 && PendingAir.Count == 0 && !faltered)
        {
            faltered = true;
            Falters++;
            nextWave += HellRules.FalterSeconds;
            FallenAce.Announce("THE GATE FALTERS");
        }
        if (now >= nextWave)
        {
            nextWave = now + HellRules.InvasionDelay(Waves, HellTerritory.Count, HellDimension.Broken);
            Wave();
        }
        if ((PendingGround.Count > 0 || PendingAir.Count > 0) && now >= nextStream)
        {
            nextStream = now + HellRules.StreamSeconds;
            UnitDefinition nextDef = PendingGround.Count > 0 ? PendingGround.Dequeue() : PendingAir.Dequeue();
            Emit(nextDef);
        }
        if (now >= nextOrders)
        {
            nextOrders = now + OrdersSeconds;
            for (int i = 0; i < Army.Count; i++) March(Army[i]);
        }
        if (now >= nextFeed)
        {
            nextFeed = now + FeedSeconds;
            Feed();
        }
        if (!HellDimension.Inside) FlyThrough();
    }

    private static void Prune(List<Unit> list)
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            Unit u = list[i];
            if (u == null || u.disabled || !HellSide.Side.Owns(u.NetworkHQ))
                list.RemoveAt(i);
        }
    }

    private static void Wave()
    {
        HellTheme theme = HellRules.Theme(Waves);
        int ground = HellRules.InvasionToSpawn(Waves, Army.Count + PendingGround.Count, HellTerritory.Count, HellDimension.Broken);
        int air = HellRules.AirToSpawn(Waves, Air.Count + PendingAir.Count);
        List<UnitDefinition> pool = Roll(theme, false);
        for (int i = 0; i < ground && pool.Count > 0 && Army.Count + PendingGround.Count < HellRules.MaxAlive; i++)
            PendingGround.Enqueue(pool[Random.Range(0, pool.Count)]);
        pool = Roll(theme, true);
        for (int i = 0; i < air && pool.Count > 0 && Air.Count + PendingAir.Count < HellRules.MaxAir; i++)
            PendingAir.Enqueue(pool[Random.Range(0, pool.Count)]);
        if (ground + air == 0) return;
        FallenAce.Announce(HellRules.Banner(Waves));
        if (theme == HellTheme.Skyfire) FallenAce.Announce("THEY ARE AIMING AT THE SKY");
        else if (theme == HellTheme.Horde) FallenAce.Announce("THE RIFT WIDENS");
        else if (air > 0 && Waves == 1) FallenAce.Announce("SOMETHING IS FLYING OUT OF IT");
        LastTheme = theme;
        Waves++;
        faltered = false;
        portal.SetScale(HellRules.GateScale(Waves));
        portal.Shockwave();
    }

    private static void Emit(UnitDefinition definition)
    {
        FactionHQ hell = HellSide.Side.HQ;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (hell == null || spawner == null || definition == null) return;
        Transform gate = portal.Root.transform;
        Vector3 forward = MissionUnitOps.Flat(gate.forward);
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Quaternion facing = Quaternion.LookRotation(forward, Vector3.up);
        string name = "HELL:" + (definition.jsonKey ?? definition.unitName ?? "unit") + ":" + ++serial;
        Unit unit = null;
        try
        {
            if (definition is AircraftDefinition flyer)
            {
                float speed = MissionUnitOps.CruiseSpeed(flyer);
                bool rotor = speed < 60f;
                Vector3 at = gate.position + forward * (portal.Radius * portal.Scale + 30f) + Vector3.up * (rotor ? 80f : 180f);
                MissionUnitOps.DefaultLoadout(flyer, out Loadout loadout, out _);
                unit = spawner.SpawnAircraft(null, flyer.unitPrefab, loadout, 1f, default, at.ToGlobalPosition(), facing,
                    forward * speed, null, hell, name, 1f, 1f);
                if (unit != null)
                {
                    MissionUnitOps.WakeAi((global::Aircraft)unit);
                    Air.Add(unit);
                    SpawnedAir++;
                }
            }
            else
            {
                Vector3 foot = gate.position - Vector3.up * 3f;
                Vector3 want = foot + 0.8f * Random.Range(-portal.Radius, portal.Radius) * right +
                    forward * (portal.Radius * portal.Scale + Random.Range(40f, 90f));
                Vector3 at = GroundPlacement.TryPlace(definition, want, facing, out Vector3 free) ? free : Ground(want);
                unit = spawner.SpawnVehicle(definition.unitPrefab, at.ToGlobalPosition(), facing, Vector3.zero, hell, name, 1f, true, null);
                if (unit != null)
                {
                    Army.Add(unit);
                    March(unit);
                }
            }
        }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] HELL'S ARMY spawn " + name + ": " + e.Message); }
        if (unit == null) return;
        Spawned++;
        HellArmy.Enlist(unit);
        Burst(unit.transform.position + Vector3.up * 3f);
    }

    private static void PostWardens(Vector3 ground, Vector3 toward)
    {
        EnsureCatalog();
        FactionHQ hell = HellSide.Side.HQ;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (hell == null || spawner == null) return;
        Wardens.Clear();
        for (int i = 0; i < HellRules.Wardens; i++)
        {
            if (!Known.TryGetValue(HellRules.WardenKeys[i % HellRules.WardenKeys.Length], out VehicleDefinition definition)) continue;
            Vector3 outward = Quaternion.Euler(0f, 45f + i * 360f / HellRules.Wardens, 0f) * toward;
            Quaternion facing = Quaternion.LookRotation(outward, Vector3.up);
            Vector3 want = ground + outward * HellRules.WardenRing;
            Vector3 at = GroundPlacement.TryPlace(definition, want, facing, out Vector3 free) ? free : Ground(want);
            try
            {
                GroundVehicle unit = spawner.SpawnVehicle(definition.unitPrefab, at.ToGlobalPosition(), facing, Vector3.zero, hell,
                    "HELL:WARDEN:" + ++serial, 1f, true, null);
                if (unit == null) continue;
                unit.SetHoldPosition(true);
                Wardens.Add(unit);
                HellArmy.Enlist(unit);
            }
            catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] HELL'S ARMY warden: " + e.Message); }
        }
    }

    private static void March(Unit unit)
    {
        if (!(unit is GroundVehicle vehicle) || vehicle.disabled || vehicle.UnitCommand == null) return;
        Vector3 at = unit.transform.position;
        GlobalPosition goal = default;
        bool found = false;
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
            found = true;
        }
        if (!found && UnitRegistry.allUnits != null)
        {
            nearest = MarchRange;
            for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
            {
                Unit other = UnitRegistry.allUnits[i];
                if (!Enemy(other) || other is global::Aircraft || other is PilotDismounted) continue;
                float distance = Vector3.Distance(other.transform.position, at);
                if (distance >= nearest) continue;
                nearest = distance;
                goal = other.GlobalPosition();
                found = true;
            }
        }
        if (!found && GameManager.GetLocalAircraft(out global::Aircraft host) && host != null)
        {
            goal = Ground(host.transform.position).ToGlobalPosition();
            found = true;
        }
        if (!found) return;
        vehicle.SetHoldPosition(false);
        vehicle.UnitCommand.SetDestination(goal, true);
    }

    private static void Feed()
    {
        FactionHQ hell = HellSide.Side.HQ;
        if (hell == null) return;
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (hq == null || hq == hell) continue;
            FeedList(hq, Army);
            FeedList(hq, Air);
            FeedList(hq, Wardens);
        }
        if (GhostSide.Side.HQ != null)
        {
            FeedList(GhostSide.Side.HQ, Army);
            FeedList(GhostSide.Side.HQ, Air);
            FeedList(GhostSide.Side.HQ, Wardens);
        }
        if (UnitRegistry.allUnits == null) return;
        for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
        {
            Unit other = UnitRegistry.allUnits[i];
            if (!Enemy(other)) continue;
            Vector3 there = other.transform.position;
            if (Near(Army, there, SightRange) || Near(Wardens, there, SightRange) || Near(Air, there, AirSight))
                MissionUnitOps.FeedTracking(hell, other);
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
        if (!GameManager.GetLocalAircraft(out global::Aircraft host) || host == null || host.disabled) return;
        Transform gate = portal.Root.transform;
        Vector3 rel = host.transform.position - gate.position;
        float across = new Vector2(rel.x, rel.z).magnitude;
        if (HellRules.EnteredRift(rel.y, across, portal.Radius * portal.Scale)) Enter();
    }

    private static void EnsureCatalog()
    {
        Encyclopedia book = Encyclopedia.i;
        if (Known.Count == 0 && book != null && book.vehicles != null)
            foreach (VehicleDefinition definition in book.vehicles)
                if (definition != null && definition.unitPrefab != null && !string.IsNullOrEmpty(definition.jsonKey))
                    Known[definition.jsonKey] = definition;
    }

    private static List<UnitDefinition> Roll(HellTheme theme, bool air)
    {
        EnsureCatalog();
        Pool.Clear();
        if (!air)
        {
            string[] roster = HellRules.Roster(theme);
            for (int i = 0; i < roster.Length; i++)
                if (Known.TryGetValue(roster[i], out VehicleDefinition definition)) Pool.Add(definition);
            return Pool;
        }
        Encyclopedia book = Encyclopedia.i;
        string[] airRoster = HellRules.AirRoster(theme);
        for (int i = 0; i < airRoster.Length; i++)
        {
            string word = airRoster[i];
            if (!Flyers.TryGetValue(word, out AircraftDefinition found) && book != null && book.aircraft != null)
            {
                foreach (AircraftDefinition definition in book.aircraft)
                    if (definition != null && definition.unitPrefab != null && definition.unitName != null &&
                        definition.unitName.Contains(word, StringComparison.OrdinalIgnoreCase))
                    {
                        found = definition;
                        break;
                    }
                Flyers[word] = found;
            }
            if (found != null) Pool.Add(found);
        }
        return Pool;
    }

    private static bool Site(global::Aircraft host, out Vector3 ground, out Vector3 toward)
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
                if (GroundPlacement.ObstructsAirfield(ground, HellRules.PortalRadius + 40f)) continue;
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

    private static void Burst(Vector3 at)
    {
        try { RadGhostLook.Burst(at, fire: true); }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] HELL'S ARMY ember burst: " + e.Message); }
    }
}

internal sealed class HellGateDirector : MonoBehaviour, ISceneService
{
    public void ResetForScene() => HellGate.Forget();

    private void OnDestroy() => HellGate.Close(false, playFx: false);

    private void Update()
    {
        if (!HellGate.Alive || !GameAccess.IsServer()) return;
        if (GhostSide.RemoteClients())
        {
            HellGate.Close(false, playFx: false);
            Plugin.Logger.LogWarning("[Spooktober] HELL'S ARMY left: a remote player joined (single player only for now).");
            FallenAce.Announce("THE GATE CLOSED: A PLAYER JOINED");
            return;
        }
        try { HellGate.Frame(Time.time); }
        catch (Exception e)
        {
            Plugin.Logger.LogError("[Spooktober] HELL'S ARMY director: " + e);
            HellGate.Close(false, playFx: false);
            FallenAce.Announce("THE GATE COLLAPSED");
        }
    }
}
