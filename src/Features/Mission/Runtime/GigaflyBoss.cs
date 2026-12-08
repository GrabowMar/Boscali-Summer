using System;
using System.Collections.Generic;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

internal static class GigaflyBoss
{
    internal const string Name = "GIGAFLY";
    private const string Key = "BS_Gigafly";
    private const float WreckRetentionSeconds = 8f;

    public static event Action Defeated;

    public static Aircraft Current { get; private set; }

    public static bool Alive { get; private set; }

    public static bool HasWreck => wreck != null;

    private static Aircraft wreck;
    private static float wreckDestroyAt = float.NegativeInfinity;
    private static int serial;

    // Found by key only: the airframe belongs to the Aircraft feature and may be switched off.
    internal static AircraftDefinition Airframe() =>
        GameAccess.EncyclopediaOrNull != null && Encyclopedia.Lookup != null &&
        Encyclopedia.Lookup.TryGetValue(Key, out UnitDefinition unit) && unit is AircraftDefinition definition && definition.unitPrefab != null
            ? definition
            : null;

    // The airframe is registered even with its module off; the "gigafly" toggle is what the player controls.
    internal static bool Registered() => MissionProfile.AllowsModule("gigafly") && Airframe() != null;

    public static string CannotSpawn()
    {
        if (!GameAccess.IsServer()) return "HOST ONLY";
        if (GhostSide.RemoteClients()) return Name + ": SINGLE PLAYER ONLY FOR NOW";
        if (!GameManager.GetLocalAircraft(out Aircraft host) || host == null || host.disabled) return Name + ": GET AIRBORNE FIRST";
        return Registered() ? null : "GIGAFLY AIRFRAME OFF";
    }

    public static string Spawn()
    {
        string why = CannotSpawn();
        if (why != null) return why;
        if (Alive) Dismiss();
        else ClearWreck(destroy: true);
        FactionHQ ghost = GhostSide.Ensure();
        if (ghost == null) return Name + ": NO GHOST SIDE";
        GameManager.GetLocalAircraft(out Aircraft host);
        AircraftDefinition definition = Airframe();
        Vector3 ahead = MissionUnitOps.Flat(host.transform.forward);
        Vector3 at = host.transform.position + ahead * 8000f;
        at.y = Mathf.Max(host.transform.position.y, Datum.LocalSeaY + 600f);
        if (Physics.Raycast(at + Vector3.up * 6000f, Vector3.down, out RaycastHit hit, 14000f, PhysicsLayers.StaticsMask))
            at.y = Mathf.Max(at.y, hit.point.y + 250f);
        Quaternion facing = Quaternion.LookRotation(-ahead, Vector3.up);
        Aircraft fly = MissionUnitOps.SpawnAi(definition, ghost, "GIGAFLY-" + ++serial, Name, Preset(definition), at, facing,
            -ahead * MissionUnitOps.CruiseSpeed(definition));
        if (fly == null)
        {
            ReleaseGhostSideIfEmpty();
            return Name + ": SPAWN FAILED";
        }
        Current = fly;
        Alive = true;
        MissionUnitOps.WakeAi(fly);
        Plugin.Logger.LogInfo("[Spooktober] GIGAFLY " + fly.UniqueName + " on " + ghost.faction.factionName + ".");
        FallenAce.Announce(Name + " INBOUND");
        Taunt("arrive", "BZZZ. GIGA CONTACT, EIGHT KILOMETRES.");
        return Name + " INBOUND";
    }

    public static string Dismiss()
    {
        bool wasAlive = Alive;
        Aircraft fly = Current;
        bool hadWreck = wreck != null;
        if (!wasAlive && !hadWreck) return "NO BOSS";
        Forget();
        if (fly != null) Despawn(fly);
        ClearWreck(destroy: true);
        ReleaseGhostSideIfEmpty();
        return wasAlive ? Name + " DISMISSED" : "NO BOSS";
    }

    internal static void Forget()
    {
        Alive = false;
        Current = null;
    }

