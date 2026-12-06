using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Domain.Sof;

internal enum TeamState : byte { Raising = 0, Ready = 1, Moving = 2, OnSite = 3, Pinned = 4, Returning = 5, Recovering = 6, Lost = 7 }

internal enum MissionKind : byte { None = 0, Recon = 1, Lase = 2, Sabotage = 3, Seize = 4, Tap = 5 }

internal enum TargetKind : byte { Ground = 0, Anchor = 1, Building = 2, Relay = 3 }

internal enum AnchorSub : byte { Uplink = 0, EwTruck = 1, DataCenter = 2, Camp = 3 }

internal enum TeamVerb : byte { Push = 1, Hold = 2, Exfil = 3, Lift = 4, Cancel = 5 }

internal enum Insertion : byte { Ground = 0, Helicopter = 1 }

internal static class SofRules
{
    public const int RaiseCost = 60, MaxTeams = 4, HeldCap = 4;
    public const float RaiseSeconds = 90f, SpeedMetresPerSecond = 35000f / 3600f, PushSpeedFactor = 1.5f, PushExposureFactor = 1.5f;
    public const float ExposureRadius = 1000f, CoverRadius = 2000f, ExposurePerEnemyPerSecond = 0.5f, BirdStareFactor = 1.25f, ExposureDecayPerSecond = 0.75f, HoldDecayFactor = 2f;
    public const float PinExposure = 100f, UnpinExposure = 60f, PinnedLostSeconds = 120f, CoverExtendSeconds = 60f, CoverKillRelief = 25f, LostExposure = 90f;

    public const int SweepCost = 4, HuntExposers = 5, MaxHostiles = 4;
    public const float SweepSeconds = 30f, SweepCooldownSeconds = 120f, HuntSeconds = 60f, DetectMetres = 3000f, DetectExposure = 50f;
    public const float WoundedSeconds = 60f, LaseMaxSeconds = 300f, MaxAdvanceSeconds = 5f, ArrivalMetres = 40f;
    public const float ReconRadius = 2000f, ReconRevealSeconds = 300f, TapSeconds = 600f, ExploitDurationFactor = 1.5f, ExploitCostFactor = 0.75f;
    public const float HeldSeconds = 600f, HeldObserveRadius = 3000f, HeldRetakeSeconds = 60f, HeldRevealPulseSeconds = 20f;
    public const float RingBoostMetres = 12000f;
    public const float LiftPickupMetres = 150f, LiftDropMetres = 300f, LiftDwellSeconds = 10f, LiftMinPayMetres = 2000f;
    public const int LiftPay = 40, ExtractionPay = 40, CoverPay = 25;
    public const int BaseOdds = 70, MinOdds = 10, MaxOdds = 95;

    public static int TeamCap(int humans, bool fob) => (humans >= 5 ? 3 : 2) + (fob ? 1 : 0);

    public static string Callsign(int slot) => (char)('A' + Math.Max(0, Math.Min(MaxTeams - 1, slot))) + "-1";

    public static int MissionCost(MissionKind kind)
    {
        switch (kind)
        {
            case MissionKind.Recon:
            case MissionKind.Lase:
            case MissionKind.Tap:
            case MissionKind.Seize:
            case MissionKind.Sabotage: return 4;
            default: return 0;
        }
    }

    public static int CostOf(MissionKind kind, bool exploit) =>
        exploit ? (int)Math.Ceiling(MissionCost(kind) * ExploitCostFactor - 1e-6) : MissionCost(kind);

    public static float OnSiteSeconds(MissionKind kind)
    {
        switch (kind)
        {
            case MissionKind.Recon: return 60f;
            case MissionKind.Lase: return LaseMaxSeconds;
            case MissionKind.Sabotage: return 90f;
            case MissionKind.Seize: return 120f;
            case MissionKind.Tap: return 60f;
            default: return 0f;
        }
    }

    public static bool Valid(MissionKind kind, TargetKind target, AnchorSub sub)
    {
        switch (kind)
        {
            case MissionKind.Lase: return target == TargetKind.Ground;
            case MissionKind.Sabotage: return target == TargetKind.Anchor;
            case MissionKind.Seize: return target == TargetKind.Building;
            case MissionKind.Tap: return target == TargetKind.Relay || (target == TargetKind.Anchor && sub == AnchorSub.DataCenter);
            default: return false;
        }
    }

    public static bool Exploit(TargetKind target, AnchorSub sub) =>
        target == TargetKind.Relay || (target == TargetKind.Anchor && (sub == AnchorSub.EwTruck || sub == AnchorSub.DataCenter));

