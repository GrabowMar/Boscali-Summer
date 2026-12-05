using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Features.UrbanCombat.Domain;

namespace BoscaliSummer.Features.UrbanCombat.Visuals.Warzone
{
    internal sealed class BattleFx
    {
        private struct Flash
        {
            public Vector3 Global;
            public float Born;
            public float Life;
            public float Size;
            public Color Color;
        }

        private struct Tracer
        {
            public Vector3 Start;
            public Vector3 Dir;
            public float Length;
            public float Born;
            public float Life;
            public Color Color;
            public bool SpawnDust;
        }

        private struct Puff
        {
            public Vector3 Global;
            public Vector3 Vel;
            public float Born;
            public float Life;
            public float StartSize;
            public float EndSize;
            public Color Color;
        }

        private struct Rpg
        {
            public Vector3 Start;
            public Vector3 Target;
            public Vector3 Dir;
            public float Distance;
            public float Born;
            public float TravelSeconds;
            public float NextPuff;
        }

        private struct Flare
        {
            public Vector3 Global;
            public float Born;
            public float Life;
        }

        private const int MaxFlashes = 160;
        private const int MaxTracers = 192;
        private const int MaxPuffs = 256;
        private const int MaxRpgs = 12;
        private const int MaxFlares = 8;
        private const float TracerSpeed = 340f;
        private const float TracerRibbonLength = 14f;
        private const float TracerRibbonWidth = 0.18f;

        private readonly List<Flash> flashes = new List<Flash>(MaxFlashes);
        private readonly List<Tracer> tracers = new List<Tracer>(MaxTracers);
        private readonly List<Puff> puffs = new List<Puff>(MaxPuffs);
        private readonly List<Rpg> rpgs = new List<Rpg>(MaxRpgs);
        private readonly List<Flare> flares = new List<Flare>(MaxFlares);

        private readonly QuadBatch glowBatch = new QuadBatch("BoscaliSummer.WarzoneGlowFx", CrowdBudget.HardCap * 2);
        private readonly QuadBatch smokeBatch = new QuadBatch("BoscaliSummer.WarzoneSmokeFx", CrowdBudget.HardCap * 2);

        private Material glowMat;
        private Material smokeMat;
        private uint rng = 0x51A7BEEFu;

        public int ActiveTracers => tracers.Count;
        public int ActiveQuads { get; private set; }

        public void EmitFlash(Vector3 globalPos, float size, Color color)
        {
            if (flashes.Count >= MaxFlashes) return;
            flashes.Add(new Flash
            {
                Global = globalPos,
                Born = Time.unscaledTime,
                Life = 0.08f,
                Size = size,
                Color = color
            });
        }

        public void EmitTracer(Vector3 globalStart, Vector3 globalTarget, Color factionColor)
        {
            if (tracers.Count >= MaxTracers) return;
            Vector3 delta = globalTarget - globalStart;
            float dist = delta.magnitude;
            if (dist < 2f) return;
            Vector3 dir = delta / dist;
            Color orange = new Color(1f, 0.55f, 0.2f, 1f);
            Color col = Color.Lerp(orange, factionColor, 0.35f);
            col.a = 1f;
            float travel = Mathf.Min(dist, 420f) / TracerSpeed;
            tracers.Add(new Tracer
            {
                Start = globalStart,
                Dir = dir,
                Length = Mathf.Min(dist, 420f),
                Born = Time.unscaledTime,
                Life = Mathf.Max(0.05f, travel),
                Color = col,
                SpawnDust = Next01() < 0.30f
            });
        }

        public void EmitDustPuff(Vector3 globalPos, float startSize = 1.1f, float endSize = 3.2f)
        {
            if (puffs.Count >= MaxPuffs) return;
            puffs.Add(new Puff
            {
                Global = globalPos + Vector3.up * 0.4f,
                Vel = new Vector3((Next01() - 0.5f) * 0.8f, 0.8f + Next01() * 0.7f, (Next01() - 0.5f) * 0.8f),
                Born = Time.unscaledTime,
                Life = 1.8f + Next01() * 0.8f,
                StartSize = startSize,
                EndSize = endSize,
                Color = new Color(0.56f, 0.52f, 0.44f, 0.55f)
            });
        }

