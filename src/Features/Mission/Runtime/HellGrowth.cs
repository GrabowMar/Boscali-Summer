using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Mission.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Lightweight GPU-instanced Voidspawn Fold architecture and organic motion driver. Builds 3 solid ossuary Anchor Pad
/// colliders plus 6 <see cref="Graphics.DrawMeshInstanced"/> batches covering scalloped ossuary floating islands with
/// hanging spine-roots, breathing curved calcified ribcage arches, gently swaying hanging abyssal stalks, and drifting
/// chitin cover spurs with zero per-frame GC allocations.
/// </summary>
internal static class HellGrowth
{
    private const int MaxBatch = 1023;

    internal static int Count { get; private set; }
    internal static int Forms { get; private set; }
    internal static int LastDrawCalls { get; private set; }

    internal static Handle CreateFold(Transform parent, FoldLayoutData layout)
    {
        if (parent == null || layout == null) return null;
        var handle = new Handle();
        try
        {
            handle.BuildFold(parent, layout);
            return handle;
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning("[Spooktober] Fold architecture build: " + e.Message);
            handle.Dispose();
            return null;
        }
    }

    internal sealed class Handle : IDisposable
    {
        private readonly struct PlateauInstance
        {
            public readonly Vector3 BasePos;
            public readonly Quaternion BaseRot;
            public readonly Vector3 Scale;
            public readonly float ShiftLift;
            public readonly float ShiftTiltDeg;
            public readonly float BobPhase;
            public readonly float BobAmp;

            public PlateauInstance(Vector3 pos, Quaternion rot, Vector3 scale, float lift, float tilt, float phase, float bob)
            {
                BasePos = pos;
                BaseRot = rot;
                Scale = scale;
                ShiftLift = lift;
                ShiftTiltDeg = tilt;
                BobPhase = phase;
                BobAmp = bob;
            }
        }

        private readonly struct RingInstance
        {
            public readonly Vector3 Center;
            public readonly Quaternion AxisRot;
            public readonly float Radius;
            public readonly float SpinRateDeg;
            public readonly float Phase;

            public RingInstance(Vector3 center, Quaternion axisRot, float radius, float spinRateDeg, float phase)
            {
                Center = center;
                AxisRot = axisRot;
                Radius = radius;
                SpinRateDeg = spinRateDeg;
                Phase = phase;
            }
        }

        private readonly struct CeilingInstance
        {
            public readonly Vector3 TopPos;
            public readonly Quaternion Rot;
            public readonly Vector3 Scale;
            public readonly float Phase;

            public CeilingInstance(Vector3 topPos, Quaternion rot, Vector3 scale, float phase)
            {
                TopPos = topPos;
                Rot = rot;
                Scale = scale;
                Phase = phase;
            }
        }

        private readonly struct MonolithInstance
        {
            public readonly Vector3 BasePos;
            public readonly Quaternion BaseRot;
            public readonly Vector3 Scale;
            public readonly float BobAmp;
            public readonly float BobPhase;
            public readonly float ShiftLift;
            public readonly float CoverRadius;

            public MonolithInstance(Vector3 pos, Quaternion rot, Vector3 scale, float bobAmp, float bobPhase, float lift, float coverR)
            {
                BasePos = pos;
                BaseRot = rot;
                Scale = scale;
                BobAmp = bobAmp;
                BobPhase = bobPhase;
                ShiftLift = lift;
                CoverRadius = coverR;
            }
        }

        private Transform ownerRoot;
        private GameObject anchorPadsRoot;
        private FoldLayoutData layout;

        private readonly List<PlateauInstance>[] plateauBuckets = { new List<PlateauInstance>(16), new List<PlateauInstance>(16), new List<PlateauInstance>(16) };
        private readonly Matrix4x4[][] plateauMatrices = new Matrix4x4[3][];

        private RingInstance[] rings = Array.Empty<RingInstance>();
        private Matrix4x4[] ringMatrices = Array.Empty<Matrix4x4>();

        private CeilingInstance[] ceilings = Array.Empty<CeilingInstance>();
        private Matrix4x4[] ceilingMatrices = Array.Empty<Matrix4x4>();

