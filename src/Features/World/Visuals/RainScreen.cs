using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

// Rain drawn on the finished picture instead of on more meshes: wet ground under the clouds, falling streaks over everything
// (TerrainRain.shader). One draw each, at a cost that does not grow with the terrain or with how hard it rains.
internal sealed class RainScreen : IClientEffect
{
    private const int SoakSize = 512;
    private const float SoakSeconds = 0.25f, TileMetres = 4096f;

    private static readonly int RaysId = Shader.PropertyToID("_RainRays"), NoiseId = Shader.PropertyToID("_WetNoise");
    private static readonly int SoakId = Shader.PropertyToID("_WetSoak"), StepId = Shader.PropertyToID("_WetStep"), RainMapId = Shader.PropertyToID("_WetRainMap");
    private static readonly int EyeId = Shader.PropertyToID("_WetEye"), EyeTileId = Shader.PropertyToID("_WetEyeTile"), LocalId = Shader.PropertyToID("_WetLocal");
    private static readonly int SkipId = Shader.PropertyToID("_WetSkip"), SkipLowId = Shader.PropertyToID("_WetSkipLow");
    private static readonly int SunId = Shader.PropertyToID("_WetSun"), SunColorId = Shader.PropertyToID("_WetSunColor");
    private static readonly int HorizonId = Shader.PropertyToID("_WetHorizon"), ZenithId = Shader.PropertyToID("_WetZenith"), FogId = Shader.PropertyToID("_WetFog");
    private static readonly int DepthTexId = Shader.PropertyToID("_CameraDepthTexture");
    private static readonly int GroundStyleId = Shader.PropertyToID("_GroundStyle");
    private static readonly int StreaksId = Shader.PropertyToID("_VeilStreaks"), AxisId = Shader.PropertyToID("_VeilAxis"), RightId = Shader.PropertyToID("_VeilRight");
    private static readonly int UpId = Shader.PropertyToID("_VeilUp"), ColorId = Shader.PropertyToID("_VeilColor");
    private static readonly Matrix4x4 UnitOrtho = Matrix4x4.Ortho(0f, 1f, 0f, 1f, -1f, 1f);

    // One raster fullscreen quad over the camera's colour (preserves TerrainRain.shader's appdata_img UV/clip contract).
    private sealed class Pass : ScriptableRenderPass
    {
        private sealed class PassData
        {
            internal Mesh Quad;
            internal Material Material;
            internal MaterialPropertyBlock Mpb;
            internal TextureHandle Depth;
            internal Matrix4x4 CameraView;
            internal Matrix4x4 CameraProj;
            internal int PassIndex;
        }

        private readonly RainScreen owner;
        private readonly string label;
        private readonly MaterialPropertyBlock mpb = new MaterialPropertyBlock();
        internal readonly string Name;
        internal int Index = -1;
        internal bool On;

        internal Pass(RainScreen owner, string name, string label, RenderPassEvent when)
        {
            this.owner = owner;
            this.label = label;
            Name = name;
            renderPassEvent = when;
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (!On || owner.material == null || owner.quad == null || Index < 0) return;
            UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
            if (cameraData.camera != owner.camera) return;
            UniversalResourceData resources = frameData.Get<UniversalResourceData>();
            if (!resources.activeColorTexture.IsValid() || !resources.cameraDepthTexture.IsValid()) return;

            using IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<PassData>(label, out PassData data);
            data.Quad = owner.quad;
            data.Material = owner.material;
            data.Mpb = mpb;
            data.Depth = resources.cameraDepthTexture;
            data.CameraView = cameraData.GetViewMatrix();
            data.CameraProj = cameraData.GetProjectionMatrix();
            data.PassIndex = Index;
            builder.UseTexture(resources.cameraDepthTexture, AccessFlags.Read);
            builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
            builder.AllowGlobalStateModification(true);
            builder.SetRenderFunc(static (PassData d, RasterGraphContext ctx) =>
            {
                d.Mpb.Clear();
                d.Mpb.SetTexture(DepthTexId, d.Depth);
                // Plain matrices: the call turns them into the GPU's own form. Turned twice, the sea drawn next is upside down and gone.
                ctx.cmd.SetViewProjectionMatrices(Matrix4x4.identity, UnitOrtho);
                ctx.cmd.DrawMesh(d.Quad, Matrix4x4.identity, d.Material, 0, d.PassIndex, d.Mpb);
                ctx.cmd.SetViewProjectionMatrices(d.CameraView, d.CameraProj);
            });
        }
    }

