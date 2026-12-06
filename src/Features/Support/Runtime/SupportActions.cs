using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using BepInEx.Logging;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Calls;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime.Actions;

namespace BoscaliSummer.Features.Support.Runtime;

internal enum SupportPool : byte
{
    Strike = 0,
    Cyber = 1
}

internal readonly struct SupportContext
{
    public readonly Player Player;
    public readonly FactionHQ Owner;
    public readonly GlobalPosition Target;
    public readonly int RequestId;
    public readonly SupportManager Host;
    public readonly SpaceActionTransaction SpaceTask;
    public readonly TaskedLaunchJob Tasked;
    public readonly float Power;
    public readonly bool MarkSnapped, MarkSar;

    public SupportContext(Player player, GlobalPosition target, int requestId, SupportManager host,
        SpaceActionTransaction spaceTask = null, TaskedLaunchJob tasked = null, float power = 1f, bool markSnapped = false, bool markSar = false)
    {
        MarkSnapped = markSnapped; MarkSar = markSar;
        Power = FrontRules.Sane(power);
        Player = player;
        Owner = player == null ? null : player.HQ;
        Target = target;
        RequestId = requestId;
        Host = host;
        SpaceTask = spaceTask;
        Tasked = tasked;
    }

    public SupportSettings Settings => Host.Settings;
    public ManualLogSource Logger => Host.Logger;
}

internal interface ISupportAction
{
    SupportResult Execute(in SupportContext context);
}

internal static class SupportNaming
{
    public const string Prefix = "BoscaliSummer:Support:";

    public static string Unique(string kind, in SupportContext context) =>
        Prefix + kind + ":" + PlayerIdentity.Of(context.Player) + ":" + context.RequestId;
}

internal sealed class SupportActionDefinition
{
    public readonly SupportActionId Id;
    public readonly string Name;
    public readonly string Description;
    public readonly ISupportAction Action;
    public readonly SpaceBirdRequirement RequiredBird;
    public readonly BirdTask? SpaceTask;
    public readonly float TaskSeconds;
    public readonly bool RequiresPhysicalLaunch;

    private readonly ConfigEntry<bool> enabled;
    private readonly Func<bool> available;

    public SupportActionDefinition(
        SupportActionId id, string name, string description,
        ConfigEntry<bool> enabled, ISupportAction action,
        SpaceBirdRequirement requiredBird = SpaceBirdRequirement.None, BirdTask? spaceTask = null,
        float taskSeconds = 0f, bool requiresPhysicalLaunch = false, Func<bool> available = null)
    {
        this.available = available;
        Id = id;
        Name = name;
        Description = description;
        this.enabled = enabled;
        Action = action;
        RequiredBird = requiredBird;
        SpaceTask = spaceTask;
        TaskSeconds = taskSeconds;
        RequiresPhysicalLaunch = requiresPhysicalLaunch;
    }

    public bool Enabled => enabled == null || enabled.Value;
    public bool Present => available == null || available();
}

internal sealed class SupportCatalog
{
    private readonly List<SupportActionDefinition> actions = new List<SupportActionDefinition>(20);