        private MonolithInstance[] monoliths = Array.Empty<MonolithInstance>();
        private Matrix4x4[] monolithMatrices = Array.Empty<Matrix4x4>();

        private float spatialShiftTarget;
        private float spatialShift;
        private float unravel;
        private int forms;
        private bool counted, disposed;

        internal int TotalInstances => forms;
        internal float SpatialShift01 => spatialShift;
        internal int AnchorPadCount { get; private set; }

        private float Shifted => spatialShift * spatialShift * (3f - 2f * spatialShift);

        internal void TriggerSpatialShift() => spatialShiftTarget = 1f;

        internal void SetUnravel(float unravel01) => unravel = Mathf.Clamp01(unravel01);

        internal void BuildFold(Transform parent, FoldLayoutData foldLayout)
        {
            ownerRoot = parent;
            layout = foldLayout;

            anchorPadsRoot = new GameObject("Fold Ossuary Anchor Pads");
            anchorPadsRoot.transform.SetParent(parent, false);
            counted = true;
            Count++;

            Material[] mats = SpookAssets.FoldSurfaceMaterials;
            Material padMat = mats != null && mats.Length > 0 ? mats[0] : null;
            PhysicsMaterial terrainPhys = GameAssets.i != null ? GameAssets.i.terrainMaterial : null;

            // 1. Ossuary Islands: Anchor Pads get solid colliders (3 GameObjects); all other islands are GPU-instanced.
            FoldPlateau[] allPlateaus = foldLayout.Plateaus;
            int padIndex = 0;
            for (int i = 0; i < allPlateaus.Length; i++)
            {
                FoldPlateau p = allPlateaus[i];
                Vector3 pos = ToUnity(p.Center);
                Quaternion rot = Quaternion.Euler(p.TiltXDeg, p.YawDeg, p.TiltZDeg);
                Vector3 scale = new Vector3(p.RadiusX, p.Thickness, p.RadiusZ);
                int variant = p.Sides == 4 ? 0 : p.Sides == 6 ? 1 : 2;

                if (p.IsAnchorPad)
                {
                    Mesh padMesh = FoldMeshKit.Plateau(padIndex % 3);
                    var padGo = new GameObject("AnchorPad_" + padIndex, typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider));
                    padGo.layer = PhysicsLayers.Statics;
                    padGo.transform.SetParent(anchorPadsRoot.transform, false);
                    padGo.transform.localPosition = pos;
                    padGo.transform.localRotation = rot;
                    padGo.transform.localScale = scale;
                    padGo.GetComponent<MeshFilter>().sharedMesh = padMesh;

                    MeshRenderer mr = padGo.GetComponent<MeshRenderer>();
                    if (padMat != null) mr.sharedMaterial = padMat;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;

                    MeshCollider mc = padGo.GetComponent<MeshCollider>();
                    mc.sharedMesh = padMesh;
                    mc.sharedMaterial = terrainPhys;

                    padIndex++;
                    AnchorPadCount++;
                    forms++;
                }
                else
                {
                    float phase = p.OrganicPhase;
                    float lift = 48f + p.SpineRootDepth * 60f;
                    float tilt = ((i & 1) == 0 ? 1f : -1f) * (3.5f + p.LobeIrregularity * 18f);
                    float bob = p.IsCrossSpan ? 4.2f : 7.0f;
                    plateauBuckets[variant].Add(new PlateauInstance(pos, rot, scale, lift, tilt, phase, bob));
                    forms++;
                }
            }

            for (int v = 0; v < 3; v++)
                plateauMatrices[v] = new Matrix4x4[Mathf.Min(plateauBuckets[v].Count, MaxBatch)];

            // 2. Colossal curved calcified ribcage fly-through arches.
            FoldRing[] allRings = foldLayout.Rings;
            int ringCount = Mathf.Min(allRings.Length, MaxBatch);
            rings = new RingInstance[ringCount];
            ringMatrices = new Matrix4x4[ringCount];
            for (int i = 0; i < ringCount; i++)
            {
                FoldRing r = allRings[i];
                Vector3 axis = ToUnity(r.Axis);
                if (axis.sqrMagnitude < 1e-4f) axis = Vector3.forward;
                Quaternion axisRot = Quaternion.LookRotation(axis.normalized, Vector3.up) * Quaternion.Euler(0f, 0f, r.CurveTwistDeg);
                rings[i] = new RingInstance(ToUnity(r.Center), axisRot, r.OuterRadius, r.SpinRateDeg, r.SwayPhase);
                forms++;
            }

