using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal sealed class Watchtower2Gimbal : MonoBehaviour
{
    private Aircraft aircraft;
    private Transform ball;
    private Transform sensor;
    private Transform auxTurret;
    private Quaternion ballRest;
    private Quaternion auxRest;
    private float scanPhase;

    private void Awake()
    {
        if (Application.isBatchMode)
        {
            enabled = false;
            return;
        }
        aircraft = GetComponentInParent<Aircraft>();
        Transform art = transform.Find("StoreArt_" + StoreArt.Watchtower);
        Transform searchRoot = art != null ? art : transform;
        ball = StoreArt.Joint(searchRoot, "Ball");
        sensor = StoreArt.Joint(searchRoot, "Sensor");
        auxTurret = StoreArt.Joint(searchRoot, "AuxTurret");
        if (ball == null && sensor == null && auxTurret == null)
        {
            enabled = false;
            return;
        }
        if (ball != null) ballRest = ball.localRotation;
        if (auxTurret != null) auxRest = auxTurret.localRotation;
    }

    private void LateUpdate()
    {
        if (aircraft == null || aircraft.disabled) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        bool hasTargets = Watchtower2Service.TryGetAimTargets(aircraft, out Vector3 primary, out Vector3 aux, out bool hasAux);
        if (hasTargets)
        {
            if (ball != null) SlewTowards(ball, primary, dt * 8f);
            else if (sensor != null) SlewTowards(sensor, primary, dt * 8f);

            if (auxTurret != null) SlewTowards(auxTurret, hasAux ? aux : primary, dt * 6f);
            return;
        }

        // Gentle idle scan sweep when no active laser target is assigned.
        scanPhase += dt * 0.7f;
        float yaw = Mathf.Sin(scanPhase) * 28f;
        float pitch = 14f + Mathf.Cos(scanPhase * 0.6f) * 8f;
        if (ball != null)
            ball.localRotation = Quaternion.Slerp(ball.localRotation, ballRest * Quaternion.Euler(pitch, yaw, 0f), dt * 3f);
        if (auxTurret != null)
            auxTurret.localRotation = Quaternion.Slerp(auxTurret.localRotation, auxRest * Quaternion.Euler(pitch * 0.6f, -yaw * 0.8f, 0f), dt * 3f);
    }

    private static void SlewTowards(Transform joint, Vector3 worldTarget, float t)
    {
        Vector3 dir = worldTarget - joint.position;
        if (dir.sqrMagnitude < 1f) return;
        Quaternion wanted = Quaternion.LookRotation(dir.normalized, Vector3.up);
        joint.rotation = Quaternion.Slerp(joint.rotation, wanted, Mathf.Clamp01(t));
    }
}

internal static class VeilCloudFx
{
    private sealed class CloudView : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private Renderer[] renderers;
        private MaterialPropertyBlock block;
        private GlobalPosition anchor;
        private float maxRadius;
        private float spawnAt;
        private float expiresAt;

        internal void Configure(GlobalPosition pos, float radius, float remainingS)
        {
            anchor = pos;
            maxRadius = Mathf.Max(10f, radius);
            spawnAt = Time.time;
            expiresAt = spawnAt + Mathf.Max(0.5f, remainingS);
            transform.position = pos.ToLocalPosition();
            if (block == null) block = new MaterialPropertyBlock();
            if (renderers == null) renderers = GetComponentsInChildren<Renderer>(true);
            ApplyFrame();
        }

        private void Update()
        {
            if (Time.time >= expiresAt)
            {
                Destroy(gameObject);
                return;
            }
            ApplyFrame();
        }

