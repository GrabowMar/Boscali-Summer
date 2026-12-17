using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Random = UnityEngine.Random;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

internal static class FallenAce
{
    internal const string Name = "FALLEN ACE";
    private const float WreckRetainSeconds = 10f;
    private const float PhantomNoticeCooldown = 6f;

    public static event Action Defeated;

    public static Aircraft Current { get; private set; }
    internal static RadGhostLook.Handle Look { get; private set; }

    public static bool Alive => Rules != null;
    internal static bool HasWreck => !float.IsNegativeInfinity(wreckCleanupAt);
    internal static AceRules Rules { get; private set; }

    internal static Unit Target;

    internal static int MoodChanges, Blinks, Rebirths, Veers, Kills, Refills, Rounds;
    internal static bool WasDefeated;

    internal static readonly List<PersistentID> Ids = new List<PersistentID>();
    internal static float LastHitAt = float.NegativeInfinity, MissileAt = float.NegativeInfinity;

    private static readonly List<Vector2> hits = new List<Vector2>();
    private static readonly Dictionary<FactionHQ, float> homing = new Dictionary<FactionHQ, float>();
    private static ConditionalWeakTable<Missile, object> veers = new ConditionalWeakTable<Missile, object>();
    private static readonly List<Rigidbody> bodies = new List<Rigidbody>();
    private static readonly List<(Vector3 Position, Quaternion Rotation, Vector3 Velocity, Vector3 Spin)> bodyPoses =
        new List<(Vector3, Quaternion, Vector3, Vector3)>();
    private static readonly List<Unit> leftovers = new List<Unit>();
    private static readonly RaycastHit[] clearanceHits = new RaycastHit[8];
    private static AircraftDefinition cachedAirframe;
    private static Aircraft defeatedWreck;
    private static float wreckCleanupAt = float.NegativeInfinity;
    private static float nextPhantomNoticeAt = float.NegativeInfinity;
    private static bool rebirthDue;
    private static float gunScale = 1f;
    private static int serial;

    internal static bool OwnsId(PersistentID id) => Ids.Contains(id);

    internal static Color PhaseTint(int phase) => phase switch
    {
        1 => new Color(0.78f, 0.58f, 1.0f, 1f),
        2 => new Color(1.0f, 0.34f, 0.28f, 1f),
        _ => new Color(0.35f, 0.88f, 1.0f, 1f),
    };

    internal static string PhaseName(int phase) => phase switch
    {
        1 => "UNSTABLE",
        2 => "CRITICAL",
        _ => "SPECTRAL",
    };

    internal static bool TryReadHud(out string title, out string detail, out float bar, out HudTone tone)
    {
        if (!Alive || Rules == null)
        {
            title = null;
            detail = null;
            bar = -1f;
            tone = HudTone.Info;
            return false;
        }
        int phase = Rules.Phase;
        title = Name + " \u00b7 LIVES " + Rules.Lives + "/" + Rules.Tuning.Lives;

        string moodTag = Rules.Mood switch
        {
            AceMood.Strike => "STRIKE",
            AceMood.Stalk => "STALK",
            AceMood.Feint => "FEINT",
            _ => "HUNT",
        };
        Aircraft ace = Current;
        if (ace != null && !ace.disabled && GameManager.GetLocalAircraft(out Aircraft host) && host != null && !host.disabled)
        {
            float km = Vector3.Distance(ace.transform.position, host.transform.position) / 1000f;
            detail = PhaseName(phase) + " \u00b7 " + moodTag + " \u00b7 " + km.ToString("0.0", CultureInfo.InvariantCulture) + " KM";
        }
        else
        {
            detail = PhaseName(phase) + " \u00b7 " + moodTag;
        }

        float lifeHull = 1f;
        if (ace != null && !ace.disabled && ace.partLookup != null && ace.partLookup.Count > 0)
        {
            float sum = 0f;
            int count = 0;
            for (int i = 0; i < ace.partLookup.Count; i++)
            {
                UnitPart part = ace.partLookup[i];
                if (part == null) continue;
                sum += Mathf.Clamp01(part.hitPoints / 100f);
                count++;
            }
            if (count > 0) lifeHull = sum / count;
        }
        int totalLives = Mathf.Max(1, Rules.Tuning.Lives);
        bar = Mathf.Clamp01((Rules.Lives - 1 + lifeHull) / totalLives);
        tone = phase >= 2 ? HudTone.Warning : phase == 1 || Rules.Mood == AceMood.Strike ? HudTone.Caution : HudTone.Info;
        return true;
    }

