using System;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Theater.Domain.TheaterOps;

namespace BoscaliSummer.Features.Theater.Runtime.TheaterOps;

internal sealed partial class GroundFrontService
{
    private const float SteeredSeconds = 8f;

    private const float OnSlotMeters = 300f;

    internal bool TryGetDestination(GroundVehicle vehicle, out GlobalPosition destination)
    {
        destination = default;
        if (!adapterOn || vehicle == null || !members.TryGetValue(vehicle, out Member member)) return false;
        Group group = member.Group;
        if (!ReferenceEquals(vehicle.NetworkHQ, group.HQ)) return false;
        float now = Time.timeSinceLevelLoad;
        if (now - lastPass > StaleSeconds) return false;
        if (group.Key == null) return false;
        if (!member.HasDestination) return false;
        destination = member.Destination;
        member.AnsweredAt = now;
        return true;
    }

    internal bool CanCarry(GroundVehicle vehicle)
    {
        if (!Eligible(vehicle)) return false;
        if (!members.TryGetValue(vehicle, out Member member)) return true;
        Group group = member.Group;
        return !(group.StalledKey != null && Time.timeSinceLevelLoad < group.StalledUntil &&
                 factions.TryGetValue(group.HQ, out FactionState fs) && fs.OpKey == group.StalledKey);
    }

    internal GroundReason ReasonFor(FactionHQ hq)
    {
        if (hq == null) return GroundReason.Pending;

        bool known = factions.TryGetValue(hq, out FactionState fs);
        return GroundReasonRule.Decide(GameAccess.IsServer(), true,
            settings != null && settings.FrontlineTacticsEnabled.Value, HasRtsCommander(), known ? fs.Eligible : -1, known ? fs.Trace.Count : -1);
    }

    private static FactionHQ HqByName(string faction)
    {
        if (string.IsNullOrEmpty(faction)) return null;
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            if (hq != null && hq.faction != null && hq.faction.factionName == faction) return hq;
        return null;
    }

    internal bool TryReport(string faction, string key, out GroundOpReport report)
    {
        report = default;
        FactionHQ hq = HqByName(faction);
        if (hq == null) return false;
        GroundReason reason = ReasonFor(hq);
        if (reason != GroundReason.Ready) { report = GroundOpReport.Unavailable(reason); return true; }
        float now = Time.timeSinceLevelLoad;
        report = new GroundOpReport { Reason = GroundReason.Ready, EtaSeconds = -1, NearestToFixMeters = -1f };
        foreach (Group group in groups)
        {
            if (group.HQ != hq) continue;
            if (group.StalledKey != null && group.StalledKey == key && now < group.StalledUntil) report.Stalled++;
            if (!group.OnEffort || group.Key != key) continue;
            report.Groups++;
            report.Vehicles += group.Members.Count;
            report.Formed += group.Formed;
            switch (group.Stage)
            {
                case GroundStage.Rally: report.Rally++; break;
                case GroundStage.Line: report.Line++; break;
                case GroundStage.Assault: report.Assault++; break;
                case GroundStage.Contact: report.Contact++; break;
                case GroundStage.Withdraw: report.Withdraw++; break;
            }
            if (group.Closing) report.Moving++;
            if (group.Eta >= 0 && (report.EtaSeconds < 0 || group.Eta < report.EtaSeconds)) report.EtaSeconds = group.Eta;
            foreach (Member member in group.Members)
            {
                GlobalPosition here = member.Vehicle.GlobalPosition();
                if (member.AnsweredAt >= 0f && now - member.AnsweredAt <= SteeredSeconds) report.Steered++;
                if (member.HasDestination && !member.Degraded &&
                    Scalar.Distance2DSquared(here.x, here.z, member.Destination.x, member.Destination.z) <= OnSlotMeters * OnSlotMeters) report.OnSlot++;
                float away = Scalar.Distance2D(here.x, here.z, group.FixX, group.FixZ);
                if (report.NearestToFixMeters < 0f || away < report.NearestToFixMeters) report.NearestToFixMeters = away;
            }
        }
        return true;
    }

    private readonly float[] markNear = new float[ForcesBuilder.MaxMarks];

    internal int CopyMarks(string faction, string key, GroundMark[] into)
    {
        FactionHQ hq = HqByName(faction);
        if (hq == null || into == null || into.Length == 0) return 0;
        int cap = Math.Min(into.Length, markNear.Length);
        int count = 0;
        foreach (Group group in groups)
        {
            if (group.HQ != hq || !group.OnEffort || group.Key != key) continue;
            float distance = Scalar.Distance2DSquared(group.CentroidX, group.CentroidZ, group.FixX, group.FixZ);
            var mark = new GroundMark(group.CentroidX, group.CentroidZ, group.Stage, (byte)Math.Min(group.Members.Count, 6));
            int at = count;
            while (at > 0 && markNear[at - 1] > distance) at--;
            if (at >= cap) continue;
            int last = Math.Min(count, cap - 1);
            for (int i = last; i > at; i--) { into[i] = into[i - 1]; markNear[i] = markNear[i - 1]; }
            into[at] = mark; markNear[at] = distance;
            if (count < cap) count++;
        }
        return count;
    }
}
