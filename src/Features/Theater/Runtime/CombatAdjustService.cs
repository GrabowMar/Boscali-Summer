using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Runs the combat tweaks behind the missile and radar patches: datalink sharing, drifting stale tracks, dud missiles and
/// failed seekers, and ticks smoke, ship decoys and SAM radar shutdown.
/// </summary>
internal sealed class CombatAdjustService : ITickRunner, ISceneService
{
    private const int MaxFogCacheEntries = 512;

    private struct FogCacheEntry
    {
        public int Bucket;
        public float LastSpotted;
        public Vector3 Offset;
    }

    public static bool AnyFog { get; private set; }
    public static CombatAdjustService Active { get; private set; }

    private readonly MissileBook book = new MissileBook();
    private readonly TrackExpiry expiry = new TrackExpiry();
    private readonly SmokeField smoke = new SmokeField();
    private readonly ShipDecoys decoys = new ShipDecoys();
    private readonly Emcon emcon = new Emcon();
    private readonly Dictionary<uint, FogCacheEntry> fogCache = new Dictionary<uint, FogCacheEntry>(256);
    private float nextFast, nextSlow, nextExpiry, lastNow;

    private bool wasEnabled;
    private bool subscribed;
    private bool cachedEnabled, cachedLinkOn, cachedFogOn, cachedExpiryOn, cachedFaultsOn;
    private bool cachedSmokeOn, cachedDecoysOn, cachedEmconOn;
    private float cachedFogScale = 1f;
    private float cachedLinkCloseRangeM = 3000f;
    private float cachedLinkChance = 0.25f;
    private float cachedTrackExpirySeconds = 180f;
    private float cachedMissileFailChance = 0.08f;
    private float cachedCountermeasureScale = 1.5f;

    public CombatAdjustSettings Settings { get; private set; }
    public bool ExternalCombat { get; private set; }

    public bool Enabled => cachedEnabled;
    public bool LinkOn => cachedLinkOn;
    public bool FogOn => cachedFogOn;
    public bool FaultsOn => cachedFaultsOn;
    public bool SmokeOn => cachedSmokeOn;
    public bool AnySmoke => smoke.Any;

    public void Configure(CombatAdjustSettings settings, bool external)
    {
        bool wasSub = subscribed;
        if (wasSub) UnsubscribeSettings();
        Settings = settings;
        ExternalCombat = external;
        if (wasSub) SubscribeSettings();
        RefreshCachedConfig();
        wasEnabled = cachedEnabled;
    }

    internal void Bind()
    {
        Active = this;
        SubscribeSettings();
        RefreshCachedConfig();
        AnyFog = cachedFogOn;
    }

    internal void Unbind()
    {
        UnsubscribeSettings();
        ResetForScene();
        if (Active == this)
        {
            Active = null;
            AnyFog = false;
        }
    }

    private void OnSettingChanged(object sender, EventArgs e) => RefreshCachedConfig();
    private void OnProfileChanged() => RefreshCachedConfig();

    private void SubscribeSettings()
    {
        if (subscribed) return;
        subscribed = true;
        MissionProfile.Changed += OnProfileChanged;
        if (Settings == null) return;
        Settings.Enabled.SettingChanged += OnSettingChanged;
        Settings.LinkDiscipline.SettingChanged += OnSettingChanged;
        Settings.LinkChance.SettingChanged += OnSettingChanged;
        Settings.LinkCloseRangeKm.SettingChanged += OnSettingChanged;
        Settings.TrackFog.SettingChanged += OnSettingChanged;
        Settings.FogScale.SettingChanged += OnSettingChanged;
        Settings.TrackExpirySeconds.SettingChanged += OnSettingChanged;
        Settings.MissileFailChance.SettingChanged += OnSettingChanged;
        Settings.CountermeasureScale.SettingChanged += OnSettingChanged;
        Settings.ArmourSmoke.SettingChanged += OnSettingChanged;
        Settings.ShipDecoys.SettingChanged += OnSettingChanged;
        Settings.SamEmcon.SettingChanged += OnSettingChanged;
    }

