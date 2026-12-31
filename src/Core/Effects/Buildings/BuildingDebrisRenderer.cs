using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Buildings;

/// <summary>
/// Draws the solid leftovers of destroyed buildings as instanced meshes: lying rubble and flying concrete chunks and
/// girders, plus fire glow sprites and a few point lights.
/// </summary>
internal sealed class BuildingDebrisRenderer
{
    private const int MaxRubbleSlots = 380;
    private const int MaxDebrisSlots = 120;
    private const int MaxGlowQuads = 96;
    private const int MaxLights = 3;
    private const int MaxTransientGlows = 48;
    private const int MaxInstancedBatch = 1023;

    private struct RubblePiece
    {
        internal bool Active;
        internal int OwnerId;
        internal RubbleKind Kind;
        internal Vector3 GlobalPos;
        internal Matrix4x4 GlobalMatrix;
        internal float Radius;
    }

    private struct BallisticPiece
    {
        internal bool Active;
        internal RubbleKind Kind;
        internal Vector3 GlobalPos;
        internal Vector3 Velocity;
        internal Quaternion Rotation;
        internal Vector3 SpinDeg;
        internal Vector3 Scale;
        internal float GroundGlobalY;
        internal float Age;
        internal float Life;
        internal bool Bounced;
    }

    private struct TransientGlow
    {
        internal bool Active;
        internal Vector3 GlobalPos;
        internal float Age;
        internal float Life;
        internal float StartSize;
        internal float EndSize;
        internal Color Color;
    }

    private struct LightCandidate
    {
        internal Vector3 LocalPos;
        internal float Range;
        internal float Intensity;
        internal Color Color;
        internal float Score;
    }

    private readonly RubblePiece[] rubble = new RubblePiece[MaxRubbleSlots];
    private readonly BallisticPiece[] debris = new BallisticPiece[MaxDebrisSlots];
    private readonly TransientGlow[] transientGlows = new TransientGlow[MaxTransientGlows];
    private readonly LightCandidate[] lightCandidates = new LightCandidate[MaxLights];
    private readonly Light[] lights = new Light[MaxLights];

    private readonly Matrix4x4[] moundMatrices = new Matrix4x4[MaxRubbleSlots + MaxDebrisSlots];
    private readonly Matrix4x4[] slabMatrices = new Matrix4x4[MaxRubbleSlots + MaxDebrisSlots];
    private readonly Matrix4x4[] girderMatrices = new Matrix4x4[MaxRubbleSlots + MaxDebrisSlots];
    private readonly Plane[] frustumPlanes = new Plane[6];

    private readonly List<Vector3> glowVerts = new List<Vector3>(MaxGlowQuads * 4);
    private readonly List<Vector2> glowUvs = new List<Vector2>(MaxGlowQuads * 4);
    private readonly List<Color32> glowColors = new List<Color32>(MaxGlowQuads * 4);
    private readonly List<int> glowTris = new List<int>(MaxGlowQuads * 6);

    private Mesh moundMesh, slabMesh, girderMesh, glowMesh;
    private Material moundMat, slabMat, girderMat, glowMat;
    private Texture2D rubbleTex, slabTex, fireGlowTex;
    private GameObject lightRoot;

    private int rubbleHead;
    private int rubbleActiveCount;
    private int debrisActiveCount;
    private int transientGlowCount;
    private int glowQuadCount;
    private int glowCap;
    private int lightCount;
    private int lightMax;
    private Vector3 glowCamPos, glowCamRight, glowCamUp;
    private float glowCullSq;
    private Vector3 lightCamPos;
    private bool initialized;

    internal int ActiveRubble => rubbleActiveCount;
    internal int ActiveDebris => debrisActiveCount;
    internal int ActiveGlows => glowQuadCount;
    internal bool HasGlowCapacity => glowQuadCount < glowCap;
    internal bool HasAnyActive => rubbleActiveCount > 0 || debrisActiveCount > 0 || transientGlowCount > 0 || ActiveLights > 0;
    internal int ActiveLights { get; private set; }
    internal int LastDrawCalls { get; private set; }

    private static bool IsFinite(Vector3 v) => Scalar.IsFinite(v.x) && Scalar.IsFinite(v.y) && Scalar.IsFinite(v.z);

    internal bool IsWarmed => initialized && moundMesh != null && slabMesh != null && girderMesh != null && glowMesh != null;

    internal void WarmAssets()
    {
        if (GameManager.IsHeadless) return;
        EnsureAssets();
    }