    public static bool Resisted(TargetKind target, AnchorSub sub) => target == TargetKind.Anchor && sub == AnchorSub.Uplink;

    public static int Odds(float exposure, int armoredNear, bool helicopter, bool exploit, bool cyberNear)
    {
        if (!float.IsFinite(exposure)) exposure = 100f;
        float v = BaseOdds - Math.Clamp(exposure, 0f, 100f) * 0.5f - 10f * Math.Clamp(armoredNear, 0, 20)
            + (helicopter ? 20f : 0f) + (exploit ? 25f : 0f) + (cyberNear ? 15f : 0f);
        return (int)Math.Max(MinOdds, Math.Min(MaxOdds, Math.Round(v)));
    }

    public static float ExposureDelta(int enemies, bool stare, bool pushed, bool held, float dt, float pressure = 1f)
    {
        if (dt <= 0f || float.IsNaN(dt)) return 0f;
        if (enemies > 0)
        {
            float rate = Math.Min(60, enemies) * ExposurePerEnemyPerSecond * (stare ? BirdStareFactor : 1f) * (pushed ? PushExposureFactor : 1f) * (float.IsFinite(pressure) && pressure > 0f ? pressure : 1f);
            return (rate - ExposureDecayPerSecond * (held ? HoldDecayFactor : 1f)) * dt;
        }
        return -ExposureDecayPerSecond * (held ? HoldDecayFactor : 1f) * dt;
    }

    public static float Distance(float ax, float az, float bx, float bz)
    {
        double dx = (double)ax - bx, dz = (double)az - bz;
        return (float)Math.Sqrt(dx * dx + dz * dz);
    }
}

internal static class SofCodes
{
    public const float CellMetres = 40f;
    private const int Bias = 16384, Mask = 0x7FFF;

    public static int PackPoint(float x, float z)
    {
        int cx = (int)Math.Clamp(Math.Round(x / CellMetres) + Bias, 0, Mask), cz = (int)Math.Clamp(Math.Round(z / CellMetres) + Bias, 0, Mask);
        return (cx << 15) | cz;
    }

    public static bool TryUnpackPoint(int packed, out float x, out float z)
    {
        x = z = 0f;
        if (packed < 0) return false;
        x = (((packed >> 15) & Mask) - Bias) * CellMetres;
        z = ((packed & Mask) - Bias) * CellMetres;
        return true;
    }

    public static int PackOrder(int slot, TeamVerb verb) => (slot & 3) | ((int)verb << 2);

    public static bool TryUnpackOrder(int packed, out int slot, out TeamVerb verb)
    {
        slot = packed & 3; verb = (TeamVerb)(packed >> 2);
        return packed >= 0 && (int)verb >= (int)TeamVerb.Push && (int)verb <= (int)TeamVerb.Cancel;
    }

    public static int PackMission(int slot, MissionKind kind) => (slot & 3) | ((int)kind << 2);

    public static bool TryUnpackMission(int packed, out int slot, out MissionKind kind)
    {
        slot = packed & 3; kind = (MissionKind)(packed >> 2);
        return packed >= 0 && (int)kind >= (int)MissionKind.Recon && (int)kind <= (int)MissionKind.Tap;
    }
}

internal static class SofWords
{
    public static string Kind(MissionKind kind)
    {
        switch (kind)
        {
            case MissionKind.Recon: return "RECON";
            case MissionKind.Lase: return "LASE";
            case MissionKind.Sabotage: return "SABOTAGE";
            case MissionKind.Seize: return "SEIZE";
            case MissionKind.Tap: return "NETWORK TAP";
            default: return "NONE";
        }
    }

    public static string State(TeamState state)
    {
        switch (state)
        {
            case TeamState.Raising: return "RAISING";
            case TeamState.Ready: return "READY";
            case TeamState.Moving: return "MOVING";
            case TeamState.OnSite: return "ON SITE";
            case TeamState.Pinned: return "PINNED";
            case TeamState.Returning: return "EXFIL";
            case TeamState.Recovering: return "WIA";
            default: return "LOST";
        }
    }

    public static string Target(TargetKind kind, AnchorSub sub, int id)
    {
        string name = kind == TargetKind.Ground ? "GROUND CONTACT" : kind == TargetKind.Building ? "BUILDING" : kind == TargetKind.Relay ? "RELAY" :
            sub == AnchorSub.Uplink ? "UPLINK" : sub == AnchorSub.EwTruck ? "EW TRUCK" : sub == AnchorSub.DataCenter ? "DATA CENTER" : "CAMP";
        return name + " #" + id.ToString(CultureInfo.InvariantCulture);
    }
}

