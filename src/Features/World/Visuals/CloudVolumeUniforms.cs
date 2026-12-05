using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

internal sealed class TapeTexture
{
    public const int Rows = 11;

    private Texture2D texture;
    private Color[] pixels;
    private BakedTape source;
    private int builtRevision = -1;

    public static bool Supported => SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat);
    public Texture2D Texture => texture;

    public bool Update(BakedTape tape)
    {
        if (!Supported) return false;
        if (texture != null && ReferenceEquals(tape, source) && tape.Revision == builtRevision) return true;
        int n = tape.Texels;
        if (texture == null || texture.width != n)
        {
            if (texture != null) Object.Destroy(texture);
            texture = new Texture2D(n, Rows, TextureFormat.RGBAFloat, false, true)
            { name = "Boscali Weather Tape", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            pixels = new Color[n * Rows];
        }
        float[] data = tape.Data;
        int stride = SkyColumns.Count;
        for (int x = 0; x < n; x++)
            for (int c = 0; c < stride; c++)
            {
                int row = SkyColumns.GpuRow[c];
                if (row < 0) continue;
                float v = data[x * stride + c];
                int index = row * n + x;
                Color p = pixels[index];
                switch (SkyColumns.GpuChannel[c])
                {
                    case 0: p.r = v; break;
                    case 1: p.g = v; break;
                    case 2: p.b = v; break;
                    default: p.a = v; break;
                }
                pixels[index] = p;
            }
        texture.SetPixels(pixels);
        texture.Apply(false, false);
        source = tape;
        builtRevision = tape.Revision;
        return true;
    }

    public void Dispose()
    {
        if (texture != null) Object.Destroy(texture);
        texture = null;
        pixels = null;
        source = null;
        builtRevision = -1;
    }
}

internal struct CloudFrame
{
    public Vector3 WorldOffset;
    public Vector3 CameraPosition, CameraForward;
    public float FieldOfView;
    public int PixelHeight;
    public Vector3 SunDirection;
    public Color SunColor, Ambient, Ground, Fog;
    public float Extinction;
    public float Flash;
    public Vector4 FlashA, FlashB;
    public float NearSteps, FarSteps;
    public bool RainVisualsEnabled;
    public float DeltaTime;
}

internal sealed class CloudVolumeUniforms
{
    private BakedTape boundsTape;
    private int boundsCell;
    private float boundsExpiry, boundsBottomCache, boundsTopCache;
    private static readonly int NoiseId = Shader.PropertyToID("_CloudNoiseTex");
    private static readonly int DetailNoiseId = Shader.PropertyToID("_CloudDetailTex");
    private static readonly int SteerFieldId = Shader.PropertyToID("_CloudSteerTex");
    private static readonly int MapSpanId = Shader.PropertyToID("_WeatherMapSpan");
    private static readonly int FarSpanId = Shader.PropertyToID("_WeatherFarSpan");
    private static readonly int BaseId = Shader.PropertyToID("_CloudBase");
    private static readonly int OffsetId = Shader.PropertyToID("_CloudWorldOffset");
    private static readonly int ForwardId = Shader.PropertyToID("_CloudCameraForward");
    private static readonly int CameraPosId = Shader.PropertyToID("_CloudCameraPos");
    private static readonly int CameraGlobalId = Shader.PropertyToID("_CloudCameraGlobal");
    private static readonly int FogBankId = Shader.PropertyToID("_FogBank");
    private static readonly int EyeId = Shader.PropertyToID("_CloudEye");
    private static readonly int HeroAId = Shader.PropertyToID("_HeroA");
    private static readonly int HeroBId = Shader.PropertyToID("_HeroB");
    private static readonly int HeroCountId = Shader.PropertyToID("_HeroCount");
    private static readonly int BoundsId = Shader.PropertyToID("_CloudAltitudeBounds");
    private static readonly int HeroBoundsId = Shader.PropertyToID("_CloudHeroBounds");
    private static readonly int WindOffsetId = Shader.PropertyToID("_CloudWindOffset");
    private static readonly int SunDirId = Shader.PropertyToID("_CloudSunDirection");
    private static readonly int SunColorId = Shader.PropertyToID("_CloudSunColor");
    private static readonly int AmbientId = Shader.PropertyToID("_CloudAmbientColor");
    private static readonly int GroundId = Shader.PropertyToID("_CloudGroundColor");
    private static readonly int FogId = Shader.PropertyToID("_CloudFogColor");
    private static readonly int ExtinctionId = Shader.PropertyToID("_CloudAirExtinction");
    private static readonly int FlashId = Shader.PropertyToID("_CloudFlash");
    private static readonly int FlashAId = Shader.PropertyToID("_CloudFlashA");
    private static readonly int FlashBId = Shader.PropertyToID("_CloudFlashB");
    private static readonly int FlashChangeId = Shader.PropertyToID("_CloudFlashChange");
    private static readonly int RainVisualsId = Shader.PropertyToID("_CloudRainVisuals");

