using System.Collections.Generic;
using System;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum FighterBayPhase : byte
{
    Empty, Ready, Servicing, Launching, Airborne, Marshal, LineUp, Final, SoftCapture, Clearing, Stowing,
}

internal enum RailgunPhase { Stowed, Opening, Lowering, Deployed, Homing, Raising, Closing }

internal enum DriveMode : byte { Auto, Ev, Hybrid }

internal enum VectorMode : byte { Drone, Plane }

internal static class NightjarHeadroom
{
    // The native view supports lean, head tracking, vertical seat travel and
    // acceleration together. Sample the finished inner roof over the pilot's reach.
    private const float HalfWidth = .24f, Aft = -.12f, Forward = .40f;
    private const int Across = 13, Along = 14;
    private const float EyeClearance = .030f;

    internal static float[] EmptyGrid()
    {
        var grid = new float[Across * Along];
        Array.Fill(grid, float.PositiveInfinity);
        return grid;
    }

    internal static void Include(float[] roof, Vector3[] vertices, int[] indices)
    {
        for (int row = 0; row < Along; row++)
        for (int col = 0; col < Across; col++)
        {
            float x = Mathf.Lerp(-HalfWidth, HalfWidth, col / (Across - 1f));
            float z = Mathf.Lerp(Aft, Forward, row / (Along - 1f));
            float lowest = float.PositiveInfinity;
            for (int i = 0; i < indices.Length; i += 3)
            {
                Vector3 a = vertices[indices[i]];
                Vector3 ab = vertices[indices[i + 1]] - a, ac = vertices[indices[i + 2]] - a;
                float det = ab.x * ac.z - ab.z * ac.x;
                if (Mathf.Abs(det) < 1e-10f) continue;
                float u = ((x - a.x) * ac.z - (z - a.z) * ac.x) / det;
                float v = (ab.x * (z - a.z) - ab.z * (x - a.x)) / det;
                if (u < -.00001f || v < -.00001f || u + v > 1.00001f) continue;
                float y = a.y + u * ab.y + v * ac.y;
                if (y > 0f) lowest = Mathf.Min(lowest, y);
            }
            int sample = row * Across + col;
            roof[sample] = Mathf.Min(roof[sample], lowest - EyeClearance);
        }
    }

    internal static Vector3 Constrain(Vector3 eye, float[] roof)
    {
        eye.x = Mathf.Clamp(eye.x, -HalfWidth, HalfWidth);
        eye.z = Mathf.Clamp(eye.z, Aft, Forward);
        float x = Mathf.InverseLerp(-HalfWidth, HalfWidth, eye.x) * (Across - 1);
        float z = Mathf.InverseLerp(Aft, Forward, eye.z) * (Along - 1);
        int col = Math.Min((int)x, Across - 2), row = Math.Min((int)z, Along - 2);
        int offset = row * Across + col;
        float aft = Mathf.Lerp(roof[offset], roof[offset + 1], x - col);
        float forward = Mathf.Lerp(roof[offset + Across], roof[offset + Across + 1], x - col);
        eye.y = Mathf.Min(eye.y, Mathf.Lerp(aft, forward, z - row));
        return eye;
    }
}

internal static class SkylarkCanopyProfile
{
    private enum Surface { Canopy, Bulkhead, Spine }

    private static readonly (string Name, Surface Surface)[] Layers =
    {
        ("Canopy", Surface.Canopy), ("Canopy_Frame", Surface.Canopy), ("Canopy_Int", Surface.Canopy),
        ("Canopy_Frame_Int", Surface.Canopy), ("Canopy_InternalView", Surface.Canopy), ("Canopy_LOD", Surface.Canopy),
        ("Cockpit_Ext", Surface.Bulkhead), ("Cockpit_Interior", Surface.Bulkhead), ("Fittings_Spine", Surface.Spine)
    };

    internal static void Refit(Transform aircraft, Dictionary<string, Transform> nodes, float size)
    {
        if (!nodes.TryGetValue("CanopyMount", out Transform hinge) || !nodes.TryGetValue("CamPoint", out Transform eye)) return;
        var meshes = new List<(MeshFilter Filter, Surface Surface)>();
        foreach (var layer in Layers)
        {
            if (!nodes.TryGetValue(layer.Name, out Transform node)) continue;
            MeshFilter filter = node.GetComponent<MeshFilter>();

            if (filter == null || filter.sharedMesh == null || !filter.sharedMesh.isReadable) return;
            meshes.Add((filter, layer.Surface));
        }

        float sill = aircraft.InverseTransformPoint(hinge.position).y + .085f * size;
        float eyeStation = aircraft.InverseTransformPoint(eye.position).z;
        foreach (var mesh in meshes) Warp(aircraft, mesh.Filter, mesh.Surface, sill, eyeStation, size);
    }