        private void ApplyFrame()
        {
            transform.position = anchor.ToLocalPosition();
            float age = Time.time - spawnAt;
            float left = expiresAt - Time.time;
            float bloom = Mathf.SmoothStep(0.18f, 1f, Mathf.Clamp01(age / 2.2f));
            float fade = Mathf.Clamp01(left / 5f);
            transform.localScale = Vector3.one * (maxRadius * bloom);

            Color tint = new Color(0.56f, 0.59f, 0.61f, 0.42f * fade);
            if (renderers == null) return;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(block);
                block.SetColor(BaseColorId, tint);
                block.SetColor(ColorId, tint);
                r.SetPropertyBlock(block);
            }
        }
    }

    private static readonly Dictionary<uint, CloudView> Live = new Dictionary<uint, CloudView>();
    private static Material sharedMaterial;
    private static Mesh sphereMesh;

    internal static void Sync(uint cloudId, GlobalPosition pos, float radius, float remainingS, bool active)
    {
        if (Application.isBatchMode || Datum.origin == null) return;
        if (!active)
        {
            if (Live.TryGetValue(cloudId, out CloudView existing))
            {
                Live.Remove(cloudId);
                if (existing != null) UnityEngine.Object.Destroy(existing.gameObject);
            }
            return;
        }

        if (!Live.TryGetValue(cloudId, out CloudView view) || view == null)
        {
            view = CreateCloud(cloudId);
            if (view == null) return;
            Live[cloudId] = view;
        }
        view.Configure(pos, radius, remainingS);
    }

    internal static void ClearAll()
    {
        foreach (CloudView view in Live.Values)
            if (view != null) UnityEngine.Object.Destroy(view.gameObject);
        Live.Clear();
    }

    private static CloudView CreateCloud(uint cloudId)
    {
        Material mat = GetSmokeMaterial();
        Mesh mesh = GetSphereMesh();
        if (mat == null || mesh == null) return null;

        var root = new GameObject("VeilCloud_" + cloudId);
        root.transform.SetParent(Datum.origin, false);

        // Layered billowing smoke lobes so the 180 m cloud reads organically from air and ground.
        Vector3[] lobes =
        {
            new Vector3(0f, 0.05f, 0f),
            new Vector3(0.32f, 0.12f, 0.22f),
            new Vector3(-0.30f, 0.08f, -0.24f),
            new Vector3(-0.22f, 0.16f, 0.30f),
            new Vector3(0.26f, -0.05f, -0.28f),
        };
        float[] scales = { 1.45f, 1.05f, 1.0f, 0.95f, 0.92f };
        for (int i = 0; i < lobes.Length; i++)
        {
            var lobe = new GameObject("Lobe_" + i);
            lobe.transform.SetParent(root.transform, false);
            lobe.transform.localPosition = lobes[i];
            lobe.transform.localScale = new Vector3(scales[i], scales[i] * 0.72f, scales[i]);
            lobe.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = lobe.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        return root.AddComponent<CloudView>();
    }

    internal static Material GetSmokeMaterial()
    {
        if (sharedMaterial != null) return sharedMaterial;
        Shader shader = VfxBuild.FindUnlitShader();
        if (shader == null) return null;
        sharedMaterial = new Material(shader);
        sharedMaterial.SetFloat("_Surface", 1f);
        sharedMaterial.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        sharedMaterial.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        sharedMaterial.SetInt("_ZWrite", 0);
        sharedMaterial.renderQueue = (int)RenderQueue.Transparent;
        sharedMaterial.color = new Color(0.56f, 0.59f, 0.61f, 0.40f);
        return sharedMaterial;
    }

    internal static Mesh GetSphereMesh()
    {
        if (sphereMesh != null) return sphereMesh;
        GameObject temp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        MeshFilter mf = temp.GetComponent<MeshFilter>();
        if (mf != null) sphereMesh = mf.sharedMesh;
        UnityEngine.Object.DestroyImmediate(temp);
        return sphereMesh;
    }
}

internal static class TempestCloudFx
{
    private sealed class PulseView : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private Renderer targetRenderer;
        private MaterialPropertyBlock block;
        private GlobalPosition anchor;
        private Color startColor;
        private float startRadius, endRadius, duration, bornAt;

        internal void Configure(GlobalPosition pos, float r0, float r1, float lifeS, Color color)
        {
            anchor = pos;
            startRadius = r0;
            endRadius = r1;
            duration = Mathf.Max(0.1f, lifeS);
            startColor = color;
            bornAt = Time.time;
            block = new MaterialPropertyBlock();
            targetRenderer = GetComponent<Renderer>();
            Update();
        }

