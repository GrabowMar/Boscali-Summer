using System;

namespace BoscaliSummer.Features.Theater.Domain.DynamicOperations;

internal static class OperationFailure
{
    internal const float AbortMoralePenalty = -1f;

    internal static bool DeliberateAbort(OperationState state) => state == OperationState.Active;

    internal static bool DeliberateAbort(Operation operation) =>
        operation != null && DeliberateAbort(operation.State);

    internal static string DismissalMessage(bool penalised) => penalised
        ? "Contract aborted. Faction morale -1. No money or XP."
        : "Contract dismissed. No reward, no penalty.";
}

internal static class OperationRequestPolicy
{
    public static bool Allows(bool pending, int pendingOperationId, int requestedOperationId, float sinceLastQuery) =>
        (!pending || pendingOperationId <= 0 && requestedOperationId > 0) &&
        (requestedOperationId > 0 || sinceLastQuery >= 2f);

    public static bool Correlated(bool isServer, bool pending, byte protocol, byte expectedProtocol,
        uint scene, uint expectedScene, uint token, uint expectedToken, bool currentConnection, bool sameFaction) =>
        !isServer && pending && protocol == expectedProtocol && scene == expectedScene && token == expectedToken &&
        currentConnection && sameFaction;

    public static bool SelectAccepted(bool actionPending, bool cancel, int pendingId, int activeCardId) =>
        actionPending && !cancel && pendingId > 0 && pendingId == activeCardId;
}

internal static class ContractShares
{
    internal static bool MayCancel(OperationState state, ulong requester, ulong acceptor, bool acceptorPresent) =>
        state != OperationState.Active || acceptor == 0 || acceptor == requester || !acceptorPresent;

    internal static float Share(bool completer, int players, float teamShare)
    {
        if (completer || players <= 1) return 1f;
        return teamShare > 0f ? Math.Min(1f, teamShare) : 0f;
    }

    internal static int Scaled(int amount, float share) =>
        (int)Math.Round(amount * share, MidpointRounding.AwayFromZero);
}

internal static class OperationChains
{
    internal const int MaximumDepth = 2;

    internal static OperationKind? FollowOn(OperationKind completed) => completed switch
    {
        OperationKind.Capture => OperationKind.Defend,
        OperationKind.Recon or OperationKind.SortieReport => OperationKind.Interdict,
        OperationKind.DamageAssessment => OperationKind.Interdict,
        OperationKind.SupplyEscort => OperationKind.SupplyInterdict,
        OperationKind.Jam or OperationKind.ElectronicWarfare => OperationKind.Intercept,
        _ => null
    };

    internal static bool CanSeed(OperationKind completed, int chainDepth) =>
        chainDepth < MaximumDepth && FollowOn(completed) != null;
}

internal static class ContractMarkerLook
{
    public const float LabelSeparation = 50f;

    public const float LabelLerp = 0.2f;
    public const float NudgeSpeedX = 1000f;
    public const float NudgeSpeedY = 300f;
    public const float NudgeDecay = 0.8f;

    public static void Step(ref float offsetX, ref float offsetY, float dx, float dy, float deltaTime)
    {
        offsetX *= NudgeDecay;
        offsetY *= NudgeDecay;
        if (!(dx * dx + dy * dy < LabelSeparation * LabelSeparation)) return;
        if (dy < 0.1f) dy += 5f;
        float length = (float)System.Math.Sqrt(dx * dx + dy * dy);
        if (length <= 0.0001f) return;
        float scale = deltaTime / length;
        offsetX -= dx * scale * NudgeSpeedX;
        offsetY -= dy * scale * NudgeSpeedY;
    }

    public static float Glide(float current, float target) => current + (target - current) * LabelLerp;
}

internal static class SortieFocusRules
{
    internal const float DefaultRadius = 8000f, MinimumRadius = 3000f, MaximumRadius = 15000f, MaximumAnchorMetres = 60000f;

    internal static float ClampRadius(float radius) =>
        !(radius > 0f) ? DefaultRadius : Math.Clamp(radius, MinimumRadius, MaximumRadius);

    internal static bool Allows(FocusRole role, OperationKind kind)
    {
        switch (kind)
        {
            case OperationKind.Capture:
            case OperationKind.SupplyInterdict:
            case OperationKind.ElectronicWarfare:
                return role == FocusRole.Assault;
            case OperationKind.Interdict:
            case OperationKind.Intercept:
            case OperationKind.StrikePost:
                return role == FocusRole.Assault || role == FocusRole.Defend;
            case OperationKind.Jam:
                return role == FocusRole.Assault || role == FocusRole.Recon;
            case OperationKind.Defend:
            case OperationKind.Patrol:
            case OperationKind.RepairCover:
            case OperationKind.SupplyEscort:
            case OperationKind.Rescue:
                return role == FocusRole.Defend;
            case OperationKind.BattlefieldSurvey:
                return role == FocusRole.Defend || role == FocusRole.Recon;
            case OperationKind.Recon:
            case OperationKind.DamageAssessment:
            case OperationKind.SortieReport:
                return role == FocusRole.Recon;
            default:
                return false;
        }
    }

    internal static string ThinBoardStatus(string place)
    {
        string name = string.IsNullOrWhiteSpace(place) ? "THE OPERATION" : place.Trim();
        if (name.Length > SortieLink.MaximumPlace) name = name.Substring(0, SortieLink.MaximumPlace);
        return "No known targets near " + name + " yet. General sorties shown; scout or wait for contact.";
    }
}
