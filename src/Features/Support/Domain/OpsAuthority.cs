using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Support.Domain;

/// <summary>
/// What a player's authorizations let their OPS base do. Grades 1-3 of a lane clear that lane's branch tier 1-3 to
/// build and use (the Fires branch has no lane and is never gated); grades 4-6 are mastery upgrades to the lane's
/// missions. One shared instance exists per grade triple (and one more for it with <see cref="C2Up"/>), so two
/// authorities are equal when they are the same object.
/// </summary>
internal sealed class OpsAuthority
{
    private const int Grades = AuthorizationCatalog.MaximumDepth, Families = 4, StarfallGrade = 4;
    /// <summary>What a command aircraft with its mast up is worth. A satellite's footprint is what its camera sees, so Space keeps its reach.</summary>
    public const float C2Reach = 1.5f, C2Cost = .85f, C2Cooldown = .8f;
    private static readonly OpsAuthority[] Table = BuildTable();

    /// <summary>A pilot with no picks: grade 1 everywhere, so tier 1 only.</summary>
    public static readonly OpsAuthority Novice = Of(1, 1, 1);

    /// <summary>Every tier cleared and no mastery: AI commanders.</summary>
    public static readonly OpsAuthority Cleared = Of(AuthorizationCatalog.ClearedGrades, AuthorizationCatalog.ClearedGrades, AuthorizationCatalog.ClearedGrades);

    /// <summary>Progression is off: nobody earns grades, so every mission is cleared, STARFALL (SPACE 4) with them.</summary>
    public static readonly OpsAuthority Open = Of(StarfallGrade, AuthorizationCatalog.ClearedGrades, AuthorizationCatalog.ClearedGrades);

    /// <summary>Everything, mastery included: the debug bypass.</summary>
    public static readonly OpsAuthority Maximum = Of(Grades, Grades, Grades);

    public readonly byte Space, Cyber, Sof;
    /// <summary>Modules the base holds beyond its core track's slots.</summary>
    public readonly int ExtraSlots;
    /// <summary>The player is flying a command aircraft with its mast up.</summary>
    public readonly bool C2Up;

    private readonly float[] cost = new float[Families], cooldown = new float[Families], range = new float[Families], duration = new float[Families];
    private string mastery;
    private OpsAuthority withC2;

    private OpsAuthority(int space, int cyber, int sof, bool c2 = false)
    {
        C2Up = c2;
        Space = (byte)space;
        Cyber = (byte)cyber;
        Sof = (byte)sof;
        for (int family = 0; family < Families; family++)
        {
            cost[family] = c2 ? C2Cost : 1f;
            cooldown[family] = c2 ? C2Cooldown : 1f;
            range[family] = c2 && family != (int)WarOpsFamily.Space ? C2Reach : 1f;
            duration[family] = 1f;
            if (!TryLane((WarOpsFamily)family, out AuthLane lane)) continue;
            for (int grade = 1; grade <= Grade(lane); grade++)
            {
                AuthEffect effect = AuthorizationCatalog.Get(lane, grade).Effect;
                switch (effect.Kind)
                {
                    case AuthEffectKind.Cost: cost[family] *= 1f - effect.Amount; break;
                    case AuthEffectKind.Cooldown: cooldown[family] *= 1f - effect.Amount; break;
                    case AuthEffectKind.Range: range[family] *= 1f + effect.Amount; break;
                    case AuthEffectKind.Duration: duration[family] *= 1f + effect.Amount; break;
                }
            }
        }
        for (int lane = 0; lane < AuthorizationCatalog.LaneCount; lane++)
            for (int grade = 1; grade <= Grade((AuthLane)lane); grade++)
            {
                AuthEffect effect = AuthorizationCatalog.Get((AuthLane)lane, grade).Effect;
                if (effect.Kind == AuthEffectKind.Slot) ExtraSlots += (int)effect.Amount;
            }
    }

    /// <summary>The shared authority for these lane grades (each clamped to 1-6).</summary>
    public static OpsAuthority Of(int space, int cyber, int sof) =>
        Table[Index(Math.Clamp(space, 1, Grades), Math.Clamp(cyber, 1, Grades), Math.Clamp(sof, 1, Grades))];

    /// <summary>The same grades with the player's command aircraft on the air.</summary>
    public OpsAuthority WithC2() => C2Up ? this : withC2 ??= new OpsAuthority(Space, Cyber, Sof, c2: true);