            // 3. Hanging tapering abyssal stalks descending from upper indigo nebula.
            FoldCeilingTower[] allCeilings = foldLayout.CeilingTowers;
            int ceilCount = Mathf.Min(allCeilings.Length, MaxBatch);
            ceilings = new CeilingInstance[ceilCount];
            ceilingMatrices = new Matrix4x4[ceilCount];
            for (int i = 0; i < ceilCount; i++)
            {
                FoldCeilingTower c = allCeilings[i];
                Vector3 scale = new Vector3(c.HalfWidthX * 2f, c.DropLength, c.HalfWidthZ * 2f);
                Quaternion rot = Quaternion.Euler(c.StalkCurvature * 24f, c.YawDeg, -c.StalkCurvature * 14f);
                ceilings[i] = new CeilingInstance(ToUnity(c.TopAnchor), rot, scale, c.SwayPhase);
                forms++;
            }

            // 4. Floating calcified chitin cover spurs.
            FoldMonolith[] allMonoliths = foldLayout.Monoliths;
            int monoCount = Mathf.Min(allMonoliths.Length, MaxBatch);
            monoliths = new MonolithInstance[monoCount];
            monolithMatrices = new Matrix4x4[monoCount];
            for (int i = 0; i < monoCount; i++)
            {
                FoldMonolith m = allMonoliths[i];
                Vector3 scale = new Vector3(m.HalfExtents.X * 2f, m.HalfExtents.Y * 2f, m.HalfExtents.Z * 2f);
                Quaternion rot = Quaternion.Euler(m.PitchDeg + m.CurveLean * 28f, m.YawDeg, m.RollDeg);
                float lift = 68f + (i % 6) * 18f;
                float coverR = Mathf.Max(HellRules.AnomalyPulseCoverRadius, m.BoundingRadius + 140f);
                monoliths[i] = new MonolithInstance(ToUnity(m.Center), rot, scale, m.BobAmplitude, m.SwayPhase, lift, coverR);
                forms++;
            }

            Forms += forms;
        }

