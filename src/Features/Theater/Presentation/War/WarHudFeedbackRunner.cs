using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Theater.Domain.War;
using BoscaliSummer.Features.Theater.Runtime.War;

namespace BoscaliSummer.Features.Theater.Presentation.War;

/// <summary>
/// 2 Hz CoreLoop runner for live War Spine HUD zone-strength chips, war notices, COMMAND radio chatter,
/// and Battle Group tactical log reports, decoupled from the maximized tactical map renderer.
/// </summary>
internal sealed class WarHudFeedbackRunner : ISceneService
{
    internal const float IntervalSeconds = 0.50f;

    private readonly Dictionary<int, byte> seenZoneOwners = new Dictionary<int, byte>(64);
    private readonly Dictionary<int, bool> seenFrontHqAlive = new Dictionary<int, bool>(16);
    private readonly OffensiveNews offensiveNews = new OffensiveNews();
    private readonly List<WarNotice> offensiveLines = new List<WarNotice>(8);
    private readonly Dictionary<int, WarAirPhase> seenAirPhases = new Dictionary<int, WarAirPhase>(16);
    private readonly HashSet<int> seenEffectIds = new HashSet<int>();
    private readonly Dictionary<int, string> seenSiteActions = new Dictionary<int, string>(16);
    private readonly GroupReports reports = new GroupReports();

    private bool feedbackSeeded;
    private int restoresSeen;
    private byte reportSide;
    private float nextSoundAt;
    private HudLineHandle zoneChipHandle;

    public void ResetForScene()
    {
        ForgetSeen();
        nextSoundAt = 0f;
        ReleaseZoneChip();
    }

    internal void ForgetSeen()
    {
        seenZoneOwners.Clear();
        seenFrontHqAlive.Clear();
        offensiveNews.Reset();
        offensiveLines.Clear();
        seenAirPhases.Clear();
        seenEffectIds.Clear();
        seenSiteActions.Clear();
        feedbackSeeded = false;
        reports.Reset();
    }