    private static readonly int TapeTexId = Shader.PropertyToID("_TapeTex");
    private static readonly int TapeInfoId = Shader.PropertyToID("_TapeInfo");
    private static readonly int TapeFrameId = Shader.PropertyToID("_TapeFrame");
    private static readonly int TapeFrame2Id = Shader.PropertyToID("_TapeFrame2");
    private static readonly int TapeChordId = Shader.PropertyToID("_TapeChord");
    private static readonly int TapeFlagsId = Shader.PropertyToID("_TapeFlags");

    private static readonly int[] TapeConstLowIds =
    {
        Shader.PropertyToID("_TapeConstLow0"), Shader.PropertyToID("_TapeConstLow1"), Shader.PropertyToID("_TapeConstLow2"),
    };

    private static readonly int[] NoiseXfIds =
    {
        Shader.PropertyToID("_NoiseXf0"), Shader.PropertyToID("_NoiseXf1"), Shader.PropertyToID("_NoiseXf2"),
        Shader.PropertyToID("_NoiseXf3"), Shader.PropertyToID("_NoiseXf4"), Shader.PropertyToID("_NoiseXf5"),
    };
    private static readonly int WindDirId = Shader.PropertyToID("_CloudWindDir");
    private static readonly int HorizonDeckId = Shader.PropertyToID("_HorizonDeck");
    private static readonly int PixelAngleId = Shader.PropertyToID("_CloudPixelAngle");
    private static readonly int StepsId = Shader.PropertyToID("_CloudSteps");
    private static readonly int FarStepsId = Shader.PropertyToID("_CloudFarSteps");
    private static readonly int FrustumId = Shader.PropertyToID("_CloudFrustum");
    private static readonly int PrevMatrixId = Shader.PropertyToID("_CloudPrevMatrix");
    private static readonly int CamDeltaId = Shader.PropertyToID("_CloudCamDelta");
    private static readonly int CheckerId = Shader.PropertyToID("_CloudChecker");
    private static readonly Vector2[] CheckerOrder = { new Vector2(0, 0), new Vector2(1, 1), new Vector2(1, 0), new Vector2(0, 1) };

    private readonly TapeTexture tapeTexture = new TapeTexture();
    private readonly Vector4[] tapeConstLow = new Vector4[3];
    private readonly Vector4[] heroA = new Vector4[Superstructures.MaxCount];
    private readonly Vector4[] heroB = new Vector4[Superstructures.MaxCount];
    private readonly float[] heroShown = new float[Superstructures.MaxCount];
    private readonly Vector2[] heroSite = new Vector2[Superstructures.MaxCount];
    private float fogShown;
    private Matrix4x4 previousRotation = Matrix4x4.identity;
    private Matrix4x4 previousProjection;
    private Camera previousCamera;
    private RenderTexture previousTarget;
    private Rect previousRect;
    private Vector3 previousPosition;
    private Quaternion previousQuat = Quaternion.identity;
    private float previousFov;
    private bool hasPrevious;
    private int checkerFrame;
    private float previousFlash;

    internal float[] HeroStrengths => heroShown;
    internal float FogShown => fogShown;
    internal Vector2 AltitudeBounds => new Vector2(boundsBottomCache, boundsTopCache);
    internal Vector2 HeroAltitudeBounds { get; private set; }

