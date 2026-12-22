using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

/// <summary>What a battle group's commander knows when choosing the next drill.</summary>
internal struct GroupSituation
{
    /// <summary>Weighted strength of this group and of friendly groups fighting beside it.</summary>
    public float OwnPower;
    /// <summary>Known hostile ground strength within <see cref="GroupTactics.AlertExitM"/>.</summary>
    public float EnemyPower;
    /// <summary>Nearest known hostile that can hurt the group; infinity when none is known.</summary>
    public float EnemyMeters;
    /// <summary>Living share of the strength the group last went forward with.</summary>
    public float Alive01;
    /// <summary>The ordered position is still ahead.</summary>
    public bool Moving;
    /// <summary>The order is to take ground, not to hold it.</summary>
    public bool Attacking;
    public bool MayWithdraw;
    public WarGroupStance Stance;

    public readonly float Odds => EnemyPower > 0.01f ? OwnPower / EnemyPower : 99f;
}

/// <summary>
/// Battle drills for one group: march in column, spread into a line when the enemy is near, fight by bounds,
/// assault with the upper hand, pull back when worn down. The group decides; its vehicles only follow.
/// </summary>
internal static class GroupTactics
{
    private const float AlertM = 3500f;
    public const float AlertExitM = 4200f;
    private const float FightM = 2000f;
    private const float FightExitM = 2600f;

    public const float BoundOdds = 0.8f;
    private const float AssaultOdds = 1.6f;
    private const float AssaultExitOdds = 1.2f;
    private const float HopelessOdds = 0.35f;
    private const float RefitAlive01 = 0.75f;
    // Driving away takes the enemy out of sight and the odds look fine at once: rest before trying again.
    public const float RefitMinS = 100f;
    private const float RefitMaxS = 300f;

    private const float DeployKmh = 25f;
    private const float BoundKmh = 14f;
    private const float AssaultKmh = 30f;
    private const float BoundPeriodS = 12f;
    private const float BoundM = 45f;

    private const float LineSpacingM = 60f;
    private const int LineWidth = 8;
    private const float CoverBehindM = 200f;
    private const float SupportBehindM = 450f;
    // A line that holds keeps its trucks close enough to rearm it.
    private const float HoldingCoverBehindM = 90f;
    private const float HoldingSupportBehindM = 120f;
    private const float PressOnS = 60f;

    public static WarGroupActivity Next(WarGroupActivity now, float secondsInIt, in GroupSituation s)
    {
        if (now == WarGroupActivity.Withdraw)
        {
            bool fit = secondsInIt >= (s.Alive01 >= RefitAlive01 ? RefitMinS : RefitMaxS);
            if (!fit && s.MayWithdraw) return WarGroupActivity.Withdraw;
            now = WarGroupActivity.March;
        }

        bool alert = s.EnemyMeters <= (IsDeployed(now) ? AlertExitM : AlertM);
        if (!alert) return s.Moving ? WarGroupActivity.March : WarGroupActivity.Hold;

        if (s.MayWithdraw && s.Stance != WarGroupStance.Aggressive)
        {
            float worn = s.Stance == WarGroupStance.Defensive ? 0.6f : 0.4f;
            if (s.Alive01 < worn || s.Odds < HopelessOdds) return WarGroupActivity.Withdraw;
        }

        bool close = s.EnemyMeters <= (now is WarGroupActivity.Fight or WarGroupActivity.Assault ? FightExitM : FightM);
        if (!close) return s.Moving ? WarGroupActivity.Deploy : WarGroupActivity.Hold;
        if (!s.Attacking) return WarGroupActivity.Fight;
        return s.Odds >= (now == WarGroupActivity.Assault ? AssaultExitOdds : AssaultOdds)
            ? WarGroupActivity.Assault
            : WarGroupActivity.Fight;
    }

    public static bool IsDeployed(WarGroupActivity activity) =>
        activity is WarGroupActivity.Deploy or WarGroupActivity.Fight or WarGroupActivity.Assault;

    /// <summary>
    /// A group in a firefight stands and shoots unless it is attacking with bearable odds. One that was only
    /// passing through presses on after a minute, or an enemy it cannot kill would pin it for good.
    /// </summary>
    public static bool HoldsGround(WarGroupActivity activity, float secondsInIt, in GroupSituation s) =>
        activity == WarGroupActivity.Fight &&
        !(s.Odds >= BoundOdds && (s.Attacking || (s.Moving && secondsInIt > PressOnS)));

    /// <summary>Speed cap for the leader in a drill; 0 = no cap beyond the slowest member.</summary>
    public static float PaceKmh(WarGroupActivity activity) => activity switch
    {
        WarGroupActivity.Deploy => DeployKmh,
        WarGroupActivity.Fight => BoundKmh,
        WarGroupActivity.Assault => AssaultKmh,
        _ => 0f,
    };

    /// <summary>
    /// Place in a line facing the enemy, in metres right of and ahead of the leader. Fighting vehicles spread to
    /// both sides in rows of eight, air defence and artillery stand behind them, trucks behind those.
    /// </summary>
    public static (float Right, float Ahead) LinePlace(int rank, GroupRow row, bool holding)
    {
        // Rank 0 in the front row is the leader's own place.
        int column = row == GroupRow.Fighting ? rank % LineWidth : rank % 4 + 1;
        int depth = row == GroupRow.Fighting ? rank / LineWidth : rank / 4;
        float behind = row switch
        {
            GroupRow.Fighting => 0f,
            GroupRow.Cover => holding ? HoldingCoverBehindM : CoverBehindM,
            _ => holding ? HoldingSupportBehindM : SupportBehindM,
        };
        return (Alternate(column) * LineSpacingM, -behind - depth * LineSpacingM);
    }