    internal void Tick()
    {
        if (Application.isBatchMode) return;
        if (!WarState.Available)
        {
            ReleaseZoneChip();
            return;
        }

        float now = Time.unscaledTime;
        WarSnapshotView snap = WarState.ViewerSnapshot;
        IReadOnlyList<WarZoneView> zones = snap.Zones;
        IReadOnlyList<WarFrontView> fronts = snap.Fronts;
        IReadOnlyList<WarEffectView> effects = snap.Effects;
        IReadOnlyList<WarOpsSiteView> sites = WarState.OpsSites;
        WarAirPackageView[] airPackages = snap.AirPackages;

        byte localSide = WarState.LocalSide;
        if (restoresSeen != WarSpineService.Restores)
        {
            restoresSeen = WarSpineService.Restores;
            ForgetSeen();
        }
        if (localSide != reportSide)
        {
            reports.Reset();
            reportSide = localSide;
        }
        if (localSide == 0)
        {
            ReleaseZoneChip();
            feedbackSeeded = false;
            return;
        }

        if (!feedbackSeeded)
        {
            feedbackSeeded = true;
            for (int i = 0; i < zones.Count; i++) seenZoneOwners[zones[i].Id] = zones[i].Owner;
            for (int i = 0; i < fronts.Count; i++) seenFrontHqAlive[fronts[i].Id] = fronts[i].HqAlive;
            offensiveNews.Reset();
            offensiveNews.Look(in snap, localSide, offensiveLines);
            offensiveLines.Clear();
            if (airPackages != null)
            {
                for (int i = 0; i < airPackages.Length; i++)
                    if (airPackages[i].Side == localSide) seenAirPhases[airPackages[i].Id] = airPackages[i].Phase;
            }
            for (int i = 0; i < effects.Count; i++) seenEffectIds.Add(effects[i].Id);
            for (int i = 0; i < sites.Count; i++)
            {
                if (sites[i].Side != localSide) continue;
                seenSiteActions[sites[i].Id] = OpsAtWork(sites[i]);
            }
        }
        else
        {
            for (int i = 0; i < zones.Count; i++)
            {
                WarZoneView z = zones[i];
                if (seenZoneOwners.TryGetValue(z.Id, out byte prev) && prev != z.Owner)
                    Emit(now, WarNotices.Capture(z.Id, ZoneName(in z), prev, z.Owner, localSide));
                seenZoneOwners[z.Id] = z.Owner;
            }
            for (int i = 0; i < fronts.Count; i++)
            {
                WarFrontView f = fronts[i];
                if (seenFrontHqAlive.TryGetValue(f.Id, out bool wasAlive) && wasAlive && !f.HqAlive)
                {
                    bool ours = f.Side == localSide;
                    string who = string.IsNullOrEmpty(f.CommanderName) ? "Front " + f.Id : f.CommanderName;
                    EmitJuice(now, "war:hq:" + f.Id, "theater", ours ? HudTone.Warning : HudTone.Ready,
                        ours ? "OUR FRONT COMMAND LOST!" : "ENEMY FRONT COMMAND DOWN!",
                        ours ? "We lost " + who + "'s command. Our plan there is frozen for 2 minutes."
                            : who + "'s command is down. The enemy plan there is frozen for 2 minutes.",
                        ours ? AvUiCue.Caution : AvUiCue.Confirm);
                }
                seenFrontHqAlive[f.Id] = f.HqAlive;
            }
            offensiveNews.Look(in snap, localSide, offensiveLines);
            for (int i = 0; i < offensiveLines.Count; i++)
            {
                WarNotice n = offensiveLines[i];
                EmitJuice(now, n.Key, "theater", n.Tone, n.Text, n.Radio, AvUiCue.Engage);
            }
            offensiveLines.Clear();
            if (airPackages != null)
            {
                for (int i = 0; i < airPackages.Length; i++)
                {
                    WarAirPackageView p = airPackages[i];
                    if (p.Side != localSide || p.AliveCount <= 0) continue;
                    bool had = seenAirPhases.TryGetValue(p.Id, out WarAirPhase prevAir);
                    if ((!had || prevAir != p.Phase) && (p.Phase == WarAirPhase.Launching || p.Phase == WarAirPhase.OnStation))
                    {
                        if (ChatterBus.Active)
                        {
                            string cs = string.IsNullOrEmpty(p.Callsign) ? "AIR OPS" : p.Callsign.ToUpperInvariant();
                            ChatterSpeaker spk = ChatterBus.Station(ChatterNet.Command, cs);
                            if (spk != null)
                            {
                                string verb = p.Phase == WarAirPhase.Launching ? "launching" : "on station";
                                string line = cs + ", " + p.AliveCount.ToString(CultureInfo.InvariantCulture) + "x " + AirPackageShort(p.Kind) + " " + verb + ".";
                                ChatterBus.Say(spk, "war:air:" + p.Id + ":" + (int)p.Phase, line, ChatterPriority.Tactical);
                            }
                        }
                    }
                    seenAirPhases[p.Id] = p.Phase;
                }
            }
            for (int i = 0; i < effects.Count; i++)
            {
                WarEffectView e = effects[i];
                if (!seenEffectIds.Add(e.Id) || e.UntilGameTime <= snap.GameTime) continue;
                if (!ShouldReportEffectToSide(in e, zones, localSide, out bool ours)) continue;
                if (TryOpsChatter(e.Label ?? string.Empty, ours, out string t, out string l))
                    EmitJuice(now, "war:eff:" + e.Id, "ops", HudTone.Caution, t, l, ours ? AvUiCue.Engage : AvUiCue.Caution);
            }
            for (int i = 0; i < sites.Count; i++)
            {
                WarOpsSiteView s = sites[i];
                if (s.Side != localSide) continue;
                string act = OpsAtWork(s);
                if (seenSiteActions.TryGetValue(s.Id, out string prevAct) && act.Length > 0 &&
                    !string.Equals(act, prevAct, StringComparison.Ordinal) && !WarState.OwnOpsSite(s.Id))
                    EmitJuice(now, "war:site:" + s.Id + ":" + act, "ops", HudTone.Info, "OPS ACTIVE: " + act.ToUpperInvariant(), null, AvUiCue.Engage);
                seenSiteActions[s.Id] = act;
            }
        }

        ReportGroups(snap.Groups, zones, localSide, now);
        UpdatePilotZoneChip(in snap, localSide);
    }

    private static string OpsAtWork(in WarOpsSiteView s) => s.Stage == 1 ? string.Empty : s.ActiveActionLabel;

    private static bool TryParseOpsSourceSide(string sourceId, out byte side)
    {
        side = 0;
        if (string.IsNullOrEmpty(sourceId) || !sourceId.StartsWith("ops:", StringComparison.Ordinal)) return false;
        int end = sourceId.IndexOf(':', 4);
        if (end <= 4) return false;
        if (byte.TryParse(sourceId.Substring(4, end - 4), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte parsed) && parsed != 0)
        {
            side = parsed;
            return true;
        }
        return false;
    }