    internal void Reset()
    {
        tapeTexture.Dispose();
        for (int i = 0; i < heroShown.Length; i++) { heroShown[i] = 0f; heroSite[i] = Vector2.zero; }
        fogShown = 0f;
        previousFlash = 0f;
        hasPrevious = false;
        previousCamera = null;
        previousTarget = null;
        checkerFrame = 0;
    }

    internal void Settle(WeatherField field)
    {
        for (int i = 0; i < heroShown.Length; i++)
        {
            if (i >= field.SuperstructureCount) { heroShown[i] = 0f; continue; }
            Superstructure s = field.SuperstructureAt(i);
            heroSite[i] = new Vector2(s.X, s.Z);
            heroShown[i] = s.Strength;
        }
        fogShown = (field.Key.Sets & Superstructures.FogBankSet) != 0 ? 1f : 0f;
    }

    internal bool BindTape(Material material, WeatherField field)
    {
        BakedTape tape = field.Tape.Tape;
        if (tape == null || !tapeTexture.Update(tape)) return false;
        TapeFrame f = field.Frame;
        material.SetTexture(TapeTexId, tapeTexture.Texture);
        material.SetVector(TapeInfoId, new Vector4(tape.Texels, 1f / tape.Texels, 1f / tape.TexelMetres, 0f));
        material.SetVector(TapeFrameId, new Vector4(f.UX, f.UZ, f.Amplitude, Mathf.Max(1f, f.Wavelength)));
        material.SetVector(TapeFrame2Id, new Vector4(f.Phase, f.Offset, f.Noise.StreetSpacing, f.Noise.StreetPhase));
        NoiseXform noise = f.Noise;
        for (int layer = 0; layer < NoiseXform.Layers; layer++)
            material.SetVector(NoiseXfIds[layer], new Vector4(noise.Cos(layer), noise.Sin(layer), noise.OffsetX(layer), noise.OffsetZ(layer)));
        material.SetVector(TapeChordId, new Vector4(tape.MidChord0, tape.MidChord1, tape.HighChord0, tape.HighChord1));
        bool constant = tape.IsConstant;
        if (constant)
        {
            for (int i = 0; i < 3; i++) tapeConstLow[i] = Vector4.zero;
            for (int c = 0; c < SkyColumns.Count; c++)
            {
                int row = SkyColumns.GpuRow[c];
                if (row < 0 || row > 2) continue;
                Vector4 v = tapeConstLow[row];
                float value = tape.Data[c];
                switch (SkyColumns.GpuChannel[c])
                {
                    case 0: v.x = value; break;
                    case 1: v.y = value; break;
                    case 2: v.z = value; break;
                    default: v.w = value; break;
                }
                tapeConstLow[row] = v;
            }
            for (int i = 0; i < 3; i++) material.SetVector(TapeConstLowIds[i], tapeConstLow[i]);
        }
        material.SetVector(TapeFlagsId, new Vector4(tape.MidPresent ? 1f : 0f, tape.HighPresent ? 1f : 0f, constant ? 1f : 0f, 0f));
        return true;
    }

    internal static void FarBounds(WeatherField field, Vector3 cameraGlobal, out float bottom, out float top)
    {
        BakedTape tape = field.Tape.Tape;
        if (tape == null) { bottom = 0f; top = CloudMaps.VolumeTop; return; }
        TapeBounds.Compute(tape, field.Frame.S(cameraGlobal.x, cameraGlobal.z), TapeBounds.FarHalfWidth, out bottom, out top);
        bottom = Mathf.Max(-30f, bottom);
        top = Mathf.Min(CloudMaps.VolumeTop, Mathf.Max(top, bottom + 1000f));
    }

