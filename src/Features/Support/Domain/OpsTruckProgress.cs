namespace BoscaliSummer.Features.Support.Domain;

internal enum OpsTruckStep { Drive, Advance, Repath }

/// <summary>One inbound leg, sampled in game time even when the server runs at accelerated speed.</summary>
internal struct OpsTruckProgress
{
    private float lastX, lastZ, lastTime, bestDistance, progressAt;
    private int retries;

    internal void Begin(float x, float z, float now, float distance)
    {
        lastX = x;
        lastZ = z;
        lastTime = progressAt = now;
        bestDistance = distance;
        retries = 0;
    }

    internal OpsTruckStep Observe(float x, float z, float now, float goalX, float goalZ, float distance, float waypointRadius)
    {
        float elapsed = now - lastTime;
        float dx = x - lastX, dz = z - lastZ;
        float gx = goalX - lastX, gz = goalZ - lastZ;
        lastX = x;
        lastZ = z;
        lastTime = now;

        // A truck can cross a gate entirely between ticks. A teleport or a long gap is not a drive-through.
        // The final pad always requires a real stop or the normal parking tolerance.
        float lengthSq = dx * dx + dz * dz;
        float limit = 45f * elapsed + 2f;
        if (waypointRadius > 0f && elapsed > 0f && elapsed <= 8f && lengthSq > 0f && lengthSq <= limit * limit)
        {
            float along = (gx * dx + gz * dz) / lengthSq;
            if (along >= 0f && along <= 1f)
            {
                float ex = gx - along * dx, ez = gz - along * dz;
                if (ex * ex + ez * ez <= waypointRadius * waypointRadius) return OpsTruckStep.Advance;
            }
        }

        // Allow ordinary road detours. Retry twice without extending the original arrival deadline.
        if (distance < bestDistance - 4f || now < progressAt)
            Begin(x, z, now, distance);
        float stalled = now - progressAt;
        if (retries < 2 && distance > 12f && (stalled >= 24f || stalled >= 10f && distance > bestDistance + 80f))
        {
            progressAt = now;
            retries++;
            return OpsTruckStep.Repath;
        }
        return OpsTruckStep.Drive;
    }
}
