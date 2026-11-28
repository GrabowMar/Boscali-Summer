using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal static class SafeRelocate
    {
        public static float SurfaceProbeHeight = 20f;

        private static readonly FieldInfo ImpactPrev = AccessTools.Field(typeof(ImpactDetector), "velocityPrev");
        private static readonly FieldInfo FuelPrev = AccessTools.Field(typeof(FuelTank), "velocityPrev");

        private static readonly List<Rigidbody> bodies = new List<Rigidbody>();
        private static readonly List<GameObject> objects = new List<GameObject>();

        public static void Move(Aircraft a, WingPose to)
        {
            Transform root = a.transform;

            Vector3 target = to.Pos.ToLocal();
            RaycastHit[] hits = Physics.RaycastAll(target + Vector3.up * SurfaceProbeHeight, Vector3.down, 2f * SurfaceProbeHeight);
            int n = 0;
            float[] ys = new float[hits.Length];
            foreach (RaycastHit hit in hits)
                if (hit.collider != null && !hit.collider.transform.IsChildOf(a.transform)) ys[n++] = hit.point.y;
            float graphY = target.y;
            target.y = SurfacePick.Closest(target.y, ys, n, SurfaceProbeHeight);
            float surfaceY = target.y;
            target += Vector3.up * (a.definition != null ? a.definition.spawnOffset.y : 0f);
            Vector3 fwd = to.Fwd.Horizontal.SqrLength > 1e-4f ? to.Fwd.Horizontal.Normalized.ToUnity() : root.forward;
            Quaternion rest = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(a.definition != null ? a.definition.restRotation : Vector3.zero);

            Transform attitude = a.cockpit != null && a.cockpit.xform != null ? a.cockpit.xform : root;
            Quaternion turn = rest * Quaternion.Inverse(attitude.rotation);
            Vector3 origin = root.position;

            bodies.Clear();
            objects.Clear();
            objects.Add(a.gameObject);
            foreach (Rigidbody rb in a.GetComponentsInChildren<Rigidbody>()) bodies.Add(rb);
            if (a.partLookup != null)
                foreach (UnitPart part in a.partLookup)
                {
                    if (part == null || part.IsDetached()) continue;
                    if (part.rb != null && !bodies.Contains(part.rb)) bodies.Add(part.rb);
                    if (!part.transform.IsChildOf(root)) objects.Add(part.gameObject);
                }
            WingLog.Verbose($"[Ground] relocating {a.definition?.unitName}: {bodies.Count} bodies, {objects.Count - 1} parts apart from it, " +
                                  $"from {origin} to {target} (graph y {graphY:0.00}, surface y {surfaceY:0.00} of {n} hits, offset " +
                                  $"{(a.definition != null ? a.definition.spawnOffset.y : 0f):0.00})");
            foreach (Rigidbody rb in bodies)
            {
                Vector3 p = target + turn * (rb.position - origin);
                Quaternion r = turn * rb.rotation;
                rb.position = p;
                rb.rotation = r;
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;

                if (!rb.transform.IsChildOf(root)) rb.transform.SetPositionAndRotation(p, r);
            }
            root.SetPositionAndRotation(target, rest);
            a.velocityPrev = Vector3.zero;
            if (a.pilots != null)
                foreach (Pilot pilot in a.pilots)
                    if (pilot != null) pilot.velocityPrev = Vector3.zero;
            foreach (GameObject o in objects)
            {
                if (ImpactPrev != null)
                    foreach (ImpactDetector d in o.GetComponentsInChildren<ImpactDetector>(true)) ImpactPrev.SetValue(d, Vector3.zero);
                if (FuelPrev != null)
                    foreach (FuelTank f in o.GetComponentsInChildren<FuelTank>(true)) FuelPrev.SetValue(f, Vector3.zero);
            }
            WingLog.Logger.LogInfo($"[Ground] moved {a.definition.unitName} to ({to.Pos.X:0}, {to.Pos.Z:0}) heading {Vec3.HeadingDeg(to.Fwd):0} (stuck, or towed round at its stand)");
            WingManager.Instance?.StartCoroutine(Watch(a, target));
        }

        private static IEnumerator Watch(Aircraft a, Vector3 target)
        {
            int frame = 0;
            foreach (int at in new[] { 1, 2, 5, 15, 60 })
            {
                while (frame < at)
                {
                    yield return new WaitForFixedUpdate();
                    frame++;
                }
                if (a == null) yield break;
                Rigidbody rb = a.rb;
                WingLog.Verbose($"[Ground] after relocation +{frame} frames: {(a.transform.position - target).magnitude:0.0} m from where it was put, " +
                                      $"v {(rb != null ? rb.velocity.magnitude : 0f):0.0} m/s, w {(rb != null ? rb.angularVelocity.magnitude : 0f):0.00} rad/s, " +
                                      $"pitch {-a.transform.eulerAngles.x:0.0}, radar {a.radarAlt:0.0}, disabled {a.disabled}");
                if (a.disabled) yield break;
            }
        }
    }
}