        public void EmitDustBurst(Vector3 globalPos, int count)
        {
            for (int i = 0; i < count; i++)
            {
                Vector3 jitter = new Vector3((Next01() - 0.5f) * 4f, Next01() * 1.2f, (Next01() - 0.5f) * 4f);
                EmitDustPuff(globalPos + jitter, 1.5f, 4.5f);
            }
        }

        public void EmitRpg(Vector3 globalStart, Vector3 globalTarget)
        {
            if (rpgs.Count >= MaxRpgs) return;
            Vector3 delta = globalTarget - globalStart;
            float dist = delta.magnitude;
            if (dist < 15f) return;
            rpgs.Add(new Rpg
            {
                Start = globalStart,
                Target = globalTarget,
                Dir = delta / dist,
                Distance = dist,
                Born = Time.unscaledTime,
                TravelSeconds = Mathf.Clamp(dist / 120f, 0.25f, 2.5f),
                NextPuff = 0f
            });
        }

        public void EmitParaFlare(Vector3 globalPos)
        {
            if (flares.Count >= MaxFlares) return;
            flares.Add(new Flare
            {
                Global = globalPos,
                Born = Time.unscaledTime,
                Life = 40f
            });
        }

        public void TickAndDraw(float dt, float now, Camera cam, Vector3 originShift, int quadCap, float fxRangeSq)
        {
            ActiveQuads = 0;
            if (cam == null || quadCap <= 0) return;
            EnsureMaterials();
            if (glowMat == null && smokeMat == null) return;

            Vector3 camLocal = cam.transform.position;
            Vector3 camGlobal = camLocal - originShift;
            Vector3 camRight = cam.transform.right;
            Vector3 camUp = cam.transform.up;

            // Update RPGs and emit trail/impacts.
            for (int i = rpgs.Count - 1; i >= 0; i--)
            {
                Rpg r = rpgs[i];
                float age = now - r.Born;
                if (age >= r.TravelSeconds)
                {
                    EmitFlash(r.Target, 5.5f, new Color(1f, 0.72f, 0.30f, 1f));
                    for (int k = 0; k < 4; k++)
                    {
                        Vector3 offset = new Vector3((Next01() - 0.5f) * 3f, (Next01() - 0.5f) * 2f, (Next01() - 0.5f) * 3f);
                        EmitDustPuff(r.Target + offset, 1.8f, 5.2f);
                    }
                    rpgs.RemoveAt(i);
                    continue;
                }
                Vector3 pos = r.Start + r.Dir * (r.Distance * (age / r.TravelSeconds));
                if (age >= r.NextPuff)
                {
                    r.NextPuff = age + 0.05f;
                    rpgs[i] = r;
                    EmitDustPuff(pos, 0.7f, 2.4f);
                }
            }

            // Update puffs and expire.
            for (int i = puffs.Count - 1; i >= 0; i--)
            {
                Puff p = puffs[i];
                float age = now - p.Born;
                if (age >= p.Life)
                {
                    puffs.RemoveAt(i);
                    continue;
                }
                p.Global += p.Vel * dt;
                puffs[i] = p;
            }

            // Expire flashes, tracers, flares.
            for (int i = flashes.Count - 1; i >= 0; i--)
                if (now - flashes[i].Born >= flashes[i].Life) flashes.RemoveAt(i);

            for (int i = tracers.Count - 1; i >= 0; i--)
            {
                Tracer t = tracers[i];
                if (now - t.Born >= t.Life)
                {
                    if (t.SpawnDust)
                    {
                        Vector3 end = t.Start + t.Dir * t.Length;
                        if ((end - camGlobal).sqrMagnitude <= fxRangeSq)
                            EmitDustPuff(end, 0.9f, 2.6f);
                    }
                    tracers.RemoveAt(i);
                }
            }

            for (int i = flares.Count - 1; i >= 0; i--)
            {
                Flare f = flares[i];
                float age = now - f.Born;
                if (age >= f.Life)
                {
                    flares.RemoveAt(i);
                    continue;
                }
                f.Global.y -= 1.5f * dt;
                flares[i] = f;
            }

            // Rebuild quad batches within quadCap and fxRangeSq.
            glowBatch.Clear();
            smokeBatch.Clear();
            int remaining = quadCap;

            for (int i = 0; i < flares.Count && remaining > 0; i++)
            {
                Flare f = flares[i];
                if ((f.Global - camGlobal).sqrMagnitude > fxRangeSq) continue;
                float u = (now - f.Born) / f.Life;
                float alpha = u < 0.1f ? u / 0.1f : (u > 0.85f ? (1f - u) / 0.15f : 1f);
                Vector3 local = f.Global + originShift;
                glowBatch.AddBillboard(local, camRight, camUp, 14f, new Color(1f, 0.94f, 0.76f, alpha));
                remaining--;
            }

            for (int i = 0; i < rpgs.Count && remaining > 0; i++)
            {
                Rpg r = rpgs[i];
                float u = Mathf.Clamp01((now - r.Born) / r.TravelSeconds);
                Vector3 g = r.Start + r.Dir * (r.Distance * u);
                if ((g - camGlobal).sqrMagnitude > fxRangeSq) continue;
                glowBatch.AddBillboard(g + originShift, camRight, camUp, 3.6f, new Color(1f, 0.78f, 0.35f, 1f));
                remaining--;
            }

            for (int i = 0; i < flashes.Count && remaining > 0; i++)
            {
                Flash fl = flashes[i];
                float dSq = (fl.Global - camGlobal).sqrMagnitude;
                if (dSq > fxRangeSq) continue;
                float alpha = 1f - Mathf.Clamp01((now - fl.Born) / fl.Life);
                Color c = fl.Color;
                c.a *= alpha;
                float dist = Mathf.Sqrt(dSq);
                float visSize = Mathf.Clamp(Mathf.Max(fl.Size, dist * 0.0055f), fl.Size, 5.5f);
                glowBatch.AddBillboard(fl.Global + originShift, camRight, camUp, visSize, c);
                remaining--;
            }

            for (int i = 0; i < tracers.Count && remaining > 0; i++)
            {
                Tracer tr = tracers[i];
                float age = now - tr.Born;
                float headDist = Mathf.Min(tr.Length, age * TracerSpeed);
                Vector3 headGlobal = tr.Start + tr.Dir * headDist;
                float dSq = (headGlobal - camGlobal).sqrMagnitude;
                if (dSq > fxRangeSq) continue;
                Vector3 tailGlobal = tr.Start + tr.Dir * Mathf.Max(0f, headDist - TracerRibbonLength);
                Vector3 headLocal = headGlobal + originShift;
                Vector3 tailLocal = tailGlobal + originShift;
                Vector3 side = Vector3.Cross(tr.Dir, headLocal - camLocal);
                float mag = side.magnitude;
                side = mag > 1e-4f ? side / mag : camRight;
                float halfW = Mathf.Clamp(Mathf.Max(TracerRibbonWidth, Mathf.Sqrt(dSq) * 0.0018f), TracerRibbonWidth, 1.8f);
                glowBatch.AddRibbon(tailLocal, headLocal, side * halfW, tr.Color);
                remaining--;
            }

            for (int i = 0; i < puffs.Count && remaining > 0; i++)
            {
                Puff pf = puffs[i];
                if ((pf.Global - camGlobal).sqrMagnitude > fxRangeSq) continue;
                float u = Mathf.Clamp01((now - pf.Born) / pf.Life);
                float size = Mathf.Lerp(pf.StartSize, pf.EndSize, u);
                Color c = pf.Color;
                c.a *= 1f - u;
                smokeBatch.AddBillboard(pf.Global + originShift, camRight, camUp, size, c);
                remaining--;
            }

            ActiveQuads = glowBatch.Quads + smokeBatch.Quads;
            if (glowMat != null && glowBatch.Quads > 0)
            {
                glowBatch.Flush(camLocal);
                Graphics.DrawMesh(glowBatch.Mesh, Matrix4x4.identity, glowMat, 0, null, 0, null, ShadowCastingMode.Off, false);
            }
            if (smokeMat != null && smokeBatch.Quads > 0)
            {
                smokeBatch.Flush(camLocal);
                Graphics.DrawMesh(smokeBatch.Mesh, Matrix4x4.identity, smokeMat, 0, null, 0, null, ShadowCastingMode.Off, false);
            }
        }

