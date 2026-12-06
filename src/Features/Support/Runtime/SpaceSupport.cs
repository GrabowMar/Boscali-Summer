using System.Collections.Generic;
using System.Globalization;
using System;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using NuclearOption.SavedMission;

namespace BoscaliSummer.Features.Support.Runtime;

internal sealed class SpaceCommandHost
{
    public const int Channel = 2;

    public const float PendingSeconds = 60f;

    private readonly byte protocol;
    private readonly SpaceNetHost ports;
    private readonly SpaceCommandLimiter limiter = new SpaceCommandLimiter();
    private readonly SpaceReplayCache cache = new SpaceReplayCache();
    private readonly List<int> stale = new List<int>(SpaceReplayCache.PerPlayer);

    public SpaceCommandHost(byte protocol, SpaceNetHost ports) { this.protocol = protocol; this.ports = ports; }
    public SpaceReplayCache Cache => cache;

    public bool Admit(ulong player, float wall) => limiter.Admit(player, wall);

    public void ResetForScene() { limiter.Clear(); cache.Clear(); }

    public bool Handle(ulong player, in SpaceCommand command, int epoch, float wall, out SpaceReply reply)
    {
        reply = default;
        if (player == 0 || command.Protocol != protocol || !command.Mutating || command.RequestId <= 0) return false;
        if (!limiter.Admit(player, wall)) { reply = Refusal(command, RefusalKind.Limited); return true; }
        switch (cache.Find(player, epoch, Channel, command, out SpaceReply known))
        {
            case SpaceReplayCache.Lookup.Mismatch: reply = Refusal(command, RefusalKind.Changed); return true;
            case SpaceReplayCache.Lookup.Replay: reply = known.AsReplay(); return true;
            case SpaceReplayCache.Lookup.Pending:

                if (ports.TryTaskedResult(player, command.RequestId, out TaskedResult now) && now.Final)
                {
                    SpaceReply final = ForTasked(command.Kind, command.RequestId, now);
                    cache.Resolve(player, epoch, Channel, command.RequestId, final);
                    reply = final.AsReplay();
                }
                else reply = known.AsReplay();
                return true;
        }
        if (!cache.Begin(player, epoch, Channel, command, ports.Now) && !(SettleStale(player, epoch) && cache.Begin(player, epoch, Channel, command, ports.Now)))
        {
            reply = Refusal(command, RefusalKind.Busy);
            return true;
        }
        try
        {
            reply = Execute(player, command);
            cache.Complete(player, epoch, Channel, command.RequestId, reply, reply.Pending);
        }
        catch
        {
            cache.Abort(player, epoch, Channel, command.RequestId);
            throw;
        }
        return true;
    }

    private bool SettleStale(ulong player, int epoch)
    {
        if (cache.StalePending(player, ports.Now, PendingSeconds, stale) == 0) return false;
        for (int i = 0; i < stale.Count; i++)
        {
            int request = stale[i];
            if (ports.TryTaskedResult(player, request, out TaskedResult result) && result.Final)
                cache.Resolve(player, epoch, Channel, request, ForTasked(SpaceCommandKind.ClaimTasked, request, result));
            else
                cache.Abort(player, epoch, Channel, request);
        }
        return true;
    }

    public SpaceReply Resolved(ulong player, int epoch, int requestId, in TaskedResult result)
    {
        SpaceReply final = ForTasked(SpaceCommandKind.ClaimTasked, requestId, result);
        cache.Resolve(player, epoch, Channel, requestId, final);
        return final;
    }