    private void UnsubscribeSettings()
    {
        if (!subscribed) return;
        subscribed = false;
        MissionProfile.Changed -= OnProfileChanged;
        if (Settings == null) return;
        Settings.Enabled.SettingChanged -= OnSettingChanged;
        Settings.LinkDiscipline.SettingChanged -= OnSettingChanged;
        Settings.LinkChance.SettingChanged -= OnSettingChanged;
        Settings.LinkCloseRangeKm.SettingChanged -= OnSettingChanged;
        Settings.TrackFog.SettingChanged -= OnSettingChanged;
        Settings.FogScale.SettingChanged -= OnSettingChanged;
        Settings.TrackExpirySeconds.SettingChanged -= OnSettingChanged;
        Settings.MissileFailChance.SettingChanged -= OnSettingChanged;
        Settings.CountermeasureScale.SettingChanged -= OnSettingChanged;
        Settings.ArmourSmoke.SettingChanged -= OnSettingChanged;
        Settings.ShipDecoys.SettingChanged -= OnSettingChanged;
        Settings.SamEmcon.SettingChanged -= OnSettingChanged;
    }

    public void ResetForScene()
    {
        emcon.ReleaseAll();
        book.Clear();
        smoke.Clear();
        decoys.Clear();
        fogCache.Clear();
        nextFast = nextSlow = nextExpiry = lastNow = 0f;
        RefreshCachedConfig();
    }

    private void RefreshCachedConfig()
    {
        if (Settings == null)
        {
            cachedEnabled = cachedLinkOn = cachedFogOn = cachedExpiryOn = cachedFaultsOn = false;
            cachedSmokeOn = cachedDecoysOn = cachedEmconOn = false;
            if (Active == this) AnyFog = false;
            return;
        }
        bool enabled = Settings.Enabled.Value && MissionProfile.AllowsModule("combat");
        bool own = enabled && !ExternalCombat;
        cachedEnabled = enabled;
        cachedLinkOn = own && Settings.LinkDiscipline.Value;
        cachedFogOn = own && Settings.TrackFog.Value;
        cachedTrackExpirySeconds = Settings.TrackExpirySeconds.Value;
        cachedExpiryOn = own && cachedTrackExpirySeconds > 0f;
        cachedFaultsOn = own;
        cachedSmokeOn = enabled && Settings.ArmourSmoke.Value;
        cachedDecoysOn = enabled && Settings.ShipDecoys.Value;
        cachedEmconOn = enabled && Settings.SamEmcon.Value;
        float newFogScale = Settings.FogScale.Value;
        if (newFogScale != cachedFogScale)
        {
            cachedFogScale = newFogScale;
            fogCache.Clear();
        }
        cachedLinkCloseRangeM = Settings.LinkCloseRangeKm.Value * 1000f;
        cachedLinkChance = Settings.LinkChance.Value;
        cachedMissileFailChance = Settings.MissileFailChance.Value;
        cachedCountermeasureScale = Settings.CountermeasureScale.Value;
        if (Active == this) AnyFog = cachedFogOn;
    }

