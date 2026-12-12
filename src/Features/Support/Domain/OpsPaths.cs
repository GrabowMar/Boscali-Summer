using System;

namespace BoscaliSummer.Features.Support.Domain;

/// <summary>
/// The three ways a base develops. A path groups modules: COMMAND is the strategic core track plus artillery and special
/// operations, OPS is space plus electronic warfare and cyber, SKILL is the line that gives perks to the player and the wing.
/// </summary>
internal enum OpsPath : byte { Command = 0, Ops = 1, Skill = 2 }

// shortcut: subpaths are tags only and every line of a path may stand together; upgrade when tiers above 3 arrive and need a chosen subpath.
/// <summary>
/// The lines inside a path. Every module carries one, so deeper tiers can later demand a choice between them.
/// </summary>
internal enum OpsSubpath : byte { Strategic, Artillery, SpecOps, Space, EwCyber, Pilot, Wing }

internal static class OpsPaths
{
    public const int Count = 3;

    private static readonly OpsSubpath[] CommandLines = { OpsSubpath.Strategic, OpsSubpath.Artillery, OpsSubpath.SpecOps };
    private static readonly OpsSubpath[] OpsLines = { OpsSubpath.Space, OpsSubpath.EwCyber };
    private static readonly OpsSubpath[] SkillLines = { OpsSubpath.Pilot, OpsSubpath.Wing };

    public static OpsPath PathOf(OpsSubpath subpath) => subpath switch
    {
        OpsSubpath.Strategic or OpsSubpath.Artillery or OpsSubpath.SpecOps => OpsPath.Command,
        OpsSubpath.Space or OpsSubpath.EwCyber => OpsPath.Ops,
        _ => OpsPath.Skill,
    };

    public static OpsPath Of(OpsModule module) => OpsDoctrine.Def(module).Path;

    public static OpsSubpath SubpathOf(OpsModule module) => OpsDoctrine.Def(module).Subpath;

    public static ReadOnlySpan<OpsSubpath> Subpaths(OpsPath path) => path switch
    {
        OpsPath.Command => CommandLines,
        OpsPath.Ops => OpsLines,
        _ => SkillLines,
    };

    public static string Name(OpsPath path) => path switch
    {
        OpsPath.Command => "COMMAND",
        OpsPath.Ops => "OPS",
        _ => "SKILL",
    };

    /// <summary>What the path builds, in a line.</summary>
    public static string Role(OpsPath path) => path switch
    {
        OpsPath.Command => "Strategic core, artillery, special operations",
        OpsPath.Ops => "Space, electronic warfare, cyber",
        _ => "Perks for you and your wing",
    };

    public static string Name(OpsSubpath subpath) => subpath switch
    {
        OpsSubpath.Strategic => "STRATEGIC",
        OpsSubpath.Artillery => "ARTILLERY",
        OpsSubpath.SpecOps => "SPEC OPS",
        OpsSubpath.Space => "SPACE",
        OpsSubpath.EwCyber => "EW / CYBER",
        OpsSubpath.Pilot => "PILOT",
        _ => "WING",
    };

    /// <summary>Levels a path can stand to when every one of its lines is built out.</summary>
    public static int Capacity(OpsPath path) => path switch
    {
        OpsPath.Command => 3 * OpsDoctrine.MaxLevel,
        OpsPath.Ops => 2 * OpsDoctrine.MaxLevel,
        _ => OpsDoctrine.MaxLevel,
    };

    /// <summary>The path's lines and how far each stands: "STRATEGIC 2 · ARTILLERY 1 · SPEC OPS 2".</summary>
    public static string Lines(OpsPath path, in OpsDoctrineState s) => path switch
    {
        OpsPath.Command => Name(OpsSubpath.Strategic) + " " + s.Core + " · " + Name(OpsSubpath.Artillery) + " " + s.Fires + " · " + Name(OpsSubpath.SpecOps) + " " + s.Sof,
        OpsPath.Ops => Name(OpsSubpath.Space) + " " + s.Space + " · " + Name(OpsSubpath.EwCyber) + " " + s.Cyber,
        _ => s.Skill + " of " + OpsDoctrine.MaxLevel + " buildings standing",
    };

    /// <summary>Levels of the path standing at a base (the core track counts toward COMMAND).</summary>
    public static int Standing(OpsPath path, in OpsDoctrineState s) => path switch
    {
        OpsPath.Command => s.Core + s.Fires + s.Sof,
        OpsPath.Ops => s.Space + s.Cyber,
        _ => s.Skill,
    };
}
