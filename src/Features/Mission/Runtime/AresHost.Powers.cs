using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// The part of ARES with the god powers aimed at a clicked spot: missile and bomb strikes, free support call-ins, fire,
/// levelling buildings and the SA-74N, plus time of day and game speed.
/// </summary>
internal sealed partial class AresHost
{
    private static readonly WaitForSeconds Wait02 = new WaitForSeconds(0.2f);
    public static readonly string[] Patterns = { "Single", "Line", "Salvo", "Carpet" };
    public static readonly string[] OpsNames = { "ROD", "BARRAGE", "PRECISION", "EMP" };
    public static readonly string[] Sa74ModeNames = { "FULL ARC", "TERMINAL", "INSTANT" };
    public static readonly string[] Sa74BurstNames = { "AIRBURST", "LOW AIR", "SURFACE" };
    public static readonly string[] Sa74YieldNames = { "15 MT", "50 MT", "74 MT" };
    private static readonly WarOpsActionId[] OpsIds =
        { WarOpsActionId.TungstenRod, WarOpsActionId.Barrage, WarOpsActionId.PrecisionStrike, WarOpsActionId.SmokeEmp };

    private const int LineRounds = 6, BarrageRounds = 8, CarpetCols = 3, CarpetRows = 4;
    private const float LineSpan = 300f, BarrageRadius = 250f, CarpetColStep = 70f, CarpetRowStep = 90f, LevelRadius = 200f, AreaToolRadius = 250f;

    // How far round the click the armed tool reaches; 0 = the point itself.
    internal float ToolRadius =>
        PickLabel == PickLevel ? LevelRadius :
        PickLabel == PickStrike && Pattern == 2 ? BarrageRadius :
        PickLabel == PickRepairArea || PickLabel == PickRearmArea || PickLabel == PickDestroyArea || PickLabel == PickDeleteArea ? AreaToolRadius :
        0f;

    private List<MissileDefinition> munitions;
    private int munition, strikes;
    public int Pattern { get; set; }
    public int OpsAction { get; set; }
    public int Sa74ModeIndex { get; set; }
    public int Sa74BurstIndex { get; set; }
    public int Sa74YieldIndex { get; set; } = 2;

    public List<MissileDefinition> Munitions()
    {
        if (munitions != null) return munitions;
        munitions = new List<MissileDefinition>();
        if (Encyclopedia.i != null && Encyclopedia.i.missiles != null)
        {
            bool events = MissionManager.AllowEventContent;
            foreach (MissileDefinition definition in Encyclopedia.i.missiles)
                if (definition != null && definition.unitPrefab != null && definition.IsAllowed(events)) munitions.Add(definition);
            munitions.Sort((a, b) => string.Compare(a.unitName, b.unitName, StringComparison.OrdinalIgnoreCase));
        }
        return munitions;
    }

    public int MunitionCount => Munitions().Count;

    public int Munition
    {
        get => munition;
        set
        {
            int n = Munitions().Count;
            munition = n == 0 ? 0 : ((value % n) + n) % n;
        }
    }

    public string MunitionName => MunitionNameAt(munition);

    public string MunitionNameAt(int index)
    {
        List<MissileDefinition> list = Munitions();
        if (list.Count == 0 || index < 0 || index >= list.Count) return "NONE";
        return (list[index].unitName ?? list[index].jsonKey ?? "?").ToUpperInvariant();
    }

    public string MunitionKeyAt(int index)
    {
        List<MissileDefinition> list = Munitions();
        if (list.Count == 0 || index < 0 || index >= list.Count) return "";
        return list[index].jsonKey ?? "";
    }

    public string ArmStrike() =>
        Arm(PickStrike, "STRIKE " + MunitionName + " (" + Patterns[Mathf.Clamp(Pattern, 0, Patterns.Length - 1)] + "). Right-click the target.",
            false, (at, heading) => StrikeAt(at));

