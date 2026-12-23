using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Wing.Domain.UnitControl;

/// <summary>Where each vehicle of one order parks: five abreast facing the way it came, further rows behind.</summary>
internal static class OrderFormation
{
    public const float Gap = 14f, RowGap = 16f, Clear = 10f;
    private const int Abreast = 5, Slots = 40;

    /// <summary>Slot k as an offset from the clicked point, for a vehicle arriving along (forwardX, forwardZ).</summary>
    public static void Slot(int k, float forwardX, float forwardZ, out float x, out float z)
    {
        float length = MathF.Sqrt(forwardX * forwardX + forwardZ * forwardZ);
        if (length < 1f) { forwardX = 0f; forwardZ = 1f; }
        else { forwardX /= length; forwardZ /= length; }
        int column = k % Abreast, row = k / Abreast;
        float side = (column + 1) / 2 * (column % 2 == 1 ? Gap : -Gap);   // middle, right, left, further right, further left
        x = forwardZ * side - forwardX * row * RowGap;
        z = -forwardX * side - forwardZ * row * RowGap;
    }

    /// <summary>The first slot nobody else is heading for; taken spots are offsets from the clicked point.</summary>
    public static void FreeSlot(float forwardX, float forwardZ, List<(float X, float Z)> taken, out float x, out float z)
    {
        for (int k = 0; k < Slots; k++)
        {
            Slot(k, forwardX, forwardZ, out x, out z);
            bool free = true;
            for (int i = 0; i < taken.Count && free; i++)
            {
                float dx = taken[i].X - x, dz = taken[i].Z - z;
                free = dx * dx + dz * dz >= Clear * Clear;
            }
            if (free) return;
        }
        x = z = 0f;
    }
}