    private SpaceReply Execute(ulong player, in SpaceCommand c)
    {
        switch (c.Kind)
        {
            case SpaceCommandKind.Mark:
                MarkVerdict verdict = ports.Mark(player, c.Target);
                if (verdict == MarkVerdict.Capacity) verdict = MarkVerdict.NoContact;
                return new SpaceReply(protocol, c.Kind, c.RequestId, (byte)verdict);
            case SpaceCommandKind.SendTasked:
                return ForTasked(c.Kind, c.RequestId, ports.Send(player, c.RequestId, c.Ids));
            case SpaceCommandKind.SendOrbitalIntel:
                return ForTasked(c.Kind, c.RequestId, ports.OrbitalIntel(player, c.RequestId, c.Target));
            case SpaceCommandKind.CyberHop:
            case SpaceCommandKind.CyberBurn:
            case SpaceCommandKind.CyberDrop:
            case SpaceCommandKind.CyberPurge:

                CyberResult done = ports.Cyber(player, c.Kind, c.Target);
                return new SpaceReply(protocol, c.Kind, c.RequestId, (byte)done.Outcome, done.NodeId, done.Charged, done.Detail);
            case SpaceCommandKind.SofRaise:
            case SpaceCommandKind.SofOrder:
            case SpaceCommandKind.SofMission:
            case SpaceCommandKind.SofDivert:
            case SpaceCommandKind.SofSweep:

                SofResult ran = ports.Sof(player, c);
                return new SpaceReply(protocol, c.Kind, c.RequestId, (byte)ran.Outcome, ran.Slot, ran.Charged, ran.Detail);
            case SpaceCommandKind.OpFund:
            case SpaceCommandKind.OpPlan:
            case SpaceCommandKind.OpCancel:

                OpResult did = ports.Ops(player, c);
                return new SpaceReply(protocol, c.Kind, c.RequestId, (byte)did.Outcome, (int)did.Kind, did.Charged, did.Detail);
            case SpaceCommandKind.FrontDirective:
            case SpaceCommandKind.FrontPriority:
            case SpaceCommandKind.FrontFocus:
            case SpaceCommandKind.FrontQueue:
            case SpaceCommandKind.FrontDonate:
            case SpaceCommandKind.RelocateBird:
            case SpaceCommandKind.TruckMove:
            case SpaceCommandKind.RephaseBird:
            case SpaceCommandKind.BookPass:
            case SpaceCommandKind.CancelPass:
            case SpaceCommandKind.Deorbit:
            case SpaceCommandKind.SetAutoEvade:
            case SpaceCommandKind.Rehome:
            case SpaceCommandKind.SetAutoRebuild:
            case SpaceCommandKind.AirIntercept:

                FrontResult fronted = ports.Front(player, c);
                return new SpaceReply(protocol, c.Kind, c.RequestId, (byte)fronted.Outcome, 0, fronted.Charged, fronted.Detail, false, SpaceWire.Clean(fronted.By, SpaceReply.MaxClaimant));
            case SpaceCommandKind.ClaimTasked:
                return ForTasked(c.Kind, c.RequestId, ports.Claim(player, c.RequestId, c.Target));
            default:

                return new SpaceReply(protocol, c.Kind, c.RequestId, (byte)TaskedOutcome.Unavailable);
        }
    }

    private SpaceReply ForTasked(SpaceCommandKind kind, int requestId, in TaskedResult r)
    {
        string claimant = r.Outcome == TaskedOutcome.ClaimedByOther ? SpaceWire.Clean(ports.Claimant(r.CallId), SpaceReply.MaxClaimant) : "";
        return new SpaceReply(protocol, kind, requestId, (byte)r.Outcome, r.CallId, r.Charged, r.Detail, r.Replayed, claimant);
    }

    private enum RefusalKind : byte { Limited, Changed, Busy }

    private SpaceReply Refusal(in SpaceCommand c, RefusalKind why)
    {
        if (c.IsCyberVerb)
            return new SpaceReply(protocol, c.Kind, c.RequestId,
                (byte)(why == RefusalKind.Limited ? CyberOutcome.RateLimited : why == RefusalKind.Changed ? CyberOutcome.NoTarget : CyberOutcome.Unavailable));
        if (c.IsSofVerb)
            return new SpaceReply(protocol, c.Kind, c.RequestId,
                (byte)(why == RefusalKind.Limited ? SofOutcome.RateLimited : why == RefusalKind.Changed ? SofOutcome.NoTarget : SofOutcome.Unavailable));
        if (c.IsOpsVerb)
            return new SpaceReply(protocol, c.Kind, c.RequestId,
                (byte)(why == RefusalKind.Limited ? OpOutcome.RateLimited : why == RefusalKind.Changed ? OpOutcome.NoTarget : OpOutcome.Unavailable));
        if (c.IsFrontVerb)
            return new SpaceReply(protocol, c.Kind, c.RequestId,
                (byte)(why == RefusalKind.Limited ? FrontOutcome.RateLimited : why == RefusalKind.Changed ? FrontOutcome.BadAmount : FrontOutcome.Unavailable));
        if (c.Kind == SpaceCommandKind.Mark)
            return new SpaceReply(protocol, c.Kind, c.RequestId, (byte)(why == RefusalKind.Limited ? MarkVerdict.RateLimited : MarkVerdict.NoContact));
        return new SpaceReply(protocol, c.Kind, c.RequestId,
            (byte)(why == RefusalKind.Changed ? TaskedOutcome.Unavailable : TaskedOutcome.Busy), c.Kind == SpaceCommandKind.ClaimTasked ? c.Target : 0);
    }
}

