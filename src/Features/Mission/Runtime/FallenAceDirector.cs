using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Flies the Fallen Ace encounter on the host: picks targets, changes mood and ghost glow, warns before a teleport, hides
/// it from radar while stalking, refills gun and flares.
/// </summary>
internal sealed class FallenAceDirector : MonoBehaviour, ISceneService
{
    private enum PendingBlink : byte { None, Damage, Feint, StalkAmbush }

    private const float Step = 0.25f, FeintRearm = 10f, TelegraphSeconds = 1.2f;
    private const float StalkBlink = 1500f, FeintBlink = 750f, FlareRegenInterval = 4f;
    private const float AirRange = 25000f, GroundRange = 15000f;

    private static readonly GameObject[] Roots = new GameObject[1];

    private AceRules rules;
    private Aircraft lastAce;
    private PendingBlink pendingKind;
    private Unit pendingAnchor;
    private float pendingAt, pendingDistance, telegraphStart;
    private float nextStep, nextSecond, nextFlareRegen, feintAt;
    private bool stalkHidden, failed;

    private void Awake() => RadGhostWatcher.ExtraTargets = AceRoots;

    public void ResetForScene()
    {
        ClearPending();
        rules = null;
        lastAce = null;
        stalkHidden = false;
        failed = false;
        FallenAce.ResetAll();
    }

    private void OnDestroy()
    {
        if (RadGhostWatcher.ExtraTargets == AceRoots) RadGhostWatcher.ExtraTargets = null;
        ResetForScene();
    }

    private static GameObject[] AceRoots()
    {
        Aircraft ace = FallenAce.Current;
        Roots[0] = ace != null && !ace.disabled ? ace.gameObject : null;
        return Roots;
    }

    private void Update()
    {
        if (!GameAccess.IsServer()) return;
        if (FallenAce.HasWreck && GhostSide.RemoteClients()) FallenAce.Dismiss();
        FallenAce.TickWreckCleanup(Time.time);
        if (!FallenAce.Alive)
        {
            ClearPending();
            lastAce = null;
            stalkHidden = false;
            return;
        }
        if (GhostSide.Made && GhostSide.RemoteClients())
        {
            ClearPending();
            Evict();
            return;
        }
        if (failed && FallenAce.Rules == rules) return;
        try
        {
            FallenAce.Frame();
            Aircraft ace = FallenAce.Current;
            if (ace == null || ace.disabled)
            {
                ClearPending();
                return;
            }
            float now = Time.time;
            if (FallenAce.Rules != rules) ResetRunState(now);
            if (ace != lastAce)
            {
                lastAce = ace;
                stalkHidden = false;
                ClearPending();
                ApplyMoodVisuals(ace, rules.Mood, rules.Phase);
            }
            if (FallenAce.Look != null) FallenAce.Look.SetAnchor(ace.transform.position);
            if (pendingKind != PendingBlink.None)
            {
                UpdateTelegraph(ace, now);
                if (now >= pendingAt) ExecutePendingBlink(ace);
            }
            if (now < nextStep) return;
            nextStep = now + Step;
            Tick(ace, now);
        }
        catch (Exception e)
        {
            if (!failed) Plugin.Logger.LogError("[Spooktober] FALLEN ACE director: " + e);
            failed = true;
            ClearPending();
            FallenAce.Dismiss();
        }
    }

    private void ResetRunState(float now)
    {
        rules = FallenAce.Rules;
        failed = false;
        nextStep = now;
        nextSecond = 0f;
        nextFlareRegen = now + FlareRegenInterval;
        feintAt = float.NegativeInfinity;
        stalkHidden = false;
        lastAce = null;
        ClearPending();
    }