    internal void AddRuinRubble(GlobalPosition center, Vector2 half, float height, uint seed, int ownerId, BuildingFxBudget budget)
    {
        if (GameManager.IsHeadless) return;
        int cap = Mathf.Min(MaxRubbleSlots, budget.RubblePieces);
        if (cap <= 0) return;

        Vector3 baseGlobal = center.AsVector3();
        if (!IsFinite(baseGlobal) || !Scalar.IsFinite(half.x) || !Scalar.IsFinite(half.y) || !Scalar.IsFinite(height)) return;
        if (Datum.origin != null && WorldEffectCamera.DistanceTo(baseGlobal + Datum.origin.position) > budget.RubbleCullMetres * 1.15f)
            return;

        float clampedHx = Mathf.Clamp(half.x, 2f, 45f);
        float clampedHz = Mathf.Clamp(half.y, 2f, 45f);
        float clampedH = Mathf.Clamp(height, 3f, 180f);
        int pieces = RubbleLayoutPolicy.PieceCount(clampedHx, clampedHz, clampedH);
        for (int i = 0; i < pieces; i++)
        {
            RubbleSpec spec = RubbleLayoutPolicy.BuildPiece(i, pieces, clampedHx, clampedHz, clampedH, seed);
            int slot = rubbleHead % cap;
            rubbleHead = (rubbleHead + 1) % cap;
            if (!rubble[slot].Active) rubbleActiveCount++;
            Vector3 gPos = new Vector3(baseGlobal.x + spec.OffsetX, baseGlobal.y + spec.OffsetY, baseGlobal.z + spec.OffsetZ);
            Quaternion rot = Quaternion.Euler(spec.PitchDeg, spec.YawDeg, spec.RollDeg);
            Vector3 scale = new Vector3(spec.ScaleX, spec.ScaleY, spec.ScaleZ);
            rubble[slot] = new RubblePiece
            {
                Active = true,
                OwnerId = ownerId,
                Kind = spec.Kind,
                GlobalPos = gPos,
                GlobalMatrix = Matrix4x4.TRS(gPos, rot, scale),
                Radius = Mathf.Max(spec.ScaleX, Mathf.Max(spec.ScaleY, spec.ScaleZ)) * 0.85f
            };
        }
    }

    internal void ReleaseOwnerRubble(int ownerId)
    {
        if (ownerId == 0) return;
        for (int i = 0; i < MaxRubbleSlots; i++)
        {
            if (rubble[i].Active && rubble[i].OwnerId == ownerId)
            {
                rubble[i].Active = false;
                rubble[i].OwnerId = 0;
                if (rubbleActiveCount > 0) rubbleActiveCount--;
            }
        }
    }

    internal void SpawnDebrisBurst(
        Vector3 globalOrigin, Vector3 baseDirection, float groundGlobalY,
        int count, float minSpeed, float maxSpeed, float scaleFactor, bool includeGirders, BuildingFxBudget budget)
    {
        if (GameManager.IsHeadless || count <= 0) return;
        if (!IsFinite(globalOrigin) || !Scalar.IsFinite(groundGlobalY) || !Scalar.IsFinite(scaleFactor) || scaleFactor <= 0.01f) return;
        int cap = Mathf.Min(MaxDebrisSlots, budget.Debris3D);
        if (cap <= 0) return;

        Vector3 dir = baseDirection.sqrMagnitude > 0.001f ? baseDirection.normalized : Vector3.up;
        int spawned = 0;
        for (int i = 0; i < cap && spawned < count; i++)
        {
            if (debris[i].Active) continue;
            bool girder = includeGirders && (spawned % 4 == 3);
            Vector3 spread = (dir + Random.insideUnitSphere * 0.65f + Vector3.up * 0.42f).normalized;
            float speed = Random.Range(minSpeed, maxSpeed);
            Vector3 sc = girder
                ? new Vector3(Random.Range(0.22f, 0.36f), Random.Range(2.4f, 5.2f) * scaleFactor, Random.Range(0.22f, 0.36f))
                : new Vector3(Random.Range(1.0f, 2.8f) * scaleFactor, Random.Range(0.45f, 1.15f) * scaleFactor, Random.Range(0.9f, 2.4f) * scaleFactor);
            debris[i] = new BallisticPiece
            {
                Active = true,
                Kind = girder ? RubbleKind.Girder : RubbleKind.Slab,
                GlobalPos = globalOrigin + Random.insideUnitSphere * (1.2f * scaleFactor),
                Velocity = spread * speed,
                Rotation = Random.rotationUniform,
                SpinDeg = new Vector3(Random.Range(-240f, 240f), Random.Range(-240f, 240f), Random.Range(-240f, 240f)),
                Scale = sc,
                GroundGlobalY = groundGlobalY + sc.y * 0.3f,
                Age = 0f,
                Life = Random.Range(2.8f, 5.2f),
                Bounced = false
            };
            debrisActiveCount++;
            spawned++;
        }
    }

