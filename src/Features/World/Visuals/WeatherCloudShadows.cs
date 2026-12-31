using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Runtime;

namespace BoscaliSummer.Features.World.Visuals;

// The clouds' shadows: a light cookie the GPU marches through the cloud cache toward the sun, so they lie under the clouds on the screen. The same pass
// tells how deep in cloud the camera is and how much sun reaches it, two or three frames late.
internal sealed class WeatherCloudShadows
{
    private const float Span = 96000f, RecentreDistance = 4000f, CutDistance = 1200f;
    // How long after a cut or a change of the weather the cache may still be filling up.
    private const float SettleSeconds = 1.8f;
    private const float ProbeIntervalSeconds = 1f / 12f;

    private static readonly int CentreId = Shader.PropertyToID("_ShadeCentre"), RightId = Shader.PropertyToID("_ShadeRight");
    private static readonly int UpId = Shader.PropertyToID("_ShadeUp"), LightId = Shader.PropertyToID("_ShadeLight");

    private readonly Action<AsyncGPUReadbackRequest> onRead;
    private RenderTexture shown, drawing, probe;
    private CommandBuffer cmd;
    private Material owner;
    private int pass = -1, strip = -1, stamp, generation, asked, activeSize;
    private LevelInfo level;
    private LightState sun, moon;
    private Vector3 centre, nextCentre, lastEye;
    private Quaternion basis = Quaternion.identity, nextBasis;
    private float settledAt, nextProbeAt, clearSince = -1f;
    private bool ready, reading;

    internal WeatherCloudShadows() => onRead = OnRead;

    // How deep in cloud the camera is: 0 in clear air, 1 well inside.
    internal float Density { get; private set; }
    // The share of the sunlight that reaches the camera.
    internal float Sunlight { get; private set; } = 1f;

