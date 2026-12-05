using System;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Theater.Domain.CombatAdjust;

namespace BoscaliSummer.Features.Theater.Runtime.CombatAdjust;

internal static class CombatStats
{
    public static int MissilesSeen, LinkShared, LinkDropped, Duds, Wanders, SmokePops, SmokeBlinds, DecoySalvos, Seduced, RadarsDark, Expired;

    public const bool ForceReactions = false;

    public static void Reset() =>
        MissilesSeen = LinkShared = LinkDropped = Duds = Wanders = SmokePops = SmokeBlinds = DecoySalvos = Seduced = RadarsDark = Expired = 0;
}

internal sealed class CombatAdjustService : MonoBehaviour, ISceneService
{
    public static CombatAdjustService Active { get; private set; }

    private readonly MissileBook book = new MissileBook();
    private readonly TrackExpiry expiry = new TrackExpiry();
    private readonly SmokeField smoke = new SmokeField();
    private readonly ShipDecoys decoys = new ShipDecoys();
    private readonly Emcon emcon = new Emcon();
    private float nextFast, nextSlow, nextExpiry, lastNow;

    private bool wasEnabled;

    public CombatAdjustSettings Settings { get; private set; }
    public bool ExternalCombat { get; private set; }

    public bool Enabled => Settings != null && Settings.Enabled.Value && MissionProfile.AllowsModule("combat");
    public bool LinkOn => Enabled && !ExternalCombat && Settings.LinkDiscipline.Value;
    public bool FogOn => Enabled && !ExternalCombat && Settings.TrackFog.Value;
    public bool ExpiryOn => Enabled && !ExternalCombat && Settings.TrackExpirySeconds.Value > 0f;
    public bool FaultsOn => Enabled && !ExternalCombat;
    public bool SmokeOn => Enabled && Settings.ArmourSmoke.Value;
    public bool DecoysOn => Enabled && Settings.ShipDecoys.Value;
    public bool EmconOn => Enabled && Settings.SamEmcon.Value;
    public bool AnySmoke => smoke.Any;

    public void Configure(CombatAdjustSettings settings, bool external)
    {
        Settings = settings;
        ExternalCombat = external;
        wasEnabled = Enabled;
    }

    private void Awake() => Active = this;

    private void OnDestroy()
    {
        ResetForScene();
        if (Active == this) Active = null;
    }

    public void ResetForScene()
    {
        emcon.ReleaseAll();
        book.Clear();
        smoke.Clear();
        decoys.Clear();
        CombatStats.Reset();
        nextFast = nextSlow = nextExpiry = lastNow = 0f;
    }

    private void Update()
    {
        if (Settings == null) return;
        if (!Enabled)
        {
            if (wasEnabled) ResetForScene();
            wasEnabled = false;
            return;
        }
        wasEnabled = true;
        float now = Time.timeSinceLevelLoad;
        if (now < lastNow) ResetForScene();
        lastNow = now;

        if (now >= nextFast)
        {
            nextFast = now + 0.1f;
            bool host = GameAccess.IsServer();
            try { book.Prune(); } catch (Exception e) { PatchGuard.Report("CombatAdjust.Prune", e); }
            if (host)
            {
                try { WanderFailedSeekers(); } catch (Exception e) { PatchGuard.Report("CombatAdjust.Faults", e); }
                try { if (SmokeOn) smoke.Blind(book, now); } catch (Exception e) { PatchGuard.Report("CombatAdjust.SmokeBlind", e); }
            }
        }
        if (now >= nextSlow)
        {
            nextSlow = now + 0.2f;
            bool host = GameAccess.IsServer();
            try { if (SmokeOn) smoke.Trigger(book, now); } catch (Exception e) { PatchGuard.Report("CombatAdjust.Smoke", e); }
            try { if (DecoysOn) decoys.Tick(book, now, host); } catch (Exception e) { PatchGuard.Report("CombatAdjust.Decoys", e); }
            try { if (host) emcon.Tick(book, now, EmconOn); } catch (Exception e) { PatchGuard.Report("CombatAdjust.Emcon", e); }
        }
        if (ExpiryOn && now >= nextExpiry)
        {
            nextExpiry = now + 5f;
            try { expiry.Sweep(now, Settings.TrackExpirySeconds.Value, book); } catch (Exception e) { PatchGuard.Report("CombatAdjust.Expiry", e); }
        }
    }