    private readonly Pass ground, veil;
    private Material material;
    private Mesh quad;
    private Texture2D noise, streaks;
    private RenderTexture soak, soakNext;
    private Camera camera;
    private bool hooked, missing;
    private int soakPass = -1;
    private float soakTime = float.NaN, localWet, shift, drySoakSeconds;
    private Vector3 veilRight = Vector3.right;

    internal RainScreen()
    {
        // Under the clouds (CloudReducedPass draws at -2), and over everything transparent.
        ground = new Pass(this, "WetGround", "Boscali Wet Ground", (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingTransparents - 3));
        veil = new Pass(this, "RainVeil", "Boscali Rain Veil", RenderPassEvent.AfterRenderingTransparents);
    }

    public string EffectId => "rain-screen";
    public void ReleaseFx() => Release();
    public void DescribeFx(IDictionary<string, object> state)
    {
        state["fx.rain-screen.ground"] = ground.On;
        state["fx.rain-screen.veil"] = veil.On;
        state["fx.rain-screen.wetness"] = localWet;
        state["fx.rain-screen.soakAllocated"] = soak != null;
    }

    internal bool GroundOn => ground.On;
    internal bool VeilOn => veil.On;

    // What the ground pass needs to know about the air and the light, gathered by the weather manager.
    internal struct GroundInput
    {
        internal float Rain;            // 0..1 at the camera
        internal float? Forced;         // a rain that holds everywhere
        internal float MissionTime, FreezingLevel, Exposure, Sunlight;
        internal Texture2D Profiles;    // the near weather map's heights and rain, or null
        internal float MapSpan;
        internal Vector3 SunDirection;
        internal Color SunColor, Horizon;
        internal global::Aircraft Followed;
        internal byte TerrainLookTier;
        internal bool MapHasRain;
        internal bool CustomGpuTerrain;
    }

    internal void TickGround(Camera view, bool enabled, in GroundInput input)
    {
        byte tier = input.TerrainLookTier;
        ground.On = enabled && tier >= 1 && view != null && Prepare(view) && ground.Index >= 0 && soakPass >= 0;
        if (!ground.On)
        {
            if (soak != null || soakNext != null)
            {
                Free(ref soak);
                Free(ref soakNext);
                soakTime = float.NaN;
                drySoakSeconds = 0f;
            }
            return;
        }

        float rain = input.Forced ?? input.Rain;
        localWet = AtmosphericSurfaceMath.AdvanceWetness(localWet, 3f * rain, Time.deltaTime);

        // Skip allocating and 4 Hz blitting the 2 MB WetSoak RT pair whenever the map is completely dry.
        bool needSoak = input.Forced.HasValue || rain > 0.001f || localWet > 0.001f || input.MapHasRain;
        bool mapped = false;
        if (needSoak)
        {
            drySoakSeconds = 0f;
            mapped = Soak(input);
        }
        else if (soak != null || soakNext != null)
        {
            drySoakSeconds += Time.deltaTime;
            if (drySoakSeconds > 6f)
            {
                Free(ref soak);
                Free(ref soakNext);
                soakTime = float.NaN;
                drySoakSeconds = 0f;
            }
        }

        float look = tier == 1 ? 0.55f : tier == 2 ? 0.85f : 1.0f;
        // Custom GPU maps already apply Boscali/Terrain Haze.hlsl aerial perspective; give vanilla maps fuller distant layering.
        float aerial = tier <= 1 ? 0f : input.CustomGpuTerrain ? 0.22f : (tier == 2 ? 0.68f : 0.88f);
        float shore = tier == 1 ? 0.50f : tier == 2 ? 0.85f : 1.0f;
        float cliff = tier <= 1 ? 0f : tier == 2 ? 0.65f : 1.0f;
        material.SetVector(GroundStyleId, new Vector4(look, aerial, shore, cliff));

        Vector3 eye = view.transform.position;
        GlobalPosition global = view.transform.GlobalPosition();
        material.SetVector(EyeId, new Vector4(global.x, global.y, global.z, mapped ? 1f / input.MapSpan : 0f));
        material.SetVector(EyeTileId, new Vector4(Mathf.Repeat(global.x, TileMetres), Mathf.Repeat(global.z, TileMetres), Mathf.Repeat(Time.time, 1000f), mapped ? 1f : 0f));
        material.SetVector(LocalId, new Vector4(localWet, rain, input.FreezingLevel, input.Exposure));

        // shortcut: only the followed aircraft stays dry of puddles, a list of spheres when wet spots show on other moving vehicles.
        global::Aircraft own = input.Followed;
        Vector4 skip = Vector4.zero;
        float below = 0f;
        if (own != null && own.definition != null)
        {
            Vector3 from = own.transform.position - eye;
            skip = new Vector4(from.x, from.y, from.z, 2f + 0.6f * Mathf.Max(own.definition.length, own.definition.width));
            below = from.y - own.radarAlt;
        }
        material.SetVector(SkipId, skip);
        material.SetVector(SkipLowId, new Vector4(below, 0.35f + 0.65f * input.Sunlight, PixelAngle(view), 0f));
        Vector3 sun = input.SunDirection.normalized;
        material.SetVector(SunId, sun);
        material.SetVector(SunColorId, input.SunColor * input.Sunlight);
        material.SetVector(HorizonId, input.Horizon);
        material.SetVector(ZenithId, RenderSettings.ambientSkyColor * RenderSettings.ambientIntensity);
        Color fog = RenderSettings.fogColor;
        material.SetVector(FogId, new Vector4(fog.r, fog.g, fog.b, RenderSettings.fog ? RenderSettings.fogDensity : 0f));
    }