    /// <param name="content">Changes with everything the clouds are made of but the place they are seen from.</param>
    internal void Update(LevelInfo current, Material march, Vector3 eye, int content)
    {
        if (Application.isBatchMode || current == null || march == null || current.sun == null || current.moon == null ||
            current.SunURPLightData == null || current.MoonURPLightData == null)
        {
            Hide();
            return;
        }
        byte tier = FxBus.Profile.CloudShadowTier;
        if (tier == 0)
        {
            Restore();
            return;
        }
        WeatherManager live = WeatherManager.Live;
        if (live != null && live.IsClearSkyForShadows)
        {
            Hide();
            if (shown != null || drawing != null)
            {
                if (clearSince < 0f) clearSince = Time.unscaledTime;
                else if (Time.unscaledTime - clearSince > 8f)
                {
                    Free(ref shown);
                    Free(ref drawing);
                    activeSize = 0;
                    clearSince = -1f;
                }
            }
            return;
        }
        clearSince = -1f;

        if (level != current)
        {
            Hide();
            level = current;
            sun = new LightState(current.sun, current.SunURPLightData);
            moon = new LightState(current.moon, current.MoonURPLightData);
        }
        if (!ReferenceEquals(owner, march)) { owner = march; pass = march.FindPass("CloudShade"); }
        Light light = WeatherLighting.Source(current);
        int targetSize = tier == 1 ? 512 : 1024;
        int targetStrips = tier == 1 ? 8 : tier == 2 ? 6 : 4;
        float turnDegrees = tier == 1 ? 0.60f : tier == 2 ? 0.35f : 0.25f;
        if (activeSize != targetSize)
        {
            Free(ref shown);
            Free(ref drawing);
            activeSize = targetSize;
            ready = false;
            strip = -1;
        }
        if (light == null || pass < 0 || !Ensure(targetSize)) return;

        if (content != stamp || (eye - lastEye).sqrMagnitude > CutDistance * CutDistance) settledAt = Time.unscaledTime + SettleSeconds;
        stamp = content;
        lastEye = eye;
        Quaternion turn = light == current.sun ? Upright(light.transform.forward) : light.transform.rotation;
        Vector3 toLight = -light.transform.forward, scale = light.transform.lossyScale * Span;
        float dx = eye.x - centre.x, dz = eye.z - centre.z;
        if (strip < 0 && (!ready || Time.unscaledTime < settledAt || Quaternion.Angle(turn, basis) > turnDegrees ||
            dx * dx + dz * dz > RecentreDistance * RecentreDistance))
        {
            strip = 0;
            nextCentre = new Vector3(eye.x, 0f, eye.z);
            nextBasis = turn;
        }

        bool read = !reading && SystemInfo.supportsAsyncGPUReadback && Time.unscaledTime >= nextProbeAt;
        bool done = false;
        if (strip >= 0 || read)
        {
            cmd.Clear();
            if (strip >= 0)
            {
                // Always slice across strips (never a synchronous full-1024 frame stall on cuts or startup).
                int rows = Mathf.Max(1, (targetSize + targetStrips - 1) / targetStrips);
                int y0 = strip * rows;
                int drawRows = Mathf.Min(rows, targetSize - y0);
                Aim(nextCentre, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.06f, 0.20f, toLight.y)),
                    nextBasis * Vector3.right * scale.x, nextBasis * Vector3.up * scale.y, toLight, targetSize);
                Draw(drawing, new Rect(0f, y0, targetSize, drawRows));
                done = ++strip * rows >= targetSize;
            }
            if (read)
            {
                nextProbeAt = Time.unscaledTime + ProbeIntervalSeconds;
                Aim(eye, -1f, Vector3.zero, Vector3.zero, toLight, targetSize);
                Draw(probe, new Rect(0f, 0f, 2f, 1f));
            }
            Graphics.ExecuteCommandBuffer(cmd);
        }
        if (done)
        {
            (shown, drawing) = (drawing, shown);
            centre = nextCentre;
            basis = nextBasis;
            strip = -1;
            ready = true;
        }
        if (read)
        {
            reading = true;
            asked = generation;
            AsyncGPUReadback.Request(probe, 0, TextureFormat.RGBA32, onRead);
        }

        if (!ready) return;
        sun.BeforeWrite(true);
        moon.BeforeWrite(false);
        Quaternion upright = Upright(current.sun.transform.forward);
        if (Quaternion.Angle(current.sun.transform.rotation, upright) > 0.001f) current.sun.transform.rotation = upright;
        // Every frame, as LevelInfo.SetCookie does (that takes a Texture2D only): the game drifts the offset while its own clouds are off, and changes over
        // between the sun and the moon.
        Vector2 anchor = light.transform.InverseTransformPoint(new GlobalPosition(centre.x, 0f, centre.z).ToLocalPosition());
        Put(current.sun, current.SunURPLightData, light == current.sun, anchor);
        Put(current.moon, current.MoonURPLightData, light == current.moon, anchor);
        sun.Wrote(true);
        moon.Wrote(false);
    }

    internal void Hide()
    {
        if (level == null && !ready) return;
        sun.Restore();
        moon.Restore();
        sun = moon = default;
        level = null;
        ready = false;
        strip = -1;
        generation++;
        Density = 0f;
        Sunlight = 1f;
    }

    internal void Restore()
    {
        Hide();
        Free(ref shown);
        Free(ref drawing);
        Free(ref probe);
        activeSize = 0;
        clearSince = -1f;
        nextProbeAt = 0f;
        cmd?.Release();
        cmd = null;
    }

    // LookRotation degenerates when forward is parallel to the reference up; use a valid reference for a vertical light.
    internal static Quaternion Upright(Vector3 forward) =>
        Quaternion.LookRotation(forward, Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.999f ? Vector3.forward : Vector3.up);

    private void OnRead(AsyncGPUReadbackRequest request)
    {
        reading = false;
        if (request.hasError || asked != generation) return;
        Unity.Collections.NativeArray<Color32> pixels = request.GetData<Color32>();
        Density = pixels[0].r / 255f;
        Sunlight = pixels[1].r / 255f;
    }

    private void Aim(Vector3 from, float strength, Vector3 right, Vector3 up, Vector3 toLight, int size)
    {
        cmd.SetGlobalVector(CentreId, new Vector4(from.x, from.y, from.z, strength));
        cmd.SetGlobalVector(RightId, new Vector4(right.x, right.y, right.z, 1f / size));
        cmd.SetGlobalVector(UpId, up);
        cmd.SetGlobalVector(LightId, toLight);
    }

    private void Draw(RenderTexture target, Rect part)
    {
        cmd.SetRenderTarget(target);
        cmd.SetViewport(part);
        cmd.DrawProcedural(Matrix4x4.identity, owner, pass, MeshTopology.Triangles, 3);
    }

    private void Put(Light light, UniversalAdditionalLightData data, bool lit, Vector2 anchor)
    {
        light.cookie = lit ? shown : null;
        data.lightCookieOffset = anchor;
        data.lightCookieSize = new Vector2(Span, Span);
    }

    private bool Ensure(int size)
    {
        cmd ??= new CommandBuffer { name = "Boscali Cloud Shadows" };
        return Ensure(ref shown, size, size, GraphicsFormat.R8_UNorm) && Ensure(ref drawing, size, size, GraphicsFormat.R8_UNorm) &&
            Ensure(ref probe, 2, 1, GraphicsFormat.R8G8B8A8_UNorm);
    }

    private static bool Ensure(ref RenderTexture texture, int width, int height, GraphicsFormat format)
    {
        if (texture == null)
            texture = new RenderTexture(width, height, 0, format)
            { name = "Boscali Cloud Shadow", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        return texture.IsCreated() || texture.Create();
    }

    private static void Free(ref RenderTexture texture)
    {
        if (texture == null) return;
        texture.Release();
        UnityEngine.Object.Destroy(texture);
        texture = null;
    }

    private struct LightState
    {
        private readonly Light light;
        private readonly UniversalAdditionalLightData data;
        private Texture cookie, writtenCookie;
        private Vector2 size, offset, writtenSize, writtenOffset;
        private Quaternion rotation, writtenRotation;
        private bool written, wroteRotation;
        internal LightState(Light light, UniversalAdditionalLightData data)
        {
            this = default;
            this.light = light; this.data = data; cookie = light.cookie;
            size = data.lightCookieSize; offset = data.lightCookieOffset;
            rotation = light.transform.rotation;
        }
        internal void BeforeWrite(bool rotate)
        {
            if (light == null || data == null) return;
            if (!written || light.cookie != writtenCookie) cookie = light.cookie;
            if (!written || !data.lightCookieSize.Equals(writtenSize)) size = data.lightCookieSize;
            if (!written || !data.lightCookieOffset.Equals(writtenOffset)) offset = data.lightCookieOffset;
            if (rotate && (!wroteRotation || !light.transform.rotation.Equals(writtenRotation)))
                rotation = light.transform.rotation;
        }
        internal void Wrote(bool rotate)
        {
            if (light == null || data == null) return;
            writtenCookie = light.cookie; writtenSize = data.lightCookieSize;
            writtenOffset = data.lightCookieOffset; written = true;
            if (rotate) { writtenRotation = light.transform.rotation; wroteRotation = true; }
        }
        internal void Restore()
        {
            if (light == null || data == null) return;
            if (written && light.cookie == writtenCookie) light.cookie = cookie;
            if (written && data.lightCookieSize.Equals(writtenSize)) data.lightCookieSize = size;
            if (written && data.lightCookieOffset.Equals(writtenOffset)) data.lightCookieOffset = offset;
            if (wroteRotation && light.transform.rotation.Equals(writtenRotation))
                light.transform.rotation = rotation;
            written = wroteRotation = false;
        }
    }
}