internal static class SofPosts
{
    public static bool IsPost(SupportActionId action) => action == SupportActionId.SofCover || action == SupportActionId.SofLase;
    public static string Label(SupportActionId action) => action == SupportActionId.SofCover ? "COVER TEAM" : "LASE TARGET";
}

internal static class DirectAction
{
    public const float Reach = 2000f, BaseSeconds = 45f;

    public static float Seconds(float power) => BaseSeconds / PerkPower.Sane(power);

    public static int OddsPercent(float power, int teamsAfield) =>
        (int)Math.Round(PerkPower.ClampOdds(0.55f * PerkPower.Sane(power) + 0.05f * Math.Max(0, teamsAfield)) * 100f, MidpointRounding.AwayFromZero);

    public static bool TryNearest(IReadOnlyList<SofTarget> revealed, Func<SofTarget, bool> highValue, float x, float z, out SofTarget best)
    {
        best = default;
        float bestD = float.MaxValue;
        bool found = false;
        for (int i = 0; revealed != null && i < revealed.Count; i++)
        {
            SofTarget t = revealed[i];
            if (t.Kind != TargetKind.Ground && t.Kind != TargetKind.Anchor) continue;
            if (highValue != null && !highValue(t)) continue;
            float d = SofRules.Distance(t.X, t.Z, x, z);
            if (d > Reach || d >= bestD) continue;
            bestD = d; best = t; found = true;
        }
        return found;
    }
}

internal readonly struct SofHostile
{
    public readonly int Attacker, Slot;
    public readonly float X, Z, Since;
    public readonly bool Hunted;
    public SofHostile(int attacker, int slot, float x, float z, bool hunted, float since = 0f) { Attacker = attacker; Slot = slot; X = x; Z = z; Hunted = hunted; Since = since; }
}

internal static class CampRules
{
    public const int MaxCamps = 2;
    public const float RebuildGoal = 120f, RaiseDamagedFactor = 1.5f;

    public static float RaiseFactor(AnchorHealth health) => health == AnchorHealth.Damaged ? RaiseDamagedFactor : 1f;

    public static void Homes(List<SofCampRow> camps, List<SofTeamRow> teams, int[] home)
    {
        var held = new int[camps.Count];
        for (int slot = 0; slot < home.Length; slot++) home[slot] = -1;
        for (int pass = 0; pass < 2; pass++)
            for (int slot = 0; slot < home.Length; slot++)
                foreach (SofTeamRow t in teams)
                {
                    if (t.Slot != slot || t.State == TeamState.Lost || (t.State == TeamState.Ready) != (pass == 0)) continue;
                    float bestD = float.MaxValue;
                    for (int c = 0; c < camps.Count; c++)
                    {
                        if (camps[c].Health == AnchorHealth.Down || held[c] >= FrontRules.TeamsPerBase) continue;
                        float d = SofRules.Distance(t.X, t.Z, camps[c].X, camps[c].Z);
                        if (d < bestD) { bestD = d; home[slot] = c; }
                    }
                    if (home[slot] >= 0) held[home[slot]]++;
                }
    }
}

internal static class SofAim
{
    public const int Sites = 1, Buildings = 2, Network = 3, Ground = 4;

    public static int Filter(TargetKind kind, AnchorSub sub) =>
        kind == TargetKind.Ground ? Ground : kind == TargetKind.Building ? Buildings : kind == TargetKind.Relay || sub == AnchorSub.DataCenter ? Network : Sites;

    public static bool CanGo(in SofTeamRow t) =>
        t.State == TeamState.Ready && t.Ammo + 0.01f >= SofDesk.AmmoPerMission && (t.Mine || string.IsNullOrEmpty(t.Controller));

    public static int Nearest(List<SofTeamRow> teams, float x, float z)
    {
        int best = -1;
        float bestD = float.MaxValue;
        foreach (SofTeamRow t in teams)
        {
            if (!CanGo(t) || t.Carried || t.LiftWaiting) continue;
            float d = SofRules.Distance(t.X, t.Z, x, z);
            if (d < bestD || (d == bestD && t.Slot < best)) { bestD = d; best = t.Slot; }
        }
        return best;
    }
}

internal sealed class SofCampSet
{
    private readonly AnchorSlotSet slots;

