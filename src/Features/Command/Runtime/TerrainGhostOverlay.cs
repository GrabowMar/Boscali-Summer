using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation;

namespace BoscaliSummer.Features.Command.Runtime;

/// <summary>
/// Draws the Terrain Ghost in flight: a see-through grid of ground and coastlines around the player's aircraft, in the
/// warning colour where terrain is near or above its altitude.
/// </summary>
[DefaultExecutionOrder(100)]
internal sealed class TerrainGhostOverlay : MonoBehaviour, ISceneService
{
    private const float FadeSeconds = .4f;
    private const float ColourInterval = .5f;
    private const float MinSpeed = 30f;
    private const float MinHeight = 2f;
    private const float RetryInterval = 2f;

    private const int Queue = 3500;

    private const string None = "none", MainCamera = "main", CockpitView = "cockpit";

    internal static TerrainGhostOverlay Live { get; private set; }

    private CommandSettings settings;
    private TerrainHeightField field;
    private float nextField;
    private Mesh mesh;
    private Material material;
    private bool shaderMissing;
    private GhostVertex[] vertices;
    private int cellX, cellZ;
    private bool placed;
    private float fade, paintedStrength, nextColours;
    private float planeX, planeY, planeZ;
    private bool seenPlane;
    private int glowing, coastVertices, coastSegments;
    private float rebuildMs;
    private Camera cockpitCamera;
    private string drawnOn = None;

    internal float? StrengthOverride { get; set; }

    internal void Configure(CommandSettings value)
    {
        settings = value;
        Live = this;
    }

    private void LateUpdate()
    {
        drawnOn = None;
        if (Application.isBatchMode || settings == null) return;
        float setting = Mathf.Clamp01(StrengthOverride ?? settings.TerrainGhost.Value);
        if (setting <= 0f)
        {
            fade = 0f;
            return;
        }

        if (field != null && !MfdTerrainRelief.IsCurrent(field))
        {
            field = null;
            placed = false;
            nextField = 0f;
        }
        bool flying = LocalAircraft(out Aircraft plane);
        if (plane != null)
        {
            if (field == null) Acquire();
            GlobalPosition at = plane.GlobalPosition();
            planeX = at.x;
            planeY = at.y;
            planeZ = at.z;
            seenPlane = true;
        }
        fade = Mathf.MoveTowards(fade, flying && CockpitOverlayGate.Open() ? 1f : 0f, Time.unscaledDeltaTime / FadeSeconds);
        float strength = setting * fade;
        if (strength <= .001f || !seenPlane || field == null || !Prepare()) return;
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera camera = cameras != null ? cameras.mainCamera : null;
        if (camera == null) return;

        TerrainGhostGrid.Snap(planeX, planeZ, out int cx, out int cz);
        bool moved = !placed || cx != cellX || cz != cellZ;
        if (moved || Time.unscaledTime >= nextColours || Mathf.Abs(strength - paintedStrength) > .01f)
            Refresh(cx, cz, strength, moved);
        Vector3 centre = new GlobalPosition(TerrainGhostGrid.Anchor(cellX), 0f, TerrainGhostGrid.Anchor(cellZ)).ToLocalPosition();
        Matrix4x4 model = Matrix4x4.Translate(centre);
        Camera target = camera;
        int layer = 0;
        Camera cockpit = CockpitOverlay(cameras, out int cockpitLayer);
        // Let the cockpit camera composite the instruments over the world mesh.
        // Retain the compressed projection for cameras that exclude the world layer.
        bool overlayOnly = cockpit != null && (camera.cullingMask & 1) == 0;
        if (overlayOnly)
        {
            GhostCockpitMath.Scales(cockpit.fieldOfView, camera.fieldOfView, cockpit.farClipPlane, out float lateral, out float depth);
            model = cockpit.cameraToWorldMatrix * Matrix4x4.Scale(new Vector3(lateral, lateral, depth)) * camera.worldToCameraMatrix * model;
            target = cockpit;
            layer = cockpitLayer;
        }
        drawnOn = overlayOnly ? CockpitView : MainCamera;
        Graphics.DrawMesh(mesh, model, material, layer, target, 0, null,
            ShadowCastingMode.Off, false, null, LightProbeUsage.Off);
    }

    private Camera CockpitOverlay(CameraStateManager cameras, out int layer)
    {
        layer = 0;
        if (cockpitCamera == null) cockpitCamera = cameras.cockpitCamRender;
        Camera overlay = cockpitCamera;
        if (overlay == null || !overlay.isActiveAndEnabled || cameras.currentState != cameras.cockpitState) return null;
        layer = GhostCockpitMath.Layer(overlay.cullingMask);
        return layer >= 0 ? overlay : null;
    }

    private static bool LocalAircraft(out Aircraft plane)
    {
        plane = null;
        if (!GameAccess.TryGetLiveLocalAircraft(out Aircraft local, allowEjected: true)) return false;
        plane = local;
        return local.speed >= MinSpeed && local.radarAlt > MinHeight;
    }