        private void Update()
        {
            float t = (Time.time - bornAt) / duration;
            if (t >= 1f)
            {
                Destroy(gameObject);
                return;
            }
            transform.position = anchor.ToLocalPosition();
            float scale = Mathf.Lerp(startRadius, endRadius, Mathf.SmoothStep(0f, 1f, t)) * 2f;
            transform.localScale = new Vector3(scale, scale * 0.55f, scale);
            if (targetRenderer != null)
            {
                Color c = startColor;
                c.a *= (1f - t);
                targetRenderer.GetPropertyBlock(block);
                block.SetColor(BaseColorId, c);
                block.SetColor(ColorId, c);
                targetRenderer.SetPropertyBlock(block);
            }
        }
    }

    private static Material additiveMat;

    internal static void Play(byte stage, GlobalPosition pos, float radius)
    {
        if (Application.isBatchMode || Datum.origin == null) return;
        Mesh mesh = VeilCloudFx.GetSphereMesh();
        if (mesh == null) return;

        bool ignite = stage == TempestNet.StageIgnite;
        Material mat = ignite ? GetAdditive() : VeilCloudFx.GetSmokeMaterial();
        if (mat == null) return;

        var go = new GameObject(ignite ? "TempestIgniteFx" : "TempestAerosolFx");
        go.transform.SetParent(Datum.origin, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;

        PulseView view = go.AddComponent<PulseView>();
        if (ignite)
            view.Configure(pos, radius * 0.35f, radius * 1.15f, 0.95f, new Color(1.4f, 0.55f, 0.14f, 0.85f));
        else
            view.Configure(pos, radius * 0.12f, radius, TempestProfile.Stage2DelayS + 0.12f, new Color(0.72f, 0.64f, 0.50f, 0.36f));
    }

    private static Material GetAdditive()
    {
        if (additiveMat != null) return additiveMat;
        additiveMat = VfxBuild.CreateAdditiveMaterial(new Color(1f, 0.55f, 0.15f, 0.8f));
        return additiveMat;
    }
}

internal static class TectonBoreholeFx
{
    private sealed class PlumeView : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private Renderer targetRenderer;
        private MaterialPropertyBlock block;
        private GlobalPosition anchor;
        private Vector3 axis;
        private Color baseColor;
        private float maxHeight, width, duration, bornAt;

        internal void Configure(GlobalPosition pos, Vector3 normal, float heightM, float widthM, float lifeS, Color color)
        {
            anchor = pos;
            axis = normal.sqrMagnitude > 1e-4f ? normal.normalized : Vector3.up;
            maxHeight = heightM;
            width = widthM;
            duration = Mathf.Max(0.2f, lifeS);
            baseColor = color;
            bornAt = Time.time;
            block = new MaterialPropertyBlock();
            targetRenderer = GetComponent<Renderer>();
            transform.rotation = Quaternion.FromToRotation(Vector3.up, axis);
            Update();
        }

        private void Update()
        {
            float t = (Time.time - bornAt) / duration;
            if (t >= 1f)
            {
                Destroy(gameObject);
                return;
            }
            float rise = Mathf.SmoothStep(0.1f, 1f, Mathf.Clamp01(t * 2.5f));
            float h = maxHeight * rise;
            float w = width * (0.65f + 0.65f * t);
            transform.position = anchor.ToLocalPosition() + axis * (h * 0.45f);
            transform.localScale = new Vector3(w, h, w);
            if (targetRenderer != null)
            {
                Color c = baseColor;
                c.a *= (1f - t);
                targetRenderer.GetPropertyBlock(block);
                block.SetColor(BaseColorId, c);
                block.SetColor(ColorId, c);
                targetRenderer.SetPropertyBlock(block);
            }
        }
    }

    internal static void Play(byte stage, GlobalPosition pos, Vector3 normal, float delayS)
    {
        if (Application.isBatchMode || Datum.origin == null) return;
        Mesh mesh = VeilCloudFx.GetSphereMesh();
        Material mat = VeilCloudFx.GetSmokeMaterial();
        if (mesh == null || mat == null) return;

        bool blast = stage == TectonNet.StageBlast;
        var go = new GameObject(blast ? "TectonSeismicGeyserFx" : "TectonBoreholeTremorFx");
        go.transform.SetParent(Datum.origin, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;

        PlumeView view = go.AddComponent<PlumeView>();
        if (blast)
            view.Configure(pos, normal, 85f, 32f, 5.5f, new Color(0.46f, 0.40f, 0.34f, 0.68f));
        else
            view.Configure(pos, normal, 16f, 9f, Mathf.Max(0.4f, delayS), new Color(0.55f, 0.48f, 0.40f, 0.52f));
    }
}