    private static bool ShouldReportEffectToSide(in WarEffectView e, IReadOnlyList<WarZoneView> zones, byte localSide, out bool ours)
    {
        ours = false;
        if (localSide == 0) return false;
        if (TryParseOpsSourceSide(e.SourceId, out byte actorSide))
        {
            ours = actorSide == localSide;
            if (ours) return true;
            string lbl = e.Label ?? string.Empty;
            if (lbl == "sof_watch" || lbl == "sof_lase" || lbl == "recon_odds" || lbl == "mover_strike")
                return false;
            if (e.TargetKind == WarEffectTargetKind.Side) return e.TargetId == localSide;
            if (e.TargetKind == WarEffectTargetKind.Zone && zones != null)
            {
                for (int i = 0; i < zones.Count; i++)
                    if (zones[i].Id == e.TargetId) return zones[i].Owner == localSide;
            }
            return false;
        }
        return true;
    }

    private static string AirPackageShort(WarAirPackageKind kind) => kind switch
    {
        WarAirPackageKind.CapSweep => "CAP",
        WarAirPackageKind.CasStrike => "CAS",
        WarAirPackageKind.Sead => "SEAD",
        WarAirPackageKind.EscortedStrike => "STRIKE",
        WarAirPackageKind.HeloAttack => "HELO",
        WarAirPackageKind.HeloGunshipEscort => "ESCORT",
        WarAirPackageKind.HeloAirAssault => "AIR ASSAULT",
        _ => "AIR",
    };

    private void Emit(float now, in WarNotice n) => EmitJuice(now, n.Key, "theater", n.Tone, n.Text, n.Radio,
        n.Tone == HudTone.Ready ? AvUiCue.Confirm : n.Tone == HudTone.Info ? AvUiCue.Engage : AvUiCue.Caution);

    private void EmitJuice(float now, string key, string channel, HudTone tone, string notice, string radioLine, AvUiCue cue)
    {
        if (notice != null && HudBus.Bound) HudBus.Notice(channel, tone, notice, null);
        if (radioLine != null)
        {
            ChatterSpeaker spk = ChatterBus.Station(ChatterNet.Command, "COMMAND");
            if (!ChatterBus.Say(spk, key, radioLine, ChatterPriority.Tactical))
                CommandOverlayState.TacticalLog.Radio("COMMAND: " + radioLine);
        }
        if (now >= nextSoundAt) { nextSoundAt = now + 2.0f; AvUiSound.Play(cue); }
    }

    private static bool TryOpsChatter(string tag, bool ours, out string notice, out string line)
    {
        (notice, line) = tag switch
        {
            "barrage" => ours ? (null, "Steel rain inbound on target grid.") : ("INCOMING ARTILLERY", "Shells inbound on our line. Heads down."),
            "precision_strike" => ours ? (null, "Guided strike inbound on target grid.") : ("INCOMING GUIDED ROUND", "Guided round inbound on our line."),
            "orbital_rod" => ours ? (null, "Rod impact on target grid.") : ("ORBITAL ROD IMPACT", "Orbital strike on our line."),
            "smoke_emp" => ours ? (null, "EMP screen going up over grid.") : ("INCOMING SMOKE / EMP", "EMP round inbound. Sensors are going out."),
            "asat_launch" => (null, ours ? "Hostile satellite is down." : "We lost the satellite."),
            "radar_jam" => ours ? (null, "Music on. Hostile radars degraded.") : ("RADARS JAMMED", "Our radars are jammed. Fly on eyes."),
            "ad_net_down" => ours ? (null, "Enemy SAM net is down.") : ("AIR DEFENSE NET DOWN", "Our SAM net is down. No launches."),
            "comms_blackout" => ours ? (null, "Enemy C2 is off the air.") : ("COMMS BLACKOUT", "Datalink is out in that sector."),
            "sof_lase" => (null, "Ground team lasing target."),
            "sof_sabotage" => ours ? (null, "Special forces hit enemy logistics.") : ("SABOTAGE", "Saboteurs hit our supply."),
            "sof_watch" => (null, "Forward recon team on station."),
            _ => ((string)null, (string)null),
        };
        return line != null;
    }

    private void ReportGroups(WarGroupView[] groups, IReadOnlyList<WarZoneView> zones, byte localSide, float now)
    {
        for (int i = 0; i < groups.Length; i++)
            if (groups[i].Side == localSide) reports.Group(in groups[i]);
        for (int i = 0; i < zones.Count; i++)
            if (zones[i].Owner == localSide) reports.Town(zones[i]);
        if (!reports.TryTake(now, out GroupReport report) || zones.Count == 0) return;

        int near = 0;
        float best = float.MaxValue;
        for (int i = 0; i < zones.Count; i++)
        {
            float d2 = Scalar.Distance2DSquared(zones[i].X, zones[i].Z, report.X, report.Z);
            if (d2 < best) { best = d2; near = i; }
        }
        CommandOverlayState.TacticalLog.Radio(report.Line(ZoneName(zones[near])));
        CommandOverlayState.EmitOrderPing(report.X, report.Z, 2);
    }