        /// <summary>Updates organic pelagic sway / Spatial Shift and submits GPU-instanced batches for this frame.</summary>
        internal void Render(float now, float dt)
        {
            if (disposed || ownerRoot == null) return;
            if (Application.isBatchMode) return;

            spatialShift = Mathf.MoveTowards(spatialShift, spatialShiftTarget, Mathf.Clamp(dt, 0f, 0.1f) * 0.28f);
            float shiftEased = Shifted;
            float unravelLift = unravel * unravel;

            Material[] mats = SpookAssets.FoldSurfaceMaterials;
            if (mats == null || mats.Length < 2 || mats[0] == null) return;
            Material chitinMat = mats[0];
            Material veinMat = mats[1] != null ? mats[1] : chitinMat;
            bool instanced = SystemInfo.supportsInstancing && chitinMat.enableInstancing;
            Matrix4x4 rootWorld = ownerRoot.localToWorldMatrix;

            int draws = 0;

            // 1. Scalloped ossuary islands (3 variant batches).
            for (int v = 0; v < 3; v++)
            {
                List<PlateauInstance> bucket = plateauBuckets[v];
                int count = Mathf.Min(bucket.Count, plateauMatrices[v].Length);
                if (count == 0) continue;
                Matrix4x4[] arr = plateauMatrices[v];
                for (int i = 0; i < count; i++)
                {
                    PlateauInstance p = bucket[i];
                    float bob = Mathf.Sin(now * 0.44f + p.BobPhase) * p.BobAmp;
                    float yOff = bob + shiftEased * p.ShiftLift + unravelLift * (145f + p.ShiftLift);
                    float gentlePitch = Mathf.Sin(now * 0.31f + p.BobPhase) * 1.1f;
                    float shiftTilt = p.ShiftTiltDeg * (shiftEased + unravelLift * 2.2f);
                    Quaternion dynRot = p.BaseRot * Quaternion.Euler(gentlePitch + shiftTilt, unravelLift * 18f, -shiftTilt * 0.6f);
                    arr[i] = rootWorld * Matrix4x4.TRS(p.BasePos + new Vector3(0f, yOff, 0f), dynRot, p.Scale);
                }
                SubmitBatch(FoldMeshKit.Plateau(v), 0, chitinMat, arr, count, instanced, ref draws);
            }

            // 2. Rings of rock to fly through (submesh 0 rock and sinew, submesh 1 the thread of light round the bore).
            if (rings.Length > 0)
            {
                float spinMult = 1f + shiftEased * 0.55f + unravelLift * 1.25f;
                for (int i = 0; i < rings.Length; i++)
                {
                    RingInstance r = rings[i];
                    float roll = (now * r.SpinRateDeg * spinMult + r.Phase * 40f) % 360f;
                    float bob = Mathf.Sin(now * 0.38f + r.Phase) * (2.4f + unravelLift * 30f);
                    Quaternion rot = r.AxisRot * Quaternion.Euler(0f, 0f, roll);
                    ringMatrices[i] = rootWorld * Matrix4x4.TRS(r.Center + new Vector3(0f, bob, 0f), rot, Vector3.one * r.Radius);
                }
                Mesh ringMesh = FoldMeshKit.GeodesicRing;
                SubmitBatch(ringMesh, 0, chitinMat, ringMatrices, rings.Length, instanced, ref draws);
                if (ringMesh.subMeshCount > 1)
                    SubmitBatch(ringMesh, 1, veinMat, ringMatrices, rings.Length, instanced, ref draws);
            }

            // 3. Rocks that hang from above, nearly still.
            if (ceilings.Length > 0)
            {
                for (int i = 0; i < ceilings.Length; i++)
                {
                    CeilingInstance c = ceilings[i];
                    float yDrop = -shiftEased * 48f + Mathf.Sin(now * 0.22f + c.Phase) * 4.2f + unravelLift * 220f;
                    float swayX = Mathf.Sin(now * 0.25f + c.Phase) * 0.6f;
                    float swayZ = Mathf.Cos(now * 0.21f + c.Phase * 1.3f) * 0.6f;
                    Quaternion rot = c.Rot * Quaternion.Euler(swayX, 0f, swayZ);
                    ceilingMatrices[i] = rootWorld * Matrix4x4.TRS(c.TopPos + new Vector3(0f, yDrop, 0f), rot, c.Scale);
                }
                SubmitBatch(FoldMeshKit.CeilingMonolith, 0, chitinMat, ceilingMatrices, ceilings.Length, instanced, ref draws);
            }

            // 4. Floating rocks, the cover from a pulse.
            if (monoliths.Length > 0)
            {
                for (int i = 0; i < monoliths.Length; i++)
                {
                    MonolithInstance m = monoliths[i];
                    float bob = Mathf.Sin(now * (0.42f + shiftEased * 0.25f) + m.BobPhase) * (m.BobAmp * 0.65f);
                    float yOff = bob + shiftEased * m.ShiftLift + unravelLift * (180f + m.ShiftLift * 1.5f);
                    Quaternion rot = m.BaseRot * Quaternion.Euler(
                        Mathf.Sin(now * 0.26f + m.BobPhase) * 2.2f,
                        (now * (2.5f + shiftEased * 4f) + m.BobPhase * 15f) % 360f,
                        0f);
                    monolithMatrices[i] = rootWorld * Matrix4x4.TRS(m.BasePos + new Vector3(0f, yOff, 0f), rot, m.Scale);
                }
                SubmitBatch(FoldMeshKit.FloatingSlab, 0, chitinMat, monolithMatrices, monoliths.Length, instanced, ref draws);
            }

            LastDrawCalls = draws;
        }