    public SupportCatalog(SupportSettings settings)
    {
        actions.Add(new SupportActionDefinition(
            SupportActionId.Recon, "RECON PASS",
            "RADAR bird reveals static and moving ground contacts through a live uplink.",
            settings.ReconEnabled, new ReconAction(),
            SpaceBirdRequirement.Radar, BirdTask.Scan, SpaceRevealWindow.BirdBusySeconds));

        actions.Add(new SupportActionDefinition(
            SupportActionId.ElintSweep, "ELINT SWEEP",
            "Station SIGINT array locates enemy ground radars that are emitting.",
            settings.ElintEnabled, new ElintAction()));

        actions.Add(new SupportActionDefinition(
            SupportActionId.SatCamera, "SAT CAMERA",
            "OPTICAL bird images the mark in daylight and reveals ground units in its window through a live uplink.",
            settings.SatCameraEnabled, new SatelliteCameraAction(),
            SpaceBirdRequirement.Optical, BirdTask.Camera, SpaceRevealWindow.BirdBusySeconds));

        actions.Add(new SupportActionDefinition(
            SupportActionId.Overwatch, "OVERWATCH",
            "RADAR bird finds the moving enemy ground units nearest the aim (3 km x power) and follows up to 4 x power of them on the map for 60 s x power.",
            settings.ReconEnabled, new OverwatchAction(), SpaceBirdRequirement.Radar));

        actions.Add(new SupportActionDefinition(
            SupportActionId.Starfall, "STARFALL",
            "KINETIC bird walks 3 to 5 small rods, 300 m apart, along the line from your aircraft through the aim.",
            settings.ArtilleryEnabled, new StarfallAction(),
            SpaceBirdRequirement.Kinetic, BirdTask.Rod, 14f, true));

        actions.Add(new SupportActionDefinition(
            SupportActionId.Siphon, "SIPHON",
            "CYBER takes funds from the strongest enemy's front budgets into yours: 40 + 15 per enemy node you hold, x power. The aim is ignored.",
            settings.CyberEnabled, new SiphonAction()));

        actions.Add(new SupportActionDefinition(
            SupportActionId.DirectAction, "DIRECT ACTION",
            "A ready SOF team raids the revealed SAM, radar or enemy anchor nearest the aim (2 km) for 45 s / power; the roll destroys it or wounds the team.",
            settings.SofEnabled, new RaidAction()));

        actions.Add(new SupportActionDefinition(
            SupportActionId.Fortify, "ZONE FORTIFICATION",
            "Reinforce a controlled zone with defenders.",
            settings.FortifyEnabled, new FortifyAction(), available: FortifyAction.Available));

        actions.Add(new SupportActionDefinition(
            SupportActionId.Artillery, "ORBITAL ROD",
            "KINETIC bird releases one rod through a live uplink. Keep a friendly laser on the target during descent. 40% hit chance without a laser.",
            settings.ArtilleryEnabled, new ArtilleryAction(),
            SpaceBirdRequirement.Kinetic, BirdTask.Rod, 14f, true));

        actions.Add(new SupportActionDefinition(
            SupportActionId.Prsm, "PRSM STRIKE",
            "One offboard ballistic missile onto the mark.",
            settings.PrsmEnabled, new PrsmAction(), SpaceBirdRequirement.OpticalOrRadar));

        actions.Add(new SupportActionDefinition(
            SupportActionId.Cruise, "CRUISE SALVO",
            "Bounded salvo of offboard cruise missiles onto the mark, counted against the faction live cap.",
            settings.CruiseEnabled, new CruiseAction(), SpaceBirdRequirement.OpticalOrRadar));

        actions.Add(new SupportActionDefinition(
            SupportActionId.Emp, "EMP SHOCK",
            "30 s hostile radar blackout. Batteries widen the pulse; a banked SCREEN package adds up to 25% radius and duration.",
            settings.EmpEnabled, new EmpAction()));

        actions.Add(new SupportActionDefinition(
            SupportActionId.FlareMissile, "DECOY BARRAGE",
            "Airburst IR countermeasure cloud.",
            settings.FlareBarrageEnabled, new FlareMissileAction()));

        actions.Add(new SupportActionDefinition(
            SupportActionId.RadarBlind, "RADAR BLIND",
            "CYBER package JAM RADAR at the aim: hostile radar range x0.4 within 1.5 km for 90 s.",
            settings.CyberEnabled, new CyberPerkAction(SupportActionId.CyberJamRadar)));

        actions.Add(new SupportActionDefinition(
            SupportActionId.SamNetDown, "SAM NET DOWN",
            "CYBER package SAM NET DOWN at the aim: hostile SAMs cannot launch within 3 km for 60 s.",
            settings.CyberEnabled, new CyberPerkAction(SupportActionId.CyberSamNetDown)));

        actions.Add(new SupportActionDefinition(
            SupportActionId.ReconTeam, "RECON TEAM",
            "A SOF recon team reveals enemy ground units within 2 km of the aim for 5 minutes. Needs a live camp.",
            settings.SofEnabled, new ReconTeamAction()));

        actions.Add(new SupportActionDefinition(
            SupportActionId.SabotageStrike, "SABOTAGE STRIKE",
            "A SOF team sabotages the nearest enemy anchor within 1 km of the aim. Needs a live camp.",
            settings.SofEnabled, new SabotageStrikeAction()));

        actions.Add(new SupportActionDefinition(
            SupportActionId.JtacMark, "JTAC MARK",
            "SOF team lases the nearest hostile unit at the mark; friendly laser-guided weapons see it.",
            null, new MarkAction()));
        actions.Add(new SupportActionDefinition(
            SupportActionId.JtacUnlase, "JTAC UNLASE",
            "Clears one lase reference on the nearest hostile unit at the mark.",
            null, new UnlaseAction()));
    }

