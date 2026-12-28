using System;
using System.Collections.Generic;
using System.Globalization;

namespace BoscaliSummer.Features.Wing.Domain;

internal readonly struct AwardOutcome
{
    public readonly int AppliedXp, PreviousPerkCount, NewPerkCount;
    public readonly bool Promoted;
    public readonly WingRank NewRank;
    public readonly string GainedSummary;

    public AwardOutcome(int appliedXp, int previousPerkCount, int newPerkCount, bool promoted, WingRank newRank, string gainedSummary)
    {
        AppliedXp = appliedXp;
        PreviousPerkCount = previousPerkCount;
        NewPerkCount = newPerkCount;
        Promoted = promoted;
        NewRank = newRank;
        GainedSummary = gainedSummary ?? string.Empty;
    }
}

internal static class PilotCareerRules
{
    public static AwardOutcome ApplyAward(int currentXp, List<PilotPerk> perks, int awardXp, bool fastLearner, Func<int, int> random, out int nextXp)
    {
        WingRank before = PilotPerks.RankFor(currentXp);
        int applied = PilotPerks.Experience(awardXp, fastLearner);
        nextXp = PilotPerks.AddXp(currentXp, applied);
        WingRank after = PilotPerks.RankFor(nextXp);
        int previousPerks = perks != null ? perks.Count : 0;
        if (after == before)
            return new AwardOutcome(applied, previousPerks, previousPerks, false, after, string.Empty);

        if (perks != null && random != null)
            PilotPerks.GrantThroughRank(perks, after, random);
        int currentPerks = perks != null ? perks.Count : 0;
        string gained = string.Empty;
        for (int i = previousPerks; i < currentPerks; i++)
            gained += (i == previousPerks ? ". Gained " : ", ") + PilotPerks.Name(perks[i]);
        return new AwardOutcome(applied, previousPerks, currentPerks, true, after, gained);
    }

    public static int PickUpcomingIndex(int selectedIndex, int count, Func<int, bool> isFree, Func<int, int> xpAt)
    {
        if (count <= 0 || isFree == null || xpAt == null) return -1;
        if (selectedIndex >= 0 && selectedIndex < count && isFree(selectedIndex)) return selectedIndex;
        int best = -1, bestXp = int.MinValue;
        for (int i = 0; i < count; i++)
        {
            if (!isFree(i)) continue;
            int xp = xpAt(i);
            if (best < 0 || xp > bestXp) { best = i; bestXp = xp; }
        }
        return best;
    }

    public static int CompareByXp(int aXp, int aIndex, int bXp, int bIndex)
    {
        int byXp = bXp.CompareTo(aXp);
        return byXp != 0 ? byXp : aIndex.CompareTo(bIndex);
    }

    public static string LossToast(string callsign, string name, WingRank rank, int kills) =>
        callsign + ", " + name + ", was lost. " + PilotPerks.RankName(rank) + ", " + kills + (kills == 1 ? " kill" : " kills");

    public static string LossLog(string callsign, int sorties, int xp, string lastAircraft, string lossCause, string killedBy) =>
        "[Pilot] " + callsign + " lost after " + sorties + " sortie(s), " +
        xp + " XP; aircraft=" + lastAircraft +
        "; cause=" + (lossCause ?? "unknown") +
        "; killer=" + (killedBy ?? "unknown");
}

/// <summary>
/// Rules for getting a downed wing pilot back: why a paid LOCAL SAR search is refused, the Commando escape roll, the
/// countdown text and the rescue messages.
/// </summary>
internal static class SarDecisionRules
{
    public static string FormatCountdown(float seconds)
    {
        int total = (int)Math.Ceiling(seconds);
        return (total / 60).ToString("00", CultureInfo.InvariantCulture) + ":" +
               (total % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    public static string LocalRecoveryRefusal(
        bool pilotMissingOrLost,
        PilotRecoveryStatus status,
        bool hasSurvivor,
        bool recoveryTimerActive,
        bool pendingAircraft,
        bool nativeUnavailableOrDead,
        bool hasNative,
        float cost,
        bool hasPlayer,
        float playerAllocation)
    {
        if (pilotMissingOrLost || !hasSurvivor ||
            (status != PilotRecoveryStatus.Downed && status != PilotRecoveryStatus.Missing))
            return SquadronWords.LocalWhy(PilotStatus.Free, false);
        if (recoveryTimerActive) return SquadronWords.LocalWhy(PilotStatus.LocalSar, false);
        if (pendingAircraft) return SquadronWords.LocalPending;
        if ((hasNative && nativeUnavailableOrDead) || (!hasNative && status != PilotRecoveryStatus.Missing))
            return SquadronWords.LocalGone;
        if (cost > 0f)
        {
            if (!hasPlayer) return SquadronWords.NoFunds;
            if (playerAllocation < cost) return SquadronWords.LocalNeeds(Credits.Text(cost), Credits.Text(playerAllocation));
        }
        return null;
    }

    public static string RescueOutcomeMessage(bool escaped, bool local) =>
        escaped ? "escaped independently and returned to pilot pool"
        : local ? "was recovered locally and returned to pilot pool"
        : "was rescued and returned to pilot pool";

    public static bool TryRollEscape(bool commando, float random01, float now, out float escapeAt)
    {
        float chance = PilotPerks.EscapeChance(commando);
        if (chance > 0f && random01 < chance)
        {
            escapeAt = now + PilotPerks.EscapeDelay;
            return true;
        }
        escapeAt = float.PositiveInfinity;
        return false;
    }
}

internal static class TakeoverRules
{
    public static bool IsCandidate(bool alive, bool released, bool onGround, bool recovering, bool localSim, bool playerControlled) =>
        alive && !released && !onGround && !recovering && localSim && !playerControlled;

    public static string Callsign(int number) =>
        number == 2 ? "TWO" : number == 3 ? "THREE" : number == 4 ? "FOUR" : "#" + number;

    public static string Meta(float fuelLevel, int storesPercent, string rangeText) =>
        "FUEL " + (int)Math.Round(fuelLevel * 100f) + "%     STORES " + storesPercent + "%     RANGE " + rangeText;

    public static string DeclineLabel(bool canRespawn) =>
        canRespawn ? "[R]  NORMAL RESPAWN" : "[R]  ACCEPT DEFEAT";

    public static int CardRows(int candidateCount) => Math.Max(1, (candidateCount + 1) / 2);

    public static float PanelHeight(int rows, float cardsTop, float cardStride, float footerHeight = 46f) =>
        cardsTop + rows * cardStride + footerHeight;
}

internal static class PortraitFramingMath
{
    public static string SelectionKey(in PortraitSelection s) =>
        $"{(int)s.Body}_{s.Face}_{s.Hair}_{s.Uniform}_{s.Accessory}_{s.Backdrop}";

    public static void CropScaleOffset(int sourceW, int sourceH, int targetW, int targetH,
        out float scaleX, out float scaleY, out float offsetX, out float offsetY)
    {
        float aspect = (float)targetW / targetH;
        float have = (float)sourceW / sourceH;
        scaleX = have > aspect ? aspect / have : 1f;
        scaleY = have > aspect ? 1f : have / aspect;
        offsetX = (1f - scaleX) * 0.5f;
        offsetY = (1f - scaleY) * 0.5f;
    }
}
