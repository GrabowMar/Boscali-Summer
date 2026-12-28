using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

internal sealed class TapeTexture
{
    public const int Rows = 11;

    private Texture2D texture;
    private float[] raw;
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
            raw = new float[n * Rows * 4];
        }
        float[] data = tape.Data;
        int stride = SkyColumns.Count;
        for (int x = 0; x < n; x++)
            for (int c = 0; c < stride; c++)
            {
                int row = SkyColumns.GpuRow[c];
                if (row < 0) continue;
                raw[((row * n + x) * 4) + SkyColumns.GpuChannel[c]] = data[x * stride + c];
            }
        texture.SetPixelData(raw, 0);
        texture.Apply(false, false);
        source = tape;
        builtRevision = tape.Revision;
        return true;
    }

    public void Dispose()
    {
        if (texture != null) Object.Destroy(texture);
        texture = null;
        raw = null;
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

/// <summary>
/// Hands the cloud shader its inputs each frame: weather, storms, fog bank, light, lightning flash, step counts and the
/// camera's place and view rays.
/// </summary>
internal sealed class CloudVolumeUniforms
{
    private BakedTape boundsTape;
    private int boundsCell;
    private float boundsExpiry, boundsBottomCache, boundsTopCache, lowTopCache, mapTop = CloudMaps.VolumeTop, snow;
    private static readonly int NoiseId = Shader.PropertyToID("_CloudNoiseTex");
    private static readonly int DetailNoiseId = Shader.PropertyToID("_CloudDetailTex");
    private static readonly int SteerFieldId = Shader.PropertyToID("_CloudSteerTex");
    private static readonly int MapSpanId = Shader.PropertyToID("_WeatherMapSpan");
    private static readonly int FarSpanId = Shader.PropertyToID("_WeatherFarSpan");
    private static readonly int BaseId = Shader.PropertyToID("_CloudBase");
    private static readonly int OffsetId = Shader.PropertyToID("_CloudWorldOffset");
    private static readonly int CabinClearId = Shader.PropertyToID("_CloudCabinClear");
    private static readonly int CameraPosId = Shader.PropertyToID("_CloudCameraPos");
    private static readonly int CameraGlobalId = Shader.PropertyToID("_CloudCameraGlobal");
    private static readonly int FogBankId = Shader.PropertyToID("_FogBank");
    private static readonly int SnowId = Shader.PropertyToID("_CloudSnow");
    private static readonly int EyeId = Shader.PropertyToID("_CloudEye");
    private static readonly int HeroAId = Shader.PropertyToID("_HeroA");
    private static readonly int HeroBId = Shader.PropertyToID("_HeroB");
    private static readonly int AnvilTopId = Shader.PropertyToID("_CloudAnvilTop");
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

    private readonly TapeTexture tapeTexture = new TapeTexture();
    private readonly Vector4[] tapeConstLow = new Vector4[3];
    private readonly Vector4[] heroA = new Vector4[Superstructures.MaxCount];
    private readonly Vector4[] heroB = new Vector4[Superstructures.MaxCount];
    private readonly float[] heroShown = new float[Superstructures.MaxCount];
    private readonly Vector2[] heroSite = new Vector2[Superstructures.MaxCount];
    private readonly float[] heroBase = new float[Superstructures.MaxCount];
    private bool heroBasesStale = true;
    private float fogShown;
    private float previousFlash;

    internal float[] HeroStrengths => heroShown;
    internal float FogShown => fogShown;
    // Where the low clouds are, the part of the sky the 3D cache holds.
    internal Vector2 LowBounds => new Vector2(boundsBottomCache, lowTopCache);
    internal Vector2 HeroAltitudeBounds { get; private set; }

    // The highest the clouds of the maps just taken over reach (CloudMaps.Top).
    internal void SetMapTop(float top) { mapTop = top; boundsExpiry = 0f; heroBasesStale = true; }

    internal void Reset()
    {
        tapeTexture.Dispose();
        for (int i = 0; i < heroShown.Length; i++) { heroShown[i] = 0f; heroSite[i] = Vector2.zero; }
        fogShown = 0f;
        previousFlash = 0f;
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

    private void FarBounds(WeatherField field, Vector3 cameraGlobal)
    {
        float bottom = 0f, top = CloudMaps.VolumeTop;
        BakedTape tape = field.Tape.Tape;
        if (tape != null) TapeBounds.Compute(tape, field.Frame.S(cameraGlobal.x, cameraGlobal.z), TapeBounds.FarHalfWidth, out bottom, out top);
        boundsBottomCache = Mathf.Max(-30f, bottom);
        lowTopCache = Mathf.Min(CloudMaps.VolumeTop, Mathf.Max(mapTop, boundsBottomCache + 1000f));
        boundsTopCache = Mathf.Min(CloudMaps.VolumeTop, Mathf.Max(top, lowTopCache));
        snow = WeatherClimate.Snow(field.Sample(cameraGlobal.x, cameraGlobal.z).Temperature);
    }

    internal void Apply(Material material, WeatherField field, in CloudFrame frame, Texture noise, Texture detailNoise = null, Texture steerField = null)
    {
        SkyParams sky = field.RowAt(0f, 0f);
        material.SetTexture(NoiseId, noise);
        material.SetTexture(DetailNoiseId, detailNoise != null ? detailNoise : noise);
        material.SetTexture(SteerFieldId, steerField != null ? steerField : Texture2D.grayTexture);
        material.SetFloat(BaseId, sky.CloudBase);
        material.SetVector(OffsetId, frame.WorldOffset);

        int heroes = field.SuperstructureCount;
        Vector4 eye = Vector4.zero;
        float heroBottom = 1e6f, heroTop = -1e6f;
        for (int i = 0; i < heroA.Length; i++)
        {
            if (i >= heroes) { heroA[i] = Vector4.zero; heroB[i] = Vector4.zero; heroShown[i] = 0f; continue; }
            Superstructure s = field.SuperstructureAt(i);
            var site = new Vector2(s.X, s.Z);
            bool moved = site != heroSite[i];
            if (moved) { heroSite[i] = site; heroShown[i] = 0f; }
            bool underStorm = s.Kind == SuperstructureKind.ShelfLine || s.Kind == SuperstructureKind.Supercell;
            if (underStorm && (moved || heroBasesStale)) heroBase[i] = field.Sample(s.X, s.Z).CloudBase;
            heroShown[i] = Mathf.MoveTowards(heroShown[i], s.Strength, frame.DeltaTime / 20f);
            heroA[i] = new Vector4(s.X, s.Z, s.Heading, (float)s.Kind);
            heroB[i] = new Vector4(s.Size, underStorm ? heroBase[i] : s.Top, heroShown[i], s.Extent);
            if (s.Kind == SuperstructureKind.StormEye) eye = new Vector4(s.X, s.Z, s.Size, heroShown[i]);

            heroBottom = Mathf.Min(heroBottom, 300f);
            // HeroTop in the shader.
            heroTop = Mathf.Max(heroTop, s.Kind == SuperstructureKind.ShelfLine ? 3.7f * heroBase[i] : underStorm ? 2.8f * heroBase[i] : s.Top + 1600f);
        }
        heroBasesStale = false;
        material.SetFloat(AnvilTopId, CloudHeights.Tropopause(field.Key.Climate));

        fogShown = Mathf.MoveTowards(fogShown, (field.Key.Sets & Superstructures.FogBankSet) != 0 ? 1f : 0f,
            frame.DeltaTime / 20f);
        material.SetFloat(FogBankId, fogShown);
        material.SetFloat(SnowId, snow);
        material.SetVectorArray(HeroAId, heroA);
        material.SetVectorArray(HeroBId, heroB);
        material.SetFloat(HeroCountId, heroes);
        material.SetVector(EyeId, eye);

        Vector3 boundsCamera = frame.CameraPosition + frame.WorldOffset;
        BakedTape boundsSource = field.Tape.Tape;
        int boundsTexel = boundsSource == null ? int.MinValue : Mathf.FloorToInt(field.Frame.S(boundsCamera.x, boundsCamera.z) / boundsSource.TexelMetres);
        if (!ReferenceEquals(boundsSource, boundsTape) || boundsTexel != boundsCell || Time.unscaledTime >= boundsExpiry)
        {
            FarBounds(field, boundsCamera);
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

    // The march's view of the camera about to draw: the rays through the screen corners and where it stands, into the command
    // buffer when there is one (the reduced pass, which draws later in the frame), else straight into the globals. Returns
    // the camera's position in global metres as it renders.
    internal Vector3 ApplyView(Camera camera, Vector3 globalPosition, Matrix4x4 view,
        Matrix4x4 projection, Material material = null, CommandBuffer cmd = null)
    {
        Matrix4x4 inverseView = view.inverse, inverseProjection = projection.inverse;
        Transform t = camera.transform;
        Matrix4x4 m = VolumeFrustum.Rays(inverseView, inverseProjection);
        Vector3 origin = inverseView.GetColumn(3);
        Vector3 forward = inverseView.MultiplyVector(Vector3.back).normalized;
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
            material.SetFloat(CabinClearId, CabinClear());
        }
        return renderedGlobalPosition;
    }

    // From a cockpit seat no cloud is marched closer than the aircraft is long, which no room of it reaches past.
    private static float CabinClear()
    {
        CameraStateManager view = SceneSingleton<CameraStateManager>.i;
        return view != null && view.currentState == view.cockpitState && view.followingUnit is Aircraft aircraft &&
            aircraft != null && !aircraft.HasEjected() ? aircraft.definition.length : 0f;
    }
}