    public static string CannotSpawn()
    {
        if (!GameAccess.IsServer()) return "HOST ONLY";
        if (GhostSide.RemoteClients()) return Name + ": SINGLE PLAYER ONLY FOR NOW";
        if (!GameManager.GetLocalAircraft(out Aircraft host) || host == null || host.disabled) return Name + ": GET AIRBORNE FIRST";
        return Airframe() == null ? Name + ": NO AIRFRAME" : null;
    }

    public static string Spawn(SpookConfig settings)
    {
        string why = settings == null ? Name + ": NOT IN A MISSION" : CannotSpawn();
        if (why != null) return why;
        if (Alive) Dismiss();
        CleanupWreck(despawn: true);
        FactionHQ ghost = GhostSide.Ensure();
        if (ghost == null) return Name + ": NO GHOST SIDE";
        GameManager.GetLocalAircraft(out Aircraft host);
        Vector3 ahead = Flat(host.transform.forward);
        Vector3 at = host.transform.position + ahead * 8000f;
        at.y = Mathf.Max(host.transform.position.y, Datum.LocalSeaY + 1200f);
        Rules = new AceRules(settings.Tuning());
        gunScale = settings.AceGunDamageScale.Value;
        MoodChanges = Blinks = Rebirths = Veers = Kills = Refills = Rounds = 0;
        WasDefeated = false;
        Ids.Clear();
        if (Make(ghost, SafeHeight(at, -ahead), Quaternion.LookRotation(-ahead, Vector3.up), -ahead * 220f) == null)
        {
            Forget();
            Retire();
            return Name + ": SPAWN FAILED";
        }
        Announce(Name + " INBOUND");
        Announce(Rules.LivesLine());
        Taunt("arrive", "I REMEMBER THIS SKY. DO YOU REMEMBER ME?");
        return Name + " INBOUND";
    }

    public static string Dismiss()
    {
        if (!Alive)
        {
            CleanupWreck(despawn: true);
            return "NO BOSS";
        }
        Aircraft ace = Current;
        Forget();
        if (ace != null && !ace.disabled)
        {
            Embers(ace.transform.position);
            Despawn(ace);
        }
        CleanupWreck(despawn: true);
        return Name + " DISMISSED";
    }

