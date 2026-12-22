using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Off-screen orthographic 3D scale model turntable (Encyclopedia recognition cards, hangar livery previews).
/// Zero physics/colliders, LOD0 only, fog disabled while rendering, drag-to-orbit + preset angles.
/// </summary>
internal sealed class AvModelPreview
{
    public enum PresetView : byte { ThreeQuarter = 0, Port = 1, Plan = 2, HeadOn = 3 }

    private const int PreviewLayer = 31;
    private const int MeshLimit = 256;
    private const float Margin = 1.15f, StudioKey = 1.15f, StudioMirror = .35f;
    private static readonly Color StudioAmbient = new Color(.30f, .31f, .33f);
    private static readonly Vector3 Park = new Vector3(0f, -4000f, 0f);

    private readonly RawImage output;
    private readonly RenderTexture texture;
    private readonly Camera cam;
    private readonly Light keyLight;
    private GameObject model;
    private GameObject loadedPrefab;
    private Bounds bounds;
    // The box of every piece of a spawned aircraft. The box round the whole aircraft is mostly air.
    private readonly List<Bounds> pieceBounds = new List<Bounds>();
    private float yaw = 315f, pitch = 22f, aspect = 2f;
    private PresetView currentPreset = PresetView.ThreeQuarter;
    private bool usingPreset = true;

    /// <summary>Lights the model the same at every hour, instead of by the sun and the sky of the mission.</summary>
    public bool StudioLight { get; set; }

    public float SpanMetres { get; private set; }
    public RenderTexture Texture => texture;
    public bool HasModel => model != null;
    public PresetView? ActivePreset => usingPreset ? currentPreset : null;

    public string AngleReadout => usingPreset
        ? currentPreset switch
        {
            PresetView.Port => "PORT · 270°",
            PresetView.Plan => "PLAN · +90°",
            PresetView.HeadOn => "HEAD-ON · 000°",
            _ => "3-QTR · 315°",
        }
        : "BRG " + Mathf.RoundToInt(yaw).ToString("000", CultureInfo.InvariantCulture) + "° · EL " +
          Mathf.RoundToInt(pitch).ToString("+0;-0;0", CultureInfo.InvariantCulture) + "°";

    public AvModelPreview(RawImage target, int texW = 768, int texH = 384)
    {
        output = target;
        texture = new RenderTexture(texW, texH, 16, RenderTextureFormat.ARGB32)
        {
            name = "BoscaliModelPreview",
            antiAliasing = 4,
            useMipMap = false,
        };
        texture.Create();
        if (!FxRtPool.Own(texture))
        {
            texture.Release();
            UnityEngine.Object.Destroy(texture);
            texture = null;
        }
        if (output != null) output.texture = texture;

        var camGo = new GameObject("ModelPreviewCamera", typeof(Camera));
        cam = camGo.GetComponent<Camera>();
        cam.enabled = false;
        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.cullingMask = 1 << PreviewLayer;
        cam.targetTexture = texture;

        var lightGo = new GameObject("ModelPreviewLight", typeof(Light));
        keyLight = lightGo.GetComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.55f;
        keyLight.color = Color.white;
        keyLight.cullingMask = 1 << PreviewLayer;
        // On for the pictures only: a directional light reaches the whole scene.
        keyLight.enabled = false;
    }

    public bool Load(GameObject prefab, bool resetAngle = true)
    {
        if (ReferenceEquals(prefab, loadedPrefab) && model != null)
        {
            if (resetAngle) Look(PresetView.ThreeQuarter);
            else Render();
            return true;
        }

        ClearModel();
        loadedPrefab = prefab;
        SpanMetres = 0f;
        if (prefab == null || texture == null) return false;

        if (!Copy(prefab.transform, prefab.GetComponentsInChildren<Renderer>(true),
                prefab.GetComponentsInChildren<LODGroup>(true), MeshLimit, null))
        {
            loadedPrefab = null;
            return false;
        }

        if (resetAngle) Look(PresetView.ThreeQuarter);
        else Render();
        return true;
    }

    /// <summary>
    /// Copies a spawned aircraft. The game takes it apart into loose bodies, so the caller hands over all of its pieces.
    /// </summary>
    /// <param name="copied">Gets every source renderer with its copy, so a caller can repaint the model.</param>
    public bool Load(Transform root, Transform[] pieces, int meshLimit, Action<Renderer, Renderer> copied)
    {
        ClearModel();
        loadedPrefab = null;
        if (texture == null) return false;
        var renderers = new List<Renderer>();
        var groups = new List<LODGroup>();
        foreach (Transform piece in pieces)
        {
            if (piece == null) continue;
            if (piece.TryGetComponent(out Renderer renderer)) renderers.Add(renderer);
            if (piece.TryGetComponent(out LODGroup group)) groups.Add(group);
        }
        return Copy(root, renderers, groups, meshLimit, copied);
    }

