namespace BoscaliSummer.Features.Support.Domain;

/// <summary>
/// The guns need eyes. Rounds go only for enemies the side has found: one it sees, or that has not moved since, is hit
/// where it stands; one that has slipped away is shelled where it was last seen; with nothing found the salvo covers the area.
/// </summary>
internal static class OpsGunnery
{
    public const float FoundSpreadM = 38f, LostSpreadM = 110f;
    /// <summary>How far a unit may have moved from its last sighting and still be hit where it was.</summary>
    public const float FoundWithinM = 50f;

    /// <summary>
    /// What a guided round takes first: a target somebody lases for it, else the best one near the aim point. 100 points are
    /// worth 5 km, the least radius of a call, so a better kind of target only wins when it is about as near.
    /// </summary>
    public static float PrecisionScore(float distanceM, bool lased, bool radar, bool airDefence, bool opsUnitOrGun, bool site) =>
        100f - distanceM / 50f + (lased ? 300f : 0f) + (radar ? 60f : 0f) + (airDefence ? 50f : opsUnitOrGun ? 45f : site ? 35f : 0f);

    /// <summary>What the pilot hears about the aim: found targets, only old sightings, or none.</summary>
    public static string EyesNote(int found, int lost) =>
        found > 0 ? found + (found == 1 ? " target found" : " targets found")
        : lost > 0 ? lost + (lost == 1 ? " last sighting" : " last sightings")
        : "no eyes on target, area fire";
}