    /// <summary>0, 1, -1, 2, -2, ...: neighbours take turns on the right and on the left.</summary>
    public static int Alternate(int index) => (index + 1) / 2 * ((index & 1) == 1 ? 1 : -1);

    /// <summary>Order on the road: fighting vehicles with air defence spread among them, trucks last.</summary>
    public static float ColumnOrder(int rank, GroupRow row) => row switch
    {
        GroupRow.Fighting => rank,
        GroupRow.Cover => 2.5f + rank * 4f,
        _ => 1000f + rank,
    };

    /// <summary>Half of the line moves up while the other half covers it, then they change over.</summary>
    public static float BoundOffsetM(int rank, float now) =>
        ((rank + (int)(now / BoundPeriodS)) & 1) == 0 ? BoundM : -BoundM;
}

internal enum GroupRow : byte
{
    Fighting = 0,
    Cover = 1,
    Support = 2,
}

/// <summary>How a follower keeps its place while the group moves.</summary>
internal static class GroupMarch
{
    public const float SpacingM = 35f;
    /// <summary>Beyond this a vehicle is not part of the column and drives its own road route to it.</summary>
    public const float JoinM = 600f;

    private const float CatchUpPerS = 0.25f;
    private const float MaxCatchUpMps = 9f;
    private const float HaltGapM = 6f;
    private const float InPlaceM = 18f;
    /// <summary>A vehicle that has stopped this near its place stays there.</summary>
    public const float StayPutM = 40f;

    /// <summary>
    /// Follows the trail <paramref name="behindM"/> metres behind the leader. False when the vehicle is too far from
    /// the trail to follow it.
    /// </summary>
    public static bool Follow(
        ColumnTrail trail, float leaderMps, float behindM, float x, float z, float mps,
        out WarPoint aim, out float wantedMps)
    {
        aim = default;
        wantedMps = 0f;
        if (!trail.TryProject(x, z, out float along, out float off) || off > JoinM) return false;

        // Ahead of or beside the leader: let the column pass.
        if (along >= trail.LeadM - 0.5f && off > HaltGapM)
        {
            aim = trail.Lead;
            return true;
        }

        float gap = trail.LeadM - behindM - (along - MathF.Max(0f, off - HaltGapM));
        wantedMps = MathF.Max(0f, leaderMps + Math.Clamp(gap * CatchUpPerS, -leaderMps, MaxCatchUpMps));
        if (leaderMps < 0.5f && gap < HaltGapM) wantedMps = 0f;
        aim = trail.At(along + 12f + MathF.Max(mps, wantedMps) + off * 0.7f);
        return true;
    }

    /// <summary>
    /// Keeps a place that moves with the leader. A vehicle ahead of its place waits for it instead of turning
    /// round, and one that has stopped near it stays where it is.
    /// </summary>
    public static void KeepPlace(
        WarPoint place, float leaderVx, float leaderVz, float x, float z, float mps,
        out WarPoint aim, out float wantedMps)
    {
        float dx = place.X - x;
        float dz = place.Z - z;
        float distance = MathF.Sqrt(dx * dx + dz * dz);
        bool leaderMoves = leaderVx * leaderVx + leaderVz * leaderVz > 0.25f;
        aim = place;
        wantedMps = 0f;
        if (!leaderMoves && distance < (MathF.Abs(mps) < 0.5f ? StayPutM : InPlaceM)) return;

        float gain = distance > 0.01f ? MathF.Min(MaxCatchUpMps, distance * CatchUpPerS) / distance : 0f;
        float vx = (leaderMoves ? leaderVx : 0f) + dx * gain;
        float vz = (leaderMoves ? leaderVz : 0f) + dz * gain;
        if (leaderMoves && vx * leaderVx + vz * leaderVz <= 0f) return;
        wantedMps = MathF.Sqrt(vx * vx + vz * vz);
        if (!leaderMoves || wantedMps < 0.5f) return;
        float ahead = (15f + 1.5f * wantedMps) / wantedMps;
        aim = new WarPoint(x + vx * ahead, z + vz * ahead);
    }

    /// <summary>The game reads the bend ahead as a speed: 120 km/h at 20 degrees down to 30 km/h at 45.</summary>
    public static float BendForSpeed(float mps) => 20f + Math.Clamp((120f - mps * 3.6f) / 90f, 0f, 1f) * 25f;

    /// <summary>
    /// Hard cap in km/h: above it the game brakes fully. The bend already sets speeds from 30 km/h up, so leave
    /// that range a margin and the brake alone.
    /// </summary>
    public static float LimitForSpeed(float mps) => mps * 3.6f + (mps > 8.4f ? 6f : 0f);

    /// <summary>What a vehicle this far behind its place adds to the stretch: one that is stuck must not hold up all the others.</summary>
    public static float Lag(float behindM) => Math.Clamp(behindM, 0f, 200f);

    /// <summary>Brakes a leader whose column is strung out, so the tail can close up.</summary>
    public static float WaitForTail(float paceKmh, float stretchM) =>
        paceKmh * Math.Clamp(1f - (stretchM - 60f) / 240f, 0.3f, 1f);
}