    public SofCampSet(int capacity)
    {
        slots = new AnchorSlotSet(capacity, CampRules.MaxCamps, requirePlacedForHealth: true);
    }

    public int Capacity => slots.Capacity;
    public int Count => slots.PlacedCount;
    public bool Placed(int i) => slots.IsPlaced(i);
    public void Place(int i, float x, float z) => slots.Place(i, x, z);
    public int FreeSlot() => slots.FreeSlot();
    public AnchorHealth Health(int index) => slots.Health(index);
    public int LiveCount() => slots.LiveCount();
    public void Set(int index, float healthFraction, bool down, float now) => slots.Set(index, healthFraction, down, now);
    public void SetPosition(int index, float x, float z) => slots.SetPosition(index, x, z);
    public bool TryPosition(int index, out float x, out float z) => slots.TryPosition(index, out x, out z);
    public bool PastGrace(int index, float now) => slots.PastGrace(index, now, AnchorRules.GraceSeconds);
    public void Restore(int index, float x, float z) => slots.Restore(index, x, z);
    public void Clear() => slots.Clear();

    public bool TryBest(out int index, out float x, out float z, out AnchorHealth health)
    {
        index = -1; x = z = 0f; health = AnchorHealth.Down;
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < slots.Capacity; i++)
            {
                AnchorHealth want = pass == 0 ? AnchorHealth.Live : AnchorHealth.Damaged;
                AnchorSlotSet.Slot s = slots.Raw(i);
                if (s == null || s.Health != want || !s.Placed) continue;
                index = i; x = s.X; z = s.Z; health = want;
                return true;
            }
        return false;
    }

    public float NearestStanding(float px, float pz, out float bx, out float bz)
    {
        float best = float.PositiveInfinity; bx = px; bz = pz;
        for (int i = 0; i < slots.Capacity; i++)
        {
            AnchorSlotSet.Slot s = slots.Raw(i);
            if (s == null || s.Health == AnchorHealth.Down || !s.Placed) continue;
            float d = SofRules.Distance(px, pz, s.X, s.Z);
            if (d < best) { best = d; bx = s.X; bz = s.Z; }
        }
        return best;
    }
}

internal sealed class SofTargetIds
{
    public const int Capacity = 128;
    private readonly Dictionary<ulong, int> byKey = new Dictionary<ulong, int>();
    private readonly Dictionary<int, ulong> byId = new Dictionary<int, ulong>();
    private readonly Stack<int> free = new Stack<int>();
    private int next;

    private static ulong Pack(TargetKind kind, AnchorSub sub, uint key) => ((ulong)(byte)kind << 40) | ((ulong)(byte)sub << 32) | key;

    public int Find(TargetKind kind, AnchorSub sub, uint key) => byKey.TryGetValue(Pack(kind, sub, key), out int id) ? id : 0;

    public int GetOrAdd(TargetKind kind, AnchorSub sub, uint key)
    {
        ulong k = Pack(kind, sub, key);
        if (byKey.TryGetValue(k, out int id)) return id;
        if (byId.Count >= Capacity) return 0;
        id = free.Count > 0 ? free.Pop() : ++next;
        byId[id] = k;
        byKey[k] = id;
        return id;
    }

    public bool Release(int id)
    {
        if (!byId.TryGetValue(id, out ulong k)) return false;
        byId.Remove(id); byKey.Remove(k); free.Push(id);
        return true;
    }

    public void CopyIds(List<int> into) { into.Clear(); foreach (int id in byId.Keys) into.Add(id); }
    public void Clear() { byKey.Clear(); byId.Clear(); free.Clear(); next = 0; }
}

internal readonly struct SofSeed
{
    public readonly TargetKind Kind;
    public readonly AnchorSub Sub;
    public readonly uint Key;
    public readonly float X, Z, Front;
    public readonly bool Sighted, Gone;

    public SofSeed(TargetKind kind, AnchorSub sub, uint key, float x, float z, float front, bool sighted, bool gone)
    { Kind = kind; Sub = sub; Key = key; X = x; Z = z; Front = front; Sighted = sighted; Gone = gone; }
}

internal readonly struct SofTarget
{
    public readonly int Id;
    public readonly TargetKind Kind;
    public readonly AnchorSub Sub;
    public readonly uint Key;
    public readonly float X, Z, Front;

    public SofTarget(int id, TargetKind kind, AnchorSub sub, uint key, float x, float z, float front)
    { Id = id; Kind = kind; Sub = sub; Key = key; X = x; Z = z; Front = front; }
}