    internal void AddTransientGlow(Vector3 globalPos, float startSize, float endSize, float life, Color color)
    {
        if (GameManager.IsHeadless || life <= 0.01f) return;
        if (!IsFinite(globalPos) || !Scalar.IsFinite(startSize) || !Scalar.IsFinite(endSize)) return;
        int slot = -1;
        float oldestAge = -1f;
        for (int i = 0; i < MaxTransientGlows; i++)
        {
            if (!transientGlows[i].Active) { slot = i; break; }
            if (transientGlows[i].Age > oldestAge) { oldestAge = transientGlows[i].Age; slot = i; }
        }
        if (slot < 0) return;
        if (!transientGlows[slot].Active) transientGlowCount++;
        transientGlows[slot] = new TransientGlow
        {
            Active = true,
            GlobalPos = globalPos,
            Age = 0f,
            Life = life,
            StartSize = startSize,
            EndSize = endSize,
            Color = color
        };
    }

    internal void Tick(float dt)
    {
        if (dt <= 0f || GameManager.IsHeadless) return;
        if (dt > 0.1f) dt = 0.1f;

        if (debrisActiveCount > 0)
        {
            int live = 0;
            for (int i = 0; i < MaxDebrisSlots; i++)
            {
                ref BallisticPiece p = ref debris[i];
                if (!p.Active) continue;
                p.Age += dt;
                if (p.Age >= p.Life)
                {
                    p.Active = false;
                    continue;
                }
                p.Velocity.y -= 14.5f * (Scalar.Pull / Scalar.G) * dt;
                p.GlobalPos += p.Velocity * dt;
                if (p.GlobalPos.y <= p.GroundGlobalY)
                {
                    p.GlobalPos.y = p.GroundGlobalY;
                    if (!p.Bounced && p.Velocity.y < -3f)
                    {
                        p.Bounced = true;
                        p.Velocity.y = -p.Velocity.y * 0.26f;
                        p.Velocity.x *= 0.52f;
                        p.Velocity.z *= 0.52f;
                        p.SpinDeg *= 0.45f;
                    }
                    else
                    {
                        p.Velocity.y = 0f;
                        p.Velocity.x *= Mathf.Max(0f, 1f - 5f * dt);
                        p.Velocity.z *= Mathf.Max(0f, 1f - 5f * dt);
                        p.SpinDeg *= Mathf.Max(0f, 1f - 6f * dt);
                    }
                }
                p.Rotation = Quaternion.Euler(p.SpinDeg * dt) * p.Rotation;
                live++;
            }
            debrisActiveCount = live;
        }

        if (transientGlowCount > 0)
        {
            int live = 0;
            for (int i = 0; i < MaxTransientGlows; i++)
            {
                ref TransientGlow g = ref transientGlows[i];
                if (!g.Active) continue;
                g.Age += dt;
                if (g.Age >= g.Life)
                {
                    g.Active = false;
                    continue;
                }
                live++;
            }
            transientGlowCount = live;
        }
    }

    internal void BeginFrameOverlays(Camera cam, BuildingFxBudget budget)
    {
        glowVerts.Clear();
        glowUvs.Clear();
        glowColors.Clear();
        glowTris.Clear();
        glowQuadCount = 0;
        glowCap = Mathf.Min(MaxGlowQuads, budget.GlowQuads);
        lightCount = 0;
        lightMax = Mathf.Min(MaxLights, budget.PointLights);

        if (cam != null)
        {
            glowCamPos = cam.transform.position;
            glowCamRight = cam.transform.right;
            glowCamUp = cam.transform.up;
            lightCamPos = glowCamPos;
        }
        else
        {
            glowCamPos = Vector3.zero;
            glowCamRight = Vector3.right;
            glowCamUp = Vector3.up;
            lightCamPos = Vector3.zero;
        }
        glowCullSq = budget.GlowCullMetres * budget.GlowCullMetres;
    }

    internal void PushGlow(Vector3 localPos, float size, Color color)
    {
        if (glowQuadCount >= glowCap || size <= 0.05f || color.a <= 0.01f) return;
        if (!IsFinite(localPos) || !Scalar.IsFinite(size)) return;
        if ((localPos - glowCamPos).sqrMagnitude > glowCullSq) return;

        float h = size * 0.5f;
        Vector3 rx = glowCamRight * h;
        Vector3 uy = glowCamUp * h;
        int b = glowVerts.Count;
        glowVerts.Add(localPos - rx - uy);
        glowVerts.Add(localPos + rx - uy);
        glowVerts.Add(localPos + rx + uy);
        glowVerts.Add(localPos - rx + uy);
        glowUvs.Add(new Vector2(0f, 0f));
        glowUvs.Add(new Vector2(1f, 0f));
        glowUvs.Add(new Vector2(1f, 1f));
        glowUvs.Add(new Vector2(0f, 1f));
        Color32 c = color;
        glowColors.Add(c);
        glowColors.Add(c);
        glowColors.Add(c);
        glowColors.Add(c);
        glowTris.Add(b);
        glowTris.Add(b + 1);
        glowTris.Add(b + 2);
        glowTris.Add(b);
        glowTris.Add(b + 2);
        glowTris.Add(b + 3);
        glowQuadCount++;
    }