internal static class SpaceCockpitThreatProbe
{
    public const float SpikeHoldSeconds = 4f;
    private const float PollSeconds = 0.25f, BanditFreshSeconds = 10f, EmitterForgetSeconds = 30f, ReLockSilenceSeconds = 6f;
    private const int MaxEmitters = 32, MaxTracksExamined = 256;

    private struct Emitter { public bool Engaged; public float Seen; }

    private static readonly Dictionary<int, Emitter> Emitters = new Dictionary<int, Emitter>(MaxEmitters);
    private static readonly List<int> Expired = new List<int>(MaxEmitters);
    private static Aircraft subscribed;
    private static float spikeUntil = -1f, nextPoll = -1f;
    private static CockpitThreatSnapshot cached;
    private static bool haveCached;

    public static bool TryRead(out CockpitThreatSnapshot snapshot)
    {
        float wall = Time.unscaledTime;
        if (haveCached && wall < nextPoll) { snapshot = cached; return true; }
        nextPoll = wall + PollSeconds;
        Player player;
        if (!GameManager.GetLocalPlayer(out player) || player == null || player.HQ == null)
        {
            Unsubscribe();
            cached = new CockpitThreatSnapshot(false, false, false, float.PositiveInfinity, 0f, false);
            haveCached = true;
            snapshot = cached;
            return false;
        }
        bool airborne = GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null && !aircraft.disabled;
        if (!airborne)
        {
            Unsubscribe();
            cached = new CockpitThreatSnapshot(false, false, false, float.PositiveInfinity, 0f, true);
            haveCached = true;
            snapshot = cached;
            return true;
        }
        Subscribe(aircraft);
        float now = SupportManager.MissionNow();
        bool rwr = now < spikeUntil;
        bool missile;
        try { MissileWarning warning = aircraft.GetMissileWarningSystem(); missile = warning != null && warning.IsWarning(); }
        catch (Exception ex) { ModLog.WarnOnce("Support.ThreatProbe.Missile", ex); missile = false; }
        float terrain = 0f;
        try
        {
            TerrainWarningSystem system = aircraft.autopilot != null ? aircraft.autopilot.GetTerrainWarningSystem() : null;
            if (system != null && aircraft.rb != null && aircraft.cockpit != null) { system.CheckTerrain(); terrain = system.urgency; }
        }
        catch (Exception ex) { ModLog.WarnOnce("Support.ThreatProbe.Terrain", ex); terrain = 0f; }
        cached = new CockpitThreatSnapshot(true, rwr, missile, NearestKnownBandit(player, aircraft), terrain, true);
        haveCached = true;
        snapshot = cached;
        return true;
    }

    public static void ResetForScene()
    {
        Unsubscribe();
        Emitters.Clear();
        spikeUntil = -1f;
        nextPoll = -1f;
        haveCached = false;
    }

    private static void Subscribe(Aircraft aircraft)
    {
        if (ReferenceEquals(subscribed, aircraft)) return;
        Unsubscribe();
        subscribed = aircraft;
        aircraft.onRadarWarning += OnRadarWarning;
    }

    private static void Unsubscribe()
    {
        if (subscribed != null) subscribed.onRadarWarning -= OnRadarWarning;
        subscribed = null;
        Emitters.Clear();
        spikeUntil = -1f;
    }

    private static void OnRadarWarning(Aircraft.OnRadarWarning report)
    {
        try
        {
            if (report.emitter == null) return;
            float now = SupportManager.MissionNow();
            if (!SpaceRules.MissionTime(now)) return;
            int key = report.emitter.GetInstanceID();
            bool engaged = report.detected || report.isTarget;
            bool spike;
            if (Emitters.TryGetValue(key, out Emitter known))
            {
                spike = (engaged && !known.Engaged) || now - known.Seen > ReLockSilenceSeconds;
                Emitters[key] = new Emitter { Engaged = engaged, Seen = now };
            }
            else
            {
                spike = true;
                if (Emitters.Count >= MaxEmitters) PruneEmitters(now);
                if (Emitters.Count < MaxEmitters) Emitters[key] = new Emitter { Engaged = engaged, Seen = now };
            }
            if (spike) spikeUntil = now + SpikeHoldSeconds;
        }
        catch (Exception ex) { ModLog.WarnOnce("Support.ThreatProbe.Rwr", ex); }
    }

    private static void PruneEmitters(float now)
    {
        Expired.Clear();
        foreach (KeyValuePair<int, Emitter> pair in Emitters)
            if (now - pair.Value.Seen > EmitterForgetSeconds) Expired.Add(pair.Key);
        for (int i = 0; i < Expired.Count; i++) Emitters.Remove(Expired[i]);
        Expired.Clear();
    }

