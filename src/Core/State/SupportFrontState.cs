using System;
using NuclearOption.Networking;

namespace BoscaliSummer.Core.State;

/// <summary>An aircraft working as a flying command post: its pilot's OPS reach farther and cost less.</summary>
internal static class CommandPlatform
{
    internal static Func<Aircraft, bool> Provider;

    internal static bool Is(Aircraft aircraft) => aircraft != null && Provider != null && Provider(aircraft);

    internal static bool Is(Player player) => player != null && Is(player.Aircraft);
}

internal readonly struct OpsAimPreview
{
    public readonly bool Active;
    public readonly byte Family;
    public readonly byte ActionId;
    public readonly bool HasOrigin;
    public readonly float OriginX;
    public readonly float OriginZ;
    public readonly float MaxRangeM;
    public readonly float AoeRadiusM;
    public readonly float PassEtaSeconds;
    public readonly string Title;

    public OpsAimPreview(
        bool active,
        byte family,
        byte actionId,
        bool hasOrigin,
        float originX,
        float originZ,
        float maxRangeM,
        float aoeRadiusM,
        float passEtaSeconds,
        string title)
    {
        Active = active;
        Family = family;
        ActionId = actionId;
        HasOrigin = hasOrigin;
        OriginX = originX;
        OriginZ = originZ;
        MaxRangeM = maxRangeM;
        AoeRadiusM = aoeRadiusM;
        PassEtaSeconds = passEtaSeconds;
        Title = title ?? string.Empty;
    }
}

/// <summary>
/// Shared OPS facts for other features: which units belong to OPS, the armed strike's aim preview, the OPS-without-FOB
/// cheat, free casts and ASAT satellite kills.
/// </summary>
internal static class SupportFrontState
{
    /// <summary>How the unique names of FOB vehicles, of a FOB's defenders and of SOF helicopters and teams begin.</summary>
    internal const string TruckPrefix = "BS_OPS_TRK_", DefenderPrefix = "BS_OPS_DEF_", SofPrefix = "BS_SOF_";

    /// <summary>A working part of a side's OPS: what a contract to hunt OPS is after.</summary>
    internal static bool IsOpsAsset(Unit unit) => Named(unit, TruckPrefix) || Named(unit, SofPrefix);

    /// <summary>A unit OPS put on the map and gives orders to, a FOB's defenders included. Holds for one whose wreck is gone.</summary>
    internal static bool IsOpsUnit(Unit unit) => IsOpsAsset(unit) || Named(unit, DefenderPrefix);

    private static bool Named(Unit unit, string prefix) =>
        !ReferenceEquals(unit, null) && unit.UniqueName != null && unit.UniqueName.StartsWith(prefix, StringComparison.Ordinal);

    private static bool opsWithoutFob;
    private static Action<bool> setOpsWithoutFob;
    private static OpsAimPreview aimPreview;

    /// <summary>When enabled by host cheat in MISC &gt; Cheats, OPS branches and strikes bypass FOB gates.</summary>
    public static bool OpsWithoutFob => opsWithoutFob;

    public static void SyncOpsWithoutFob(bool enabled) => opsWithoutFob = enabled;

    public static void SetOpsWithoutFobFromHost(bool enabled)
    {
        opsWithoutFob = enabled;
        setOpsWithoutFob?.Invoke(enabled);
    }

    public static void BindOpsWithoutFob(Action<bool> onChanged) => setOpsWithoutFob = onChanged;

    public static OpsAimPreview ArmedAimPreview => aimPreview;

    public static void SetAimPreview(OpsAimPreview preview) => aimPreview = preview;

    public static void ClearAimPreview() => aimPreview = default;

    internal static readonly StateSlot<ISupportFrontPort> SupportFrontSlot = new StateSlot<ISupportFrontPort>("Support.Perks");

    internal static class Perks
    {
        public static bool Available => SupportFrontSlot.Available;
        public static int PerkCount { get { ISupportFrontPort p = SupportFrontSlot.Current; return p != null ? p.PerkCount : 0; } }
        public static string PerkLabel(int index) { ISupportFrontPort p = SupportFrontSlot.Current; return p != null ? p.PerkLabel(index) : null; }
        public static bool PerkArmed(int index) { ISupportFrontPort p = SupportFrontSlot.Current; return p != null && p.PerkArmed(index); }
        public static int PerkCooldown(int index) { ISupportFrontPort p = SupportFrontSlot.Current; return p != null ? p.PerkCooldown(index) : 0; }
        public static bool PerkPress(int index) { ISupportFrontPort p = SupportFrontSlot.Current; return p != null && p.PerkPress(index); }

        public static void Bind(ISupportFrontPort port) => SupportFrontSlot.Bind(port);

        public static void Unbind() => SupportFrontSlot.Unbind();
    }

    /// <summary>Server: an air-launched ASAT reached its kill altitude for this faction; Support kills the hostile satellite.</summary>
    internal static class AirAsat
    {
        private static Action<FactionHQ> strike;

        public static void Strike(FactionHQ attacker) => strike?.Invoke(attacker);

        public static void Bind(Action<FactionHQ> handler) => strike = handler;

        public static void Unbind() => strike = null;
    }

    /// <summary>Host: runs an OPS mission at a point for a side at once and for free, and says how it went.</summary>
    public static Func<FactionHQ, WarOpsActionId, GlobalPosition, string> CastHandler;

    public static void ResetForScene()
    {
        opsWithoutFob = false;
        aimPreview = default;
    }

    public static void ClearBindings()
    {
        CastHandler = null;
        CommandPlatform.Provider = null;
        opsWithoutFob = false;
        setOpsWithoutFob = null;
        aimPreview = default;
        SupportFrontSlot.Unbind();
        AirAsat.Unbind();
    }
}