    internal void Apply(Material material, WeatherField field, in CloudFrame frame, Texture noise, Texture detailNoise = null, Texture steerField = null)
    {
        SkyParams sky = field.RowAt(0f, 0f);
        material.SetTexture(NoiseId, noise);
        material.SetTexture(DetailNoiseId, detailNoise != null ? detailNoise : noise);
        material.SetTexture(SteerFieldId, steerField != null ? steerField : Texture2D.grayTexture);
        material.SetFloat(BaseId, sky.CloudBase);
        material.SetVector(OffsetId, frame.WorldOffset);
        material.SetVector(ForwardId, frame.CameraForward);

        int heroes = field.SuperstructureCount;
        Vector4 eye = Vector4.zero;
        float heroBottom = 1e6f, heroTop = -1e6f;
        for (int i = 0; i < heroA.Length; i++)
        {
            if (i >= heroes) { heroA[i] = Vector4.zero; heroB[i] = Vector4.zero; heroShown[i] = 0f; continue; }
            Superstructure s = field.SuperstructureAt(i);
            var site = new Vector2(s.X, s.Z);
            if (site != heroSite[i]) { heroSite[i] = site; heroShown[i] = 0f; }
            heroShown[i] = Mathf.MoveTowards(heroShown[i], s.Strength, frame.DeltaTime / 20f);
            heroA[i] = new Vector4(s.X, s.Z, s.Heading, (float)s.Kind);
            heroB[i] = new Vector4(s.Size, s.Top, heroShown[i], s.Extent);
            if (s.Kind == SuperstructureKind.StormEye) eye = new Vector4(s.X, s.Z, s.Size, heroShown[i]);

            heroBottom = Mathf.Min(heroBottom, 300f);
            heroTop = Mathf.Max(heroTop, s.Top + 1500f);
        }

        fogShown = Mathf.MoveTowards(fogShown, (field.Key.Sets & Superstructures.FogBankSet) != 0 ? 1f : 0f,
            frame.DeltaTime / 20f);
        material.SetFloat(FogBankId, fogShown);
        material.SetVectorArray(HeroAId, heroA);
        material.SetVectorArray(HeroBId, heroB);
        material.SetFloat(HeroCountId, heroes);
        material.SetVector(EyeId, eye);

        Vector3 boundsCamera = frame.CameraPosition + frame.WorldOffset;
        BakedTape boundsSource = field.Tape.Tape;
        int boundsTexel = boundsSource == null ? int.MinValue : Mathf.FloorToInt(field.Frame.S(boundsCamera.x, boundsCamera.z) / boundsSource.TexelMetres);
        if (!ReferenceEquals(boundsSource, boundsTape) || boundsTexel != boundsCell || Time.unscaledTime >= boundsExpiry)
        {
            FarBounds(field, boundsCamera, out boundsBottomCache, out boundsTopCache);
            boundsTape = boundsSource; boundsCell = boundsTexel; boundsExpiry = Time.unscaledTime + 2f;
        }
        float boundsBottom = boundsBottomCache, boundsTop = boundsTopCache;
        material.SetVector(BoundsId, new Vector2(boundsBottom, boundsTop));
        HeroAltitudeBounds = heroes > 0 ? new Vector2(heroBottom, heroTop) : Vector2.zero;
        material.SetVector(HeroBoundsId, HeroAltitudeBounds);
        material.SetVector(WindOffsetId, Vector2.zero);

        material.SetVector(SunDirId, frame.SunDirection.normalized);
        material.SetColor(SunColorId, frame.SunColor * 0.75f);
        material.SetColor(AmbientId, frame.Ambient);
        material.SetColor(GroundId, frame.Ground);
        material.SetColor(FogId, frame.Fog);
        material.SetFloat(ExtinctionId, frame.Extinction);
        material.SetFloat(FlashId, frame.Flash);
        material.SetVector(FlashAId, frame.FlashA);
        material.SetVector(FlashBId, frame.FlashB);
        Shader.SetGlobalFloat(FlashChangeId, Mathf.Abs(frame.Flash - previousFlash));
        previousFlash = frame.Flash;
        material.SetFloat(RainVisualsId, frame.RainVisualsEnabled ? 1f : 0f);

        BindTape(material, field);

        WeatherMath.HeadingToVector(field.PrevailingHeading, out float windX, out float windZ);
        material.SetVector(WindDirId, new Vector2(windX, windZ));
        material.SetFloat(HorizonDeckId, field.Tape.Tape.DeckAltitude);
        material.SetFloat(PixelAngleId,
            2f * Mathf.Tan(frame.FieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, frame.PixelHeight));
        material.SetFloat(StepsId, frame.NearSteps);
        material.SetFloat(FarStepsId, frame.FarSteps);
    }

