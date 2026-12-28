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
    private static readonly int StreaksId = Shader.PropertyToID("_VeilStreaks"), AxisId = Shader.PropertyToID("_VeilAxis"), RightId = Shader.PropertyToID("_VeilRight");
    private static readonly int UpId = Shader.PropertyToID("_VeilUp"), ColorId = Shader.PropertyToID("_VeilColor");

    // One blit over the camera's colour.
    private sealed class Pass : ScriptableRenderPass, ICommandBufferPass
    {
        private readonly RainScreen owner;
        private readonly string label;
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
            if (!On || owner.material == null || frameData.Get<UniversalCameraData>().camera != owner.camera) return;
            UnsafeFxPass.Record(renderGraph, frameData, label, this);
        }

        void ICommandBufferPass.Draw(CommandBuffer cmd, RTHandle color, RTHandle depth)
        {
            cmd.Blit(Texture2D.blackTexture, color, owner.material, Index);
            cmd.SetRenderTarget(color, depth);
        }
    }

    private readonly Pass ground, veil;
    private Material material;
    private Texture2D noise, streaks;
    private RenderTexture soak, soakNext;
    private Camera camera;
    private bool hooked, missing;
    private int soakPass = -1;
    private float soakTime = float.NaN, localWet, shift;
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
    }

    internal void TickGround(Camera view, bool enabled, in GroundInput input)
    {
        ground.On = enabled && view != null && Prepare(view) && ground.Index >= 0 && soakPass >= 0;
        if (!ground.On) return;

        float rain = input.Forced ?? input.Rain;
        localWet = AtmosphericSurfaceMath.AdvanceWetness(localWet, 3f * rain, Time.deltaTime);
        bool mapped = Soak(input);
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
        }
        camera = view;
        if (!hooked)
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            hooked = true;
        }
        return true;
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
        if (noise != null) UnityEngine.Object.Destroy(noise);
        if (streaks != null) UnityEngine.Object.Destroy(streaks);
        material = null;
        noise = streaks = null;
        soakTime = float.NaN;
        localWet = 0f;
    }
}