    internal void OfferLight(Vector3 localPos, float range, float intensity, Color color, float priorityBoost)
    {
        if (lightMax <= 0 || intensity <= 0.05f) return;
        if (!IsFinite(localPos) || !Scalar.IsFinite(range) || !Scalar.IsFinite(intensity)) return;
        float distSq = (localPos - lightCamPos).sqrMagnitude;
        if (distSq > 1250f * 1250f) return;
        float score = (intensity * priorityBoost) / (1f + distSq * 0.000025f);

        if (lightCount < lightMax)
        {
            lightCandidates[lightCount++] = new LightCandidate
            {
                LocalPos = localPos,
                Range = range,
                Intensity = intensity,
                Color = color,
                Score = score
            };
            return;
        }

        int worst = 0;
        for (int i = 1; i < lightCount; i++)
            if (lightCandidates[i].Score < lightCandidates[worst].Score) worst = i;
        if (score > lightCandidates[worst].Score)
        {
            lightCandidates[worst] = new LightCandidate
            {
                LocalPos = localPos,
                Range = range,
                Intensity = intensity,
                Color = color,
                Score = score
            };
        }
    }

    internal void DrawAndApplyLights(Camera cam, BuildingFxBudget budget)
    {
        LastDrawCalls = 0;
        if (GameManager.IsHeadless || Datum.origin == null || cam == null)
        {
            if (ActiveLights > 0) DisableAllLights();
            return;
        }
        if (rubbleActiveCount == 0 && debrisActiveCount == 0 && transientGlowCount == 0 && glowQuadCount == 0 && lightCount == 0)
        {
            if (ActiveLights > 0) DisableAllLights();
            return;
        }
        ActiveLights = 0;
        EnsureAssets();

        Vector3 originShift = Datum.origin.position;
        Vector3 camPos = cam.transform.position;

        float rubbleCullSq = budget.RubbleCullMetres * budget.RubbleCullMetres;
        int rubbleCap = Mathf.Min(MaxRubbleSlots, budget.RubblePieces);
        int moundCount = 0, slabCount = 0, girderCount = 0;
        int moundLimit = Mathf.Min(MaxInstancedBatch, moundMatrices.Length);
        int slabLimit = Mathf.Min(MaxInstancedBatch, slabMatrices.Length);
        int girderLimit = Mathf.Min(MaxInstancedBatch, girderMatrices.Length);
        bool canInstance = SystemInfo.supportsInstancing;

        if (canInstance && rubbleActiveCount > 0)
        {
            GeometryUtility.CalculateFrustumPlanes(cam, frustumPlanes);
            for (int i = 0; i < rubbleCap; i++)
            {
                ref RubblePiece p = ref rubble[i];
                if (!p.Active) continue;
                Vector3 localPos = p.GlobalPos + originShift;
                if ((localPos - camPos).sqrMagnitude > rubbleCullSq) continue;
                if (!SphereInFrustum(localPos, p.Radius)) continue;
                Matrix4x4 m = p.GlobalMatrix;
                m.m03 += originShift.x;
                m.m13 += originShift.y;
                m.m23 += originShift.z;
                if (p.Kind == RubbleKind.Mound) { if (moundCount < moundLimit) moundMatrices[moundCount++] = m; }
                else if (p.Kind == RubbleKind.Slab) { if (slabCount < slabLimit) slabMatrices[slabCount++] = m; }
                else { if (girderCount < girderLimit) girderMatrices[girderCount++] = m; }
            }
        }

        if (canInstance && debrisActiveCount > 0)
        {
            int debrisCap = Mathf.Min(MaxDebrisSlots, budget.Debris3D);
            for (int i = 0; i < debrisCap; i++)
            {
                ref BallisticPiece p = ref debris[i];
                if (!p.Active) continue;
                Vector3 localPos = p.GlobalPos + originShift;
                if ((localPos - camPos).sqrMagnitude > rubbleCullSq) continue;
                float u = p.Age / Mathf.Max(0.01f, p.Life);
                float fade = u > 0.85f ? Mathf.Clamp01((1f - u) / 0.15f) : 1f;
                if (fade <= 0.02f) continue;
                Matrix4x4 m = Matrix4x4.TRS(localPos, p.Rotation, p.Scale * fade);
                if (p.Kind == RubbleKind.Girder) { if (girderCount < girderLimit) girderMatrices[girderCount++] = m; }
                else { if (slabCount < slabLimit) slabMatrices[slabCount++] = m; }
            }
        }

        if (canInstance && moundCount > 0 && moundMesh != null && moundMat != null)
        {
            Graphics.DrawMeshInstanced(moundMesh, 0, moundMat, moundMatrices, moundCount, null,
                ShadowCastingMode.Off, true, 0, null, LightProbeUsage.Off);
            LastDrawCalls++;
        }
        if (canInstance && slabCount > 0 && slabMesh != null && slabMat != null)
        {
            Graphics.DrawMeshInstanced(slabMesh, 0, slabMat, slabMatrices, slabCount, null,
                ShadowCastingMode.Off, true, 0, null, LightProbeUsage.Off);
            LastDrawCalls++;
        }
        if (canInstance && girderCount > 0 && girderMesh != null && girderMat != null)
        {
            Graphics.DrawMeshInstanced(girderMesh, 0, girderMat, girderMatrices, girderCount, null,
                ShadowCastingMode.Off, true, 0, null, LightProbeUsage.Off);
            LastDrawCalls++;
        }

        // Append transient blast/collapse core glows into the same single HDR quad batch.
        if (transientGlowCount > 0)
        {
            float night = LightPoints.NightLevel();
            float lightIntensity = 12f + night * 48f;
            for (int i = 0; i < MaxTransientGlows; i++)
            {
                ref TransientGlow g = ref transientGlows[i];
                if (!g.Active) continue;
                float u = Mathf.Clamp01(g.Age / Mathf.Max(0.01f, g.Life));
                float fade = u < 0.12f ? u / 0.12f : 1f - ((u - 0.12f) / 0.88f);
                fade = fade * fade;
                Color c = g.Color;
                c.a *= fade;
                Vector3 localPos = g.GlobalPos + originShift;
                PushGlow(localPos, Mathf.Lerp(g.StartSize, g.EndSize, u), c);
                if (fade > 0.15f && (night > 0.08f || u < 0.35f))
                    OfferLight(localPos + Vector3.up * 4f, Mathf.Clamp(g.EndSize * 2.8f, 45f, 90f),
                        lightIntensity * fade, c, 2.2f);
            }
        }

        if (glowQuadCount > 0 && glowMesh != null && glowMat != null)
        {
            glowMesh.Clear(false);
            glowMesh.SetVertices(glowVerts);
            glowMesh.SetUVs(0, glowUvs);
            glowMesh.SetColors(glowColors);
            glowMesh.SetTriangles(glowTris, 0, false);
            glowMesh.bounds = new Bounds(camPos, Vector3.one * 20000f);
            Graphics.DrawMesh(glowMesh, Matrix4x4.identity, glowMat, 0, null, 0, null, ShadowCastingMode.Off, false);
            LastDrawCalls++;
        }

        ApplyLights();
    }