    private void Tick(Aircraft ace, float now)
    {
        FallenAce.WakeCombat(ace);
        if (now >= nextSecond)
        {
            nextSecond = now + 1f;
            Retarget(ace);
            Bottomless(ace, now);
            FeedTracks(ace, now);
        }
        Unit target = FallenAce.Target;
        var sense = new AceSense
        {
            Now = now,
            HasTarget = target != null,
            TargetDistance = target != null ? Vector3.Distance(target.transform.position, ace.transform.position) : 0f,
            HullLostInWindow = FallenAce.HullLost(now, rules.Tuning.BlinkWindow),
            SinceHit = now - FallenAce.LastHitAt,
            MissileInbound = now - FallenAce.MissileAt < 3f && now - feintAt > FeintRearm,
        };
        AceMood was = rules.Mood;
        AceMood mood = rules.Tick(sense, Random.value, Random.value);
        bool blinkedThisTick = mood != was && Enter(ace, was, mood, target, now);
        if (!blinkedThisTick && pendingKind == PendingBlink.None && rules.WantsBlink(sense))
        {
            Unit anchor = FallenAce.Anchor();
            float dist = Random.Range(rules.Tuning.BlinkMin, rules.Tuning.BlinkMax);
            ScheduleBlink(ace, PendingBlink.Damage, anchor, dist, now);
            FallenAce.ClearHits();
            Plugin.Logger.LogInfo("[Spooktober] FALLEN ACE telegraphing phase shift after a solid hit.");
        }
        ApplyStrikePosture(ace, mood, sense.TargetDistance);
        if (pendingKind == PendingBlink.None) ApplyMoodVisuals(ace, mood, rules.Phase);
        Repair(ace, rules.RepairNow(sense, Step));
    }

    private bool Enter(Aircraft ace, AceMood was, AceMood mood, Unit target, float now)
    {
        FallenAce.MoodChanges++;
        Plugin.Logger.LogInfo("[Spooktober] FALLEN ACE mood " + was + " -> " + mood + (target != null
            ? " (target " + target.unitName + " at " + (Vector3.Distance(target.transform.position, ace.transform.position) / 1000f).ToString("0.0") + " km)"
            : " (no target)") + ".");

        if (mood == AceMood.Stalk && !stalkHidden)
        {
            SetRadarHidden(ace, true, now);
            stalkHidden = true;
        }
        else if (was == AceMood.Stalk && mood != AceMood.Stalk && stalkHidden)
        {
            SetRadarHidden(ace, false, now);
            stalkHidden = false;
        }

        bool scheduled = false;
        if (mood == AceMood.Feint)
        {
            feintAt = now;
            if (pendingKind == PendingBlink.None && rules.TryConsumeBlink(now))
            {
                ScheduleBlink(ace, PendingBlink.Feint, null, FeintBlink, now);
                scheduled = true;
            }
        }
        else if (was == AceMood.Stalk && target != null && !target.disabled && pendingKind == PendingBlink.None)
        {
            ScheduleBlink(ace, PendingBlink.StalkAmbush, target, StalkBlink, now);
            scheduled = true;
        }

        ApplyMoodVisuals(ace, mood, rules.Phase);
        FallenAce.Reassess(ace);
        return scheduled;
    }

    private void ScheduleBlink(Aircraft ace, PendingBlink kind, Unit anchor, float distance, float now)
    {
        pendingKind = kind;
        pendingAnchor = anchor;
        pendingDistance = distance;
        telegraphStart = now;
        pendingAt = now + TelegraphSeconds;
        SpookAudio.Play(SpookAudio.Whisper, 0.9f);
        if (kind == PendingBlink.StalkAmbush) HudBus.Notice("spook", HudTone.Warning, "AMBUSH BEHIND", FallenAce.Name);
        else HudBus.Notice("spook", HudTone.Warning, "GHOST ACE \u00b7 PHASE SHIFT");
        FallenAce.Embers(ace.transform.position);
        UpdateTelegraph(ace, now);
    }

    private void UpdateTelegraph(Aircraft ace, float now)
    {
        if (FallenAce.Look == null || rules == null) return;
        float p = Mathf.Clamp01((now - telegraphStart) / TelegraphSeconds);
        FallenAce.Look.SetStrength(Mathf.Lerp(0.92f, 1f, p));
        FallenAce.Look.SetPhaseTint(FallenAce.PhaseTint(rules.Phase) * Mathf.Lerp(1.15f, 2.2f, p));
        FallenAce.Look.SetVisualBoost(Mathf.Lerp(6f, 16f, p), Mathf.Lerp(1.5f, 3.2f, p));
    }