    private bool Copy(Transform root, IReadOnlyList<Renderer> source, IReadOnlyList<LODGroup> groups, int limit,
        Action<Renderer, Renderer> copied)
    {
        var excluded = new HashSet<Renderer>();
        foreach (LODGroup group in groups)
        {
            LOD[] lods = group.GetLODs();
            for (int i = 1; i < lods.Length; i++)
                foreach (Renderer r in lods[i].renderers)
                    if (r != null) excluded.Add(r);
        }
        if (CopyMeshes(root, source, excluded, true, limit, copied) || CopyMeshes(root, source, excluded, false, limit, copied))
            return true;
        ClearModel();
        return false;
    }

    public void Look(PresetView preset)
    {
        currentPreset = preset;
        usingPreset = true;
        yaw = preset switch
        {
            PresetView.HeadOn => 0f,
            PresetView.ThreeQuarter => 315f,
            _ => 270f,
        };
        pitch = preset switch
        {
            PresetView.Plan => 89.5f,
            PresetView.ThreeQuarter => 22f,
            _ => 0f,
        };
        Render();
    }

    public void Orbit(float deltaYawDeg, float deltaPitchDeg)
    {
        if (model == null) return;
        usingPreset = false;
        yaw = Mathf.Repeat(yaw + deltaYawDeg, 360f);
        pitch = Mathf.Clamp(pitch + deltaPitchDeg, -35f, 89.5f);
        Render();
    }

    public void SetAspect(float next)
    {
        next = Mathf.Clamp(next, 0.5f, 6f);
        if (Mathf.Abs(next - aspect) < 0.01f) return;
        aspect = next;
        Render();
    }

    public void Render()
    {
        if (texture == null || model == null || cam == null) return;
        float yawRad = yaw * Mathf.Deg2Rad;
        float pitchRad = pitch * Mathf.Deg2Rad;
        var flat = new Vector3(Mathf.Sin(yawRad), 0f, Mathf.Cos(yawRad));
        Vector3 toCam = flat * Mathf.Cos(pitchRad) + Vector3.up * Mathf.Sin(pitchRad);
        Quaternion look = Quaternion.LookRotation(-toCam, pitch > 88.5f ? -flat : Vector3.up);

        Vector3 right = look * Vector3.right;
        Vector3 up = look * Vector3.up;
        Vector2 min = Vector2.one * float.MaxValue, max = -min;
        for (int i = 0; i < Mathf.Max(1, pieceBounds.Count); i++)
        {
            Bounds box = pieceBounds.Count > 0 ? pieceBounds[i] : bounds;
            Vector3 at = box.center - bounds.center;
            var middle = new Vector2(Vector3.Dot(at, right), Vector3.Dot(at, up));
            var half = new Vector2(Reach(box.extents, right), Reach(box.extents, up));
            min = Vector2.Min(min, middle - half);
            max = Vector2.Max(max, middle + half);
        }

        float size = Mathf.Max(0.05f, Mathf.Max((max.y - min.y) * .5f, (max.x - min.x) * .5f / aspect) * (pieceBounds.Count > 0 ? 1f : Margin));
        float radius = Mathf.Max(0.05f, bounds.extents.magnitude);
        Vector3 centre = bounds.center + right * ((min.x + max.x) * .5f) + up * ((min.y + max.y) * .5f);
        cam.orthographicSize = size;
        cam.aspect = aspect;
        cam.transform.SetPositionAndRotation(centre + toCam * (radius + 1f), look);
        cam.nearClipPlane = 0.01f;
        cam.farClipPlane = radius * 2f + 2f;
        cam.backgroundColor = AvInk.Inert.WithAlpha(1f);

        keyLight.transform.rotation = look * Quaternion.Euler(30f, 26f, 0f);
        keyLight.color = Color.Lerp(Color.white, AvInk.Ink, 0.25f);

        bool prevFog = RenderSettings.fog;
        RenderSettings.fog = false;
        keyLight.enabled = true;
        try
        {
            if (StudioLight) RenderInStudio();
            else cam.Render();
        }
        finally
        {
            RenderSettings.fog = prevFog;
            keyLight.enabled = false;
        }
        SpanMetres = size * 2f * aspect;
    }