    private void ApplyLights()
    {
        int cap = System.Math.Min(lightMax, FxBus.Profile.FireLightCap);
        if (cap <= 0 || lightCount == 0)
        {
            DisableAllLights();
            return;
        }
        EnsureLightPool();
        if (lightRoot == null) return;
        float now = Time.timeSinceLevelLoad;
        ActiveLights = 0;
        for (int i = 0; i < MaxLights; i++)
        {
            Light l = lights[i];
            if (l == null) continue;
            if (i < lightCount && ActiveLights < cap)
            {
                ref LightCandidate c = ref lightCandidates[i];
                if (FxFrame.TryClaimPointLight(c.LocalPos))
                {
                    float flicker = 0.78f + 0.22f * Mathf.PerlinNoise(i * 11.3f, now * 6.5f);
                    l.transform.position = c.LocalPos;
                    l.color = c.Color;
                    l.range = c.Range;
                    l.intensity = c.Intensity * flicker;
                    l.enabled = true;
                    ActiveLights++;
                    continue;
                }
            }
            l.enabled = false;
        }
    }

    private void DisableAllLights()
    {
        for (int i = 0; i < MaxLights; i++)
            if (lights[i] != null) lights[i].enabled = false;
        ActiveLights = 0;
    }

    private bool SphereInFrustum(Vector3 center, float radius)
    {
        for (int i = 0; i < 6; i++)
            if (frustumPlanes[i].GetDistanceToPoint(center) < -radius) return false;
        return true;
    }

    internal void Clear()
    {
        System.Array.Clear(rubble, 0, rubble.Length);
        System.Array.Clear(debris, 0, debris.Length);
        System.Array.Clear(transientGlows, 0, transientGlows.Length);
        rubbleHead = rubbleActiveCount = debrisActiveCount = transientGlowCount = glowQuadCount = 0;
        LastDrawCalls = 0;
        DisableAllLights();
    }