    public string StrikeAt(GlobalPosition at)
    {
        if (!Host(out string refusal)) return Say(refusal);
        List<MissileDefinition> list = Munitions();
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (list.Count == 0 || spawner == null) return Say("No munitions in this game build.");
        MissileDefinition definition = list[Mathf.Clamp(munition, 0, list.Count - 1)];
        if (definition.jsonKey == "VG_Sa74N")
            return LaunchSa74At(at);
        FactionHQ hq = SideHq(Side);
        if (hq == null) GameAccess.TryGetLocalFaction(out hq);
        Vector3 target = Ground(at, out _);
        int seed = ++strikes;
        int pattern = Mathf.Clamp(Pattern, 0, Patterns.Length - 1);
        switch (pattern)
        {
            case 1:
                StartCoroutine(Volley(spawner, definition, hq, target, seed, 1, LineRounds));
                return Say("LINE: " + LineRounds + " x " + MunitionName + " inbound.");
            case 2:
                StartCoroutine(Volley(spawner, definition, hq, target, seed, 2, BarrageRounds));
                return Say("SALVO: " + BarrageRounds + " x " + MunitionName + " inbound.");
            case 3:
                int carpetTotal = CarpetCols * CarpetRows;
                StartCoroutine(Volley(spawner, definition, hq, target, seed, 3, carpetTotal));
                return Say("CARPET: " + carpetTotal + " x " + MunitionName + " inbound.");
            default:
            {
                AresDropProfile drop = ResolveDropProfile(definition);
                return Say(Round(spawner, definition, hq, target + Vector3.up * drop.SpawnHeightM, Vector3.down * drop.DownwardSpeedMps, target, seed * 31, drop)
                    ? "SPLASH: " + MunitionName + " falling from " + (drop.SpawnHeightM * 0.001f).ToString("0.0") + " km." : "The game refused the round.");
            }
        }
    }

    private IEnumerator Volley(Spawner spawner, MissileDefinition definition, FactionHQ hq, Vector3 centre, int seed, int pattern, int total)
    {
        float bearing = (seed * 137.5f) % 360f;
        AresDropProfile drop = ResolveDropProfile(definition);
        for (int i = 0; i < total; i++)
        {
            if (!CanUse || spawner != NetworkSceneSingleton<Spawner>.i) yield break;
            PatternOffset(pattern, seed, i, total, bearing, out float x, out float z);
            var point = new Vector3(centre.x + x, 0f, centre.z + z);
            point.y = GroundY(point);
            Round(spawner, definition, hq, point + Vector3.up * drop.SpawnHeightM, Vector3.down * drop.DownwardSpeedMps, point, seed * 31 + i, drop);
            yield return Wait02;
        }
    }

    private static void PatternOffset(int pattern, int seed, int index, int total, float bearing, out float x, out float z)
    {
        if (pattern == 1)
        {
            float t = total > 1 ? index / (float)(total - 1) - 0.5f : 0f;
            AresMath.Rotate(0f, t * LineSpan, bearing, out x, out z);
            return;
        }
        if (pattern == 3)
        {
            int col = index % CarpetCols;
            int row = index / CarpetCols;
            float right = (col - (CarpetCols - 1) * 0.5f) * CarpetColStep;
            float forward = (row - (CarpetRows - 1) * 0.5f) * CarpetRowStep;
            AresMath.Rotate(right, forward, bearing, out x, out z);
            return;
        }
        AresMath.Barrage(seed, index, BarrageRadius, out x, out z);
    }

    private static AresDropProfile ResolveDropProfile(MissileDefinition definition)
    {
        GameObject prefab = definition != null ? definition.unitPrefab : null;
        if (prefab == null) return new AresDropProfile(1500f, 80f, true, 0f);
        OpticalSeekerBomb bombSeeker = prefab.GetComponentInChildren<OpticalSeekerBomb>(true);
        BallisticMissileGuidance ballistic = prefab.GetComponentInChildren<BallisticMissileGuidance>(true);
        OpticalSeekerCruiseMissile cruise = prefab.GetComponentInChildren<OpticalSeekerCruiseMissile>(true);
        return AresMath.StrikeDropProfile(
            isBombSeeker: bombSeeker != null,
            bombArmDelay: bombSeeker != null ? bombSeeker.armDelay : 0f,
            bombAltitudeFuseHeight: bombSeeker != null ? bombSeeker.altitudeFuseHeight : 0f,
            isBallisticGuidance: ballistic != null,
            ballisticAirburstHeight: ballistic != null ? ballistic.airburstHeight : 0f,
            isCruiseSeeker: cruise != null);
    }