    private bool Acquire()
    {
        if (field != null) return true;
        if (Time.unscaledTime < nextField) return false;
        nextField = Time.unscaledTime + RetryInterval;
        return MfdTerrainRelief.TryGetHeightField(out field);
    }

    private bool Prepare()
    {
        if (mesh != null && material != null) return true;
        if (shaderMissing) return false;
        Shader shader = Shader.Find("Hidden/Internal-Colored");
        if (shader == null)
        {
            shaderMissing = true;
            return false;
        }
        material = new Material(shader) { name = "BoscaliTerrainGhost", hideFlags = HideFlags.HideAndDontSave, renderQueue = Queue };
        material.SetInt(Core.Effects.ShaderIds.SrcBlend, (int)BlendMode.SrcAlpha);
        material.SetInt(Core.Effects.ShaderIds.DstBlend, (int)BlendMode.One);
        material.SetInt(Core.Effects.ShaderIds.Cull, (int)CullMode.Off);
        material.SetInt(Core.Effects.ShaderIds.ZWrite, 0);
        material.SetInt(Core.Effects.ShaderIds.ZTest, (int)CompareFunction.Always);
        vertices = new GhostVertex[TerrainGhostGrid.VertexCount + GhostCoast.MaxVertices];
        mesh = new Mesh { name = "BoscaliTerrainGhost", hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        mesh.SetVertexBufferParams(vertices.Length,
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4));
        // The fixed grid and an optional prefix of coast pairs share one draw.
        int[] indices = TerrainGhostGrid.BuildIndices();
        System.Array.Resize(ref indices, TerrainGhostGrid.IndexCount + GhostCoast.MaxVertices);
        for (int i = 0; i < GhostCoast.MaxVertices; i++)
            indices[TerrainGhostGrid.IndexCount + i] = TerrainGhostGrid.VertexCount + i;
        mesh.SetIndices(indices, MeshTopology.Lines, 0, false);

        mesh.bounds = new Bounds(Vector3.zero, new Vector3(2f * TerrainGhostGrid.Radius, 30000f, 2f * TerrainGhostGrid.Radius));
        return true;
    }

    private void Refresh(int cx, int cz, float strength, bool moved)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        if (moved)
        {
            TerrainGhostGrid.FillHeights(field, cx, cz, vertices);
            coastVertices = GhostCoast.Build(field, cx, cz, vertices);
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, TerrainGhostGrid.IndexCount + coastVertices, MeshTopology.Lines)
            {
                vertexCount = TerrainGhostGrid.VertexCount + coastVertices,
                bounds = mesh.bounds
            }, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            cellX = cx;
            cellZ = cz;
            placed = true;
        }
        VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
        GhostTint ink = Tint(palette.AllClear);
        glowing = TerrainGhostGrid.FillColours(cellX, cellZ, planeX, planeY, planeZ, strength,
            ink, Tint(palette.Warning), field.SeaLevel, vertices);
        coastSegments = GhostCoast.Colour(vertices, coastVertices, planeX - TerrainGhostGrid.Anchor(cellX),
            planeY, planeZ - TerrainGhostGrid.Anchor(cellZ), strength, ink);
        mesh.SetVertexBufferData(vertices, 0, 0, TerrainGhostGrid.VertexCount + coastVertices, 0,
            MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers);
        paintedStrength = strength;
        nextColours = Time.unscaledTime + ColourInterval;
        rebuildMs = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000f / System.Diagnostics.Stopwatch.Frequency;
    }

    internal static GhostTint Tint(Color c) => new GhostTint(Byte(c.r), Byte(c.g), Byte(c.b));

    private static byte Byte(float v) => (byte)(Mathf.Clamp01(v) * 255f + .5f);

    internal Dictionary<string, object> State()
    {
        if (settings != null && !Application.isBatchMode)
        {
            if (field == null) MfdTerrainRelief.TryGetHeightField(out field);
            if (field != null) Prepare();
        }
        return new Dictionary<string, object>
        {
            { "ok", true },
            { "saved", false },
            { "strength", Mathf.Clamp01(StrengthOverride ?? settings?.TerrainGhost.Value ?? 0f) },
            { "supportedMap", field != null },
            { "materialFound", material != null },
            { "vertexCount", mesh != null ? mesh.vertexCount : 0 },
            { "lastRebuildMs", rebuildMs },
            { "fade", fade },
            { "cautionVertices", glowing },
            { "coastSegments", drawnOn != None && (StrengthOverride ?? settings?.TerrainGhost.Value ?? 0f) > 0f ? coastSegments : 0 },
            { "camera", drawnOn },
            { "cockpitCamera", cockpitCamera != null },
        };
    }

    public void ResetForScene()
    {
        if (mesh != null) Destroy(mesh);
        if (material != null) Destroy(material);
        mesh = null;
        material = null;
        vertices = null;
        field = null;
        shaderMissing = false;
        cockpitCamera = null;
        drawnOn = None;
        placed = seenPlane = false;
        fade = paintedStrength = nextColours = nextField = rebuildMs = 0f;
        glowing = coastVertices = coastSegments = 0;
        StrengthOverride = null;
    }

    private void OnDestroy()
    {
        if (Live == this) Live = null;
        ResetForScene();
    }
}