    internal void DestroyAll()
    {
        Clear();
        if (moundMesh != null) { Object.Destroy(moundMesh); moundMesh = null; }
        if (slabMesh != null) { Object.Destroy(slabMesh); slabMesh = null; }
        if (girderMesh != null) { Object.Destroy(girderMesh); girderMesh = null; }
        if (glowMesh != null) { Object.Destroy(glowMesh); glowMesh = null; }
        if (moundMat != null) { Object.Destroy(moundMat); moundMat = null; }
        if (slabMat != null) { Object.Destroy(slabMat); slabMat = null; }
        if (girderMat != null) { Object.Destroy(girderMat); girderMat = null; }
        if (glowMat != null) { Object.Destroy(glowMat); glowMat = null; }
        if (rubbleTex != null) { Object.Destroy(rubbleTex); rubbleTex = null; }
        if (slabTex != null) { Object.Destroy(slabTex); slabTex = null; }
        if (fireGlowTex != null) { Object.Destroy(fireGlowTex); fireGlowTex = null; }
        if (lightRoot != null) { Object.Destroy(lightRoot); lightRoot = null; }
        System.Array.Clear(lights, 0, lights.Length);
        initialized = false;
    }

    private void EnsureLightPool()
    {
        if (lightRoot != null || Datum.origin == null) return;
        lightRoot = new GameObject("BoscaliSummer.BuildingDamageLights");
        lightRoot.transform.SetParent(Datum.origin, false);
        for (int i = 0; i < MaxLights; i++)
        {
            var go = new GameObject("DamageLight_" + i);
            go.transform.SetParent(lightRoot.transform, false);
            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.shadows = LightShadows.None;
            l.renderMode = LightRenderMode.Auto;
            l.color = new Color(1f, 0.45f, 0.12f);
            l.intensity = 0f;
            l.range = 40f;
            l.enabled = false;
            lights[i] = l;
        }
    }

    private void EnsureAssets()
    {
        if (initialized && moundMesh != null && slabMesh != null && girderMesh != null && glowMesh != null) return;
        initialized = true;

        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) lit = Shader.Find("Standard");

        if (rubbleTex == null) rubbleTex = BuildConcreteTexture("BoscaliSummer.RubbleMoundTex", 0.30f, 0.27f, 0.24f, true);
        if (slabTex == null) slabTex = BuildConcreteTexture("BoscaliSummer.RubbleSlabTex", 0.48f, 0.44f, 0.39f, false);

        if (lit != null)
        {
            if (moundMat == null) moundMat = MakeLitMaterial("BoscaliSummer.RubbleMoundMat", lit, new Color(0.85f, 0.82f, 0.78f, 1f), rubbleTex, 0f, 0.06f);
            if (slabMat == null) slabMat = MakeLitMaterial("BoscaliSummer.RubbleSlabMat", lit, new Color(0.92f, 0.89f, 0.84f, 1f), slabTex, 0f, 0.10f);
            if (girderMat == null) girderMat = MakeLitMaterial("BoscaliSummer.RubbleGirderMat", lit, new Color(0.20f, 0.17f, 0.15f, 1f), null, 0.42f, 0.22f);
        }

        if (GlowFx.Glow != null)
        {
            if (fireGlowTex == null) fireGlowTex = BuildFireGlowTexture();
            if (glowMat == null)
            {
                glowMat = new Material(GlowFx.Glow)
                {
                    name = "BoscaliSummer.BuildingFireGlow",
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (glowMat.HasProperty(ShaderIds.BaseMap)) glowMat.SetTexture(ShaderIds.BaseMap, fireGlowTex);
                if (glowMat.HasProperty(ShaderIds.MainTex)) glowMat.SetTexture(ShaderIds.MainTex, fireGlowTex);
                if (glowMat.HasProperty(ShaderIds.BaseColor)) glowMat.SetColor(ShaderIds.BaseColor, new Color(1.75f, 1.75f, 1.75f, 1f));
                if (glowMat.HasProperty(ShaderIds.Color)) glowMat.SetColor(ShaderIds.Color, new Color(1.75f, 1.75f, 1.75f, 1f));
            }
        }

        if (moundMesh == null) moundMesh = BuildMoundMesh();
        if (slabMesh == null) slabMesh = BuildSlabMesh();
        if (girderMesh == null) girderMesh = BuildGirderMesh();
        if (glowMesh == null)
        {
            glowMesh = new Mesh { name = "BoscaliSummer.BuildingGlowBatch", hideFlags = HideFlags.HideAndDontSave };
            glowMesh.MarkDynamic();
        }
    }

