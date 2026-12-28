namespace BoscaliSummer.Features.Theater.Domain;

internal enum NavalRole { Patrol, Screen, CoastalSupport, Withdraw }

/// <summary>
/// Pure rules for AI warships: the offset position for patrol, screen, coastal support or withdrawal, and whether the host
/// may redirect a ship at all.
/// </summary>
internal static class NavalTask
{
    internal const float AssignmentRadius = 12000f;

    internal static void Position(NavalRole role, float x, float z, int shipId, int leg,
        out float destinationX, out float destinationZ)
    {
        int side = (shipId & 1) == 0 ? 1 : -1;
        int turn = (leg & 1) == 0 ? 1 : -1;
        switch (role)
        {
            case NavalRole.Patrol:
                destinationX = x + side * 1800f;
                destinationZ = z + turn * 2200f;
                break;
            case NavalRole.Screen:
                destinationX = x + side * 1200f;
                destinationZ = z + turn * 900f;
                break;
            case NavalRole.CoastalSupport:
                destinationX = x + side * 600f;
                destinationZ = z + turn * 500f;
                break;
            default:
                destinationX = x + side * 1000f;
                destinationZ = z;
                break;
        }
    }

    internal static bool CanRedirect(bool host, bool commanded, bool holding, bool inCombat,
        bool hasTask) => host && !commanded && !holding && !inCombat && hasTask;

    internal static bool WithinAssignment(float ax, float az, float bx, float bz)
    {
        float dx = ax - bx, dz = az - bz;
        return dx * dx + dz * dz <= AssignmentRadius * AssignmentRadius;
    }
}
