using System;
using System.Globalization;

namespace BoscaliSummer.Core.State;

/// <summary>The lanes of the authorization board, in board order. A pick's id is lane * 6 + grade - 1.</summary>
internal enum AuthLane : byte { Space = 0, Cyber = 1, Sof = 2 }

internal enum AuthEffectKind : byte
{
    /// <summary>Clears one tier of the lane's OPS branch to build and use: <see cref="AuthEffect.Amount"/> is the tier.</summary>
    Clearance,
    /// <summary>The lane's missions cost this fraction less Pool.</summary>
    Cost,
    /// <summary>The lane's missions cool down this fraction faster.</summary>
    Cooldown,
    /// <summary>The lane's missions reach this fraction farther.</summary>
    Range,
    /// <summary>The lane's missions run this fraction longer.</summary>
    Duration,
    /// <summary>The base holds this many more modules.</summary>
    Slot,
}

internal readonly struct AuthEffect
{
    public readonly AuthEffectKind Kind;
    public readonly float Amount;

    public AuthEffect(AuthEffectKind kind, float amount)
    {
        Kind = kind;
        Amount = amount;
    }
}

/// <summary>
/// One authorization: what the command clears a pilot to do with their OPS base. Grades 1-3 of a lane clear that
/// branch's tier 1-3 (grade 1 is held from the start); grades 4-6 are mastery upgrades.
/// </summary>
internal readonly struct AuthorizationDef
{
    public const byte PickCost = 1;
    public readonly byte Id;
    public readonly AuthLane LaneId;
    public readonly string Lane;
    public readonly byte Grade;
    public readonly string Name;
    public readonly string Description;
    /// <summary>Short board tag: TIER n, MASTERY or CAPSTONE.</summary>
    public readonly string Tag;
    public readonly byte Cost;
    public readonly string Icon;
    public readonly AuthEffect Effect;

    public AuthorizationDef(byte id, AuthLane lane, byte grade, string name, string description, string tag, string icon, AuthEffect effect)
    {
        Id = id;
        LaneId = lane;
        Lane = AuthorizationCatalog.LaneName(lane);
        Grade = grade;
        Name = name;
        Description = description;
        Tag = tag;
        Cost = grade == 1 ? (byte)0 : PickCost;
        Icon = icon;
        Effect = effect;
    }

    public bool IsClearance => Effect.Kind == AuthEffectKind.Clearance;
}

/// <summary>
/// The 18 authorizations (3 lanes x 6 grades), shared by the pilot board that earns them (Wing) and the OPS base
/// that honours them (Support). Ids and lane order are the saved and networked pick bits: never renumber them.
/// </summary>
internal static class AuthorizationCatalog
{
    public const string Group = "OPS AUTHORIZATIONS";
    public const string Space = "SPACE";
    public const string Cyber = "CYBER";
    public const string Sof = "SOF";
    public const int MaximumDepth = 6, ClearedGrades = 3, LaneCount = 3;

    public static readonly string[] Lanes = { Space, Cyber, Sof };

    public static readonly AuthorizationDef[] All =
    {
        Clearance(0, AuthLane.Space, 1, "RECON PASS", "GROUND STATION", "OPTICAL: task a satellite sweep that reveals everything in its circle (RECON PASS).", "Satellite"),
        Clearance(1, AuthLane.Space, 2, "SAT CAMERA", "TRACKING ARRAY", "Hold the camera on a target and follow it as it moves (GMTI TRACK).", "Camera"),
        Clearance(2, AuthLane.Space, 3, "OVERWATCH", "LAUNCH COMPLEX", "Overwatch from orbit, with the ASAT interceptor to deny the enemy the sky.", "Eye"),
        Mastery(3, AuthLane.Space, 4, "STARFALL", AuthEffectKind.Cooldown, 0.20f, "Walked kinetic rods are not built yet: interim bonus.", "Burst"),
        Mastery(4, AuthLane.Space, 5, "ORBITAL ROD", AuthEffectKind.Duration, 0.30f, "The big kinetic rod is not built yet: interim bonus.", "Bomb"),
        Mastery(5, AuthLane.Space, 6, "4TH MODULE SLOT", AuthEffectKind.Slot, 1f, string.Empty, "Settings"),

        Clearance(6, AuthLane.Cyber, 1, "ELINT SWEEP", "EW DETACHMENT", "Sweep the radar bands and send the jammer truck out to JAM RADAR.", "RadarDish"),
        Clearance(7, AuthLane.Cyber, 2, "DECOY BARRAGE", "NETWORK CELL", "Deception on the wire cuts hostile command and datalinks (BLACKOUT).", "Formation"),
        Clearance(8, AuthLane.Cyber, 3, "RADAR BLIND", "DATA CENTER", "Blind the whole air-defence net at once (AD NET DOWN).", "EyeOff"),
        Mastery(9, AuthLane.Cyber, 4, "SIPHON", AuthEffectKind.Cost, 0.20f, "Stealing enemy front funds is not built yet: interim bonus.", "Coins"),
        Mastery(10, AuthLane.Cyber, 5, "SAM NET DOWN", AuthEffectKind.Duration, 0.30f, "A downed net stays dark longer.", "WaveSine"),
        Mastery(11, AuthLane.Cyber, 6, "EMP", AuthEffectKind.Range, 0.40f, "The high-altitude burst is not built yet: interim bonus.", "Broadcast"),

        Clearance(12, AuthLane.Sof, 1, "JTAC LASE", "TEAM HIDE", "A JTAC-trained team sits in the hide and spots ground contacts (WATCH POST).", "Crosshair"),
        Clearance(13, AuthLane.Sof, 2, "RECON TEAM", "AIR CELL", "A helicopter inserts the team to lase targets (SOF LASE) and reveal what is around it.", "MapPin"),
        Clearance(14, AuthLane.Sof, 3, "FORTIFY", "STRIKE CELL", "The demolition team can SABOTAGE a site. Digging in a held town is not built yet.", "Shield"),
        Mastery(15, AuthLane.Sof, 4, "SABOTAGE STRIKE", AuthEffectKind.Cooldown, 0.20f, string.Empty, "Skull"),
        Mastery(16, AuthLane.Sof, 5, "DIRECT ACTION", AuthEffectKind.Range, 0.25f, "Raid from where the team stands.", "Building"),
        Mastery(17, AuthLane.Sof, 6, "TIER ONE", AuthEffectKind.Cost, 0.25f, "Odds and exposure are not modelled yet: interim bonus.", "Territory"),
    };