    public SupportActionDefinition Find(SupportActionId id)
    {
        for (int i = 0; i < actions.Count; i++)
            if (actions[i].Id == id) return actions[i].Present ? actions[i] : null;
        return null;
    }
}

internal static class SupportTargeting
{
    public static bool TryMapPoint(GlobalPosition target, out Vector3 point)
    {
        Vector3 local = target.ToLocalPosition();
        Vector3 origin = new Vector3(local.x, Mathf.Max(local.y, Datum.LocalSeaY) + 8000f, local.z);
        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 16000f,
            (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ShipsMask))
        {
            point = hit.point;
            return true;
        }

        point = new Vector3(local.x, Mathf.Max(local.y, Datum.LocalSeaY), local.z);
        return true;
    }

    public static float MaxRange(in SupportContext context) =>
        context.Settings.MaximumRange.Value * (CommandPlatform.Is(context.Player) ? CommandPlatform.RangeFactor : 1f);

    public static SupportResult ReserveStrike(in SupportContext context, MissileDefinition definition, string unavailable, out Vector3 ground)
    {
        ground = default;
        if (definition == null || definition.unitPrefab == null)
        {
            context.Logger.LogWarning(unavailable);
            return SupportResult.CapabilityUnavailable;
        }
        if (NetworkSceneSingleton<Spawner>.i == null) return SupportResult.CapabilityUnavailable;
        if (!TryMapPoint(context.Target, out ground)) return SupportResult.InvalidTarget;
        if (TryOrigin(context.Player, out Vector3 origin) && Vector3.Distance(origin, ground) > MaxRange(context))
            return SupportResult.OutOfRange;
        return context.Host.TryReserve(context.Owner, SupportPool.Strike) ? SupportResult.Accepted : SupportResult.Busy;
    }

    public static bool TryOrigin(Player player, out Vector3 origin)
    {
        if (player != null && player.Aircraft != null)
        {
            origin = player.Aircraft.transform.position;
            return true;
        }
        origin = default;
        return false;
    }

    public static float FrontDistanceOf(FactionHQ owner, Vector3 point, float fallback = 1000000f)
    {
        float nearest = float.PositiveInfinity;
        if (FactionRegistry.airbaseLookup != null)
            foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
            {
                if (airbase == null || airbase.disabled || airbase.center == null || airbase.CurrentHQ == null || airbase.CurrentHQ == owner) continue;
                Vector3 d = point - airbase.center.position; d.y = 0f;
                nearest = Mathf.Min(nearest, d.magnitude);
            }
        return float.IsInfinity(nearest) ? fallback : nearest;
    }

    public static Airbase NearestOwnedAirbase(Player player, Vector3 local, out float distance)
    {
        Airbase closest = null;
        distance = float.MaxValue;
        if (player == null || player.HQ == null) return null;
        foreach (Airbase airbase in player.HQ.GetAirbases())
        {
            if (airbase == null || airbase.AttachedAirbase || airbase.CurrentHQ != player.HQ) continue;
            Vector3 center = airbase.center != null ? airbase.center.position : airbase.transform.position;
            float candidate = Vector3.Distance(center, local);
            if (candidate >= distance) continue;
            closest = airbase;
            distance = candidate;
        }
        return closest;
    }
}

internal static class SupportEffectPolicy
{
    public const float RodCoreRadius = 150f;
    public const float RodBlastRadius = 420f;
    public const float EmpDelay = 3f;
    public const float EmpDuration = 30f;
    public const float EmpBurstAltitude = 30000f;
    public const float MaxEmpRadius = 90000f;

    public static float RodDamage(float distance, float damageScale, float radiusScale)
    {
        float reach = RodBlastRadius * radiusScale, core = RodCoreRadius * radiusScale;
        if (float.IsNaN(distance) || distance < 0f || distance >= reach) return 0f;
        if (distance <= core) return 12000f * damageScale;
        float falloff = (reach - distance) / (reach - core);
        return 12000f * damageScale * falloff * falloff * falloff;
    }