    private void ExecutePendingBlink(Aircraft ace)
    {
        PendingBlink kind = pendingKind;
        Unit anchor = pendingAnchor;
        float dist = pendingDistance;
        ClearPending();
        switch (kind)
        {
            case PendingBlink.Damage:
                Unit target = anchor != null && !anchor.disabled ? anchor : FallenAce.Anchor();
                if (target != null) FallenAce.BlinkBehind(ace, target, dist);
                else FallenAce.BlinkSideways(ace, dist);
                FallenAce.ClearHits();
                break;
            case PendingBlink.Feint:
                FallenAce.BlinkSideways(ace, dist);
                break;
            case PendingBlink.StalkAmbush:
                Unit prey = anchor != null && !anchor.disabled ? anchor : FallenAce.Anchor();
                if (prey != null) FallenAce.BlinkBehind(ace, prey, dist);
                else FallenAce.BlinkSideways(ace, dist);
                break;
        }
        if (rules != null) ApplyMoodVisuals(ace, rules.Mood, rules.Phase);
        FallenAce.Reassess(ace);
    }

    private void ClearPending()
    {
        pendingKind = PendingBlink.None;
        pendingAnchor = null;
        pendingAt = float.NegativeInfinity;
        pendingDistance = 0f;
    }

    private static void ApplyStrikePosture(Aircraft ace, AceMood mood, float targetDistance)
    {
        bool strike = mood == AceMood.Strike;
        ace.bravery = strike ? 2.5f : 1f;
        if (!strike) return;
        Pilot pilot = AircraftReadout.PrimaryPilot(ace);
        if (pilot == null || pilot.dead || pilot.ejected || pilot.AICombatState == null) return;
        pilot.AICombatState.aimEffort = 1f;
        if (pilot.AICombatState.attackMode == AIPilotCombatModes.AttackMode.BreakOffAttack &&
            pilot.AICombatState.breakOffTimer > 0.5f && targetDistance > 650f)
        {
            pilot.AICombatState.breakOffTimer = 0f;
        }
    }

    private static void ApplyMoodVisuals(Aircraft ace, AceMood mood, int phase)
    {
        RadGhostLook.Handle look = FallenAce.Look;
        if (look == null) return;
        Color baseTint = FallenAce.PhaseTint(phase);
        switch (mood)
        {
            case AceMood.Strike:
                look.SetStrength(1f);
                look.SetPhaseTint(baseTint * 1.3f);
                look.SetVisualBoost(5f, 1.9f);
                break;
            case AceMood.Stalk:
                look.SetStrength(0.68f);
                look.SetPhaseTint(baseTint * 0.85f);
                look.SetVisualBoost(3f, 0.45f);
                break;
            case AceMood.Feint:
                look.SetStrength(0.95f);
                look.SetPhaseTint(baseTint * 1.15f);
                look.SetVisualBoost(6f, 1.35f);
                break;
            default:
                look.SetStrength(0.90f);
                look.SetPhaseTint(baseTint);
                look.SetVisualBoost(4f, 1f);
                break;
        }
    }

    private static void Retarget(Aircraft ace)
    {
        Unit was = FallenAce.Target;
        Unit pick = Pick(ace);
        if (was == pick) return;
        if (was != null && was.disabled) KillCheck(was);
        FallenAce.Target = pick;

        if (pick != null && !pick.disabled && ace.NetworkHQ != null &&
            (FallenAce.Rules == null || FallenAce.Rules.Mood != AceMood.Stalk))
        {
            MissionUnitOps.FeedTracking(ace.NetworkHQ, pick);
        }
        FallenAce.Reassess(ace);
    }

    private static Unit Pick(Aircraft ace)
    {
        FactionHQ own = ace.NetworkHQ;
        GameManager.GetLocalAircraft(out Aircraft host);
        Vector3 at = ace.transform.position;
        Unit best = null, far = null;
        float score = 0f, farthest = float.MaxValue;
        foreach (Aircraft a in UnitRegistry.allAircraft)
        {
            if (!Hostile(a, own) || a.HasEjected() || a.radarAlt < 10f) continue;
            float distance = Vector3.Distance(a.transform.position, at);
            if (distance > AirRange)
            {
                if (distance < farthest) { farthest = distance; far = a; }
                continue;
            }
            float value = (a == host ? 2f : 1f) / Mathf.Max(distance, 100f);
            if (value <= score) continue;
            score = value;
            best = a;
        }
        if (best != null) return best;
        float nearest = GroundRange;
        foreach (Unit u in UnitRegistry.allUnits)
        {
            if (!(u is GroundVehicle) || !Hostile(u, own)) continue;
            float distance = Vector3.Distance(u.transform.position, at);
            if (distance >= nearest) continue;
            nearest = distance;
            best = u;
        }
        return best != null ? best : far;
    }