        /// <summary>
        /// Whether the pilot is safe from a pulse: high enough, behind a floating or hanging rock, or with an island in between.
        /// Rocks are taken where they stand now, after the shift.
        /// </summary>
        internal bool IsShieldedFromPulse(Vector3 playerLocal, Vector3 pulseOriginLocal)
        {
            if (playerLocal.y >= HellRules.AnomalyPulseSafeAltitude) return true;

            for (int i = 0; i < monoliths.Length; i++)
            {
                MonolithInstance m = monoliths[i];
                if (HellRules.Covered(ToVec(playerLocal), ToVec(pulseOriginLocal), ToVec(m.BasePos + Vector3.up * (Shifted * m.ShiftLift)), m.CoverRadius)) return true;
            }

            if (layout != null)
            {
                FoldCeilingTower[] towers = layout.CeilingTowers;
                for (int i = 0; i < towers.Length; i++)
                {
                    FoldCeilingTower c = towers[i];
                    float dx = playerLocal.x - c.TopAnchor.X;
                    float dz = playerLocal.z - c.TopAnchor.Z;
                    float r = c.BoundingRadiusXZ + 180f;
                    if (dx * dx + dz * dz <= r * r && playerLocal.y >= c.BottomY - 220f && playerLocal.y <= c.TopAnchor.Y + 120f
                        && dx * (c.TopAnchor.X - pulseOriginLocal.x) + dz * (c.TopAnchor.Z - pulseOriginLocal.z) >= 0f)
                        return true;
                }

                Vector3 seg = playerLocal - pulseOriginLocal;
                float segLenSq = seg.sqrMagnitude;
                if (segLenSq > 100f)
                {
                    for (int v = 0; v < plateauBuckets.Length; v++)
                    for (int i = 0; i < plateauBuckets[v].Count; i++)
                    {
                        PlateauInstance p = plateauBuckets[v][i];
                        Vector3 pc = p.BasePos + new Vector3(0f, Shifted * p.ShiftLift - p.Scale.y * 0.35f, 0f);
                        float t = Mathf.Clamp01(Vector3.Dot(pc - pulseOriginLocal, seg) / segLenSq);
                        if (t <= 0.08f || t >= 0.96f) continue;
                        Vector3 closest = pulseOriginLocal + seg * t;
                        float dx = closest.x - pc.x;
                        float dz = closest.z - pc.z;
                        float dy = closest.y - pc.y;
                        float rad = Mathf.Max(p.Scale.x, p.Scale.z) * 0.85f;
                        if (dx * dx + dz * dz <= rad * rad && Mathf.Abs(dy) <= p.Scale.y * 0.75f)
                            return true;
                    }
                }
            }
            return false;
        }

        private static void SubmitBatch(Mesh mesh, int submesh, Material material, Matrix4x4[] matrices, int count, bool instanced, ref int draws)
        {
            if (mesh == null || material == null || count <= 0) return;
            if (instanced)
            {
                Graphics.DrawMeshInstanced(mesh, submesh, material, matrices, count, null, ShadowCastingMode.Off, false, 0);
                draws++;
            }
            else
            {
                for (int i = 0; i < count; i++)
                    Graphics.DrawMesh(mesh, matrices[i], material, 0, null, submesh, null, ShadowCastingMode.Off, false);
                draws += count;
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (anchorPadsRoot != null) Object.Destroy(anchorPadsRoot);
            anchorPadsRoot = null;
            ownerRoot = null;
            layout = null;
            for (int v = 0; v < 3; v++)
            {
                plateauBuckets[v].Clear();
                plateauMatrices[v] = null;
            }
            rings = Array.Empty<RingInstance>();
            ringMatrices = Array.Empty<Matrix4x4>();
            ceilings = Array.Empty<CeilingInstance>();
            ceilingMatrices = Array.Empty<Matrix4x4>();
            monoliths = Array.Empty<MonolithInstance>();
            monolithMatrices = Array.Empty<Matrix4x4>();
            Forms -= forms;
            forms = 0;
            AnchorPadCount = 0;
            LastDrawCalls = 0;
            if (counted) { Count--; counted = false; }
        }
    }

    private static Vector3 ToUnity(Vec3 v) => new Vector3(v.X, v.Y, v.Z);
    private static Vec3 ToVec(Vector3 v) => new Vec3(v.x, v.y, v.z);
}