    /// <param name="apparent">How the drops move as seen from the camera, metres a second.</param>
    internal void TickVeil(Camera view, float rain, Vector3 apparent, Color color)
    {
        float speed = apparent.magnitude;
        veil.On = rain > 0.02f && speed > 0.5f && view != null && Prepare(view) && veil.Index >= 0;
        if (!veil.On) return;
        Vector3 axis = apparent / speed;
        // Carried along from frame to frame, so the streaks do not spin round the axis when it turns.
        Vector3 right = Vector3.ProjectOnPlane(veilRight, axis);
        if (right.sqrMagnitude < 0.01f) right = Vector3.ProjectOnPlane(Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right, axis);
        veilRight = right.normalized;
        float tile = RainVisualMath.StreakLength(speed) * RainTextures.StreaksToTile;
        shift = Mathf.Repeat(shift + speed * Time.deltaTime / tile, 1f);
        Vector3 up = Vector3.Cross(axis, veilRight);
        material.SetVector(AxisId, new Vector4(axis.x, axis.y, axis.z, 1f / tile));
        material.SetVector(RightId, new Vector4(veilRight.x, veilRight.y, veilRight.z, shift));
        material.SetVector(UpId, new Vector4(up.x, up.y, up.z, PixelAngle(view)));
        material.SetVector(ColorId, new Vector4(color.r, color.g, color.b, rain));
    }

    internal void StopVeil() => veil.On = false;

