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
            public float Speed;
            public float RibbonLength;
            public float Born;
            public float Life;
            public Color Color;
            public bool Heavy;
            public bool SpawnDust;
        }

        private struct Spark
        {
            public Vector3 Global;
            public Vector3 Vel;
            public float Born;
            public float Life;
            public Color Color;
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

        private const int MaxFlashes = 192;
        private const int MaxTracers = 256;
        private const int MaxSparks = 96;
        private const int MaxPuffs = 420;
        private const int MaxRpgs = 16;
        private const int MaxFlares = 8;

        private readonly List<Flash> flashes = new List<Flash>(MaxFlashes);
        private readonly List<Tracer> tracers = new List<Tracer>(MaxTracers);
        private readonly List<Spark> sparks = new List<Spark>(MaxSparks);
        private readonly List<Puff> puffs = new List<Puff>(MaxPuffs);
        private readonly List<Rpg> rpgs = new List<Rpg>(MaxRpgs);
        private readonly List<Flare> flares = new List<Flare>(MaxFlares);

        private readonly QuadBatch streakBatch = new QuadBatch("BoscaliSummer.WarzoneStreakFx", MaxTracers + MaxSparks);
        private readonly QuadBatch glowBatch = new QuadBatch("BoscaliSummer.WarzoneGlowFx", MaxFlashes + MaxRpgs + MaxFlares);
        private readonly QuadBatch smokeBatch = new QuadBatch("BoscaliSummer.WarzoneSmokeFx", MaxPuffs);

        private Texture2D streakTex;
        private Texture2D denseSmokeTex;
        private Material streakMat;
        private Material glowMat;
        private Material smokeMat;
        private uint rng = 0x51A7BEEFu;

        public int ActiveTracers => tracers.Count;
        public int ActiveQuads { get; private set; }

        public void EmitFlash(Vector3 globalPos, float size, Color color, float life = 0.11f)
        {
            if (flashes.Count >= MaxFlashes) return;
            flashes.Add(new Flash
            {
                Global = globalPos,
                Born = Time.unscaledTime,
                Life = life,
                Size = size,
                Color = color
            });
        }

        public void EmitTracer(Vector3 globalStart, Vector3 globalTarget, Color factionColor, bool defender = true, bool heavy = false)
        {
            if (tracers.Count >= MaxTracers) return;
            Vector3 delta = globalTarget - globalStart;
            float dist = delta.magnitude;
            if (dist < 2f) return;
            Vector3 dir = delta / dist;
            UrbanFxPlan.TracerColor(factionColor.r, factionColor.g, factionColor.b, defender, out float r, out float g, out float b);
            Color col = new Color(r, g, b, 1f);
            float speed = heavy ? 380f : 310f;
            float maxLen = heavy ? 520f : 380f;
            float length = Mathf.Min(dist, maxLen);
            tracers.Add(new Tracer
            {
                Start = globalStart,
                Dir = dir,
                Length = length,
                Speed = speed,
                RibbonLength = heavy ? 30f : 18f,
                Born = Time.unscaledTime,
                Life = Mathf.Max(0.07f, length / speed),
                Color = col,
                Heavy = heavy,
                SpawnDust = heavy || Next01() < 0.35f
            });
        }

        public void EmitExplosion(Vector3 globalPos, float scale = 1f)
        {
            // Single brief bright flash so explosions read crisply without lingering orange sun orbs.
            EmitFlash(globalPos + Vector3.up * 1.1f, 3.8f * scale, new Color(1f, 0.88f, 0.55f, 0.95f), 0.14f);

            // Tall billowing dark-shock + urban concrete-dust plume (high CAS readability from 300-2000 m AGL).
            int plumeCount = Mathf.Clamp(Mathf.RoundToInt(7 * scale), 5, 9);
            for (int k = 0; k < plumeCount; k++)
            {
                float frac = k / (float)plumeCount;
                Vector3 jitter = new Vector3((Next01() - 0.5f) * 4.0f * scale, 0.4f + frac * 3.0f, (Next01() - 0.5f) * 4.0f * scale);
                Vector3 vel = new Vector3(
                    (Next01() - 0.5f) * 2.2f + 1.1f,
                    4.5f + frac * 6.8f + Next01() * 2.4f,
                    (Next01() - 0.5f) * 2.2f);
                Color col = k < 3
                    ? new Color(0.14f, 0.13f, 0.12f, 0.84f)
                    : new Color(0.46f, 0.41f, 0.35f, 0.68f);
                EmitCustomPuff(globalPos + jitter, vel, 6.2f + Next01() * 3.5f, (3.4f + frac * 1.4f) * scale, (16f + frac * 11f) * scale, col);
            }

            // Flying glowing sparks/embers.
            int sparkCount = Mathf.Clamp(Mathf.RoundToInt(6 * scale), 4, 9);
            for (int k = 0; k < sparkCount && sparks.Count < MaxSparks; k++)
            {
                float a = Next01() * Mathf.PI * 2f;
                float spd = (9f + Next01() * 15f) * scale;
                sparks.Add(new Spark
                {
                    Global = globalPos + Vector3.up * 0.8f,
                    Vel = new Vector3(Mathf.Cos(a) * spd, (7f + Next01() * 11f) * scale, Mathf.Sin(a) * spd),
                    Born = Time.unscaledTime,
                    Life = 0.55f + Next01() * 0.55f,
                    Color = new Color(1f, 0.72f, 0.25f, 1f)
                });
            }
        }

        public void EmitTacticalSmoke(Vector3 globalPos, Color tint)
        {
            Color col = new Color(tint.r, tint.g, tint.b, 0.88f);
            for (int i = 0; i < 3; i++)
            {
                Vector3 jitter = new Vector3((Next01() - 0.5f) * 2.0f, 1.0f + i * 2.2f, (Next01() - 0.5f) * 2.0f);
                Vector3 vel = new Vector3(1.5f + (Next01() - 0.5f) * 0.6f, 3.2f + i * 1.1f + Next01() * 0.9f, 0.35f + (Next01() - 0.5f) * 0.6f);
                EmitCustomPuff(globalPos + jitter, vel, 10.5f + Next01() * 2.5f, 5.5f, 26f, col);
            }
        }

        public void EmitBattleSmoke(Vector3 globalPos, bool withFire)
        {
            Vector3 vel = new Vector3(1.5f + (Next01() - 0.5f) * 0.8f, 3.8f + Next01() * 1.6f, 0.4f + (Next01() - 0.5f) * 0.8f);
            Color dark = new Color(0.10f, 0.09f, 0.09f, 0.82f);
            EmitCustomPuff(globalPos + Vector3.up * 1.2f, vel, 11.5f + Next01() * 3.5f, 5.5f, 27f, dark);
            if (withFire)
            {
                float size = 2.4f + Next01() * 1.2f;
                EmitFlash(globalPos + Vector3.up * 1.1f, size, new Color(1f, 0.42f, 0.08f, 0.85f), 0.35f);
            }
        }

        public void EmitDustPuff(Vector3 globalPos, float startSize = 1.4f, float endSize = 4.2f)
        {
            Vector3 vel = new Vector3((Next01() - 0.5f) * 1.0f, 1.0f + Next01() * 0.9f, (Next01() - 0.5f) * 1.0f);
            EmitCustomPuff(globalPos + Vector3.up * 0.4f, vel, 2.2f + Next01() * 1.1f, startSize, endSize,
                new Color(0.54f, 0.49f, 0.42f, 0.58f));
        }

        public void EmitDustBurst(Vector3 globalPos, int count)
        {
            for (int i = 0; i < count; i++)
            {
                Vector3 jitter = new Vector3((Next01() - 0.5f) * 4.5f, Next01() * 1.5f, (Next01() - 0.5f) * 4.5f);
                EmitDustPuff(globalPos + jitter, 2.0f, 6.5f);
            }
        }

        public void EmitRpg(Vector3 globalStart, Vector3 globalTarget)
        {
            if (rpgs.Count >= MaxRpgs) return;
            Vector3 delta = globalTarget - globalStart;
            float dist = delta.magnitude;
            if (dist < 15f) return;
            EmitFlash(globalStart, 3.2f, new Color(1f, 0.72f, 0.30f, 1f), 0.16f);
            EmitDustPuff(globalStart, 1.8f, 5.5f);
            rpgs.Add(new Rpg
            {
                Start = globalStart,
                Target = globalTarget,
                Dir = delta / dist,
                Distance = dist,
                Born = Time.unscaledTime,
                TravelSeconds = Mathf.Clamp(dist / 105f, 0.30f, 2.6f),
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
            if (glowMat == null && smokeMat == null && streakMat == null) return;

            Vector3 camLocal = cam.transform.position;
            Vector3 camGlobal = camLocal - originShift;
            Vector3 camRight = cam.transform.right;
            Vector3 camUp = cam.transform.up;

            // Update RPGs and emit dense smoke trail + impact explosion.
            for (int i = rpgs.Count - 1; i >= 0; i--)
            {
                Rpg r = rpgs[i];
                float age = now - r.Born;
                if (age >= r.TravelSeconds)
                {
                    if ((r.Target - camGlobal).sqrMagnitude <= fxRangeSq)
                        EmitExplosion(r.Target, 1.15f);
                    rpgs.RemoveAt(i);
                    continue;
                }
                float u = age / r.TravelSeconds;
                float arc = 4f * u * (1f - u) * Mathf.Min(12f, r.Distance * 0.06f);
                Vector3 pos = r.Start + r.Dir * (r.Distance * u) + Vector3.up * arc;
                if (age >= r.NextPuff)
                {
                    r.NextPuff = age + 0.045f;
                    rpgs[i] = r;
                    EmitCustomPuff(pos, new Vector3(0.4f, 0.6f, 0.2f), 2.8f, 1.0f, 3.8f, new Color(0.80f, 0.78f, 0.75f, 0.55f));
                }
            }

            // Update sparks.
            for (int i = sparks.Count - 1; i >= 0; i--)
            {
                Spark sp = sparks[i];
                if (now - sp.Born >= sp.Life)
                {
                    sparks.RemoveAt(i);
                    continue;
                }
                sp.Vel.y -= 9.81f * dt;
                sp.Global += sp.Vel * dt;
                sparks[i] = sp;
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
                    Vector3 end = t.Start + t.Dir * t.Length;
                    if ((end - camGlobal).sqrMagnitude <= fxRangeSq)
                    {
                        if (t.SpawnDust) EmitDustPuff(end, t.Heavy ? 1.8f : 1.0f, t.Heavy ? 5.0f : 2.8f);
                        if (t.Heavy && sparks.Count + 2 <= MaxSparks)
                        {
                            for (int s = 0; s < 2; s++)
                            {
                                sparks.Add(new Spark
                                {
                                    Global = end,
                                    Vel = (-t.Dir + new Vector3(Next01() - 0.5f, 0.4f + Next01() * 0.8f, Next01() - 0.5f)) * (7f + Next01() * 8f),
                                    Born = now,
                                    Life = 0.35f + Next01() * 0.25f,
                                    Color = new Color(1f, 0.82f, 0.38f, 1f)
                                });
                            }
                        }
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
            streakBatch.Clear();
            glowBatch.Clear();
            smokeBatch.Clear();
            int remaining = quadCap;

            for (int i = 0; i < flares.Count && remaining > 0; i++)
            {
                Flare f = flares[i];
                if ((f.Global - camGlobal).sqrMagnitude > fxRangeSq) continue;
                float u = (now - f.Born) / f.Life;
                float alpha = u < 0.1f ? u / 0.1f : (u > 0.85f ? (1f - u) / 0.15f : 1f);
                glowBatch.AddBillboard(f.Global + originShift, camRight, camUp, 18f, new Color(1f, 0.94f, 0.76f, alpha));
                remaining--;
            }

            for (int i = 0; i < rpgs.Count && remaining > 0; i++)
            {
                Rpg r = rpgs[i];
                float u = Mathf.Clamp01((now - r.Born) / r.TravelSeconds);
                float arc = 4f * u * (1f - u) * Mathf.Min(12f, r.Distance * 0.06f);
                Vector3 g = r.Start + r.Dir * (r.Distance * u) + Vector3.up * arc;
                if ((g - camGlobal).sqrMagnitude > fxRangeSq) continue;
                glowBatch.AddBillboard(g + originShift, camRight, camUp, 4.5f, new Color(1f, 0.82f, 0.38f, 1f));
                remaining--;
            }

            for (int i = 0; i < tracers.Count && remaining > 0; i++)
            {
                Tracer tr = tracers[i];
                float age = now - tr.Born;
                float headDist = Mathf.Min(tr.Length, age * tr.Speed);
                Vector3 headGlobal = tr.Start + tr.Dir * headDist;
                float dSq = (headGlobal - camGlobal).sqrMagnitude;
                if (dSq > fxRangeSq) continue;
                Vector3 tailGlobal = tr.Start + tr.Dir * Mathf.Max(0f, headDist - tr.RibbonLength);
                Vector3 headLocal = headGlobal + originShift;
                Vector3 tailLocal = tailGlobal + originShift;
                Vector3 side = Vector3.Cross(tr.Dir, headLocal - camLocal);
                float mag = side.magnitude;
                side = mag > 1e-4f ? side / mag : camRight;
                float halfW = UrbanFxPlan.TracerHalfWidth(Mathf.Sqrt(dSq), tr.Heavy);
                streakBatch.AddRibbon(tailLocal, headLocal, side * halfW, tr.Color);
                remaining--;
            }

            for (int i = 0; i < sparks.Count && remaining > 0; i++)
            {
                Spark sp = sparks[i];
                float dSq = (sp.Global - camGlobal).sqrMagnitude;
                if (dSq > fxRangeSq) continue;
                float alpha = 1f - Mathf.Clamp01((now - sp.Born) / sp.Life);
                Vector3 headLocal = sp.Global + originShift;
                Vector3 velDir = sp.Vel.sqrMagnitude > 0.1f ? sp.Vel.normalized : Vector3.up;
                Vector3 tailLocal = headLocal - velDir * 2.2f;
                Vector3 side = Vector3.Cross(velDir, headLocal - camLocal);
                float mag = side.magnitude;
                side = mag > 1e-4f ? side / mag : camRight;
                Color c = sp.Color;
                c.a *= alpha;
                streakBatch.AddRibbon(tailLocal, headLocal, side * Mathf.Clamp(Mathf.Sqrt(dSq) * 0.0012f, 0.14f, 0.9f), c);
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
                float visSize = UrbanFxPlan.FlashSize(fl.Size, Mathf.Sqrt(dSq));
                glowBatch.AddBillboard(fl.Global + originShift, camRight, camUp, visSize, c);
                remaining--;
            }

            for (int i = 0; i < puffs.Count && remaining > 0; i++)
            {
                Puff pf = puffs[i];
                if ((pf.Global - camGlobal).sqrMagnitude > fxRangeSq) continue;
                float u = Mathf.Clamp01((now - pf.Born) / pf.Life);
                float size = Mathf.Lerp(pf.StartSize, pf.EndSize, u);
                float fadeIn = u < 0.08f ? u / 0.08f : 1f;
                Color c = pf.Color;
                c.a *= fadeIn * (1f - u * u);
                smokeBatch.AddBillboard(pf.Global + originShift, camRight, camUp, size, c);
                remaining--;
            }

            ActiveQuads = streakBatch.Quads + glowBatch.Quads + smokeBatch.Quads;
            if (streakMat != null && streakBatch.Quads > 0)
            {
                streakBatch.Flush(camLocal);
                Graphics.DrawMesh(streakBatch.Mesh, Matrix4x4.identity, streakMat, 0, null, 0, null, ShadowCastingMode.Off, false);
            }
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
            sparks.Clear();
            puffs.Clear();
            rpgs.Clear();
            flares.Clear();
            ActiveQuads = 0;
        }

        public void Release()
        {
            Clear();
            streakBatch.Release();
            glowBatch.Release();
            smokeBatch.Release();
            if (streakMat != null) { UnityEngine.Object.Destroy(streakMat); streakMat = null; }
            if (streakTex != null) { UnityEngine.Object.Destroy(streakTex); streakTex = null; }
            if (denseSmokeTex != null) { UnityEngine.Object.Destroy(denseSmokeTex); denseSmokeTex = null; }
            if (glowMat != null) { UnityEngine.Object.Destroy(glowMat); glowMat = null; }
            if (smokeMat != null) { UnityEngine.Object.Destroy(smokeMat); smokeMat = null; }
        }

        private void EmitCustomPuff(Vector3 globalPos, Vector3 vel, float life, float startSize, float endSize, Color color)
        {
            if (puffs.Count >= MaxPuffs) return;
            puffs.Add(new Puff
            {
                Global = globalPos,
                Vel = vel,
                Born = Time.unscaledTime,
                Life = life,
                StartSize = startSize,
                EndSize = endSize,
                Color = color
            });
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
                if (glowMat.HasProperty("_BaseColor")) glowMat.SetColor("_BaseColor", new Color(6.5f, 6.5f, 6.5f, 1f));
                if (glowMat.HasProperty("_Color")) glowMat.SetColor("_Color", new Color(6.5f, 6.5f, 6.5f, 1f));
            }
            if (streakMat == null && GlowFx.Glow != null)
            {
                streakTex = CreateStreakTexture();
                streakMat = new Material(GlowFx.Glow)
                {
                    name = "BoscaliSummer.WarzoneStreak",
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (streakMat.HasProperty("_BaseMap")) streakMat.SetTexture("_BaseMap", streakTex);
                if (streakMat.HasProperty("_MainTex")) streakMat.SetTexture("_MainTex", streakTex);
                streakMat.mainTexture = streakTex;
                if (streakMat.HasProperty("_BaseColor")) streakMat.SetColor("_BaseColor", new Color(11f, 11f, 11f, 1f));
                if (streakMat.HasProperty("_Color")) streakMat.SetColor("_Color", new Color(11f, 11f, 11f, 1f));
            }
            if (smokeMat == null && SmokeFx.Puff != null)
            {
                denseSmokeTex = CreateDenseSmokeTexture();
                smokeMat = new Material(SmokeFx.Puff)
                {
                    name = "BoscaliSummer.WarzoneSmoke",
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (smokeMat.HasProperty("_BaseMap")) smokeMat.SetTexture("_BaseMap", denseSmokeTex);
                if (smokeMat.HasProperty("_MainTex")) smokeMat.SetTexture("_MainTex", denseSmokeTex);
                smokeMat.mainTexture = denseSmokeTex;
            }
        }

        private static Texture2D CreateDenseSmokeTexture()
        {
            const int res = 64;
            var tex = new Texture2D(res, res, TextureFormat.RGBA32, false)
            {
                name = "BoscaliSummer.WarzoneDenseSmokeTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var px = new Color[res * res];
            for (int y = 0; y < res; y++)
            {
                float v = (y + 0.5f) / res * 2f - 1f;
                for (int x = 0; x < res; x++)
                {
                    float u = (x + 0.5f) / res * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float rim = 1f - Mathf.SmoothStep(0.42f, 1.0f, r);
                    float billow = 0.78f + 0.22f * Mathf.PerlinNoise(x * 0.23f + 3.1f, y * 0.23f + 7.4f);
                    px[y * res + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(rim * billow));
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D CreateStreakTexture()
        {
            const int w = 64, h = 16;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "BoscaliSummer.WarzoneStreakTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h * 2f - 1f;
                float av = Mathf.Abs(v);
                float across = Mathf.Exp(-av * av * 5.2f) + 0.35f * (1f - Mathf.SmoothStep(0.45f, 1f, av));
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    // Tail at u=0 tapers softly; hot tip near u=0.92..1.0 glows white-hot.
                    float tailIn = Mathf.SmoothStep(0f, 0.32f, u);
                    float headOut = 1f - Mathf.SmoothStep(0.88f, 1f, u);
                    float along = tailIn * headOut * (0.45f + 0.55f * u);
                    float a = Mathf.Clamp01(along * across);
                    float hotCore = Mathf.Clamp01(Mathf.Exp(-av * av * 16f) * Mathf.SmoothStep(0.55f, 0.92f, u));
                    float lum = 1f + hotCore * 0.5f;
                    px[y * w + x] = new Color(lum, lum, lum, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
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
                verts.Add(center - rx - uy);
                verts.Add(center + rx - uy);
                verts.Add(center + rx + uy);
                verts.Add(center - rx + uy);
                AddTail(color, false);
            }

            public void AddRibbon(Vector3 tail, Vector3 head, Vector3 halfSide, Color color)
            {
                if (Quads >= maxQuads) return;
                // Tail at u=0, Head at u=1 so streak texture puts bright hot tip at head!
                verts.Add(tail - halfSide);
                verts.Add(head - halfSide);
                verts.Add(head + halfSide);
                verts.Add(tail + halfSide);
                AddTail(color, true);
            }

            private void AddTail(Color color, bool ribbon)
            {
                int b = verts.Count - 4;
                Color32 c = color;
                if (ribbon)
                {
                    uvs.Add(new Vector2(0f, 0f));
                    uvs.Add(new Vector2(1f, 0f));
                    uvs.Add(new Vector2(1f, 1f));
                    uvs.Add(new Vector2(0f, 1f));
                }
                else
                {
                    uvs.Add(new Vector2(0f, 0f));
                    uvs.Add(new Vector2(1f, 0f));
                    uvs.Add(new Vector2(1f, 1f));
                    uvs.Add(new Vector2(0f, 1f));
                }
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