internal sealed class SkywebStrobeFx : MonoBehaviour
{
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private static Material canopyMat;
    private static Material strobeMat;

    private Missile missile;
    private Transform canopy;
    private Renderer strobeRenderer;
    private MaterialPropertyBlock block;
    private float bornAt;

    internal static void Attach(Missile missile)
    {
        if (Application.isBatchMode || missile == null || missile.definition == null || missile.definition.jsonKey != VanguardKeys.Skyweb)
            return;
        if (missile.GetComponent<SkywebStrobeFx>() != null) return;
        SkywebStrobeFx fx = missile.gameObject.AddComponent<SkywebStrobeFx>();
        fx.Init(missile);
    }

    private void Init(Missile owner)
    {
        missile = owner;
        bornAt = Time.time;
        block = new MaterialPropertyBlock();

        Mesh sphere = VeilCloudFx.GetSphereMesh();
        if (sphere == null) return;

        // Visible parachute canopy hovering above the drifting air mine.
        var chuteGo = new GameObject("SkywebCanopy");
        chuteGo.transform.SetParent(transform, false);
        chuteGo.transform.localPosition = Vector3.up * 1.5f;
        chuteGo.transform.localScale = Vector3.one * 0.05f;
        chuteGo.AddComponent<MeshFilter>().sharedMesh = sphere;
        MeshRenderer cmr = chuteGo.AddComponent<MeshRenderer>();
        cmr.sharedMaterial = GetCanopyMaterial();
        cmr.shadowCastingMode = ShadowCastingMode.Off;
        cmr.receiveShadows = false;
        canopy = chuteGo.transform;

        // High-visibility blinking amber warning strobe (visible to all factions).
        var strobeGo = new GameObject("SkywebStrobe");
        strobeGo.transform.SetParent(transform, false);
        strobeGo.transform.localPosition = Vector3.zero;
        strobeGo.transform.localScale = Vector3.one * 0.55f;
        strobeGo.AddComponent<MeshFilter>().sharedMesh = sphere;
        MeshRenderer smr = strobeGo.AddComponent<MeshRenderer>();
        smr.sharedMaterial = GetStrobeMaterial();
        smr.shadowCastingMode = ShadowCastingMode.Off;
        smr.receiveShadows = false;
        strobeRenderer = smr;
    }

    private void LateUpdate()
    {
        if (missile == null || missile.disabled)
        {
            enabled = false;
            return;
        }
        float age = Time.time - bornAt;
        if (canopy != null)
        {
            float open = Mathf.SmoothStep(0.05f, 1f, Mathf.Clamp01(age / 0.8f));
            canopy.position = transform.position + Vector3.up * (1.5f * open);
            canopy.rotation = Quaternion.identity;
            canopy.localScale = new Vector3(2.2f * open, 0.75f * open, 2.2f * open);
        }
        if (strobeRenderer != null)
        {
            float pulse = SkywebProfile.StrobeIntensity(Time.time);
            Color c = new Color(1f * pulse, 0.62f * pulse, 0.08f * pulse, 0.9f);
            strobeRenderer.GetPropertyBlock(block);
            block.SetColor(BaseColorId, c);
            block.SetColor(ColorId, c);
            strobeRenderer.SetPropertyBlock(block);
            float scale = Mathf.Lerp(0.35f, 0.85f, pulse);
            strobeRenderer.transform.localScale = Vector3.one * scale;
        }
    }

    private static Material GetCanopyMaterial()
    {
        if (canopyMat != null) return canopyMat;
        Shader shader = VfxBuild.FindUnlitShader();
        if (shader == null) return null;
        canopyMat = new Material(shader) { color = new Color(0.34f, 0.37f, 0.30f, 1f) };
        return canopyMat;
    }

    private static Material GetStrobeMaterial()
    {
        if (strobeMat != null) return strobeMat;
        strobeMat = VfxBuild.CreateAdditiveMaterial(new Color(1f, 0.62f, 0.08f, 0.9f));
        return strobeMat;
    }
}