    public static string RodName(string name, float damageScale, float radiusScale) =>
        name + ":k=" + Math.Round(damageScale * 100f).ToString(CultureInfo.InvariantCulture) + "," + Math.Round(radiusScale * 100f).ToString(CultureInfo.InvariantCulture);

    public static void RodScales(string name, out float damage, out float radius)
    {
        damage = 1f; radius = 1f;
        int index = name == null ? -1 : name.LastIndexOf(":k=", StringComparison.Ordinal);
        if (index < 0) return;
        string[] parts = name.Substring(index + 3).Split(',');
        if (parts.Length != 2) return;
        if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) && d >= 30 && d <= 150) damage = d / 100f;
        if (int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) && r >= 30 && r <= 100) radius = r / 100f;
    }

    public static float EmpField(float dx, float dz, float radius)
    {
        if (!(radius > 0f)) return 0f;
        float x = dx / radius, z = dz / radius;
        float r = (float)Math.Sqrt(x * x + z * z);
        if (float.IsNaN(r) || r > 1f) return 0f;
        float hx = x, hz = z - 0.15f;
        float hole = (float)Math.Exp(-(hx * hx + hz * hz) / 0.04f);
        float smile = 0.85f + 0.15f * Math.Max(-1f, Math.Min(1f, -z / 0.6f));
        float t = Math.Max(0f, Math.Min(1f, (r - 0.7f) / 0.3f));
        float edge = 1f - 0.65f * t * t * (3f - 2f * t);
        return Math.Max(0f, Math.Min(1f, smile * edge * (1f - 0.8f * hole)));
    }

    public static string EmpName(string name, float radius) =>
        name + ":r=" + radius.ToString("R", CultureInfo.InvariantCulture);

    public static float EmpRadius(string name)
    {
        int index = name == null ? -1 : name.LastIndexOf(":r=", StringComparison.Ordinal);
        return index >= 0 && float.TryParse(name.AsSpan(index + 3), NumberStyles.Float,
            CultureInfo.InvariantCulture, out float value) && !float.IsNaN(value) &&
            value >= 500f && value <= MaxEmpRadius ? value : 12000f;
    }

    public static string FlareName(string name, float radius, float duration, int count) =>
        name + ":f=" + radius.ToString("R", CultureInfo.InvariantCulture) + "," +
        duration.ToString("R", CultureInfo.InvariantCulture) + "," + count.ToString(CultureInfo.InvariantCulture);

    public static void FlareBarrage(string name, out float radius, out float duration, out int count)
    {
        radius = 4000f;
        duration = 15f;
        count = 36;
        int index = name == null ? -1 : name.LastIndexOf(":f=", StringComparison.Ordinal);
        if (index < 0) return;
        string[] parts = name.Substring(index + 3).Split(',');
        if (parts.Length != 3) return;
        if (float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float r) &&
            r >= 500f && r <= 15000f) radius = r;
        if (float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float d) &&
            d >= 5f && d <= 45f) duration = d;
        if (int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) &&
            n >= 12 && n <= 64) count = n;
    }
}

internal static class SupportWords
{
    public static string OutsideFootprint(string bird) => "TARGET OUTSIDE " + bird + " SWATH · CHECK ORBIT FORECAST";