    private static bool Hostile(Unit u, FactionHQ own) => u != null && !u.disabled && u.NetworkHQ != null && u.NetworkHQ != own;

    private static void KillCheck(Unit victim)
    {
        Dictionary<PersistentID, float> credit = victim.damageCredit;
        if (credit == null) return;
        float mine = 0f, top = 0f;
        foreach (KeyValuePair<PersistentID, float> entry in credit)
        {
            if (FallenAce.Ids.Contains(entry.Key)) mine += entry.Value;
            else top = Mathf.Max(top, entry.Value);
        }
        if (!(mine > 0f) || mine < top) return;
        FallenAce.Kills++;
        Plugin.Logger.LogInfo("[Spooktober] FALLEN ACE kill: " + victim.unitName + ".");
        if (FallenAce.Kills % 2 == 1) FallenAce.Taunt("kill1", "ONE MORE FOR THE COLD.");
        else FallenAce.Taunt("kill2", "THEY NEVER CHECK THEIR SIX.");
    }

    private static void SetRadarHidden(Aircraft ace, bool hidden, float now)
    {
        FactionHQ own = ace.NetworkHQ;
        GameManager.GetLocalHQ(out FactionHQ mine);
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (hq == null || hq == own) continue;
            if (hidden)
            {
                if (!FallenAce.Homing(hq, now)) hq.DeregisterTrackedUnit(ace);
            }
            else if (hq == mine || FallenAce.Homing(hq, now))
            {
                MissionUnitOps.FeedTracking(hq, ace);
            }
        }
    }

    private static void FeedTracks(Aircraft ace, float now)
    {
        FactionHQ own = ace.NetworkHQ;
        Unit target = FallenAce.Target;
        bool stalking = FallenAce.Rules != null && FallenAce.Rules.Mood == AceMood.Stalk;
        if (own != null && target != null && !target.disabled && !stalking) MissionUnitOps.FeedTracking(own, target);
        GameManager.GetLocalHQ(out FactionHQ mine);
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (hq == null || hq == own) continue;
            if (FallenAce.Homing(hq, now) || (!stalking && hq == mine)) MissionUnitOps.FeedTracking(hq, ace);
        }
    }

    private void Bottomless(Aircraft ace, float now)
    {
        foreach (WeaponStation station in ace.weaponStations)
            if (station != null && station.WeaponInfo != null && station.WeaponInfo.gun && station.Ammo < station.FullAmmo)
            {
                FallenAce.Rounds += station.FullAmmo - station.Ammo;
                station.Rearm(station.FullAmmo - station.Ammo);
                FallenAce.Refills++;
            }
        if (now < nextFlareRegen) return;
        nextFlareRegen = now + FlareRegenInterval;
        CountermeasureManager countermeasures = ace.countermeasureManager;
        if (countermeasures == null || countermeasures.countermeasureStations == null) return;
        for (int i = 0; i < countermeasures.countermeasureStations.Count; i++)
        {
            var station = countermeasures.countermeasureStations[i];
            if (station == null || station.ammo >= station.maxAmmo || station.countermeasures == null) continue;
            for (int j = 0; j < station.countermeasures.Count; j++)
            {
                if (!(station.countermeasures[j] is FlareEjector flare)) continue;
                int cap = flare.maxAmmo > 0 ? flare.maxAmmo : station.maxAmmo;
                if (flare.ammo >= cap) continue;
                flare.ammo++;
                station.ammo = Mathf.Min(station.maxAmmo, station.ammo + 1);
                break;
            }
        }
    }

    private static void Repair(Aircraft ace, float fraction)
    {
        if (!(fraction > 0f)) return;
        if (ace.partLookup != null)
            foreach (UnitPart part in ace.partLookup)
                if (part != null && !part.IsDetached() && part.hitPoints < 100f)
                    part.hitPoints = Mathf.Min(100f, part.hitPoints + fraction * 100f);
        if (ace.pilots != null)
            foreach (Pilot pilot in ace.pilots)
                if (pilot != null && !pilot.dead)
                    pilot.hitPoints = Mathf.Min(100f, pilot.hitPoints + fraction * 100f);
    }

    private static void Evict()
    {
        FallenAce.Dismiss();
        Plugin.Logger.LogWarning("[Spooktober] FALLEN ACE left: a remote player joined (GHOST is single player only for now).");
        FallenAce.Announce("FALLEN ACE LEFT: A PLAYER JOINED");
    }
}