    private static float NearestKnownBandit(Player player, Aircraft own)
    {
        FactionHQ hq = player.HQ;
        if (hq == null || hq.trackingDatabase == null) return float.PositiveInfinity;
        GlobalPosition here = own.transform.GlobalPosition();
        float nativeNow = Time.timeSinceLevelLoad;
        float best = float.PositiveInfinity;
        int examined = 0;
        foreach (TrackingInfo track in hq.trackingDatabase.Values)
        {
            if (track == null) continue;
            if (++examined > MaxTracksExamined) break;
            float age = nativeNow - track.lastSpottedTime;
            if (age < 0f || age > BanditFreshSeconds) continue;
            if (!track.TryGetUnit(out Unit unit) || !(unit is Aircraft) || unit.disabled) continue;
            if (unit.NetworkHQ == null || unit.NetworkHQ == hq) continue;
            float dx = (float)(track.lastKnownPosition.x - here.x), dy = (float)(track.lastKnownPosition.y - here.y), dz = (float)(track.lastKnownPosition.z - here.z);
            float distance = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
            if (distance < best) best = distance;
        }
        return best;
    }
}

internal static class SpaceHeliFob
{
    internal const string Prefix = SupportNaming.Prefix + "HeliFob:";
    private const string DisplayName = "OPS HELI FOB";

    internal static Airbase Create(Spawner spawner, FactionHQ owner, GlobalPosition center,
        GlobalPosition first, GlobalPosition second, int serial)
    {
        if (MissionManager.CurrentMission == null || GameAssets.i == null || GameAssets.i.airbasePrefab == null)
            throw new InvalidOperationException("Native airbase prefab is unavailable");
        string name = Prefix + FormattableString.Invariant(
            $"{serial}:{center.x:F2}:{center.y:F2}:{center.z:F2}:{first.x:F2}:{first.y:F2}:{first.z:F2}:{second.x:F2}:{second.y:F2}:{second.z:F2}");
        SavedAirbase data = CreateData(name, center, first, second);
        data.faction = owner.faction.factionName;
        try
        {
            return MissionManager.CurrentMission.SpawnCustomAirbase(data, spawner.ServerObjectManager);
        }
        catch
        {
            Remove(data.Airbase);
            throw;
        }
    }

    // Airbase's native spawn rehydrates mission-defined custom bases by name. Runtime sites
    // carry their global layout in that same initial sync field, including for late joiners.
    internal static SavedAirbase ClientData(string name)
    {
        if (string.IsNullOrEmpty(name) || !name.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        string[] fields = name.Substring(Prefix.Length).Split(':');
        if (fields.Length != 10 || !ReadPosition(fields, 1, out GlobalPosition center) ||
            !ReadPosition(fields, 4, out GlobalPosition first) || !ReadPosition(fields, 7, out GlobalPosition second)) return null;
        return CreateData(name, center, first, second);
    }

    private static bool ReadPosition(string[] fields, int start, out GlobalPosition point)
    {
        point = default;
        if (!ReadNumber(fields[start], out float x) || !ReadNumber(fields[start + 1], out float y) ||
            !ReadNumber(fields[start + 2], out float z)) return false;
        point = new GlobalPosition(x, y, z);
        return true;
    }

    private static bool ReadNumber(string field, out float value) =>
        float.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    private static SavedAirbase CreateData(string name, GlobalPosition center, GlobalPosition first, GlobalPosition second)
    {
        var data = new SavedAirbase
        {
            UniqueName = name,
            DisplayName = DisplayName,
            Capturable = false,
            CaptureRange = 80f,
            Center = center,
            SelectionPosition = new GlobalPosition(center.x, center.y + 12f, center.z - 22f)
        };
        data.VerticalLandingPoints.Add(first);
        data.VerticalLandingPoints.Add(second);
        data.ServicePoints.Add(first);
        data.ServicePoints.Add(second);
        return data;
    }

    internal static void Remove(Airbase fob)
    {
        if (fob == null) return;
        try
        {
            if (fob.CurrentHQ != null) fob.CurrentHQ.RemoveAirbase(fob);
            if (fob.IsServer && fob.ServerObjectManager != null) fob.ServerObjectManager.Destroy(fob.gameObject);
        }
        catch (Exception e) { PatchGuard.Report("Support.SpaceHeliFob.Remove", e); }
        finally { if (fob != null) UnityEngine.Object.Destroy(fob.gameObject); }
    }
}
