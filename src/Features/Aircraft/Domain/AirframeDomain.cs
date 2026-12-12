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
