using System.Collections.Generic;

namespace BoscaliSummer.Features.World.Domain;

// The numbers of the Citadel class arsenal ship that are not in her bundle, from her model (nomodkit naval/citadel, citadel.json).
// Metres; x to starboard, y up, z forward from the ship's origin, which lies amidships and Freeboard over the waterline.
internal static class CitadelLayout
{
    internal const string Key = "BS_Citadel";
    internal const float Freeboard = 7.4f, Mass = 22805000f, CentreOfMassZ = -1.64f;

    // How far under water the game must count every hull part at the drawn draught, and how far under the lift the weight hangs (her
    // metacentric height). The game lifts each part at one point, so that distance is all that keeps her upright.
    internal const float Under = 0.42f, Metacentre = 2.2f;

    // Name in the bundle, the part of the stock destroyer that does its work, the part it hangs on (and is torn off), its share of weight
    // and buoyancy, where that acts, and the parts that flood with it.
    internal static readonly (string Name, string Donor, string On, float Share, float Z, string Beside)[] Parts =
    {
        ("vls_m", "", "", 0.1536f, 4.2f, "vls_f vls_a"),
        ("vls_f", "Hull_CF", "vls_m", 0.1549f, 27.5f, "fore vls_m"),
        ("fore", "Hull_CFF", "vls_f", 0.1738f, 53.46f, "bow vls_f"),
        ("bow", "Hull_CFFF", "fore", 0.0552f, 78.59f, "fore"),
        ("vls_a", "Hull_CR", "vls_m", 0.1536f, -19f, "vls_m machinery"),
        ("machinery", "Hull_CruiseMissileBattery3", "vls_a", 0.1966f, -45.52f, "vls_a stern"),
        ("stern", "Hull_hangarFloor", "machinery", 0.1123f, -73.82f, "machinery"),
        ("bridge", "Hull_Bridge", "fore", 0f, 0f, ""),
        ("mast", "Hull_Radar", "bridge", 0f, 0f, ""),
    };

    // The stock mounts she carries, the part each stands on, and where.
    internal static readonly (string Name, string On, float X, float Y, float Z)[] Mounts =
    {
        ("CIWS_FR", "bridge", 4.9f, 5.95f, 60.9f),
        ("CIWS_FL", "bridge", -4.9f, 5.95f, 60.9f),
        ("CIWS_RR", "machinery", 5.9f, 7.65f, -57f),
        ("CIWS_RL", "machinery", -5.9f, 7.65f, -57f),
        ("turret_F", "bow", 0f, 6.15f, 78f),
        ("SAM_F", "bridge", 0f, 6.3f, 64.4f),
        ("SAM_R", "machinery", 0f, 7.9f, -37f),
    };

    // Twelve blocks of 24 cells, two abreast. The two foremost pairs hold air defence missiles, the others cruise missiles.
    internal const int Pairs = 6, AirDefencePairs = 2, CellsInPair = 48;
    internal const float CellTop = 3.4f;

    // The cells of the pairs from first up to last, in the order they fire: from side to side, so that no two neighbours follow.
    internal static IEnumerable<(float X, float Z)> Cells(int first, int last)
    {
        for (int row = 0; row < 6; row++)
            for (int column = 0; column < 4; column++)
                for (int pair = first; pair < last; pair++)
                    for (int side = 1; side >= -1; side -= 2)
                        yield return (side * (1.5f + (column + 0.5f) * 1.62f), 33f - pair * 11.6f + (row - 2.5f) * 1.62f);
    }
}