    private static float PixelAngle(Camera view) => 2f * Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, view.pixelHeight);

    // How wet each part of the map is: it soaks in half a minute and dries in three. False while there is no map to follow.
    private bool Soak(in GroundInput input)
    {
        if (input.Profiles == null || input.MapSpan <= 0f || !Ensure(ref soak) || !Ensure(ref soakNext)) { soakTime = float.NaN; return false; }
        float passed = input.MissionTime - soakTime;
        if (passed >= 0f && passed < SoakSeconds) return true;
        bool fresh = !(passed >= 0f && passed < 10f);
        soakTime = input.MissionTime;
        material.SetTexture(RainMapId, input.Profiles);
        material.SetVector(StepId, new Vector4(fresh ? 1f : passed / 35f, fresh ? 1f : passed / 180f, input.Forced ?? -1f, 0f));
        Graphics.Blit(soak, soakNext, material, soakPass);
        (soak, soakNext) = (soakNext, soak);
        material.SetTexture(SoakId, soak);
        return true;
    }

    private static bool Ensure(ref RenderTexture target)
    {
        if (target != null && target.IsCreated()) return true;
        Free(ref target);
        target = new RenderTexture(SoakSize, SoakSize, 0, RenderTextureFormat.RGHalf, RenderTextureReadWrite.Linear)
        {
            name = "Boscali wet ground", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
        };
        if (FxRtPool.Own(target) && target.Create()) return true;
        Free(ref target);
        return false;
    }

    private static void Free(ref RenderTexture target)
    {
        if (target == null) return;
        FxRtPool.Disown(target);
        target.Release();
        UnityEngine.Object.Destroy(target);
        target = null;
    }

    private bool Prepare(Camera view)
    {
        if (missing || Application.isBatchMode) return false;
        if (material == null)
        {
            Shader shader = CanopyShaderBundle.GetTerrainShader();
            if (shader == null) { missing = true; return false; }
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            ground.Index = material.FindPass(ground.Name);
            veil.Index = material.FindPass(veil.Name);
            soakPass = material.FindPass("WetSoak");
            noise = Picture("Boscali ground noise", TextureFormat.RGBA32, RainTextures.Ground(7));
            streaks = Picture("Boscali rain streaks", TextureFormat.RG16, RainTextures.Streaks(3));
            material.SetTexture(NoiseId, noise);
            material.SetTexture(StreaksId, streaks);
            quad = BuildOrthoQuad();
        }
        camera = view;
        if (!hooked)
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            hooked = true;
        }
        return true;
    }

    private static Mesh BuildOrthoQuad()
    {
        var mesh = new Mesh { name = "Boscali rain quad", hideFlags = HideFlags.HideAndDontSave };
        mesh.vertices = new[]
        {
            new Vector3(0f, 0f, 0f),
            new Vector3(1f, 0f, 0f),
            new Vector3(1f, 1f, 0f),
            new Vector3(0f, 1f, 0f),
        };
        mesh.uv = new[]
        {
            new Vector2(0f, 0f),
            new Vector2(1f, 0f),
            new Vector2(1f, 1f),
            new Vector2(0f, 1f),
        };
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.bounds = new Bounds(new Vector3(0.5f, 0.5f, 0f), new Vector3(2f, 2f, 2f));
        mesh.UploadMeshData(true);
        return mesh;
    }

    private static Texture2D Picture(string name, TextureFormat format, byte[] pixels)
    {
        var texture = new Texture2D(RainTextures.Size, RainTextures.Size, format, true, true)
        {
            name = name, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Repeat, hideFlags = HideFlags.HideAndDontSave
        };
        texture.SetPixelData(pixels, 0);
        texture.Apply(true, true);
        return texture;
    }

    private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
    {
        if (!(ground.On || veil.On) || rendering == null || rendering != camera || material == null) return;
        UniversalAdditionalCameraData data = rendering.GetUniversalAdditionalCameraData();
        if (data == null || data.renderType != CameraRenderType.Base || data.scriptableRenderer == null) return;
        Transform t = rendering.transform;
        Matrix4x4 projection = rendering.projectionMatrix, rays = Matrix4x4.zero;
        rays.SetRow(0, t.right / projection.m00);
        rays.SetRow(1, t.up / projection.m11);
        rays.SetRow(2, t.forward);
        material.SetMatrix(RaysId, rays);
        if (ground.On) data.scriptableRenderer.EnqueuePass(ground);
        if (veil.On) data.scriptableRenderer.EnqueuePass(veil);
    }

    internal void Release()
    {
        if (hooked) RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        hooked = missing = ground.On = veil.On = false;
        camera = null;
        Free(ref soak);
        Free(ref soakNext);
        if (material != null) UnityEngine.Object.Destroy(material);
        if (quad != null) UnityEngine.Object.Destroy(quad);
        if (noise != null) UnityEngine.Object.Destroy(noise);
        if (streaks != null) UnityEngine.Object.Destroy(streaks);
        material = null;
        quad = null;
        noise = streaks = null;
        soakTime = float.NaN;
        localWet = 0f;
        drySoakSeconds = 0f;
    }
}