    public void Tick(float deltaTime)
    {
        if (Settings == null) return;
        float now = Time.timeSinceLevelLoad;
        if (now < lastNow) ResetForScene();
        lastNow = now;

        if (!cachedEnabled)
        {
            if (wasEnabled) ResetForScene();
            wasEnabled = false;
            return;
        }
        wasEnabled = true;

        if (now >= nextFast)
        {
            nextFast = now + 0.1f;
            bool host = GameAccess.IsServer();
            try { book.Prune(); } catch (Exception e) { PatchGuard.Report("CombatAdjust.Prune", e); }
            if (host)
            {
                try { WanderFailedSeekers(); } catch (Exception e) { PatchGuard.Report("CombatAdjust.Faults", e); }
                try { if (cachedSmokeOn) smoke.Blind(book, now); } catch (Exception e) { PatchGuard.Report("CombatAdjust.SmokeBlind", e); }
            }
        }
        if (now >= nextSlow)
        {
            nextSlow = now + 0.2f;
            bool host = GameAccess.IsServer();
            try { if (cachedSmokeOn) smoke.Trigger(book, now); } catch (Exception e) { PatchGuard.Report("CombatAdjust.Smoke", e); }
            try { if (cachedDecoysOn) decoys.Tick(book, now, host); } catch (Exception e) { PatchGuard.Report("CombatAdjust.Decoys", e); }
            try { if (host) emcon.Tick(book, now, cachedEmconOn); } catch (Exception e) { PatchGuard.Report("CombatAdjust.Emcon", e); }
        }
        if (cachedExpiryOn && now >= nextExpiry)
        {
            nextExpiry = now + 5f;
            try { expiry.Sweep(now, cachedTrackExpirySeconds, book); } catch (Exception e) { PatchGuard.Report("CombatAdjust.Expiry", e); }
        }
    }

    public bool LinkShares(TargetDetector detector, PersistentID id) => Shares(detector, id);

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
        return LinkRules.Shares(kind, distance, cachedLinkCloseRangeM, cachedLinkChance, roll);
    }

    public Vector3 FogOffset(TrackingInfo info)
    {
        if (info == null || info.Observed() || cachedFogScale <= 0f) return Vector3.zero;

        float now = Time.timeSinceLevelLoad;
        int bucket = (int)(now * 2f);
        uint id = info.id.Id;
        if (fogCache.TryGetValue(id, out FogCacheEntry cached) &&
            cached.Bucket == bucket &&
            cached.LastSpotted == info.lastSpottedTime)
        {
            return cached.Offset;
        }

        if (!info.TryGetUnit(out Unit unit) || unit == null) return Vector3.zero;
        MoverClass c = CombatUnits.ClassOf(unit);
        float radius = TrackFog.Radius(c, TrackFog.StaleAge(now - info.lastSpottedTime), cachedFogScale);
        Vector3 offset;
        if (radius <= 0f)
        {
            offset = Vector3.zero;
        }
        else
        {
            Vec3 drift = TrackFog.Drift(id, info.lastSpottedTime, now, radius, c != MoverClass.Air);
            offset = new Vector3(drift.X, drift.Y, drift.Z);
        }

        if (fogCache.Count >= MaxFogCacheEntries) fogCache.Clear();
        fogCache[id] = new FogCacheEntry
        {
            Bucket = bucket,
            LastSpotted = info.lastSpottedTime,
            Offset = offset,
        };
        return offset;
    }

    public void OnMissileStart(Missile missile)
    {
        if (!Enabled) return;
        book.Add(missile);
    }

    public void OnLocalStart(Missile missile)
    {
        if (!FaultsOn) return;
        MissileBook.Entry e = book.Add(missile);
        if (e == null || e.Kind == SeekerKind.None || e.Kind == SeekerKind.Shell) return;
        uint id = MissileBook.Id(missile);
        switch (MissileFaults.Roll(id, cachedMissileFailChance, e.Fusable))
        {
            case Fault.DudFuse:
                e.Dud = true;
                break;
            case Fault.SeekerFail:
                e.FailAt = MissileFaults.FailDelay(id);
                float angle = Seeded.Roll01(id, 0xFA17u, 3) * 2f * Mathf.PI;
                e.FailDirection = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                break;
        }
        float scale = cachedCountermeasureScale;
        if (scale <= 1f) return;
        MissileSeeker seeker = MissileBook.SeekerOf(missile);
        if (seeker is IRSeeker ir) { ir.flareRejectionBase /= scale; ir.flareRejectionExtra /= scale; }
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