    internal static void ApplySpans(Material material, float mapHalf, float farHalf)
    {
        material.SetFloat(MapSpanId, mapHalf * 2f);
        material.SetFloat(FarSpanId, farHalf * 2f);
    }

    internal bool ApplyView(Camera camera, Vector3 globalPosition, Matrix4x4 view,
        Matrix4x4 projection, Material material = null, CommandBuffer cmd = null)
    {
        Matrix4x4 inverseView = view.inverse, inverseProjection = projection.inverse;
        Transform t = camera.transform;
        Matrix4x4 m = VolumeFrustum.Rays(inverseView, inverseProjection);
        Vector3 origin = inverseView.GetColumn(3);
        Vector3 forward = inverseView.MultiplyVector(Vector3.back).normalized;
        Quaternion rotation = Quaternion.LookRotation(forward, inverseView.GetColumn(1));
        Vector3 worldOffset = globalPosition - t.position;
        Vector3 renderedGlobalPosition = origin + worldOffset;
        if (cmd != null)
        {
            cmd.SetGlobalMatrix(FrustumId, m);
            cmd.SetGlobalVector(CameraPosId, origin);
            cmd.SetGlobalVector(CameraGlobalId, renderedGlobalPosition);
        }
        else
        {
            Shader.SetGlobalMatrix(FrustumId, m);
            Shader.SetGlobalVector(CameraPosId, origin);
            Shader.SetGlobalVector(CameraGlobalId, renderedGlobalPosition);
        }
        if (material != null)
        {
            material.SetVector(OffsetId, worldOffset);
            material.SetVector(ForwardId, forward);
        }

        Vector3 delta = renderedGlobalPosition - previousPosition;
        float rotAngle = hasPrevious ? Quaternion.Angle(rotation, previousQuat) : 180f;
        float dt = Mathf.Max(0.001f, Time.unscaledDeltaTime);
        float degPerSec = hasPrevious ? rotAngle / dt : 360f;
        float rotMotion = hasPrevious ? Mathf.Clamp01(Mathf.Max(rotAngle * 0.22f, degPerSec / 140f)) : 1f;
        bool orthoMatch = Mathf.Abs(projection.m33 - previousProjection.m33) < 0.001f;
        bool reusable = hasPrevious && previousCamera == camera && previousTarget == camera.targetTexture &&
            previousRect == camera.pixelRect && orthoMatch && delta.sqrMagnitude < 1500f * 1500f &&
            Mathf.Abs(camera.fieldOfView - previousFov) < 18f && rotAngle < 50f;
        Matrix4x4 prevMatrix = previousProjection * previousRotation;
        Vector4 camDelta = new Vector4(delta.x, delta.y, delta.z, rotMotion);
        Vector2 offset = CheckerOrder[checkerFrame & 3];
        Vector4 checker = new Vector4(offset.x, offset.y, 0f, reusable ? 1f : 0f);
        if (cmd != null)
        {
            cmd.SetGlobalMatrix(PrevMatrixId, prevMatrix);
            cmd.SetGlobalVector(CamDeltaId, camDelta);
            cmd.SetGlobalVector(CheckerId, checker);
        }
        else
        {
            Shader.SetGlobalMatrix(PrevMatrixId, prevMatrix);
            Shader.SetGlobalVector(CamDeltaId, camDelta);
            Shader.SetGlobalVector(CheckerId, checker);
        }
        checkerFrame++;
        previousRotation = view;
        previousRotation.SetColumn(3, new Vector4(0f, 0f, 0f, 1f));
        previousPosition = renderedGlobalPosition;
        previousQuat = rotation;
        previousFov = camera.fieldOfView;
        previousProjection = projection;
        previousCamera = camera;
        previousTarget = camera.targetTexture;
        previousRect = camera.pixelRect;
        hasPrevious = true;
        return reusable;
    }
}
