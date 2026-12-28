using UnityEngine;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Game;

/// <summary>
/// Raycasts for the ground height below a point or along the flight path in the coming seconds, and checks whether a spot
/// is dry land and how steep it is for a helicopter landing.
/// </summary>
internal static class TerrainProbe
{
    public static readonly float[] LookAheadSeconds = { 0f, 2f, 5f, 10f }, FarSeconds = { 15f, 20f, 30f };
    private const float CastHeight = 5000f;

    public static float GroundY(Vec3 at)
    {
        Vector3 local = at.ToLocal();
        var origin = new Vector3(local.x, local.y + CastHeight, local.z);
        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 2f * CastHeight + System.Math.Abs(at.Y), PhysicsLayers.StaticsMask))
            return System.Math.Max(0f, hit.point.GlobalY());
        return 0f;
    }

    public static bool Landing(Vec3 at, out float groundY, out float normalY)
    {
        Vector3 local = at.ToLocal();
        var origin = new Vector3(local.x, local.y + CastHeight, local.z);
        groundY = 0f;
        normalY = 0f;
        if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 2f * CastHeight + System.Math.Abs(at.Y), PhysicsLayers.StaticsMask))
            return false;
        groundY = hit.point.GlobalY();
        normalY = hit.normal.y;
        return groundY > 0.5f;
    }

    public static float LookAhead(Vec3 pos, Vec3 vel) => LookAhead(pos, vel, out _);

    public static float LookAhead(Vec3 pos, Vec3 vel, out float near)
    {
        Vec3 h = vel.Horizontal;
        float top = 0f;
        near = 0f;
        for (int i = 0; i < LookAheadSeconds.Length; i++)
        {
            top = System.Math.Max(top, GroundY(pos + h * LookAheadSeconds[i]));
            if (i == 1) near = top;
        }
        return top;
    }

    public static float LookAheadFar(Vec3 pos, Vec3 vel)
    {
        Vec3 h = vel.Horizontal;
        float top = 0f;
        for (int i = 0; i < FarSeconds.Length; i++) top = System.Math.Max(top, GroundY(pos + h * FarSeconds[i]));
        return top;
    }
}