    internal static void ForgetAll()
    {
        Forget();
        ClearWreck(destroy: false);
    }

    internal static void TickWreck(float now)
    {
        if (wreck == null)
        {
            wreckDestroyAt = float.NegativeInfinity;
            return;
        }
        if (now < wreckDestroyAt) return;
        ClearWreck(destroy: true);
        ReleaseGhostSideIfEmpty();
    }

    // Server only, from GigaflyDirector.
    internal static void Frame()
    {
        if (!Alive) return;
        Aircraft fly = Current;
        if (fly == null)
        {
            Plugin.Logger.LogWarning("[Spooktober] GIGAFLY aircraft vanished (not by a kill); the boss is gone.");
            Forget();
            ReleaseGhostSideIfEmpty();
            return;
        }
        if (fly.disabled) Defeat(fly);
    }

    internal static bool TryReadHud(out string title, out string detail, out float bar, out HudTone tone)
    {
        Aircraft fly = Current;
        if (!Alive || fly == null || fly.disabled)
        {
            title = detail = null;
            bar = -1f;
            tone = HudTone.Info;
            return false;
        }
        float hull = 1f;
        if (fly.partLookup != null)
        {
            float sum = 0f;
            int count = 0;
            foreach (UnitPart part in fly.partLookup)
            {
                if (part == null) continue;
                sum += part.IsDetached() ? 0f : Mathf.Clamp01(part.hitPoints / 100f);
                count++;
            }
            if (count > 0) hull = sum / count;
        }
        else if (fly.partDamageTracker != null)
        {
            hull = 1f - Mathf.Clamp01(fly.partDamageTracker.GetDetachedRatio());
        }
        string rangeText = "";
        if (GameManager.GetLocalAircraft(out Aircraft host) && host != null && !host.disabled)
        {
            float km = Vector3.Distance(host.transform.position, fly.transform.position) / 1000f;
            rangeText = " · " + km.ToString("0.0") + " KM";
        }
        title = Name;
        detail = "HULL " + Mathf.RoundToInt(hull * 100f) + "%" + rangeText;
        bar = hull;
        tone = hull < 0.35f ? HudTone.Warning : HudTone.Caution;
        return true;
    }

    private static void Defeat(Aircraft fly)
    {
        Plugin.Logger.LogInfo("[Spooktober] GIGAFLY defeated.");
        FallenAce.Announce(Name + " DOWN");
        Taunt("death", "BZZT... SIGNAL LOST. GOOD FLYING.");
        Forget();
        if (fly != null)
        {
            wreck = fly;
            wreckDestroyAt = Time.time + WreckRetentionSeconds;
        }
        else
        {
            ReleaseGhostSideIfEmpty();
        }
        try { Defeated?.Invoke(); }
        catch (Exception e) { Plugin.Logger.LogError("[Spooktober] GIGAFLY defeat listener: " + e); }
    }

    private static void ClearWreck(bool destroy)
    {
        Aircraft pending = wreck;
        wreck = null;
        wreckDestroyAt = float.NegativeInfinity;
        if (destroy && pending != null) Despawn(pending);
    }

    private static void Despawn(Aircraft fly)
    {
        try { MissionUnitOps.DespawnUnit(fly); }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] GIGAFLY despawn: " + e.Message); }
    }

    private static void ReleaseGhostSideIfEmpty()
    {
        if (!GhostSide.Made || FallenAce.Alive) return;
        if (UnitRegistry.allUnits != null)
            foreach (Unit unit in UnitRegistry.allUnits)
                if (unit != null && GhostSide.IsGhost(unit.NetworkHQ)) return;
        GhostSide.Forget();
    }

    private static Loadout Preset(AircraftDefinition definition)
    {
        MissionUnitOps.DefaultLoadout(definition, out Loadout loadout, out _);
        List<Loadout> presets = definition.aircraftParameters != null ? definition.aircraftParameters.loadouts : null;
        return loadout ?? (presets != null && presets.Count > 0 ? presets[0] : null);
    }

    internal static void Taunt(string key, string text)
    {
        if (!ChatterBus.Active) return;
        ChatterBus.Say(ChatterBus.Station(ChatterNet.Enemy, Name), "spook:giga:" + key, SpookText.Glitch(text, serial * 11 + key.Length, 0.08f),
            ChatterPriority.Tactical);
    }
}