    private static bool Round(Spawner spawner, MissileDefinition definition, FactionHQ hq, Vector3 from, Vector3 velocity, Vector3 aim, int salt, AresDropProfile drop)
    {
        if (!GameAccess.IsServer()) return false;
        Missile missile = spawner.SpawnSavedMissile(definition.unitPrefab, from.ToGlobalPosition(), Quaternion.LookRotation(velocity.normalized), hq,
            string.Empty, string.Empty, velocity.magnitude, "ARES:strike:" + salt);
        if (missile == null) return false;
        missile.transform.position = from;
        if (missile.rb != null) missile.rb.position = from;
        GlobalPosition aimGlobal = aim.ToGlobalPosition();
        missile.SetAimpoint(aimGlobal, Vector3.zero);
        if (missile.seeker is OpticalSeekerBomb bombSeeker)
            bombSeeker.knownPos = aimGlobal;
        else if (missile.seeker is BallisticMissileGuidance ballistic)
            ballistic.knownPos = aimGlobal;
        if (drop.PreArm)
            missile.Arm();
        if (drop.CustomAirburstHeightM > 1f)
            missile.gameObject.AddComponent<AresAirburstFuse>().Initialize(missile, drop.CustomAirburstHeightM);
        return true;
    }

    public float Hour => NetworkSceneSingleton<LevelInfo>.i != null ? NetworkSceneSingleton<LevelInfo>.i.NetworktimeOfDay : 12f;
    public float Weather01 => NetworkSceneSingleton<LevelInfo>.i != null ? NetworkSceneSingleton<LevelInfo>.i.conditions : 0f;
    public float WindSpeedMps => NetworkSceneSingleton<LevelInfo>.i != null ? NetworkSceneSingleton<LevelInfo>.i.windSpeed : 0f;
    public float CloudHeightM => NetworkSceneSingleton<LevelInfo>.i != null ? NetworkSceneSingleton<LevelInfo>.i.cloudHeight : 1800f;

    public string SetHour(float hour)
    {
        if (!Host(out string refusal)) return Say(refusal);
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (level == null) return Say("No level clock.");
        float h = ((hour % 24f) + 24f) % 24f;
        level.SetTimeOfDay(h);
        return Say("TIME: " + AresMath.Hour(h) + ".");
    }

    public string SetWeather(float condition)
    {
        if (!Host(out string refusal)) return Say(refusal);
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (level == null) return Say("No level weather.");
        float clamped = Mathf.Clamp01(condition);
        level.SetWeather(clamped, 1.5f);
        level.UpdateSkybox(true);
        return Say("WEATHER: " + Mathf.RoundToInt(clamped * 100f) + "%.");
    }

    public string SetWindSpeed(float speedMps)
    {
        if (!Host(out string refusal)) return Say(refusal);
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (level == null) return Say("No level weather.");
        float clamped = Mathf.Clamp(speedMps, 0f, 35f);
        level.SetWindSpeed(clamped, 1.5f);
        return Say("WIND: " + Mathf.RoundToInt(clamped) + " m/s.");
    }

    public string SetCloudHeight(float heightM)
    {
        if (!Host(out string refusal)) return Say(refusal);
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (level == null) return Say("No level weather.");
        float clamped = Mathf.Clamp(heightM, 600f, 6500f);
        level.SetCloudHeight(clamped, 1.5f);
        return Say("CLOUDS: " + Mathf.RoundToInt(clamped) + " m.");
    }

    public static readonly float[] Speeds = { 0.25f, 0.5f, 1f, 2f, 4f };
    public int SpeedIndex { get; private set; } = 2;