    public static string LaneName(AuthLane lane) => Lanes[(int)lane];

    public static bool IsDefined(byte id) => id < All.Length;

    public static AuthorizationDef Get(byte id)
    {
        if (!IsDefined(id)) throw new ArgumentOutOfRangeException(nameof(id));
        return All[id];
    }

    public static int IdOf(AuthLane lane, int grade) => (int)lane * MaximumDepth + System.Math.Clamp(grade, 1, MaximumDepth) - 1;

    public static AuthorizationDef Get(AuthLane lane, int grade) => All[IdOf(lane, grade)];

    /// <summary>The previous grade of the same lane; grade 1 has none.</summary>
    public static byte PrerequisiteOf(byte id) =>
        IsDefined(id) && All[id].Grade > 1 ? (byte)(id - 1) : NoPrerequisite;

    public const byte NoPrerequisite = 255;

    public static bool TryLaneOf(string lane, out AuthLane result)
    {
        for (int i = 0; i < Lanes.Length; i++)
        {
            if (!string.Equals(Lanes[i], lane, StringComparison.Ordinal)) continue;
            result = (AuthLane)i;
            return true;
        }
        result = default;
        return false;
    }

    private static AuthorizationDef Clearance(byte id, AuthLane lane, byte grade, string name, string module, string what, string icon)
    {
        string text = "CLEARS " + module + ": " + what + (grade == 1 ? " Held from the start." : string.Empty);
        return new AuthorizationDef(id, lane, grade, name, text, "TIER " + grade.ToString(CultureInfo.InvariantCulture), icon,
            new AuthEffect(AuthEffectKind.Clearance, grade));
    }

    private static AuthorizationDef Mastery(byte id, AuthLane lane, byte grade, string name, AuthEffectKind kind, float amount, string note, string icon)
    {
        var effect = new AuthEffect(kind, amount);
        bool capstone = grade == MaximumDepth;
        string text = (capstone ? "CAPSTONE: " : "MASTERY: ") + EffectText(lane, effect) + (note.Length > 0 ? " " + note : string.Empty);
        return new AuthorizationDef(id, lane, grade, name, text, capstone ? "CAPSTONE" : "MASTERY", icon, effect);
    }

    private static string EffectText(AuthLane lane, AuthEffect effect)
    {
        string word = LaneName(lane);
        string pct = ((int)MathF.Round(effect.Amount * 100f)).ToString(CultureInfo.InvariantCulture);
        switch (effect.Kind)
        {
            case AuthEffectKind.Cost: return word + " missions cost " + pct + "% less Pool.";
            case AuthEffectKind.Cooldown: return word + " missions cool down " + pct + "% faster.";
            case AuthEffectKind.Range: return word + " missions reach " + pct + "% farther.";
            case AuthEffectKind.Duration: return word + " effects last " + pct + "% longer.";
            case AuthEffectKind.Slot:
                int slots = (int)effect.Amount;
                return "Your base holds " + slots.ToString(CultureInfo.InvariantCulture) + " more module" + (slots == 1 ? "." : "s.");
            default: return string.Empty;
        }
    }
}
