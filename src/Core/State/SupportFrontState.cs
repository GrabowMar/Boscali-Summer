using System;
using NuclearOption.Networking;

namespace BoscaliSummer.Core.State;

internal static class CommandPlatform
{
    internal const float RangeFactor = 1.5f, CostFactor = .85f, CooldownFactor = .8f;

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

internal static class SupportFrontState
{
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

    internal static class Perks
    {

        private static Func<int> perkCount;
        private static Func<int, string> perkLabel;
        private static Func<int, bool> perkArmed;
        private static Func<int, int> perkCooldown;
        private static Action<int> perkPress;

        public static bool Available => perkCount != null;
        public static int PerkCount => perkCount != null ? perkCount() : 0;
        public static string PerkLabel(int index) => perkLabel != null ? perkLabel(index) : null;
        public static bool PerkArmed(int index) => perkArmed != null && perkArmed(index);
        public static int PerkCooldown(int index) => perkCooldown != null ? perkCooldown(index) : 0;
        public static void PerkPress(int index) => perkPress?.Invoke(index);

        public static void Unbind()
        {
            perkCount = null;
            perkLabel = null;
            perkArmed = null;
            perkCooldown = null;
            perkPress = null;
        }
    }

    /// <summary>Server: an air-launched ASAT reached its kill altitude for this faction; Support kills the hostile satellite.</summary>
    internal static class AirAsat
    {
        private static Action<FactionHQ> strike;

        public static void Strike(FactionHQ attacker) => strike?.Invoke(attacker);

        public static void Bind(Action<FactionHQ> handler) => strike = handler;

        public static void Unbind() => strike = null;
    }

    public static Func<byte, GlobalPosition, string> CastHandler;

    public static string CastAt(byte actionId, GlobalPosition target) =>
        CastHandler != null ? CastHandler(actionId, target) : null;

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
        Perks.Unbind();
        AirAsat.Unbind();
    }
}