    private static Material MakeLitMaterial(string name, Shader shader, Color tint, Texture2D tex, float metallic, float smoothness)
    {
        var m = new Material(shader)
        {
            name = name,
            enableInstancing = true,
            hideFlags = HideFlags.HideAndDontSave
        };
        if (m.HasProperty(ShaderIds.BaseColor)) m.SetColor(ShaderIds.BaseColor, tint);
        if (m.HasProperty(ShaderIds.Color)) m.SetColor(ShaderIds.Color, tint);
        if (tex != null)
        {
            if (m.HasProperty(ShaderIds.BaseMap)) m.SetTexture(ShaderIds.BaseMap, tex);
            if (m.HasProperty(ShaderIds.MainTex)) m.SetTexture(ShaderIds.MainTex, tex);
        }
        if (m.HasProperty(ShaderIds.Metallic)) m.SetFloat(ShaderIds.Metallic, metallic);
        if (m.HasProperty(ShaderIds.Smoothness)) m.SetFloat(ShaderIds.Smoothness, smoothness);
        return m;
    }

    private static Texture2D BuildConcreteTexture(string name, float rBase, float gBase, float bBase, bool scorched)
    {
        const int res = 128;
        var tex = new Texture2D(res, res, TextureFormat.RGBA32, true)
        {
            name = name,
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };
        var px = new Color32[res * res];
        for (int y = 0; y < res; y++)
        {
            for (int x = 0; x < res; x++)
            {
                float coarse = Mathf.PerlinNoise(x * 0.09f + 2.3f, y * 0.09f + 5.7f);
                float fine = Mathf.PerlinNoise(x * 0.31f + 11.1f, y * 0.31f + 19.4f);
                float speck = Deterministic.UnitFloat(Deterministic.Hash(x, y, scorched ? 17 : 53)) * 0.16f - 0.08f;
                float tone = 0.55f + 0.55f * coarse + 0.25f * (fine - 0.5f) + speck;
                if (scorched && coarse < 0.36f) tone *= 0.45f;
                float r = Mathf.Clamp01(rBase * tone);
                float g = Mathf.Clamp01(gBase * tone);
                float b = Mathf.Clamp01(bBase * tone);
                px[y * res + x] = new Color32((byte)(r * 255f), (byte)(g * 255f), (byte)(b * 255f), 255);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(true, true);
        return tex;
    }

    private static Texture2D BuildFireGlowTexture()
    {
        const int res = 128;
        var tex = new Texture2D(res, res, TextureFormat.RGBA32, false)
        {
            name = "BoscaliSummer.BuildingFireGlowTex",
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
                float wisp = 0.86f + 0.24f * Mathf.PerlinNoise(x * 0.08f + 4.1f, y * 0.08f + 9.3f);
                float t = Mathf.Clamp01(1f - r);
                // Smooth cubic falloff to exact 0 at r=1 with no sharp outer rim even under HDR bloom.
                float a = t * t * t * (0.45f + 0.55f * t * t) * wisp;
                px[y * res + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a));
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, true);
        return tex;
    }

    private static Mesh BuildMoundMesh()
    {
        // Faceted irregular rubble mound spanning [-0.5..0.5] XZ, [0..1] Y, with embedded skirt at y=-0.15.
        const int sides = 8;
        var verts = new List<Vector3>(32);
        var uvs = new List<Vector2>(32);
        var tris = new List<int>(96);

        float[] rOuter = { 0.52f, 0.44f, 0.55f, 0.47f, 0.50f, 0.43f, 0.54f, 0.46f };
        float[] rMid = { 0.31f, 0.26f, 0.35f, 0.28f, 0.33f, 0.25f, 0.32f, 0.29f };
        float[] yMid = { 0.54f, 0.42f, 0.62f, 0.48f, 0.58f, 0.44f, 0.55f, 0.46f };

        for (int i = 0; i < sides; i++)
        {
            float a = i / (float)sides * Mathf.PI * 2f;
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            verts.Add(new Vector3(c * rOuter[i], -0.12f, s * rOuter[i]));
            uvs.Add(new Vector2(c * 1.4f + 0.5f, s * 1.4f + 0.5f));
        }
        for (int i = 0; i < sides; i++)
        {
            float a = (i + 0.25f) / sides * Mathf.PI * 2f;
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            verts.Add(new Vector3(c * rMid[i], yMid[i], s * rMid[i]));
            uvs.Add(new Vector2(c * 0.8f + 0.5f, s * 0.8f + 0.5f));
        }
        int peak = verts.Count;
        verts.Add(new Vector3(0.04f, 1.0f, -0.03f));
        uvs.Add(new Vector2(0.5f, 0.5f));

        for (int i = 0; i < sides; i++)
        {
            int next = (i + 1) % sides;
            int b0 = i, b1 = next;
            int m0 = sides + i, m1 = sides + next;
            tris.Add(b0); tris.Add(m0); tris.Add(m1);
            tris.Add(b0); tris.Add(m1); tris.Add(b1);
            tris.Add(m0); tris.Add(peak); tris.Add(m1);
        }

        return FinalizeFacetedMesh("BoscaliSummer.RubbleMoundMesh", verts, uvs, tris);
    }

    private static Mesh BuildSlabMesh()
    {
        // Chipped asymmetric concrete slab box [-0.5..0.5].
        Vector3[] c =
        {
            new Vector3(-0.50f, -0.50f, -0.48f),
            new Vector3( 0.46f, -0.50f, -0.52f),
            new Vector3( 0.52f, -0.50f,  0.44f),
            new Vector3(-0.44f, -0.50f,  0.50f),
            new Vector3(-0.42f,  0.44f, -0.44f),
            new Vector3( 0.50f,  0.52f, -0.36f),
            new Vector3( 0.36f,  0.38f,  0.50f),
            new Vector3(-0.50f,  0.48f,  0.38f)
        };
        var verts = new List<Vector3>(24);
        var uvs = new List<Vector2>(24);
        var tris = new List<int>(36);
        AddQuad(verts, uvs, tris, c[4], c[7], c[6], c[5]);
        AddQuad(verts, uvs, tris, c[0], c[1], c[2], c[3]);
        AddQuad(verts, uvs, tris, c[0], c[4], c[5], c[1]);
        AddQuad(verts, uvs, tris, c[1], c[5], c[6], c[2]);
        AddQuad(verts, uvs, tris, c[2], c[6], c[7], c[3]);
        AddQuad(verts, uvs, tris, c[3], c[7], c[4], c[0]);
        return FinalizeFacetedMesh("BoscaliSummer.RubbleSlabMesh", verts, uvs, tris);
    }

    private static Mesh BuildGirderMesh()
    {
        // Crossed I-beam silhouette centered at origin, height 1 along Y.
        var verts = new List<Vector3>(48);
        var uvs = new List<Vector2>(48);
        var tris = new List<int>(72);
        AddBox(verts, uvs, tris, Vector3.zero, new Vector3(1.0f, 1.0f, 0.24f));
        AddBox(verts, uvs, tris, Vector3.zero, new Vector3(0.24f, 1.0f, 1.0f));
        return FinalizeFacetedMesh("BoscaliSummer.RubbleGirderMesh", verts, uvs, tris);
    }

    private static void AddBox(List<Vector3> verts, List<Vector2> uvs, List<int> tris, Vector3 center, Vector3 size)
    {
        Vector3 h = size * 0.5f;
        Vector3 p0 = center + new Vector3(-h.x, -h.y, -h.z);
        Vector3 p1 = center + new Vector3( h.x, -h.y, -h.z);
        Vector3 p2 = center + new Vector3( h.x, -h.y,  h.z);
        Vector3 p3 = center + new Vector3(-h.x, -h.y,  h.z);
        Vector3 p4 = center + new Vector3(-h.x,  h.y, -h.z);
        Vector3 p5 = center + new Vector3( h.x,  h.y, -h.z);
        Vector3 p6 = center + new Vector3( h.x,  h.y,  h.z);
        Vector3 p7 = center + new Vector3(-h.x,  h.y,  h.z);
        AddQuad(verts, uvs, tris, p4, p7, p6, p5);
        AddQuad(verts, uvs, tris, p0, p1, p2, p3);
        AddQuad(verts, uvs, tris, p0, p4, p5, p1);
        AddQuad(verts, uvs, tris, p1, p5, p6, p2);
        AddQuad(verts, uvs, tris, p2, p6, p7, p3);
        AddQuad(verts, uvs, tris, p3, p7, p4, p0);
    }

    private static void AddQuad(List<Vector3> verts, List<Vector2> uvs, List<int> tris,
        Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        int i = verts.Count;
        verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
        uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(0f, 1f));
        uvs.Add(new Vector2(1f, 1f)); uvs.Add(new Vector2(1f, 0f));
        tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
        tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
    }

    private static Mesh FinalizeFacetedMesh(string name, List<Vector3> srcVerts, List<Vector2> srcUvs, List<int> srcTris)
    {
        // Split triangles so RecalculateNormals produces crisp broken-concrete facets.
        var fv = new List<Vector3>(srcTris.Count);
        var fu = new List<Vector2>(srcTris.Count);
        var ft = new List<int>(srcTris.Count);
        for (int i = 0; i < srcTris.Count; i++)
        {
            int idx = srcTris[i];
            fv.Add(srcVerts[idx]);
            fu.Add(srcUvs[idx]);
            ft.Add(i);
        }
        var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
        mesh.SetVertices(fv);
        mesh.SetUVs(0, fu);
        mesh.SetTriangles(ft, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        return mesh;
    }
}