    internal static void Retire()
    {
        if (!GhostSide.Made) return;
        leftovers.Clear();
        if (UnitRegistry.allUnits != null)
        {
            foreach (Unit unit in UnitRegistry.allUnits)
            {
                if (unit != null && GhostSide.IsGhost(unit.NetworkHQ) && Ids.Contains(unit.persistentID) && unit != defeatedWreck &&
                    unit.Identity != null && unit.Identity.NetId != 0)
                    leftovers.Add(unit);
            }
        }
        NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
        Mirage.ServerObjectManager objects = networkManager != null ? networkManager.ServerObjectManager : null;
        foreach (Unit unit in leftovers)
        {
            if (unit is Aircraft aircraft && aircraft.pilots != null)
                foreach (Pilot pilot in aircraft.pilots)
                {
                    if (pilot == null) continue;
                    try { pilot.SwitchState(null); }
                    catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] GHOST stop pilot: " + e.Message); }
                }
            try { if (objects != null) objects.Destroy(unit.Identity, !unit.Identity.IsSceneObject); }
            catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] GHOST leftover " + unit.name + ": " + e.Message); }
        }
        leftovers.Clear();
        GhostSide.ReleaseIfIdle();
    }

    internal static void Forget()
    {
        if (Look != null)
        {
            Look.Remove();
            Look = null;
        }
        Rules = null;
        Current = null;
        Target = null;
        rebirthDue = false;
        hits.Clear();
        homing.Clear();
        LastHitAt = MissileAt = nextPhantomNoticeAt = float.NegativeInfinity;
        veers = new ConditionalWeakTable<Missile, object>();
    }

    internal static void ResetAll()
    {
        CleanupWreck(despawn: false);
        Forget();
        Ids.Clear();
        cachedAirframe = null;
    }

    internal static void TickWreckCleanup(float now)
    {
        if (!HasWreck || (defeatedWreck != null && now < wreckCleanupAt)) return;
        CleanupWreck(despawn: true);
    }

    internal static void CleanupWreck(bool despawn)
    {
        Aircraft wreck = defeatedWreck;
        defeatedWreck = null;
        wreckCleanupAt = float.NegativeInfinity;
        if (despawn && wreck != null) Despawn(wreck);
        if (despawn && !Alive) Retire();
    }

    internal static void Frame()
    {
        if (!Alive) return;
        Aircraft ace = Current;
        if (rebirthDue)
        {
            Rebirth(ace, wreck: false);
            return;
        }
        if (ace == null)
        {
            Plugin.Logger.LogWarning("[Spooktober] FALLEN ACE aircraft vanished (not by a kill); the boss is gone.");
            Forget();
            Retire();
            return;
        }
        if (!ace.disabled) return;

        if (Rules.AbsorbLethal()) Rebirth(ace, wreck: true);
        else Defeat(ace);
    }

    private static void Defeat(Aircraft ace)
    {
        int totalLives = Rules != null ? Rules.Tuning.Lives : 1;
        Plugin.Logger.LogInfo("[Spooktober] FALLEN ACE defeated (" + totalLives + "/" + totalLives + " lives exhausted).");
        if (ace != null)
        {
            Vector3 at = ace.transform.position;
            Embers(at);
            try { RadGhostLook.Burst(at, fire: true); }
            catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] FALLEN ACE defeat burst: " + e.Message); }
        }
        Announce(Name + " DOWN");
        HudBus.Notice("spook", HudTone.Ready, Name + " DOWN");
        Taunt("death", "FINALLY... THE GROUND IS QUIET.");
        Forget();
        defeatedWreck = ace;
        wreckCleanupAt = ace != null ? Time.time + WreckRetainSeconds : float.NegativeInfinity;
        WasDefeated = true;
        try { Defeated?.Invoke(); }
        catch (Exception e) { Plugin.Logger.LogError("[Spooktober] FALLEN ACE defeat listener: " + e); }
    }

    private static void Rebirth(Aircraft old, bool wreck)
    {
        rebirthDue = false;
        Current = null;
        if (Look != null)
        {
            Look.Remove();
            Look = null;
        }
        Vector3 from = old != null ? old.transform.position : Vector3.zero;
        Vector3 oldHeading = old != null ? Flat(old.transform.forward) : Vector3.forward;
        float speed = old != null ? Mathf.Clamp(old.speed, 180f, 250f) : 200f;
        if (old != null)
        {
            Embers(from);
            if (!wreck) Despawn(old);
        }

        Unit anchor = Anchor();
        float flankDist = Random.Range(3000f, 4000f);
        float side = Random.value < 0.5f ? -1f : 1f;
        Vector3 at;
        Vector3 heading;
        if (anchor != null)
        {
            Vector3 anchorFwd = Flat(anchor.transform.forward);
            Vector3 anchorRight = Vector3.Cross(Vector3.up, anchorFwd);
            Vector3 flankDir = (-anchorFwd * 0.5f + anchorRight * side * 0.866f).normalized;
            at = anchor.transform.position + flankDir * flankDist;
            at.y = Mathf.Max(anchor.transform.position.y + 300f, Datum.LocalSeaY + 600f);
            heading = Flat(anchor.transform.position - at);
        }
        else
        {
            Vector3 right = Vector3.Cross(Vector3.up, oldHeading);
            Vector3 flankDir = (-oldHeading * 0.5f + right * side * 0.866f).normalized;
            at = from + flankDir * flankDist;
            at.y = Mathf.Max(from.y, Datum.LocalSeaY + 600f);
            heading = Flat(from - at);
        }

        FactionHQ ghost = GhostSide.Ensure();
        Aircraft fresh = ghost != null ? Make(ghost, SafeHeight(at, heading), Quaternion.LookRotation(heading, Vector3.up), heading * speed) : null;
        if (fresh == null)
        {
            Plugin.Logger.LogError("[Spooktober] FALLEN ACE rebirth failed; the boss is gone (no defeat).");
            Forget();
            Retire();
            return;
        }
        Rebirths++;
        hits.Clear();
        LastHitAt = float.NegativeInfinity;
        Plugin.Logger.LogInfo("[Spooktober] FALLEN ACE reborn (" + (wreck ? "after a kill" : "lethal hit absorbed") + "), " +
                              Rules.Lives + "/" + Rules.Tuning.Lives + " lives left (phase " + PhaseName(Rules.Phase) + "), " +
                              (anchor != null ? "flanking " + anchor.unitName : "flanking previous track") + ".");
        Announce(Rules.LivesLine() + " \u00b7 " + PhaseName(Rules.Phase));
        HudBus.Notice("spook", Rules.Phase >= 2 ? HudTone.Warning : HudTone.Caution, Rules.LivesLine(), "PHASE \u00b7 " + PhaseName(Rules.Phase));
        if (Rules.Lives > 1) Taunt("reborn1", "YOU KILLED ME ONCE BEFORE. IT DID NOT TAKE.");
        else Taunt("reborn2", "LAST LIFE. THIS ONE YOU HAVE TO EARN.");
    }

    private static Aircraft Make(FactionHQ hq, Vector3 at, Quaternion facing, Vector3 velocity)
    {
        AircraftDefinition definition = Airframe();
        Aircraft ace = definition != null
            ? MissionUnitOps.SpawnAi(definition, hq, "FALLEN-ACE-" + ++serial, Name, GunOnly(definition), at, facing, velocity)
            : null;
        if (ace == null) return null;
        Current = ace;
        Ids.Add(ace.persistentID);
        Look = RadGhostLook.Apply(ace.gameObject, RadGhostLook.Profile.Aircraft);
        if (Look != null)
        {
            Look.SetPhaseTint(PhaseTint(Rules != null ? Rules.Phase : 0));
            Look.SetAnchor(ace.transform.position);
        }
        WakeCombat(ace);
        Reassess(ace);
        Embers(at);
        Plugin.Logger.LogInfo("[Spooktober] FALLEN ACE " + ace.UniqueName + " (" + definition.unitName + ") on " + hq.faction.factionName +
                              ", " + Rules.Lives + "/" + Rules.Tuning.Lives + " lives.");
        return ace;
    }

    private static AircraftDefinition Airframe()
    {
        if (cachedAirframe != null) return cachedAirframe;
        Encyclopedia book = GameAccess.EncyclopediaOrNull;
        List<AircraftDefinition> all = book != null ? book.aircraft : null;
        if (all == null) return null;
        AircraftDefinition fallback = null;
        foreach (AircraftDefinition each in all)
        {
            if (each == null || each.unitPrefab == null || each.unitPrefab.GetComponentInChildren<AutopilotPlane>(true) == null || GunOnly(each) == null) continue;
            if (each.unitName != null && each.unitName.Contains("Vortex", StringComparison.OrdinalIgnoreCase))
            {
                cachedAirframe = each;
                return cachedAirframe;
            }
            if (fallback == null) fallback = each;
        }
        cachedAirframe = fallback;
        return cachedAirframe;
    }

    private static Loadout GunOnly(AircraftDefinition definition)
    {
        // shortcut: 0.35 has no loadouts[0] to fall back on, so only DefaultPlayerLoadout (0.34's loadouts[1]) is tried; scan StandardLoadouts if an airframe's default lacks its gun.
        Loadout preset = definition.aircraftParameters != null ? definition.aircraftParameters.DefaultPlayerLoadout : null;
        if (preset == null) return null;
        var mounts = new List<Loadout.Mount>(preset.mounts);
        bool gun = false;
        for (int i = 0; i < mounts.Count; i++)
            if (mounts[i].WeaponMount == null || mounts[i].WeaponMount.info == null || !mounts[i].WeaponMount.info.gun) mounts[i] = Loadout.Mount.Empty;
            else gun = true;
        return gun ? new Loadout(mounts) : null;
    }

    private static void Despawn(Aircraft ace)
    {
        try { MissionUnitOps.DespawnUnit(ace); }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] FALLEN ACE despawn: " + e.Message); }
    }

    internal static void WakeCombat(Aircraft ace)
    {
        Pilot pilot = AircraftReadout.PrimaryPilot(ace);
        if (pilot == null || pilot.dead || pilot.ejected || pilot.AICombatState == null) return;
        if (pilot.currentState != pilot.AICombatState) pilot.SwitchState(pilot.AICombatState);
    }

    internal static void Reassess(Aircraft ace)
    {
        Pilot pilot = AircraftReadout.PrimaryPilot(ace);
        if (pilot == null || pilot.AICombatState == null || pilot.currentState != pilot.AICombatState) return;
        try { pilot.AICombatState.AssessHQTargets(); }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] FALLEN ACE reassess: " + e.Message); }
    }

    internal static void BlinkBehind(Aircraft ace, Unit anchor, float distance)
    {
        Vector3 heading = Flat(anchor.transform.forward);
        Vector3 to = anchor.transform.position - heading * distance;
        to.y = anchor.transform.position.y;
        Vector3 from = Flat(ace.transform.forward);
        Quaternion turn = Quaternion.AngleAxis(Vector3.SignedAngle(from, heading, Vector3.up), Vector3.up);
        Blink(ace, SafeHeight(to, heading), turn);
    }

    internal static void BlinkSideways(Aircraft ace, float distance)
    {
        Vector3 forward = Flat(ace.transform.forward);
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Vector3 to = ace.transform.position + right * (Random.value < 0.5f ? -distance : distance);
        Blink(ace, SafeHeight(to, forward), Quaternion.identity);
    }

    private static void Blink(Aircraft ace, Vector3 to, Quaternion turn)
    {
        Embers(ace.transform.position);
        Relocate(ace, to, turn);
        Embers(to);
        Blinks++;
    }

    internal static void Relocate(Aircraft ace, Vector3 to, Quaternion turn, Vector3? flightVelocity = null)
    {
        Transform root = ace.transform;
        Vector3 from = root.position;
        bodies.Clear();
        ace.GetComponentsInChildren(false, bodies);
        if (ace.partLookup != null)
            foreach (UnitPart part in ace.partLookup)
                if (part != null && !part.IsDetached() && part.rb != null && !bodies.Contains(part.rb)) bodies.Add(part.rb);

        bodyPoses.Clear();
        foreach (Rigidbody rb in bodies)
            bodyPoses.Add((to + turn * (rb.position - from), turn * rb.rotation,
                flightVelocity ?? turn * rb.linearVelocity, flightVelocity.HasValue ? Vector3.zero : turn * rb.angularVelocity));
        root.SetPositionAndRotation(to, turn * root.rotation);
        for (int i = 0; i < bodies.Count; i++)
        {
            Rigidbody rb = bodies[i];
            var pose = bodyPoses[i];
            rb.position = pose.Position;
            rb.rotation = pose.Rotation;
            rb.linearVelocity = pose.Velocity;
            rb.angularVelocity = pose.Spin;
            rb.transform.SetPositionAndRotation(pose.Position, pose.Rotation);
        }
        ace.velocityPrev = Vector3.zero;
        if (ace.pilots != null)
            foreach (Pilot pilot in ace.pilots)
                if (pilot != null) pilot.velocityPrev = Vector3.zero;
        MissionUnitOps.ResetPrevVelocity(ace.gameObject);
        if (ace.partLookup != null)
            foreach (UnitPart part in ace.partLookup)
                if (part != null && !part.transform.IsChildOf(root)) MissionUnitOps.ResetPrevVelocity(part.gameObject);
        bodies.Clear();
        bodyPoses.Clear();
        if (GameManager.IsLocalAircraft(ace) && FloatingOrigin.Instance != null) FloatingOrigin.Instance.OriginShift(ace.transform.position);
    }

    internal static bool TakePartHit(UnitPart part, bool critical, ref float pierce, ref float blast, float amount, ref float fire, ref float impact)
    {
        if (Rules == null) return true;
        if (rebirthDue) return false;
        ArmorProperties armor = part.GetArmorProperties();
        Scale(armor, Rules.Tuning.DamageScale, ref pierce, ref blast, ref fire, ref impact);
        float net = Net(armor, pierce, blast, amount, fire, impact);
        if (!(net > 0f)) return true;
        if (critical && part.hitPoints - net <= 0f && !part.parentUnit.disabled) return !Lethal("a vital hit on " + part.name);
        LastHitAt = Time.time;
        int partCount = part.parentUnit != null && part.parentUnit.partLookup != null ? part.parentUnit.partLookup.Count : 0;
        float weight = Mathf.Max(4f, partCount * 0.25f);
        hits.Add(new Vector2(LastHitAt, net * 0.01f / weight));
        return true;
    }

    internal static bool TakePilotHit(Pilot pilot, float hitPoints, ref float pierce, ref float blast, ref float fire, ref float impact)
    {
        if (Rules == null || pilot == null || pilot.ejected || pilot.dead) return true;
        if (rebirthDue) return false;
        float k = Rules.Tuning.DamageScale;
        pierce *= k;
        blast *= k;
        fire *= k;
        impact *= k;
        float total = pierce + blast + fire + impact;
        if (total > 0f) LastHitAt = Time.time;
        if (!pilot.pilotNumber.IsPrimary) return true;
        return !(hitPoints - total < 0f) || !Lethal("a killing wound");
    }

    internal static bool SkipEjection(Aircraft ace)
    {
        if (Rules == null) return false;
        if (rebirthDue) return true;
        bool wreck = ace.partDamageTracker.GetDetachedRatio() > 0.12f || ace.cockpit.xform.position.y < Datum.LocalSeaY ||
                     (ace.speed < 1f && ace.radarAlt < 1f);
        if (wreck) return Lethal("a bail-out from a wreck");
        Plugin.Logger.LogInfo("[Spooktober] FALLEN ACE refused a bail-out from a flyable aircraft.");
        return true;
    }

    private static bool Lethal(string what)
    {
        if (!Rules.AbsorbLethal()) return false;
        rebirthDue = true;
        Plugin.Logger.LogInfo("[Spooktober] FALLEN ACE absorbed " + what + "; " + Rules.Lives + " lives left.");
        return true;
    }

    internal static void ScaleGunHit(ArmorProperties armor, ref float pierce, ref float blast, ref float fire, ref float impact)
    {
        if (gunScale != 1f) Scale(armor, gunScale, ref pierce, ref blast, ref fire, ref impact);
    }

    internal static void Aim(Missile missile, ref GlobalPosition aimPoint)
    {
        Aircraft ace = Current;
        if (ace == null || Rules == null) return;
        if (!veers.TryGetValue(missile, out object offset))
        {
            offset = FirstSight(missile, ace);
            veers.Add(missile, offset);
        }
        Vector3 veer = (Vector3)offset;
        if (veer == Vector3.zero)
        {
            if (missile.NetworkHQ != null) homing[missile.NetworkHQ] = Time.time;
            MissileAt = Time.time;
        }
        else
        {
            aimPoint += veer;
            if (GameManager.GetLocalHQ(out FactionHQ localHq) && missile.NetworkHQ == localHq && Time.time >= nextPhantomNoticeAt)
            {
                nextPhantomNoticeAt = Time.time + PhantomNoticeCooldown;
                string km = (Rules.Tuning.PhantomRange / 1000f).ToString("0.#", CultureInfo.InvariantCulture);
                HudBus.Notice("spook", HudTone.Caution, "PHANTOM LOCK \u00b7 CLOSE INSIDE " + km + " KM");
            }
        }
    }

    private static object FirstSight(Missile missile, Aircraft ace)
    {
        Vector3 line = ace.transform.position - missile.transform.position;
        if (!AceRules.PhantomVeers(line.magnitude, Rules.Tuning.PhantomRange)) return Vector3.zero;
        Veers++;
        Vector3 side = Vector3.Cross(line.normalized, Vector3.up);
        if (side.sqrMagnitude < 0.01f) side = Vector3.right;
        Plugin.Logger.LogInfo("[Spooktober] FALLEN ACE phantom: a missile from " + (line.magnitude / 1000f).ToString("0.0") + " km veers off.");
        return side.normalized * (Random.value < 0.5f ? -350f : 350f);
    }

    internal static void ChooseTarget(Aircraft ace, List<WeaponStation> stations, ref CombatAI.TargetSearchResults result)
    {
        if (Rules == null) return;
        if (Rules.Mood == AceMood.Stalk)
        {
            result = new CombatAI.TargetSearchResults(null, null, 0f, result.outOfAmmo, false);
            return;
        }
        Unit target = Target;
        TrackingInfo track = target != null && !target.disabled && ace.NetworkHQ != null ? ace.NetworkHQ.GetTrackingData(target.persistentID) : null;
        if (track == null || stations == null) return;
        WeaponStation best = null;
        float opportunity = 0f;
        foreach (WeaponStation station in stations)
        {
            if (station == null || station.Cargo || station.Ammo <= 0 || station.WeaponInfo == null) continue;
            float value = CombatAI.AnalyzeTarget(station, ace, track, out _, 0f, -1f, 100f).opportunity;
            if (value <= opportunity) continue;
            opportunity = value;
            best = station;
        }
        if (best != null)
        {
            if (Rules.Mood == AceMood.Strike) opportunity = Mathf.Max(opportunity * 2.5f, 10f);
            result = new CombatAI.TargetSearchResults(target, best, opportunity, result.outOfAmmo, false);
        }
    }

    internal static float HullLost(float now, float window)
    {
        for (int i = hits.Count - 1; i >= 0; i--)
            if (now - hits[i].x > window) hits.RemoveAt(i);
        float lost = 0f;
        foreach (Vector2 h in hits) lost += h.y;
        return lost;
    }

    internal static void ClearHits() => hits.Clear();

    internal static bool Homing(FactionHQ hq, float now) => homing.TryGetValue(hq, out float at) && now - at < 2f;

    internal static Unit Anchor()
    {
        if (Target != null && !Target.disabled) return Target;
        return GameManager.GetLocalAircraft(out Aircraft host) && host != null && !host.disabled ? host : null;
    }

    private static void Scale(ArmorProperties armor, float k, ref float pierce, ref float blast, ref float fire, ref float impact)
    {
        if (armor == null) return;
        if (pierce > armor.pierceArmor) pierce = armor.pierceArmor + (pierce - armor.pierceArmor) * k;
        blast *= k;
        if (fire > armor.fireArmor) fire = armor.fireArmor + (fire - armor.fireArmor) * k;
        impact *= k;
    }

    private static float Net(ArmorProperties armor, float pierce, float blast, float amount, float fire, float impact) =>
        armor == null ? pierce + blast * amount + fire + impact
            : Mathf.Max(pierce - armor.pierceArmor, 0f) / Mathf.Max(armor.pierceTolerance, 0.01f)
              + blast * amount / Mathf.Max(armor.blastTolerance, 0.01f)
              + Mathf.Max(fire - armor.fireArmor, 0f) / Mathf.Max(armor.fireTolerance, 0.01f) + impact;

    internal static Vector3 Flat(Vector3 v) => MissionUnitOps.Flat(v);

    private static Vector3 SafeHeight(Vector3 at, Vector3 forward)
    {
        at.y = Mathf.Max(at.y, ClearGroundY(at) + 250f);
        Vector3 fwd = Flat(forward);
        at.y = Mathf.Max(at.y, ClearGroundY(at + fwd * 500f) + 250f);
        int count = Physics.RaycastNonAlloc(at, fwd, clearanceHits, 500f, PhysicsLayers.StaticsMask);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = clearanceHits[i];
            if (HellDimension.IsSurface(hit.collider)) continue;
            at.y = Mathf.Max(at.y, ClearGroundY(hit.point) + 250f);
        }
        at.y = Mathf.Max(at.y, Datum.LocalSeaY + 250f);
        return at;
    }

    private static float ClearGroundY(Vector3 column)
    {
        float best = float.NegativeInfinity;
        int count = Physics.RaycastNonAlloc(column + Vector3.up * 6000f, Vector3.down, clearanceHits, 14000f, PhysicsLayers.StaticsMask);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = clearanceHits[i];
            if (HellDimension.IsSurface(hit.collider)) continue;
            if (hit.point.y > best) best = hit.point.y;
        }
        return best;
    }

    internal static void Embers(Vector3 at)
    {
        try { RadGhostLook.Burst(at); }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] FALLEN ACE ember burst: " + e.Message); }
    }

    internal static void Announce(string text)
    {
        if (NetworkSceneSingleton<MessageManager>.i != null) NetworkSceneSingleton<MessageManager>.i.RpcAllHQMessage(text);
    }

    internal static void Taunt(string key, string text)
    {
        if (!ChatterBus.Active) return;
        ChatterBus.Say(ChatterBus.Station(ChatterNet.Enemy, Name), "spook:ace:" + key, SpookText.Glitch(text, serial * 7 + key.Length, 0.08f),
            ChatterPriority.Tactical);
    }
}