internal sealed class GigaflyDirector : MonoBehaviour, ISceneService
{
    private const int MaxConsecutiveErrors = 3;

    private static readonly string[] Chatter =
    {
        "BZZZ. YOU FLY LIKE A MOTH.",
        "ROTOR WASH? NO. WING WASH.",
        "ANOTHER BOTTLE, ON THE HOUSE.",
        "STAY STILL. I AM ONLY LOOKING."
    };

    private float nextSecond, nextTaunt;
    private int taunts, errorCount;

    public void ResetForScene()
    {
        GigaflyBoss.ForgetAll();
        nextTaunt = 0f;
        taunts = 0;
        errorCount = 0;
    }

    private void OnDestroy() => GigaflyBoss.ForgetAll();

    private void Update()
    {
        if (!GameAccess.IsServer()) return;
        if ((GigaflyBoss.Alive || GigaflyBoss.HasWreck) && GhostSide.RemoteClients())
        {
            Evict();
            return;
        }
        try { GigaflyBoss.TickWreck(Time.time); }
        catch (Exception e) { HandleError(e); }

        if (!GigaflyBoss.Alive)
        {
            nextTaunt = 0f;
            taunts = 0;
            if (!GigaflyBoss.HasWreck) errorCount = 0;
            return;
        }
        try
        {
            GigaflyBoss.Frame();
            Aircraft fly = GigaflyBoss.Current;
            float now = Time.time;
            if (fly == null || fly.disabled || now < nextSecond)
            {
                errorCount = 0;
                return;
            }
            nextSecond = now + 1f;
            Tick(fly, now);
            errorCount = 0;
        }
        catch (Exception e)
        {
            HandleError(e);
        }
    }

    private void HandleError(Exception e)
    {
        errorCount++;
        if (errorCount == 1) Plugin.Logger.LogError("[Spooktober] GIGAFLY director: " + e);
        if (errorCount < MaxConsecutiveErrors) return;
        Plugin.Logger.LogError("[Spooktober] GIGAFLY director failed repeatedly; dismissing boss.");
        errorCount = 0;
        GigaflyBoss.Dismiss();
    }

    private static void Evict()
    {
        bool flying = GigaflyBoss.Alive;
        GigaflyBoss.Dismiss();
        if (!flying) return;
        Plugin.Logger.LogWarning("[Spooktober] GIGAFLY left: a remote player joined (GHOST is single player only for now).");
        FallenAce.Announce("GIGAFLY LEFT: A PLAYER JOINED");
    }

    private void Tick(Aircraft fly, float now)
    {
        Bottomless(fly);
        FactionHQ own = fly.NetworkHQ;
        if (GameManager.GetLocalAircraft(out Aircraft host) && host != null && !host.disabled) MissionUnitOps.FeedTracking(own, host);
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            if (hq != null && hq != own) MissionUnitOps.FeedTracking(hq, fly);
        if (nextTaunt == 0f) nextTaunt = now + 25f;
        else if (now >= nextTaunt)
        {
            nextTaunt = now + UnityEngine.Random.Range(30f, 50f);
            GigaflyBoss.Taunt("taunt" + taunts % Chatter.Length, Chatter[taunts++ % Chatter.Length]);
        }
    }

    // Only the gun needs topping up: the airframe itself keeps its bottle rack full (once the release rail settles)
    // and its laser charged; rearming the rack here mid-release would leave cells hidden but loaded.
    private static void Bottomless(Aircraft fly)
    {
        foreach (WeaponStation station in fly.weaponStations)
            if (station?.WeaponInfo != null && station.WeaponInfo.gun && station.Ammo < station.FullAmmo) station.Rearm(station.FullAmmo - station.Ammo);
    }
}