    public bool LinkShares(TargetDetector detector, PersistentID id)
    {
        bool shared = Shares(detector, id);
        if (shared) CombatStats.LinkShared++;
        else CombatStats.LinkDropped++;
        return shared;
    }

    private bool Shares(TargetDetector detector, PersistentID id)
    {
        Unit reporter = detector.GetAttachedUnit();
        if (reporter == null) return true;
        Reporter kind = reporter is Missile ? Reporter.Missile
            : reporter is Aircraft || detector is Radar ? Reporter.Networked
            : Reporter.Eyes;
        if (kind != Reporter.Eyes) return kind == Reporter.Networked;
        if (!UnitRegistry.TryGetUnit(id, out Unit target) || target == null) return true;
        float distance = FastMath.Distance(reporter.GlobalPosition(), target.GlobalPosition());

        float roll = Seeded.Roll01(reporter.persistentID.Id, id.Id, (uint)Mathf.FloorToInt(Time.timeSinceLevelLoad / 2f));
        return LinkRules.Shares(kind, distance, Settings.LinkCloseRangeKm.Value * 1000f, Settings.LinkChance.Value, roll);
    }

    public Vector3 FogOffset(TrackingInfo info)
    {
        if (info.Observed() || !info.TryGetUnit(out Unit unit) || unit == null) return Vector3.zero;
        MoverClass c = CombatUnits.ClassOf(unit);
        float now = Time.timeSinceLevelLoad;
        float radius = TrackFog.Radius(c, TrackFog.StaleAge(now - info.lastSpottedTime), Settings.FogScale.Value);
        if (radius <= 0f) return Vector3.zero;
        Vec3 drift = TrackFog.Drift(info.id.Id, info.lastSpottedTime, now, radius, c != MoverClass.Air);
        return new Vector3(drift.X, drift.Y, drift.Z);
    }

    public void OnMissileStart(Missile missile)
    {
        if (!Enabled) return;
        if (missile != null && !book.TryGet(missile, out _)) CombatStats.MissilesSeen++;
        book.Add(missile);
    }

    public void OnLocalStart(Missile missile)
    {
        if (!FaultsOn) return;
        MissileBook.Entry e = book.Add(missile);
        if (e == null || e.Kind == SeekerKind.None || e.Kind == SeekerKind.Shell) return;
        uint id = MissileBook.Id(missile);
        switch (MissileFaults.Roll(id, Settings.MissileFailChance.Value, e.Fusable))
        {
            case Fault.DudFuse:
                e.Dud = true;
                CombatStats.Duds++;
                break;
            case Fault.SeekerFail:
                CombatStats.Wanders++;
                e.FailAt = MissileFaults.FailDelay(id);
                float angle = Seeded.Roll01(id, 0xFA17u, 3) * 2f * Mathf.PI;
                e.FailDirection = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                break;
        }
        float scale = Settings.CountermeasureScale.Value;
        if (scale <= 1f) return;
        MissileSeeker seeker = MissileBook.SeekerOf(missile);
        if (seeker is IRSeeker ir) ir.flareRejection /= scale;
        else if (seeker is ARHSeeker arh) arh.jamTolerance /= scale;
        else if (seeker is SARHSeeker sarh) sarh.jamTolerance /= scale;
    }

    public bool IsDud(Missile missile) => FaultsOn && book.TryGet(missile, out MissileBook.Entry e) && e.Dud;

    public bool TryAimOffset(Missile missile, out Vector3 offset)
    {
        if (FaultsOn) return book.TryOffset(missile, out offset);
        offset = Vector3.zero;
        return false;
    }

    public bool SmokeBlocksSight(TargetDetector detector, Unit target)
    {
        if (detector == null || target == null) return false;
        Transform scan = detector.GetScanPoint();
        return scan != null && smoke.Blocks(scan.position, target.transform.position);
    }

    private void WanderFailedSeekers()
    {
        foreach (Missile m in book.Live)
        {
            if (m == null || !book.TryGet(m, out MissileBook.Entry e) || e.FailAt < 0f) continue;
            float since = m.timeSinceSpawn - e.FailAt;
            if (since <= 0f) continue;
            e.Fault = e.FailDirection * MissileFaults.FailRadius(since);
            book.Touch(m, e);
        }
    }
}