        public void Clear()
        {
            flashes.Clear();
            tracers.Clear();
            puffs.Clear();
            rpgs.Clear();
            flares.Clear();
            ActiveQuads = 0;
        }

        public void Release()
        {
            Clear();
            glowBatch.Release();
            smokeBatch.Release();
            if (glowMat != null) { UnityEngine.Object.Destroy(glowMat); glowMat = null; }
            if (smokeMat != null) { UnityEngine.Object.Destroy(smokeMat); smokeMat = null; }
        }

        private void EnsureMaterials()
        {
            if (glowMat == null && GlowFx.Glow != null)
            {
                glowMat = new Material(GlowFx.Glow)
                {
                    name = "BoscaliSummer.WarzoneGlow",
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (glowMat.HasProperty("_BaseColor")) glowMat.SetColor("_BaseColor", new Color(6f, 6f, 6f, 1f));
                if (glowMat.HasProperty("_Color")) glowMat.SetColor("_Color", new Color(6f, 6f, 6f, 1f));
            }
            if (smokeMat == null && SmokeFx.Puff != null)
            {
                smokeMat = new Material(SmokeFx.Puff)
                {
                    name = "BoscaliSummer.WarzoneSmoke",
                    hideFlags = HideFlags.HideAndDontSave
                };
            }
        }

        private float Next01()
        {
            rng ^= rng << 13;
            rng ^= rng >> 17;
            rng ^= rng << 5;
            return (rng & 0x00FFFFFFu) / 16777216f;
        }

        private sealed class QuadBatch
        {
            public readonly Mesh Mesh;
            private readonly List<Vector3> verts;
            private readonly List<Vector2> uvs;
            private readonly List<Color32> colors;
            private readonly List<int> tris;
            private readonly int maxQuads;

            public int Quads { get; private set; }

            public QuadBatch(string name, int quadCapacity)
            {
                maxQuads = quadCapacity;
                verts = new List<Vector3>(quadCapacity * 4);
                uvs = new List<Vector2>(quadCapacity * 4);
                colors = new List<Color32>(quadCapacity * 4);
                tris = new List<int>(quadCapacity * 6);
                Mesh = new Mesh { name = name };
                Mesh.MarkDynamic();
            }

            public void Clear()
            {
                verts.Clear();
                uvs.Clear();
                colors.Clear();
                tris.Clear();
                Quads = 0;
            }

            public void AddBillboard(Vector3 center, Vector3 right, Vector3 up, float size, Color color)
            {
                if (Quads >= maxQuads) return;
                float h = size * 0.5f;
                Vector3 rx = right * h;
                Vector3 uy = up * h;
                int b = verts.Count;
                verts.Add(center - rx - uy);
                verts.Add(center + rx - uy);
                verts.Add(center + rx + uy);
                verts.Add(center - rx + uy);
                AddTail(color);
            }

            public void AddRibbon(Vector3 tail, Vector3 head, Vector3 halfSide, Color color)
            {
                if (Quads >= maxQuads) return;
                int b = verts.Count;
                verts.Add(tail - halfSide);
                verts.Add(tail + halfSide);
                verts.Add(head + halfSide);
                verts.Add(head - halfSide);
                AddTail(color);
            }

            private void AddTail(Color color)
            {
                int b = verts.Count - 4;
                Color32 c = color;
                uvs.Add(new Vector2(0f, 0f));
                uvs.Add(new Vector2(1f, 0f));
                uvs.Add(new Vector2(1f, 1f));
                uvs.Add(new Vector2(0f, 1f));
                colors.Add(c); colors.Add(c); colors.Add(c); colors.Add(c);
                tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
                tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
                Quads++;
            }

            public void Flush(Vector3 camLocal)
            {
                Mesh.Clear(false);
                Mesh.SetVertices(verts);
                Mesh.SetUVs(0, uvs);
                Mesh.SetColors(colors);
                Mesh.SetTriangles(tris, 0, false);
                Mesh.bounds = new Bounds(camLocal, Vector3.one * 20000f);
            }

            public void Release()
            {
                Clear();
                if (Mesh != null) UnityEngine.Object.Destroy(Mesh);
            }
        }
    }
}