    private static void Warp(Transform aircraft, MeshFilter filter, Surface surface, float sill, float eyeStation, float size)
    {
        Mesh source = filter.sharedMesh;
        Vector3[] vertices = source.vertices;
        Vector3[] normals = source.normals;
        Vector4[] tangents = source.tangents;
        Matrix4x4 toAir = aircraft.worldToLocalMatrix * filter.transform.localToWorldMatrix;
        Matrix4x4 toMesh = toAir.inverse;
        Matrix4x4 normalToAir = toMesh.transpose, normalToMesh = toAir.transpose;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 point = toAir.MultiplyPoint3x4(vertices[i]);
            float aboveSill = point.y - sill;
            float station = (point.z - eyeStation) / size;

            if (aboveSill <= 0f || (surface == Surface.Bulkhead && station > -.50f)) continue;
            float compression = Compression(station, surface);
            point.y -= compression * aboveSill;
            vertices[i] = toMesh.MultiplyPoint3x4(point);

            float slopeY = 1f - compression;
            const float sample = .001f;
            float slopeZ = -aboveSill * (Compression(station + sample, surface) - Compression(station - sample, surface)) / (2f * sample * size);
            if (normals.Length == vertices.Length)
            {
                Vector3 normal = normalToAir.MultiplyVector(normals[i]);
                normal.y /= slopeY;
                normal.z -= slopeZ * normal.y;
                normals[i] = normalToMesh.MultiplyVector(normal).normalized;
            }
            if (tangents.Length == vertices.Length)
            {
                Vector4 original = tangents[i];
                Vector3 tangent = toAir.MultiplyVector(new Vector3(original.x, original.y, original.z));
                tangent.y = tangent.y * slopeY + tangent.z * slopeZ;
                tangent = toMesh.MultiplyVector(tangent).normalized;
                tangents[i] = new Vector4(tangent.x, tangent.y, tangent.z, original.w);
            }
        }

        Mesh profile = UnityEngine.Object.Instantiate(source);
        profile.name = source.name + "_FlightProfile";
        profile.vertices = vertices;
        if (normals.Length == vertices.Length) profile.normals = normals;
        else profile.RecalculateNormals();
        if (tangents.Length == vertices.Length) profile.tangents = tangents;
        profile.RecalculateBounds();
        filter.sharedMesh = profile;
    }

    private static float Compression(float station, Surface surface)
    {
        if (surface == Surface.Spine)
        {
            float blend = Mathf.InverseLerp(-1.55f, -.70f, station);
            return .25f * blend + .02f * Mathf.Sin(Mathf.PI * blend);
        }

        float aft = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-.64f, -.22f, station));
        float fore = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.20f, .96f, station));
        return .135f + .115f * aft + .235f * fore;
    }
}

internal sealed class SkylarkHinge
{
    private readonly Transform node;
    private readonly Quaternion rest;
    private readonly Vector3 restPosition, axis, slide;
    private readonly float angle;

    internal float Amount { get; private set; }

    internal SkylarkHinge(Transform aircraft, Transform node, Vector3 axis, float angle, Vector3 slide = default)
    {
        this.node = node;
        this.angle = angle;
        rest = node.localRotation;
        restPosition = node.localPosition;
        this.axis = node.parent.InverseTransformDirection(aircraft.TransformDirection(axis));
        this.slide = node.parent.InverseTransformVector(aircraft.TransformVector(slide));
    }

    internal bool Step(float target, float seconds, float deltaTime)
    {
        if (Amount == target) return false;
        Set(Mathf.MoveTowards(Amount, target, deltaTime / seconds));
        return true;
    }

    internal void Set(float target)
    {
        Amount = Mathf.Clamp01(target);
        node.SetLocalPositionAndRotation(restPosition + slide * Amount, Quaternion.AngleAxis(angle * Amount, axis) * rest);
    }
}
