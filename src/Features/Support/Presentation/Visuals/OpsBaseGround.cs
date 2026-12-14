using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals;

/// <summary>
/// Builds ONE continuous, terrain-draped FOB-wide ground surface covering the entire adaptive 12-sided compound
/// (bulldozed compacted earth, smooth curved ring roads &amp; N/S MSR with wheel tracks, central octagonal command
/// courtyard, seamlessly graded radial plot bays with weathered yellow vehicle stalls, logistics aprons, and an
/// organic ground-buried perimeter edge). Replaces individual square floor slabs with a single draw call.
/// </summary>
internal static class OpsBaseGround
{
    private const int Sectors = 96;
    private const int InteriorRings = 24;
    private const int TotalRings = InteriorRings + 3;
    private const int AlbedoSize = 1024;
    private const int NormalSize = 512;
    private const float InteriorLiftM = 0.17f;

    internal sealed class Surface
    {
        public GameObject Go;
        public Mesh Mesh;
        public Texture2D Albedo;
        public Texture2D Normal;
        public Material Material;

        public void Dispose()
        {
            if (Go != null) { UnityEngine.Object.Destroy(Go); Go = null; }
            if (Mesh != null) { UnityEngine.Object.Destroy(Mesh); Mesh = null; }
            if (Albedo != null) { UnityEngine.Object.Destroy(Albedo); Albedo = null; }
            if (Normal != null) { UnityEngine.Object.Destroy(Normal); Normal = null; }
            if (Material != null) { UnityEngine.Object.Destroy(Material); Material = null; }
        }
    }

    internal static void Rebuild(OpsBaseWire w, IReadOnlyList<OpsPlot> plots, Transform root, ref Surface surface)
    {
        if (surface != null) surface.Dispose();
        if (plots == null || plots.Count == 0 || root == null)
        {
            surface = null;
            return;
        }

        Span<(float X, float Z)> poly = stackalloc (float X, float Z)[OpsBaseLayout.PerimeterSides];
        OpsBaseLayout.PerimeterPolygon(plots, poly);

        float maxPolyR = 32f;
        for (int i = 0; i < OpsBaseLayout.PerimeterSides; i++)
        {
            float r = MathF.Sqrt(poly[i].X * poly[i].X + poly[i].Z * poly[i].Z);
            if (r > maxPolyR) maxPolyR = r;
        }
        float span = maxPolyR + 9.5f;

        Vector3 originLocal = OpsService.World(w.X, w.Z, w.Heading, 0f, 0f).ToLocalPosition();
        Mesh mesh = BuildMesh(w, poly, span, originLocal);
        BuildTextures(w, plots, poly, span, out Texture2D albedo, out Texture2D normal);
        Material mat = BuildMaterial(albedo, normal);

        var go = new GameObject("FOB_GroundSurface");
        Transform t = go.transform;
        t.SetParent(root, false);
        t.SetPositionAndRotation(originLocal, Quaternion.identity);

        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = mat;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = true;

        surface = new Surface
        {
            Go = go,
            Mesh = mesh,
            Albedo = albedo,
            Normal = normal,
            Material = mat,
        };
    }