    public int Grade(AuthLane lane) => lane == AuthLane.Space ? Space : lane == AuthLane.Cyber ? Cyber : Sof;

    /// <summary>The authorization lane that clears a branch; false for Fires, which any base may build and use.</summary>
    public static bool TryLane(WarOpsFamily family, out AuthLane lane)
    {
        switch (family)
        {
            case WarOpsFamily.Space: lane = AuthLane.Space; return true;
            case WarOpsFamily.Cyber: lane = AuthLane.Cyber; return true;
            case WarOpsFamily.Sof: lane = AuthLane.Sof; return true;
            default: lane = default; return false;
        }
    }

    /// <summary>Whether the branch's tier is cleared to build and use.</summary>
    public bool Clears(WarOpsFamily family, int tier) => !TryLane(family, out AuthLane lane) || Grade(lane) >= tier;

    /// <summary>The lane grade a mission needs: its branch tier, or for the rod's Starfall mode the mastery that unlocks it.</summary>
    public static int GradeFor(in OpsActionDef def) => def.ActionId == WarOpsActionId.TungstenRod && def.Mode == 1 ? StarfallGrade : def.MinTier;

    /// <summary>Whether the mission, in the mode it is configured for, is cleared.</summary>
    public bool Clears(in OpsActionDef def) => Clears(def.Family, GradeFor(def));

    public string LockReason(in OpsActionDef def) => LockReason(def.Family, GradeFor(def));

    /// <summary>Why the tier is not cleared ("Needs SAT CAMERA (SPACE 2)"); empty when it is.</summary>
    public string LockReason(WarOpsFamily family, int tier)
    {
        if (Clears(family, tier) || !TryLane(family, out AuthLane lane)) return string.Empty;
        AuthorizationDef needed = AuthorizationCatalog.Get(lane, tier);
        return "Needs " + needed.Name + " (" + needed.Lane + " " + needed.Grade + ")";
    }

    public float CostFactor(WarOpsFamily family) => At(cost, family);
    public float CooldownFactor(WarOpsFamily family) => At(cooldown, family);
    public float RangeFactor(WarOpsFamily family) => At(range, family);
    public float DurationFactor(WarOpsFamily family) => At(duration, family);

    /// <summary>The mission as this player runs it: their mastery applied to its cost, duration, cooldown and reach.</summary>
    public OpsActionDef Apply(in OpsActionDef def)
    {
        WarOpsFamily family = def.Family;
        float c = CostFactor(family), d = DurationFactor(family), k = CooldownFactor(family), r = RangeFactor(family);
        return c == 1f && d == 1f && k == 1f && r == 1f ? def : def.Scaled(c, d, k, r);
    }

    /// <summary>The grades as a short line: "SPACE 2 · CYBER 1 · SOF 3".</summary>
    public string Summary =>
        AuthorizationCatalog.Space + " " + Space + " · " + AuthorizationCatalog.Cyber + " " + Cyber + " · " + AuthorizationCatalog.Sof + " " + Sof;

    /// <summary>The mastery authorizations held (grades 4-6 of every lane), by name: "STARFALL · SIPHON"; empty with none.</summary>
    public string Mastery
    {
        get
        {
            if (mastery != null) return mastery;
            var names = new System.Text.StringBuilder();
            for (int lane = 0; lane < AuthorizationCatalog.LaneCount; lane++)
                for (int grade = AuthorizationCatalog.ClearedGrades + 1; grade <= Grade((AuthLane)lane); grade++)
                {
                    if (names.Length > 0) names.Append(" · ");
                    names.Append(AuthorizationCatalog.Get((AuthLane)lane, grade).Name);
                }
            return mastery = names.ToString();
        }
    }

    private static float At(float[] factors, WarOpsFamily family) => (uint)family < (uint)factors.Length ? factors[(int)family] : 1f;

    private static int Index(int space, int cyber, int sof) => ((space - 1) * Grades + (cyber - 1)) * Grades + (sof - 1);

    private static OpsAuthority[] BuildTable()
    {
        var all = new OpsAuthority[Grades * Grades * Grades];
        for (int s = 1; s <= Grades; s++)
            for (int c = 1; c <= Grades; c++)
                for (int f = 1; f <= Grades; f++)
                    all[Index(s, c, f)] = new OpsAuthority(s, c, f);
        return all;
    }
}
