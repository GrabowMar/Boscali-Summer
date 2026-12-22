using NuclearOption.Jobs;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Runtime.War;

/// <summary>How a grouped vehicle finds its way.</summary>
internal enum GroundFollow : byte
{
    /// <summary>Drives straight to its own place.</summary>
    Slot = 0,
    /// <summary>Keeps PlaceA metres behind the leader on the road the leader has driven.</summary>
    Column = 1,
    /// <summary>Keeps PlaceA metres right of and PlaceB metres ahead of the leader.</summary>
    Line = 2,
    /// <summary>Drives a road route of its own to catch up.</summary>
    Route = 3,
}

/// <summary>
/// Live movement of one battle group, shared by the control entries of all its vehicles. The steerer decides a few
/// times a minute who follows how; between two decisions the followers read the leader's position from here.
/// </summary>
internal sealed class GroundColumn
{
    private const float RefreshS = 0.15f;

    public readonly ColumnTrail Trail = new ColumnTrail();
    /// <summary>Where the line faces.</summary>
    public float HeadingX;
    public float HeadingZ = 1f;
    /// <summary>Speed cap for the leader; 0 = none.</summary>
    public float PaceKmh;
    /// <summary>The leader stands still but keeps its route.</summary>
    public bool Halted;
    /// <summary>The two halves of the line take turns moving up.</summary>
    public bool Bounding;
    /// <summary>When a vehicle of the group was last hit.</summary>
    public float HitAt = float.NegativeInfinity;

    private GroundVehicle leader;
    private float refreshedAt;
    private float leaderMps;
    private float leaderVx;
    private float leaderVz;

    public void SetLeader(GroundVehicle gv)
    {
        if (ReferenceEquals(leader, gv)) return;
        leader = gv;
        GlobalPosition at = gv.GlobalPosition();
        Trail.HandOver(at.x, at.z);
        refreshedAt = 0f;
    }

    public void Refresh(float now)
    {
        if (leader == null || now - refreshedAt < RefreshS && now >= refreshedAt) return;
        refreshedAt = now;
        GlobalPosition at = leader.GlobalPosition();
        Trail.Record(at.x, at.z);
        leaderMps = Mathf.Max(0f, leader.speed);
        Vector3 forward = leader.transform.forward;
        leaderVx = forward.x * leaderMps;
        leaderVz = forward.z * leaderMps;
    }

    /// <summary>Where a follower should steer now and how fast. False = it has to find its own way.</summary>
    public static bool TrySteer(
        in GroundUnitControlEntry entry, GlobalPosition at, float mps, float now, out Vector3 to, out float wantedMps)
    {
        GroundColumn column = entry.Column;
        WarPoint aim;
        to = default;
        switch (entry.Follow)
        {
            case GroundFollow.Column when column != null:
                column.Refresh(now);
                if (!GroupMarch.Follow(column.Trail, column.leaderMps, entry.PlaceA, at.x, at.z, mps, out aim, out wantedMps))
                    return false;
                break;
            case GroundFollow.Line when column != null:
                column.Refresh(now);
                float ahead = entry.PlaceB + (column.Bounding ? GroupTactics.BoundOffsetM(entry.Rank, now) : 0f);
                var place = new WarPoint(
                    column.Trail.Lead.X + column.HeadingZ * entry.PlaceA + column.HeadingX * ahead,
                    column.Trail.Lead.Z - column.HeadingX * entry.PlaceA + column.HeadingZ * ahead);
                GroupMarch.KeepPlace(place, column.leaderVx, column.leaderVz, at.x, at.z, mps, out aim, out wantedMps);
                break;
            case GroundFollow.Slot:
                GroupMarch.KeepPlace(new WarPoint(entry.SlotWorldTarget.x, entry.SlotWorldTarget.z), 0f, 0f,
                    at.x, at.z, mps, out aim, out wantedMps);
                break;
            default:
                wantedMps = 0f;
                return false;
        }
        to = new Vector3(aim.X - at.x, 0f, aim.Z - at.z);
        return float.IsFinite(to.x) && float.IsFinite(to.z);
    }

    /// <summary>Caps the vehicle's speed until its next steering update; the vehicle jobs reset the cap every step.</summary>
    public static void LimitSpeed(GroundVehicle gv, float kmh)
    {
        if (!gv.JobFields.IsCreated) return;
        ref GroundVehicleFields fields = ref gv.JobFields.Ref();
        if (kmh < fields.speedLimit) fields.speedLimit = kmh;
    }
}