    internal void ReleaseZoneChip()
    {
        zoneChipHandle?.Release();
        zoneChipHandle = null;
    }

    private void UpdatePilotZoneChip(in WarSnapshotView snapshot, byte localSide)
    {
        if (!HudBus.Bound || !GameAccess.TryGetLiveLocalAircraft(out Aircraft ac))
        {
            ReleaseZoneChip();
            return;
        }

        IReadOnlyList<WarZoneView> zones = snapshot.Zones;
        GlobalPosition pos = ac.GlobalPosition();
        int bestIdx = -1;
        float bestDistSq = float.MaxValue;
        for (int i = 0; i < zones.Count; i++)
        {
            WarZoneView z = zones[i];
            float d2 = Scalar.Distance2DSquared(z.X, z.Z, pos.x, pos.z);
            float maxR = Mathf.Max(z.RadiusM * 2.2f, 9000f);
            if (d2 <= maxR * maxR && d2 < bestDistSq) { bestDistSq = d2; bestIdx = i; }
        }
        if (bestIdx < 0)
        {
            ReleaseZoneChip();
            return;
        }

        WarZoneView zv = zones[bestIdx];
        zoneChipHandle ??= HudBus.Acquire(this, "theater", "zone_strength");
        if (zoneChipHandle == null) return;

        string ownerTag = zv.Owner == 0 ? "NEUTRAL" : zv.Owner == localSide ? "FRIENDLY" : "HOSTILE";
        string zName = ZoneName(in zv).ToUpperInvariant();
        string text = zName + " · " + ownerTag + " " + Mathf.RoundToInt(Mathf.Clamp01(zv.Strength) * 100f).ToString(CultureInfo.InvariantCulture) + "%";
        string detail = zv.CandidateOwner != zv.Owner && zv.CaptureHoldSeconds > 0f ? "CONTESTED"
            : zv.Owner != 0 && zv.Supply <= 0.10f ? "CUT OFF!"
            : "SUP " + Mathf.RoundToInt(Mathf.Clamp01(zv.Supply) * 100f).ToString(CultureInfo.InvariantCulture) + "%";
        if (IsMainEffortZone(in snapshot, localSide, zv.Id)) detail = "MAIN · " + detail;
        string airSupport = FindNearbyFriendlyAirTag(in snapshot, localSide, zv.Id, zv.X, zv.Z);
        if (!string.IsNullOrEmpty(airSupport)) detail += " · " + airSupport;
        HudTone tone = zv.Owner == localSide ? (zv.Supply <= 0.10f ? HudTone.Caution : HudTone.Ready) : (zv.CandidateOwner == localSide ? HudTone.Info : HudTone.Warning);
        zoneChipHandle.Set(tone, text, detail, Mathf.Clamp01(zv.Strength));
    }

    private static string FindNearbyFriendlyAirTag(in WarSnapshotView snapshot, byte side, int zoneId, float zx, float zz)
    {
        WarAirPackageView[] pkgs = snapshot.AirPackages;
        if (pkgs == null || side == 0) return string.Empty;
        const float maxRangeSq = 15000f * 15000f;
        for (int i = 0; i < pkgs.Length; i++)
        {
            WarAirPackageView p = pkgs[i];
            if (p.Side != side || p.AliveCount <= 0) continue;
            if (p.Phase != WarAirPhase.OnStation && p.Phase != WarAirPhase.Engaging) continue;
            if (p.TargetZoneId == zoneId || Scalar.Distance2DSquared(p.X, p.Z, zx, zz) <= maxRangeSq)
                return AirPackageShort(p.Kind) + " ON STA";
        }
        return string.Empty;
    }

    private static string ZoneName(in WarZoneView zone) => WarNotices.ZoneName(in zone);

    private static bool IsMainEffortZone(in WarSnapshotView snapshot, byte side, int zoneId)
    {
        for (int f = 0; f < snapshot.Fronts.Count; f++)
        {
            WarFrontView front = snapshot.Fronts[f];
            if (front.Side != side || front.Directive.Priority != WarPriority.Main) continue;
            if (front.HqZoneId == zoneId || front.Directive.ObjectiveId == zoneId) return true;
            for (int i = 0; i < snapshot.Offensives.Count; i++)
            {
                WarOffensiveView off = snapshot.Offensives[i];
                if (off.Side != side || off.FrontId != front.Id || off.Phase == WarOffensivePhase.Cooldown) continue;
                return WarMapRoute.TryNext(in snapshot, side, off.PathZoneIds, out _, out WarZoneView target) && target.Id == zoneId;
            }
            return false;
        }
        return false;
    }
}