    // How far a box reaches along a direction.
    private static float Reach(Vector3 extents, Vector3 along) =>
        extents.x * Mathf.Abs(along.x) + extents.y * Mathf.Abs(along.y) + extents.z * Mathf.Abs(along.z);

    // The sun and the moon go out for this one picture, and the sky turns to a plain grey.
    private void RenderInStudio()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        Light sun = level != null ? level.sun : null, moon = level != null ? level.moon : null;
        bool day = sun != null && sun.enabled, night = moon != null && moon.enabled;
        AmbientMode mode = RenderSettings.ambientMode;
        Color ambient = RenderSettings.ambientLight;
        float mirror = RenderSettings.reflectionIntensity, key = keyLight.intensity;
        try
        {
            if (day) sun.enabled = false;
            if (night) moon.enabled = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = StudioAmbient;
            RenderSettings.reflectionIntensity = StudioMirror;
            keyLight.intensity = StudioKey;
            cam.Render();
        }
        finally
        {
            if (day) sun.enabled = true;
            if (night) moon.enabled = true;
            RenderSettings.ambientMode = mode;
            RenderSettings.ambientLight = ambient;
            RenderSettings.reflectionIntensity = mirror;
            keyLight.intensity = key;
        }
    }

    private bool CopyMeshes(Transform root, IReadOnlyList<Renderer> source, HashSet<Renderer> excluded, bool activeOnly,
        int limit, Action<Renderer, Renderer> onCopy)
    {
        ClearModel();
        model = new GameObject("ModelPreviewCopy");
        model.layer = PreviewLayer;
        model.transform.position = Park;
        bool hasBounds = false;
        int count = 0;

        for (int i = 0; i < source.Count; i++)
        {
            Renderer r = source[i];
            if (r == null || !r.enabled || excluded.Contains(r) || count >= limit) continue;
            if (activeOnly && !ActiveUnder(r.transform, root)) continue;

            Mesh mesh = r is SkinnedMeshRenderer skin ? skin.sharedMesh
                : r.TryGetComponent(out MeshFilter mf) ? mf.sharedMesh : null;
            if (mesh == null || mesh.vertexCount == 0) continue;

            Material[] mats = r.sharedMaterials;
            bool anyMat = false;
            for (int m = 0; m < mats.Length; m++)
                if (mats[m] != null) { anyMat = true; break; }
            if (!anyMat) continue;

            var part = new GameObject("Part", typeof(MeshFilter), typeof(MeshRenderer));
            part.layer = PreviewLayer;
            part.transform.SetParent(model.transform, false);
            part.transform.SetLocalPositionAndRotation(
                root.InverseTransformPoint(r.transform.position),
                Quaternion.Inverse(root.rotation) * r.transform.rotation);

            Vector3 rScale = root.lossyScale;
            Vector3 pScale = r.transform.lossyScale;
            part.transform.localScale = new Vector3(
                pScale.x / Mathf.Max(0.0001f, Mathf.Abs(rScale.x)),
                pScale.y / Mathf.Max(0.0001f, Mathf.Abs(rScale.y)),
                pScale.z / Mathf.Max(0.0001f, Mathf.Abs(rScale.z)));

            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer copy = part.GetComponent<MeshRenderer>();
            copy.sharedMaterials = mats;
            copy.shadowCastingMode = ShadowCastingMode.Off;
            copy.receiveShadows = false;

            if (!hasBounds) { bounds = copy.bounds; hasBounds = true; }
            else bounds.Encapsulate(copy.bounds);
            if (onCopy != null)
            {
                pieceBounds.Add(copy.bounds);
                onCopy(r, copy);
            }
            count++;
        }

        return hasBounds;
    }

    private static bool ActiveUnder(Transform part, Transform root)
    {
        for (Transform t = part; t != null && t != root; t = t.parent)
            if (!t.gameObject.activeSelf) return false;
        return true;
    }

    private void ClearModel()
    {
        pieceBounds.Clear();
        if (model == null) return;
        model.SetActive(false);
        UnityEngine.Object.Destroy(model);
        model = null;
    }

    public void Dispose()
    {
        ClearModel();
        loadedPrefab = null;
        SpanMetres = 0f;
        if (output != null) output.texture = null;
        if (cam != null) cam.targetTexture = null;
        if (texture != null)
        {
            FxRtPool.Disown(texture);
            texture.Release();
            UnityEngine.Object.Destroy(texture);
        }
        if (keyLight != null)
        {
            keyLight.enabled = false;
            UnityEngine.Object.Destroy(keyLight.gameObject);
        }
        if (cam != null) UnityEngine.Object.Destroy(cam.gameObject);
    }
}