    private static Mesh BuildMesh(OpsBaseWire w, ReadOnlySpan<(float X, float Z)> poly, float span, Vector3 originLocal)
    {
        int vertCount = 1 + Sectors * TotalRings;
        var verts = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        float inv2Span = 1f / (2f * span);

        verts[0] = Vector3.up * InteriorLiftM;
        uvs[0] = new Vector2(0.5f, 0.5f);

        for (int s = 0; s < Sectors; s++)
        {
            float az = s * (MathF.PI * 2f / Sectors);
            float sa = MathF.Sin(az), ca = MathF.Cos(az);
            float polyR = PolyRadius(poly, az);
            float wobble = OrganicWobble(az, w.Seed);
            float innerEdgeR = polyR + 1.8f;

            for (int ri = 0; ri < TotalRings; ri++)
            {
                float r;
                float lift;
                if (ri < InteriorRings)
                {
                    float frac = (ri + 1) / (float)InteriorRings;
                    r = frac * innerEdgeR;
                    lift = InteriorLiftM;
                }
                else if (ri == InteriorRings)
                {
                    r = innerEdgeR + 1.8f + wobble * 0.65f;
                    lift = 0.04f;
                }
                else if (ri == InteriorRings + 1)
                {
                    r = innerEdgeR + 4.2f + wobble;
                    lift = -0.14f;
                }
                else
                {
                    r = innerEdgeR + 7.0f + wobble;
                    lift = -0.55f;
                }

                float bx = sa * r;
                float bz = ca * r;
                Vector3 vLocal = OpsService.World(w.X, w.Z, w.Heading, bx, bz).ToLocalPosition() - originLocal;
                vLocal.y += lift;
                int idx = 1 + ri * Sectors + s;
                verts[idx] = vLocal;
                uvs[idx] = new Vector2((bx + span) * inv2Span, (bz + span) * inv2Span);
            }
        }

        int triCount = Sectors + Sectors * (TotalRings - 1) * 2;
        var tris = new int[triCount * 3];
        int ti = 0;
        for (int s = 0; s < Sectors; s++)
        {
            int sNext = (s + 1) % Sectors;
            tris[ti++] = 0;
            tris[ti++] = 1 + s;
            tris[ti++] = 1 + sNext;
        }
        for (int ri = 0; ri < TotalRings - 1; ri++)
        {
            int rowA = 1 + ri * Sectors;
            int rowB = 1 + (ri + 1) * Sectors;
            for (int s = 0; s < Sectors; s++)
            {
                int sNext = (s + 1) % Sectors;
                int a0 = rowA + s, a1 = rowA + sNext;
                int b0 = rowB + s, b1 = rowB + sNext;
                tris[ti++] = a0;
                tris[ti++] = b0;
                tris[ti++] = b1;
                tris[ti++] = a0;
                tris[ti++] = b1;
                tris[ti++] = a1;
            }
        }

        var mesh = new Mesh
        {
            name = "OpsBaseGround_" + w.Id,
            indexFormat = vertCount <= ushort.MaxValue ? IndexFormat.UInt16 : IndexFormat.UInt32,
        };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void BuildTextures(
        OpsBaseWire w,
        IReadOnlyList<OpsPlot> plots,
        ReadOnlySpan<(float X, float Z)> poly,
        float span,
        out Texture2D albedo,
        out Texture2D normal)
    {
        var px = new Color32[AlbedoSize * AlbedoSize];
        var hGrid = new float[NormalSize * NormalSize];

        bool hasR1East = false, hasR1West = false, hasR2East = false, hasR2West = false;
        for (int i = 0; i < plots.Count; i++)
        {
            if (plots[i].Ring == 1) { if (plots[i].Side > 0) hasR1East = true; else hasR1West = true; }
            else if (plots[i].Ring >= 2) { if (plots[i].Side > 0) hasR2East = true; else hasR2West = true; }
        }

        float frontZ = poly[0].Z;
        float rearZ = poly[6].Z;
        byte core = w.Doctrine.Core;
        byte fort = Math.Max(w.Doctrine.Fortify, core >= 3 ? (byte)1 : (byte)0);
        int seed = w.Seed;

        // Pre-sample polygon radii over 360 buckets for O(1) perimeter distance lookup per pixel.
        Span<float> polyRadLut = stackalloc float[360];
        for (int deg = 0; deg < 360; deg++)
            polyRadLut[deg] = PolyRadius(poly, deg * (MathF.PI / 180f));

        // Four subtle seeded ground themes so every FOB blends naturally with its hilltop while keeping distinct character.
        int theme = (int)((uint)(seed * 2654435761u) % 4u);
        float baseR, baseG, baseB;
        switch (theme)
        {
            case 1: baseR = 175f; baseG = 166f; baseB = 144f; break; // Dry crushed limestone
            case 2: baseR = 166f; baseG = 141f; baseB = 113f; break; // Warm ochre-red graded earth
            case 3: baseR = 159f; baseG = 152f; baseB = 134f; break; // Dusty gravel yard
            default: baseR = 168f; baseG = 152f; baseB = 122f; break; // Sun-baked Boscali khaki clay
        }

        float twoSpan = 2f * span;
        float invSize = 1f / AlbedoSize;

        // Pass 1: Compound-wide bulldozed earth, outer meadow edge tint, smooth curved ring roads, N/S MSR,
        // checkpoint markings, perimeter wall AO, Core L2 supply yards, and central Ring 0 command octagon.
        for (int py = 0; py < AlbedoSize; py++)
        {
            float bz = ((py + 0.5f) * invSize * 2f - 1f) * span;
            int rowOff = py * AlbedoSize;
            int hRowOff = (py >> 1) * NormalSize;
            bool writeH = (py & 1) == 0;

            for (int pxI = 0; pxI < AlbedoSize; pxI++)
            {
                float bx = ((pxI + 0.5f) * invSize * 2f - 1f) * span;
                float r = MathF.Sqrt(bx * bx + bz * bz);
                float azDeg = MathF.Atan2(bx, bz) * (180f / MathF.PI);
                if (azDeg < 0f) azDeg += 360f;
                int lutIdx = (int)azDeg;
                if (lutIdx >= 360) lutIdx = 359;
                float polyR = polyRadLut[lutIdx];

                // Fast skip for unused square texture corners well outside the polar mesh skirt.
                if (r > polyR + 9.0f)
                {
                    px[rowOff + pxI] = new Color32(124, 128, 86, 255);
                    continue;
                }

                // Multi-octave organic soil, bulldozer grader streaks & fine gravel aggregate micro-speckle.
                float nMacro = Fbm2(bx * 0.055f, bz * 0.055f, seed);
                float nMid = ValueNoise(bx * 0.24f, bz * 0.24f, seed + 17);
                float nFine = ValueNoise(bx * 1.15f, bz * 1.15f, seed + 53);
                float nSpeck = ValueNoise(bx * 2.85f, bz * 2.85f, seed + 131);
                float grader = (ValueNoise(bx * 0.07f, bz * 0.52f, seed + 89) - 0.5f) * 9f;
                float grit = (nFine - 0.5f) * 16f + (nMid - 0.5f) * 10f + (nSpeck - 0.5f) * 10f + grader;

                // Sun-baked compacted sandy-earth base (calibrated for sRGB -> Linear PBR brightness).
                float cr = baseR + (nMacro - 0.5f) * 28f + grit;
                float cg = baseG + (nMacro - 0.5f) * 25f + grit * 0.92f;
                float cb = baseB + (nMacro - 0.5f) * 20f + grit * 0.80f;
                // Flat roller-compacted surface heightfield (crisp gravel grit, minimal lumpy waviness).
                float hVal = (nMacro - 0.5f) * 0.05f + (nMid - 0.5f) * 0.07f + (nFine - 0.5f) * 0.14f + (nSpeck - 0.5f) * 0.08f;

                // Subtle perimeter security patrol track & baked wall-base ambient occlusion shadow.
                if (fort >= 1)
                {
                    float wallBand = MathF.Abs(r - (polyR - 1.5f));
                    if (wallBand < 2.6f)
                    {
                        float t = Smooth(2.6f, 0.8f, wallBand) * 0.50f;
                        cr = Lerp(cr, (baseR - 20f) + grit * 0.75f, t);
                        cg = Lerp(cg, (baseG - 16f) + grit * 0.70f, t);
                        cb = Lerp(cb, (baseB - 8f) + grit * 0.62f, t);
                    }
                    float wallAo = MathF.Abs(r - polyR);
                    if (wallAo < 1.35f)
                    {
                        float ao = Smooth(1.35f, 0.0f, wallAo) * 18f;
                        cr -= ao; cg -= ao; cb -= ao * 0.9f;
                    }
                }

                // Continuous compound road network (N/S Main Supply Route + smooth Ring 1 & Ring 2 curves).
                float roadMask = 0f;
                float rutMask = 0f;
                if (core >= 1)
                {
                    // N/S Main Supply Route from South Gate through Hub to North Gate.
                    if (bz >= rearZ - 3.5f && bz <= frontZ + 3.5f)
                    {
                        float dNs = MathF.Abs(bx);
                        if (dNs < 4.1f)
                        {
                            float m = Smooth(4.1f, 2.5f, dNs);
                            if (m > roadMask) roadMask = m;
                            float dRut = MathF.Abs(dNs - 1.25f);
                            float rm = Smooth(0.72f, 0.16f, dRut) * m;
                            if (rm > rutMask) rutMask = rm;
                        }
                    }

                    // Ring 1 smooth circular road (r = 16.8 m) on built semicircles.
                    if ((bx >= -2.5f && hasR1East) || (bx <= 2.5f && hasR1West))
                    {
                        float dR1 = MathF.Abs(r - 16.8f);
                        if (dR1 < 3.9f)
                        {
                            float m = Smooth(3.9f, 2.35f, dR1);
                            if (m > roadMask) roadMask = m;
                            float dRut = MathF.Abs(dR1 - 1.2f);
                            float rm = Smooth(0.68f, 0.15f, dRut) * m;
                            if (rm > rutMask) rutMask = rm;
                        }
                    }

                    // Ring 2 smooth circular road (r = 44.8 m) on built semicircles.
                    if ((bx >= -2.5f && hasR2East) || (bx <= 2.5f && hasR2West))
                    {
                        float dR2 = MathF.Abs(r - 44.8f);
                        if (dR2 < 4.0f)
                        {
                            float m = Smooth(4.0f, 2.45f, dR2);
                            if (m > roadMask) roadMask = m;
                            float dRut = MathF.Abs(dR2 - 1.25f);
                            float rm = Smooth(0.68f, 0.15f, dRut) * m;
                            if (rm > rutMask) rutMask = rm;
                        }
                    }
                }

                if (roadMask > 0.001f)
                {
                    float roadR = 138f + grit * 0.85f;
                    float roadG = 129f + grit * 0.80f;
                    float roadB = 112f + grit * 0.72f;
                    if (rutMask > 0.001f)
                    {
                        roadR = Lerp(roadR, 110f + grit * 0.55f, rutMask * 0.75f);
                        roadG = Lerp(roadG, 103f + grit * 0.50f, rutMask * 0.75f);
                        roadB = Lerp(roadB, 88f + grit * 0.45f, rutMask * 0.75f);
                    }
                    cr = Lerp(cr, roadR, roadMask);
                    cg = Lerp(cg, roadG, roadMask);
                    cb = Lerp(cb, roadB, roadMask);
                    hVal += roadMask * 0.06f - rutMask * 0.14f;

                    // Painted checkpoint stop bars & yellow threshold chevrons at North & South gates.
                    if (fort >= 1 && MathF.Abs(bx) < 2.6f)
                    {
                        float gateBar = MathF.Min(MathF.Abs(bz - (frontZ - 2.4f)), MathF.Abs(bz - (rearZ + 2.4f)));
                        if (gateBar < 0.34f)
                        {
                            float stripe = Smooth(0.34f, 0.12f, gateBar) * (0.58f + 0.42f * nFine);
                            cr = Lerp(cr, 218f, stripe);
                            cg = Lerp(cg, 192f, stripe);
                            cb = Lerp(cb, 86f, stripe);
                        }
                    }
                }

                // Core L2 gravel logistics aprons beside the N/S corridor.
                if (core >= 2)
                {
                    float yd = MathF.Min(
                        BoxEdgeDist(bx + 10.2f, bz + 31.5f, 3.6f, 6.4f),
                        BoxEdgeDist(bx - 10.2f, bz - 31.5f, 3.6f, 6.4f));
                    if (yd < 1.0f)
                    {
                        float t = Smooth(1.0f, -0.3f, yd);
                        cr = Lerp(cr, 152f + grit * 0.80f, t);
                        cg = Lerp(cg, 144f + grit * 0.75f, t);
                        cb = Lerp(cb, 128f + grit * 0.68f, t);
                        hVal += t * 0.04f;
                    }
                }

                // Central Ring 0 octagonal weathered concrete/limestone command courtyard.
                if (r < 11.4f)
                {
                    float octD = OctagonDist(bx, bz, 10.0f);
                    if (octD < 1.1f)
                    {
                        float t = Smooth(1.1f, -0.35f, octD);
                        float slabGrit = (nFine - 0.5f) * 10f + (nMid - 0.5f) * 6f;
                        // Subtle weathered 3.2 m concrete expansion joints.
                        float jx = MathF.Abs(((bx + 64f) % 3.2f) - 1.6f);
                        float jz = MathF.Abs(((bz + 64f) % 3.2f) - 1.6f);
                        float joint = (jx > 1.52f || jz > 1.52f) ? 1f : 0f;
                        float hr = 188f + slabGrit - joint * 16f;
                        float hg = 182f + slabGrit * 0.96f - joint * 15f;
                        float hb = 170f + slabGrit * 0.90f - joint * 14f;
                        // Subtle weathered yellow command compass ring around central flagpole.
                        float compRing = MathF.Abs(r - 1.85f);
                        if (compRing < 0.14f && octD < 0f)
                        {
                            float ym = Smooth(0.14f, 0.04f, compRing) * (0.68f + 0.32f * nFine);
                            hr = Lerp(hr, 218f, ym);
                            hg = Lerp(hg, 186f, ym);
                            hb = Lerp(hb, 68f, ym);
                        }
                        cr = Lerp(cr, hr, t);
                        cg = Lerp(cg, hg, t);
                        cb = Lerp(cb, hb, t);
                        hVal = Lerp(hVal, 0.08f - joint * 0.10f + (nFine - 0.5f) * 0.05f, t);
                    }
                }

                // Outer edge blends smoothly into sunlit Boscali olive-earth topsoil so the submerged skirt dissolves into meadow grass.
                float outPast = r - (polyR + 0.6f);
                if (outPast > 0f)
                {
                    float et = Smooth(0f, 4.4f, outPast);
                    cr = Lerp(cr, 124f + grit * 0.55f, et);
                    cg = Lerp(cg, 128f + grit * 0.55f, et);
                    cb = Lerp(cb, 86f + grit * 0.42f, et);
                }

                px[rowOff + pxI] = PackColor(cr, cg, cb);
                if (writeH && (pxI & 1) == 0)
                    hGrid[hRowOff + (pxI >> 1)] = hVal;
            }
        }

        // Pass 2: Rasterize seamlessly graded radial plot bays & painted yellow vehicle stalls over each plot's tight AABB.
        for (int p = 0; p < plots.Count; p++)
        {
            OpsPlot plot = plots[p];
            float rad = plot.Yaw * (MathF.PI / 180f);
            float c = MathF.Cos(rad), sn = MathF.Sin(rad);
            float side = plot.Side;

            // Compute conservative base-space AABB for this plot (covers u in [-5.5, 19.2], v in [-10.2, +10.2]).
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            float uMin = plot.Ring == 0 ? -3.0f : -5.6f;
            float uMax = plot.Ring == 0 ? 3.0f : 19.2f;
            float vMax = plot.Ring == 0 ? 6.6f : 10.2f;
            for (int k = 0; k < 4; k++)
            {
                float cu = (k & 1) == 0 ? uMin : uMax;
                float cv = (k & 2) == 0 ? -vMax : vMax;
                OpsBaseLayout.ToBase(in plot, cu, cv, 0f, out float wx, out float wz, out _);
                if (wx < minX) minX = wx;
                if (wx > maxX) maxX = wx;
                if (wz < minZ) minZ = wz;
                if (wz > maxZ) maxZ = wz;
            }

            int x0 = Math.Clamp((int)MathF.Floor((minX + span) / twoSpan * AlbedoSize), 0, AlbedoSize - 1);
            int x1 = Math.Clamp((int)MathF.Ceiling((maxX + span) / twoSpan * AlbedoSize), 0, AlbedoSize - 1);
            int y0 = Math.Clamp((int)MathF.Floor((minZ + span) / twoSpan * AlbedoSize), 0, AlbedoSize - 1);
            int y1 = Math.Clamp((int)MathF.Ceiling((maxZ + span) / twoSpan * AlbedoSize), 0, AlbedoSize - 1);

            for (int py = y0; py <= y1; py++)
            {
                float bz = ((py + 0.5f) * invSize * 2f - 1f) * span;
                int rowOff = py * AlbedoSize;
                int hRowOff = (py >> 1) * NormalSize;
                bool writeH = (py & 1) == 0;

                for (int pxI = x0; pxI <= x1; pxI++)
                {
                    float bx = ((pxI + 0.5f) * invSize * 2f - 1f) * span;
                    float rx = bx - plot.X, rz = bz - plot.Z;
                    float u = (rx * c - rz * sn) * side;
                    float v = rx * sn + rz * c;

                    float nMid = ValueNoise(bx * 0.28f, bz * 0.28f, seed + 31);
                    float nFine = ValueNoise(bx * 1.25f, bz * 1.25f, seed + 71);
                    float grit = (nFine - 0.5f) * 14f + (nMid - 0.5f) * 8f;

                    Color32 cur = px[rowOff + pxI];
                    float cr = cur.r, cg = cur.g, cb = cur.b;
                    float hDelta = 0f;
                    bool touched = false;

                    // 2a. Equipment bay: compacted pale crushed-limestone aggregate pad integrated seamlessly inside the curbs.
                    if (plot.Ring > 0)
                    {
                        float bayDist = BoxEdgeDist(u - 10.5f, v, 7.55f, 9.0f);
                        if (bayDist < 0.85f)
                        {
                            float t = Smooth(0.85f, -0.35f, bayDist);
                            // Subtle sunlit crushed-limestone aggregate (neatly lighter than raw earth, harmonizing organically).
                            float br = 182f + grit * 0.80f;
                            float bg = 174f + grit * 0.75f;
                            float bb = 158f + grit * 0.68f;
                            // Subtle drainage/expansion groove across the middle of the bay.
                            float seam = MathF.Min(MathF.Abs(u - 10.5f), MathF.Abs(v));
                            if (seam < 0.08f && bayDist < -0.25f)
                            {
                                br -= 12f; bg -= 12f; bb -= 11f;
                            }
                            cr = Lerp(cr, br, t * 0.85f);
                            cg = Lerp(cg, bg, t * 0.85f);
                            cb = Lerp(cb, bb, t * 0.85f);
                            // Soft ambient-occlusion shadow hugging the 3D concrete border curbs.
                            float curbAo = MathF.Abs(bayDist);
                            if (curbAo < 0.48f)
                            {
                                float ao = Smooth(0.48f, 0.0f, curbAo) * 14f;
                                cr -= ao; cg -= ao; cb -= ao * 0.9f;
                            }
                            hDelta = t * 0.05f;
                            touched = true;
                        }

                        // 2b. Driveway throat smoothly blending the vehicle stall into the adjacent ring road.
                        float throatDist = BoxEdgeDist(u + 3.4f, v, 1.9f, 5.1f);
                        if (throatDist < 0.9f)
                        {
                            float t = Smooth(0.9f, -0.25f, throatDist) * 0.72f;
                            cr = Lerp(cr, 136f + grit * 0.70f, t);
                            cg = Lerp(cg, 128f + grit * 0.65f, t);
                            cb = Lerp(cb, 112f + grit * 0.60f, t);
                            touched = true;
                        }
                    }

                    // 2c. Roadside vehicle parking stall (u in [-2.35, +2.35], v in [-5.85, +5.85]) + weathered yellow markings.
                    float stallDist = BoxEdgeDist(u, v, 2.35f, 5.85f);
                    if (stallDist < 0.75f)
                    {
                        float t = Smooth(0.75f, -0.2f, stallDist);
                        float oil = Smooth(1.8f, 0.2f, MathF.Sqrt(u * u * 1.6f + v * v * 0.22f)) * 16f;
                        float sr = 128f + grit * 0.70f - oil;
                        float sg = 121f + grit * 0.66f - oil;
                        float sb = 108f + grit * 0.60f - oil * 0.85f;
                        cr = Lerp(cr, sr, t * 0.90f);
                        cg = Lerp(cg, sg, t * 0.90f);
                        cb = Lerp(cb, sb, t * 0.90f);
                        hDelta = MathF.Max(hDelta, t * 0.03f);
                        touched = true;

                        // Weathered yellow painted bay outline inside the stall perimeter.
                        float lineDist = MathF.Abs(BoxEdgeDist(u, v, 2.15f, 5.6f));
                        if (lineDist < 0.16f)
                        {
                            float scuff = 0.62f + 0.38f * nFine;
                            float ym = Smooth(0.16f, 0.04f, lineDist) * scuff;
                            cr = Lerp(cr, 224f, ym);
                            cg = Lerp(cg, 190f, ym);
                            cb = Lerp(cb, 68f, ym);
                        }
                    }

                    if (touched)
                    {
                        px[rowOff + pxI] = PackColor(cr, cg, cb);
                        if (writeH && (pxI & 1) == 0)
                            hGrid[hRowOff + (pxI >> 1)] += hDelta;
                    }
                }
            }
        }

        // Pass 3: Blackened blast craters & soot scorch marks for destroyed (ModuleLost) plots & breached wall facets.
        if (w.Modules != null)
        {
            for (int i = 0; i < w.Modules.Length; i++)
            {
                if (w.Modules[i].State != OpsService.ModuleLost) continue;
                OpsPlot lostPlot = w.Modules[i].Plot;
                OpsBaseLayout.ToBase(in lostPlot, lostPlot.Ring > 0 ? 10.6f : 4.5f, 0f, 0f, out float cx, out float cz, out _);
                PaintBlastScorch(px, hGrid, cx, cz, 8.8f, span, seed + i * 29);
            }
        }
        if (w.BreachedMask != 0)
        {
            for (int e = 0; e < OpsBaseLayout.PerimeterSides; e++)
            {
                if (((w.BreachedMask >> e) & 1) == 0) continue;
                (float ax, float az) = poly[e];
                (float bx, float bz) = poly[(e + 1) % OpsBaseLayout.PerimeterSides];
                PaintBlastScorch(px, hGrid, 0.5f * (ax + bx), 0.5f * (az + bz), 7.6f, span, seed + e * 53);
            }
        }

        albedo = new Texture2D(AlbedoSize, AlbedoSize, TextureFormat.RGB24, mipChain: true, linear: false)
        {
            name = "OpsBaseGround_Albedo_" + w.Id,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 8,
        };
        albedo.SetPixels32(px);
        albedo.Apply(updateMipmaps: true, makeNoLongerReadable: true);

        normal = BuildNormalMap(hGrid, w.Id);
    }

    private static void PaintBlastScorch(Color32[] px, float[] hGrid, float cx, float cz, float radius, float span, int salt)
    {
        float twoSpan = 2f * span;
        float invSize = 1f / AlbedoSize;
        int x0 = Math.Clamp((int)MathF.Floor((cx - radius + span) / twoSpan * AlbedoSize), 0, AlbedoSize - 1);
        int x1 = Math.Clamp((int)MathF.Ceiling((cx + radius + span) / twoSpan * AlbedoSize), 0, AlbedoSize - 1);
        int y0 = Math.Clamp((int)MathF.Floor((cz - radius + span) / twoSpan * AlbedoSize), 0, AlbedoSize - 1);
        int y1 = Math.Clamp((int)MathF.Ceiling((cz + radius + span) / twoSpan * AlbedoSize), 0, AlbedoSize - 1);

        for (int py = y0; py <= y1; py++)
        {
            float bz = ((py + 0.5f) * invSize * 2f - 1f) * span;
            int rowOff = py * AlbedoSize;
            int hRowOff = (py >> 1) * NormalSize;
            bool writeH = (py & 1) == 0;
            for (int pxI = x0; pxI <= x1; pxI++)
            {
                float bx = ((pxI + 0.5f) * invSize * 2f - 1f) * span;
                float dx = bx - cx, dz = bz - cz;
                float dist = MathF.Sqrt(dx * dx + dz * dz);
                if (dist >= radius) continue;
                float ang = MathF.Atan2(dx, dz);
                float streak = 0.82f + 0.36f * ValueNoise(ang * 3.8f, dist * 0.22f, salt);
                float effR = radius * streak;
                if (dist >= effR) continue;
                float norm = dist / effR;
                float soot = Smooth(1f, 0.22f, norm);
                float coreChar = Smooth(0.45f, 0.08f, norm);
                float grit = (ValueNoise(bx * 1.4f, bz * 1.4f, salt + 19) - 0.5f) * 14f;
                Color32 cur = px[rowOff + pxI];
                float cr = Lerp(cur.r, 74f + grit, soot * 0.78f);
                float cg = Lerp(cur.g, 63f + grit * 0.9f, soot * 0.78f);
                float cb = Lerp(cur.b, 50f + grit * 0.8f, soot * 0.78f);
                cr = Lerp(cr, 34f + grit * 0.5f, coreChar * 0.88f);
                cg = Lerp(cg, 31f + grit * 0.5f, coreChar * 0.88f);
                cb = Lerp(cb, 28f + grit * 0.4f, coreChar * 0.88f);
                px[rowOff + pxI] = PackColor(cr, cg, cb);
                if (writeH && (pxI & 1) == 0)
                {
                    // Depressed crater bowl with raised blasted rim lip.
                    float rim = MathF.Exp(-(norm - 0.42f) * (norm - 0.42f) * 32f) * 0.22f;
                    float bowl = -Smooth(0.40f, 0.0f, norm) * 0.36f;
                    hGrid[hRowOff + (pxI >> 1)] += rim + bowl;
                }
            }
        }
    }

    private static Texture2D BuildNormalMap(float[] hGrid, int baseId)
    {
        var nPx = new Color32[NormalSize * NormalSize];
        const float strength = 0.55f;
        for (int y = 0; y < NormalSize; y++)
        {
            int ym = y > 0 ? y - 1 : 0;
            int yp = y + 1 < NormalSize ? y + 1 : NormalSize - 1;
            int row = y * NormalSize, rowM = ym * NormalSize, rowP = yp * NormalSize;
            for (int x = 0; x < NormalSize; x++)
            {
                int xm = x > 0 ? x - 1 : 0;
                int xp = x + 1 < NormalSize ? x + 1 : NormalSize - 1;
                float dx = (hGrid[row + xp] - hGrid[row + xm]) * strength;
                float dy = (hGrid[rowP + x] - hGrid[rowM + x]) * strength;
                float nx = -dx, ny = -dy, nz = 1f;
                float inv = 1f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                byte gx = ToByte((nx * inv * 0.5f + 0.5f) * 255f);
                byte gy = ToByte((ny * inv * 0.5f + 0.5f) * 255f);
                byte gz = ToByte((nz * inv * 0.5f + 0.5f) * 255f);
                // Pack (R=nx, G=ny, B=nz, A=nx) so both UnpackNormalAG (DXT5nm D3D11) and UnpackNormalRGB unpack accurately.
                nPx[row + x] = new Color32(gx, gy, gz, gx);
            }
        }
        var tex = new Texture2D(NormalSize, NormalSize, TextureFormat.RGBA32, mipChain: true, linear: true)
        {
            name = "OpsBaseGround_Normal_" + baseId,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            anisoLevel = 4,
        };
        tex.SetPixels32(nPx);
        tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
        return tex;
    }

    private static Material BuildMaterial(Texture2D albedo, Texture2D normal)
    {
        Shader shader = SpaceBundleCache.OpsLitShader();
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
        var mat = new Material(shader) { name = "BoscaliSummer.FobGround" };
        if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, Color.white);
        if (mat.HasProperty(ShaderIds.Color)) mat.SetColor(ShaderIds.Color, Color.white);
        if (mat.HasProperty(ShaderIds.BaseMap)) mat.SetTexture(ShaderIds.BaseMap, albedo);
        mat.mainTexture = albedo;
        if (mat.HasProperty("_BumpMap"))
        {
            mat.SetTexture("_BumpMap", normal);
            mat.EnableKeyword("_NORMALMAP");
            if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 0.35f);
        }
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.06f);
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.06f);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
        if (mat.HasProperty("_EnvironmentReflections")) mat.SetFloat("_EnvironmentReflections", 0.12f);
        AssetStore.UseGameShader(mat);
        return mat;
    }

    /// <summary>Exact ray-to-12-sided-polygon distance from origin along clockwise azimuth <paramref name="azRad"/> from +Z.</summary>
    private static float PolyRadius(ReadOnlySpan<(float X, float Z)> poly, float azRad)
    {
        float dx = MathF.Sin(azRad), dz = MathF.Cos(azRad);
        float deg = azRad * (180f / MathF.PI) % 360f;
        if (deg < 0f) deg += 360f;
        int e = deg < 15f || deg >= 345f ? 11 : (int)((deg - 15f) / 30f);
        (float ax, float az) = poly[e];
        (float bx, float bz) = poly[(e + 1) % OpsBaseLayout.PerimeterSides];
        float ex = bx - ax, ez = bz - az;
        float denom = dx * ez - dz * ex;
        if (MathF.Abs(denom) < 1e-5f) return MathF.Sqrt(ax * ax + az * az);
        float t = (ax * ez - az * ex) / denom;
        return t > 1f ? t : MathF.Sqrt(ax * ax + az * az);
    }

    private static float OrganicWobble(float az, int seed)
    {
        float p1 = (seed & 255) * 0.0245f;
        float p2 = ((seed >> 8) & 255) * 0.0245f;
        return 0.85f * MathF.Sin(az * 7f + p1) + 0.55f * MathF.Cos(az * 13f + p2) + 0.35f * MathF.Sin(az * 19f - p1);
    }

    private static float BoxEdgeDist(float x, float z, float hx, float hz)
    {
        float qx = MathF.Abs(x) - hx;
        float qz = MathF.Abs(z) - hz;
        float outD = MathF.Sqrt(MathF.Max(qx, 0f) * MathF.Max(qx, 0f) + MathF.Max(qz, 0f) * MathF.Max(qz, 0f));
        return outD + MathF.Min(MathF.Max(qx, qz), 0f);
    }

    private static float OctagonDist(float x, float z, float apothem)
    {
        float ax = MathF.Abs(x), az = MathF.Abs(z);
        float diag = (ax + az) * 0.70710678f;
        return MathF.Max(MathF.Max(ax, az), diag) - apothem;
    }

    private static float Fbm2(float x, float z, int seed) =>
        0.65f * ValueNoise(x, z, seed) + 0.35f * ValueNoise(x * 2.13f + 11.7f, z * 2.13f - 5.3f, seed + 101);

    private static float ValueNoise(float x, float z, int seed)
    {
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        float fx = x - ix, fz = z - iz;
        fx = fx * fx * (3f - 2f * fx);
        fz = fz * fz * (3f - 2f * fz);
        float a = Hash01(ix, iz, seed);
        float b = Hash01(ix + 1, iz, seed);
        float c = Hash01(ix, iz + 1, seed);
        float d = Hash01(ix + 1, iz + 1, seed);
        return Lerp(Lerp(a, b, fx), Lerp(c, d, fx), fz);
    }

    private static float Hash01(int x, int z, int seed)
    {
        uint h = (uint)x * 374761393u + (uint)z * 668265263u + (uint)seed * 1442695041u;
        h = (h ^ (h >> 13)) * 1274126177u;
        h ^= h >> 16;
        return (h & 0xFFFFu) * (1f / 65535f);
    }

    private static float Smooth(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static Color32 PackColor(float r, float g, float b) => new Color32(ToByte(r), ToByte(g), ToByte(b), 255);

    private static byte ToByte(float v) => v <= 0f ? (byte)0 : v >= 255f ? (byte)255 : (byte)v;
}