    public static string Refusal(SupportResult result)
    {
        switch (result)
        {
            case SupportResult.Accepted: return "";
            case SupportResult.OutOfCoverage: return "NEGATIVE: " + OutsideFootprint("SATELLITE");
            case SupportResult.Disabled: return "NEGATIVE: CALL DISABLED — TRY ANOTHER CALL";
            case SupportResult.NotUnlocked: return CallWords.Refusal(CallRefusal.Locked);
            case SupportResult.InvalidTarget: return "NEGATIVE: UNUSABLE AIM — MOVE THE AIM";
            case SupportResult.NoMarkTarget: return "NEGATIVE: NO CONTACT — MARK A UNIT";
            case SupportResult.NoCamp: return "NEGATIVE: NO LIVE CAMP — RESTORE A SOF CAMP";
            case SupportResult.NoAnchor: return "NEGATIVE: NO ENEMY ANCHOR NEAR THE AIM — MOVE THE AIM";
            case SupportResult.NoMovers: return "NEGATIVE: NO MOVING CONTACTS NEAR THE AIM";
            case SupportResult.NothingToSiphon: return "NEGATIVE: NOTHING TO SIPHON";
            case SupportResult.NoReadyTeam: return "NEGATIVE: NO READY TEAM";
            case SupportResult.NoHighValue: return "NEGATIVE: NO HIGH-VALUE TARGET NEAR THE AIM";
            case SupportResult.OutOfRange: return CallWords.Refusal(CallRefusal.OutOfRange);
            case SupportResult.NotAirborne: return "NEGATIVE: NO AIRCRAFT — SPAWN AN AIRCRAFT";
            case SupportResult.InsufficientAllocation: return "NEGATIVE: LOW ALLOCATION — EARN MORE OR TRY A CHEAPER PERK";
            case SupportResult.NoStock: return "NEGATIVE: NO STOCK — TRY ANOTHER CALL";
            case SupportResult.Cooldown: return "NEGATIVE: COOLDOWN — STAND BY";
            case SupportResult.Busy:
            case SupportResult.RateLimited: return CallWords.Refusal(CallRefusal.Busy);
            case SupportResult.Duplicate: return "NEGATIVE: ALREADY HANDLED — CHECK THE CALL STATUS";
            case SupportResult.CapabilityUnavailable: return "NEGATIVE: UNAVAILABLE ON THIS MAP — TRY ANOTHER CALL";
            case SupportResult.UplinkDown: return "NEGATIVE: NO LIVE PAD — BUILD ONE";
            case SupportResult.BirdNotReady: return "NEGATIVE: BIRD BUSY — WAIT FOR THE NEXT TASK";
            case SupportResult.OpticalNight: return SpaceFeedRules.OpticalRefusal(OpticalVerdict.NightUnavailable);
            case SupportResult.SkyUnknown: return SpaceFeedRules.OpticalRefusal(OpticalVerdict.SkyUnknown);
            case SupportResult.FriendlyNear: return "NEGATIVE: FRIENDLY TOO CLOSE TO THE IMPACT — MOVE THE AIM";
            case SupportResult.SpawnFailed: return "NEGATIVE: DELIVERY FAILED — TRY AGAIN";
            default: return CallWords.Refusal(CallRefusal.Unavailable);
        }
    }
}

internal sealed class VanillaSupportCatalog
{
    public MissileDefinition Artillery(string key) => Resolve(key, BallisticShell.Is, HeavyWords, 200f);
    public MissileDefinition Cruise(string key) => Resolve(key, IsCruiseSeeker, CruiseWords, 10000f);

    private static readonly string[] HeavyWords = { "heavy", "penetrator" };
    private static readonly string[] CruiseWords = { "cruise" };

    private static MissileDefinition Resolve(string key, Func<MissileDefinition, bool> flies, string[] prefer, float maxYield)
    {
        if (Encyclopedia.i == null || Encyclopedia.i.missiles == null)
            return null;
        string wanted = string.IsNullOrEmpty(key) ? null : key.Trim();
        MissileDefinition fallback = null;
        MissileDefinition preferred = null;

        for (int i = 0; i < Encyclopedia.i.missiles.Count; i++)
        {
            MissileDefinition definition = Encyclopedia.i.missiles[i];
            if (definition == null || definition.unitPrefab == null) continue;

            bool keyed = wanted != null && string.Equals(definition.jsonKey, wanted, StringComparison.Ordinal);
            if (!flies(definition))
            {
                if (keyed) return null;
                continue;
            }

            Missile missile = definition.unitPrefab.GetComponent<Missile>();
            float yield = missile != null ? missile.GetYield() : 0f;

            if (yield > maxYield)
            {
                if (keyed) return null;
                continue;
            }

            if (keyed) return definition;
            string name = definition.jsonKey ?? string.Empty;

            if (name.StartsWith("VG_", StringComparison.Ordinal)) continue;
            if (fallback == null) fallback = definition;

            foreach (string word in prefer)
                if (name.Contains(word, StringComparison.OrdinalIgnoreCase)) preferred = definition;
        }

        if (wanted != null) return null;
        return preferred != null ? preferred : fallback;
    }

    internal static bool IsCruiseSeeker(MissileDefinition definition)
    {
        if (definition == null || definition.unitPrefab == null) return false;
        return definition.unitPrefab.GetComponentInChildren<OpticalSeekerCruiseMissile>(true) != null;
    }
}
