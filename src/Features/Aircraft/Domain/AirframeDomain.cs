using BoscaliSummer.Core.Math;
using System.Collections.Generic;
using System;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum FighterBayPhase : byte
{
    Empty, Ready, Servicing, Launching, Airborne, Marshal, LineUp, Final, SoftCapture, Clearing, Stowing,
}

internal enum BellyGunPhase { Stowed, Opening, Lowering, Deployed, Homing, Raising, Closing }

// Laying a gun on a moving carrier: the round keeps the carrier's speed and sinks on the way.
internal static class GunLay
{
    // Seconds a round takes for `range` metres and how far it falls on the way. It loses the same share of its speed on
    // every metre (BulletSim), so both have an exact answer.
    private static void Flight(double range, double speed, double loss, double gravity, out float time, out float fall)
    {
        double x = loss * range, rate = loss * speed;
        double t = x < 1e-6 ? range / speed : (Math.Exp(x) - 1d) / rate;
        time = (float)t;
        fall = (float)((double)Scalar.Pull * gravity * (x < 1e-6 ? .5d * t * t : (Math.Exp(2d * x) - 1d - 2d * x) / (4d * rate * rate)));
    }

    // Where a round is after `range` metres, seen from the muzzle of a gun on a moving carrier.
    internal static Vector3 Reach(Vector3 barrel, float range, Vector3 carrier, float muzzle, float drag, float gravity)
    {
        Vector3 velocity = carrier + barrel.normalized * muzzle;
        float speed = velocity.magnitude;
        Flight(range, speed, drag / muzzle, gravity, out _, out float fall);
        return velocity * (range / speed) + Vector3.down * fall;
    }

    // The barrel line, as long as the range, that puts a round on a target `way` from the muzzle.
    internal static Vector3 Aim(Vector3 way, Vector3 pace, Vector3 surge, Vector3 carrier, float muzzle, float drag, float gravity)
    {
        Vector3 meet = way, barrel = way;
        for (int i = 0; i < 5; i++)
        {
            Vector3 along = meet.normalized;
            float with = Vector3.Dot(along, carrier);
            float speed = with + Mathf.Sqrt(Mathf.Max(muzzle * muzzle - carrier.sqrMagnitude + with * with, 1f));
            barrel = along * speed - carrier;
            Flight(meet.magnitude, speed, drag / muzzle, gravity, out float time, out float fall);
            meet = way + pace * time + surge * (.5f * time * time) + Vector3.up * fall;
        }
        return barrel.normalized * way.magnitude;
    }
}

internal enum DriveMode : byte { Auto, Ev, Hybrid }

internal enum VectorMode : byte { Drone, Plane }

/// <summary>
/// Stops the pilot's eye from going through the Nightjar cockpit roof: samples the ceiling mesh into a height grid and
/// holds head movement and lean below it.
/// </summary>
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

/// <summary>
/// Decides which procedural airframe and cockpit meshes are safe to mark GPU-only after template refit finishes,
/// preserving glass panes for rain drops and display quads measured on first cockpit entry or taxi.
/// </summary>
internal static class AirframeMeshPolicy
{
    internal static bool ShouldUploadSkylarkMesh(string meshName) =>
        !string.IsNullOrEmpty(meshName) &&
        !string.Equals(meshName, "Canopy_Int", StringComparison.Ordinal) &&
        !string.Equals(meshName, "Canopy", StringComparison.Ordinal) &&
        !string.Equals(meshName, "Canopy_InternalView", StringComparison.Ordinal);

    internal static bool ShouldUploadNightjarCockpitPart(string partName) =>
        !string.IsNullOrEmpty(partName) &&
        !string.Equals(partName, "MainDisplay", StringComparison.Ordinal) &&
        !string.Equals(partName, "MainFlightDisplay", StringComparison.Ordinal) &&
        !string.Equals(partName, "PortDisplay", StringComparison.Ordinal) &&
        !string.Equals(partName, "StarboardDisplay", StringComparison.Ordinal) &&
        !string.Equals(partName, "PortGlazing", StringComparison.Ordinal) &&
        !string.Equals(partName, "StarboardGlazing", StringComparison.Ordinal);
}