    public string SetSpeed(int index)
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (GameManager.gameState != GameState.SinglePlayer) return Say("SPEED is single player only.");
        AresCheats.BulletTime = false;
        SpeedIndex = Mathf.Clamp(index, 0, Speeds.Length - 1);
        TimeScaleManager.Scale = Speeds[SpeedIndex];
        return Say("SPEED: x" + Speeds[SpeedIndex].ToString("0.##") + ".");
    }

    public string ArmCast() =>
        Arm(PickCast, "CAST " + OpsNames[OpsAction] + " FREE. Right-click the target.", false, (at, heading) => CastAt(at));

    public string CastAt(GlobalPosition at)
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (SupportFrontState.CastHandler == null) return Say("The Support module is off.");
        return Say(OpsNames[OpsAction] + ": " + SupportFrontState.CastHandler(SideHq(Side), OpsIds[OpsAction], at));
    }

    public string ArmFire() => Arm(PickFire, "FIRE. Right-click where it should burn.", false, (at, heading) => FireAt(at));

    public string FireAt(GlobalPosition at)
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (WorldFireService.Active == null) return Say("The Fire and Destruction module is off.");
        int lit = WorldFireService.TryIgnite(at) ? 1 : 0;
        for (int i = 0; i < 4; i++)
        {
            AresMath.Rotate(0f, 40f, i * 90f + 45f, out float dx, out float dz);
            if (WorldFireService.TryIgnite(new GlobalPosition(at.x + dx, at.y, at.z + dz))) lit++;
        }
        return Say(lit > 0 ? "FIRE: " + lit + (lit == 1 ? " site" : " sites") + " burning." : "Nothing caught: water, fires off or the fire limit.");
    }

    public string ArmLevel() => Arm(PickLevel, "LEVEL. Right-click the centre. Every building within 200 m falls.", false, (at, heading) => LevelAt(at));

    private readonly Collider[] levelColliders = new Collider[512];
    private readonly HashSet<MapBuilding> levelBuildings = new HashSet<MapBuilding>();
    private readonly List<Unit> levelUnits = new List<Unit>(128);
    private readonly List<Unit> areaTargets = new List<Unit>(64);

    private void CollectAreaUnits(GlobalPosition at, float radius, List<Unit> into, bool skipFlown, bool skipMapBuildings)
    {
        into.Clear();
        levelUnits.Clear();
        try
        {
            Vector3 centre = Ground(at, out _);
            float r2 = radius * radius;
            levelUnits.AddRange(UnitRegistry.allUnits);
            for (int i = 0; i < levelUnits.Count; i++)
            {
                Unit unit = levelUnits[i];
                if (unit == null || unit.disabled || unit is Missile) continue;
                if (skipFlown && Flown(unit)) continue;
                if (skipMapBuildings && PartOfMap(unit)) continue;
                if ((unit.transform.position - centre).sqrMagnitude <= r2) into.Add(unit);
            }
        }
        finally { levelUnits.Clear(); }
    }

    public string ArmRepairArea() =>
        Arm(PickRepairArea, "REPAIR AREA. Right-click the centre. Repairs units within 250 m.", false, (at, heading) => RepairAreaAt(at));

    public string RepairAreaAt(GlobalPosition at)
    {
        if (!Host(out string refusal)) return Say(refusal);
        try
        {
            CollectAreaUnits(at, AreaToolRadius, areaTargets, skipFlown: false, skipMapBuildings: false);
            if (areaTargets.Count == 0) return Say("No units within 250 m.");
            return Repair(areaTargets);
        }
        finally { areaTargets.Clear(); }
    }

    public string ArmRearmArea() =>
        Arm(PickRearmArea, "REARM AREA. Right-click the centre. Rearms and refuels units within 250 m.", false, (at, heading) => RearmAreaAt(at));

    public string RearmAreaAt(GlobalPosition at)
    {
        if (!Host(out string refusal)) return Say(refusal);
        try
        {
            CollectAreaUnits(at, AreaToolRadius, areaTargets, skipFlown: false, skipMapBuildings: false);
            if (areaTargets.Count == 0) return Say("No units within 250 m.");
            return Rearm(areaTargets);
        }
        finally { areaTargets.Clear(); }
    }

    public string ArmDestroyArea() =>
        Arm(PickDestroyArea, "DESTROY AREA. Right-click the centre. Destroys units within 250 m.", false, (at, heading) => DestroyAreaAt(at));

    public string DestroyAreaAt(GlobalPosition at)
    {
        if (!Host(out string refusal)) return Say(refusal);
        try
        {
            CollectAreaUnits(at, AreaToolRadius, areaTargets, skipFlown: true, skipMapBuildings: false);
            if (areaTargets.Count == 0) return Say("No units within 250 m.");
            return Destroy(areaTargets);
        }
        finally { areaTargets.Clear(); }
    }

    public string ArmDeleteArea() =>
        Arm(PickDeleteArea, "DELETE AREA. Right-click the centre. Deletes non-map units within 250 m.", false, (at, heading) => DeleteAreaAt(at));

    public string DeleteAreaAt(GlobalPosition at)
    {
        if (!Host(out string refusal)) return Say(refusal);
        try
        {
            CollectAreaUnits(at, AreaToolRadius, areaTargets, skipFlown: true, skipMapBuildings: true);
            if (areaTargets.Count == 0) return Say("No deletable units within 250 m.");
            return Delete(areaTargets);
        }
        finally { areaTargets.Clear(); }
    }

    public string LevelAt(GlobalPosition at)
    {
        if (!Host(out string refusal)) return Say(refusal);
        Vector3 centre = Ground(at, out _);
        float r2 = LevelRadius * LevelRadius;
        int fallen = 0;
        levelBuildings.Clear();
        int hits = Physics.OverlapSphereNonAlloc(centre, LevelRadius, levelColliders, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        try
        {
            for (int i = 0; i < hits; i++)
            {
                Collider col = levelColliders[i];
                if (col == null) continue;
                MapBuilding building = col.GetComponentInParent<MapBuilding>();
                if (building == null || !levelBuildings.Add(building)) continue;
                if ((building.transform.position - centre).sqrMagnitude > r2) continue;
                try
                {
                    building.TakeDamage(0f, 0f, 1f, 0f, 100000f, default);
                    fallen++;
                }
                catch (Exception error) { log?.LogWarning("[Ares] level: " + error.Message); }
            }
        }
        finally
        {
            levelBuildings.Clear();
            Array.Clear(levelColliders, 0, hits);
        }
        levelUnits.Clear();
        try
        {
            levelUnits.AddRange(UnitRegistry.allUnits);
            for (int i = 0; i < levelUnits.Count; i++)
            {
                if (levelUnits[i] is Building building && !building.disabled && (building.transform.position - centre).sqrMagnitude <= r2)
                {
                    building.DisableUnit();
                    fallen++;
                }
            }
        }
        finally { levelUnits.Clear(); }
        return Say(fallen > 0 ? "LEVELLED: " + fallen + (fallen == 1 ? " building." : " buildings.") : "No buildings within 200 m.");
    }

    // shortcut: SA-74N triggered from ARES cheats panel; move behind dedicated strategic call-in mechanic when implemented.
    public string ArmSa74Launch() =>
        Arm(PickSa74, "SA-74N FLASHBACK (" + Sa74ModeNames[Mathf.Clamp(Sa74ModeIndex, 0, 2)] + "). Right-click ground zero.",
            false, (at, heading) => LaunchSa74At(at));

    public string LaunchSa74At(GlobalPosition at)
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (!Sa74ControlState.Available) return Say("SA-74N Flashback requires Vanguard enabled.");
        var mode = (Sa74LaunchMode)Mathf.Clamp(Sa74ModeIndex, 0, 2);
        var burst = (Sa74BurstMode)Mathf.Clamp(Sa74BurstIndex, 0, 2);
        float yieldKt = Sa74ControlState.YieldPresetsKt[Mathf.Clamp(Sa74YieldIndex, 0, Sa74ControlState.YieldPresetsKt.Length - 1)];
        return Say(Sa74ControlState.LaunchAt(at, mode, burst, yieldKt, (byte)Mathf.Clamp(Side, 0, 255)));
    }

    public string AbortSa74()
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (!Sa74ControlState.Available) return Say("SA-74N Flashback requires Vanguard enabled.");
        int count = Sa74ControlState.AbortActive();
        return Say(count > 0 ? "SA-74N ABORTED: " + count + (count == 1 ? " flight" : " flights") + " terminated." : "No active SA-74N flights.");
    }

    public string ClearSa74()
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (!Sa74ControlState.Available) return Say("SA-74N Flashback requires Vanguard enabled.");
        Sa74ControlState.ClearAftermath();
        return Say("SA-74N aftermath and flights cleared.");
    }
}

internal sealed class AresAirburstFuse : MonoBehaviour
{
    private Missile missile;
    private float airburstHeightM;
    private bool triggered;

    internal void Initialize(Missile targetMissile, float heightM)
    {
        missile = targetMissile;
        airburstHeightM = heightM;
        triggered = false;
    }

    private void FixedUpdate()
    {
        if (triggered || missile == null || missile.disabled || !GameAccess.IsServer()) return;
        if (missile.timeSinceSpawn < 1.0f) return;
        missile.UpdateRadarAlt();
        if (missile.rb != null && missile.rb.linearVelocity.y < -5f && missile.radarAlt <= airburstHeightM)
        {
            triggered = true;
            enabled = false;
            if (!missile.IsArmed()) missile.Arm();
            missile.Detonate(missile.rb.linearVelocity, hitArmor: false, hitTerrain: false);
        }
    }
}
