using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation;

namespace BoscaliSummer.Features.Command.Runtime;

/// <summary>
/// The terrain grid of the visor. The shader draws everything; this class hands it the heights of the map once, and now and
/// then who holds the tiles around the aircraft, the known air defence cover and the towns.
/// </summary>
[DefaultExecutionOrder(100)]
internal sealed class TerrainGhostOverlay : MonoBehaviour, ISceneService
{
    private const float OpenSeconds = 1.6f, CloseSeconds = .4f, WarInterval = .5f, RetryInterval = 2f;
    private const float MinSpeed = 30f, MinHeight = 2f;
    private const int Queue = 3500, HeightLimit = 1024, Marks = 16;
    private const float TakeSeconds = 12f; // WarRules.CaptureHoldSecondsThreshold

    private const string None = "none", MainCamera = "main", CockpitView = "cockpit";

    private static readonly int HeightTex = Shader.PropertyToID("_HeightTex"), HoldTex = Shader.PropertyToID("_HoldTex"),
        HeightMap = Shader.PropertyToID("_HeightMap"), AnchorAt = Shader.PropertyToID("_Anchor"), PlaneAt = Shader.PropertyToID("_Plane"),
        Shape = Shader.PropertyToID("_Shape"), Occlude = Shader.PropertyToID("_Occlude"), Blind = Shader.PropertyToID("_Blind"), Cover = Shader.PropertyToID("_Cover"),
        CoverCount = Shader.PropertyToID("_CoverCount"), Towns = Shader.PropertyToID("_Towns"), Taking = Shader.PropertyToID("_Taking"),
        TownCount = Shader.PropertyToID("_TownCount"), Ink = Shader.PropertyToID("_Ink"), Caution = Shader.PropertyToID("_Caution");

    internal static TerrainGhostOverlay Live { get; private set; }

    private CommandSettings settings;
    private float cachedStrength;
    private bool strengthHooked;
    private TerrainHeightField field;
    private Task<float[]> reading;
    private int heightSide;
    private Texture2D heights, holds;
    private Mesh mesh;
    private Material material;
    private bool shaderMissing, seenPlane;
    private float nextField, nextWar, open, fade, height;
    private float spread = 1f;
    private Vector3 plane;

    private float Reach => TerrainGridMath.Reach * spread;
    private Camera cockpitCamera;
    private string drawnOn = None;

    private readonly float[] holdPixels = new float[TerrainGridMath.HoldSide * TerrainGridMath.HoldSide];
    private readonly AirDefenceRing[] rings = new AirDefenceRing[ThreatPictureLimits.MaximumRings];
    private readonly Vector4[] cover = new Vector4[Marks], towns = new Vector4[Marks], taking = new Vector4[Marks];
    private readonly float[] coverAway = new float[Marks], townAway = new float[Marks];
    private int covers, townsShown, tilesHeld;

    internal float? StrengthOverride { get; set; }

    internal void Configure(CommandSettings value)
    {
        UnhookStrength();
        settings = value;
        if (settings != null && settings.TerrainGhost != null)
        {
            cachedStrength = settings.TerrainGhost.Value;
            settings.TerrainGhost.SettingChanged += OnStrengthChanged;
            strengthHooked = true;
        }
        else cachedStrength = 0f;
        Live = this;
    }

    private void UnhookStrength()
    {
        if (!strengthHooked || settings == null) { strengthHooked = false; return; }
        strengthHooked = false;
        if (settings.TerrainGhost != null) settings.TerrainGhost.SettingChanged -= OnStrengthChanged;
    }

    private void OnStrengthChanged(object sender, EventArgs args) =>
        cachedStrength = settings != null && settings.TerrainGhost != null ? settings.TerrainGhost.Value : 0f;

    private void LateUpdate()
    {
        drawnOn = None;
        if (Application.isBatchMode || settings == null) return;
        float setting = Mathf.Clamp01(StrengthOverride ?? cachedStrength);
        if (setting <= 0f)
        {
            fade = open = 0f;
            return;
        }
        if (field != null && !MfdTerrainRelief.IsCurrent(field)) DropField();
        bool flying = LocalAircraft(out Aircraft aircraft);
        if (aircraft != null)
        {
            plane = aircraft.GlobalPosition().AsVector3();
            height = aircraft.radarAlt;
            seenPlane = true;
        }
        bool wanted = flying && CockpitOverlayGate.Open();
        float dt = Time.unscaledDeltaTime;
        fade = Mathf.MoveTowards(fade, wanted ? 1f : 0f, dt / CloseSeconds);
        if (fade <= .001f || !seenPlane || !Prepare())
        {
            open = 0f;
            return;
        }
        // It opens outwards from under the aircraft.
        open = Mathf.MoveTowards(open, 1f, dt / OpenSeconds);
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera camera = cameras != null ? cameras.mainCamera : null;
        if (camera == null) return;
        if (Time.unscaledTime >= nextWar) ReadWar();

        spread = TerrainGridMath.Spread(height, spread);
        float x = TerrainGridMath.Anchor(plane.x, spread), z = TerrainGridMath.Anchor(plane.z, spread);
        material.SetVector(AnchorAt, new Vector4(x, 0f, z));
        material.SetVector(PlaneAt, new Vector4(plane.x, plane.y, plane.z, setting * fade * HudFocus.Quiet));
        // Under fire it steps back like everything that only informs.
        material.SetVector(Shape, new Vector4(TerrainGridMath.TileMetres, Reach, 1f - (1f - open) * (1f - open), Daylight()));

        Matrix4x4 model = Matrix4x4.Translate(new GlobalPosition(x, 0f, z).ToLocalPosition());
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
        material.SetFloat(Occlude, overlayOnly ? 0f : 1f);
        material.SetVector(Blind, new Vector4(InCloud() ? 1f : 0f, RenderSettings.fog ? RenderSettings.fogDensity : 0f, spread));
        drawnOn = overlayOnly ? CockpitView : MainCamera;
        Graphics.DrawMesh(mesh, model, material, layer, target, 0, null, ShadowCastingMode.Off, false, null, LightProbeUsage.Off);
    }

    // The shader sees the cloud before every pixel in the mod's reduced cloud picture. This answers for the cases without one.
    // shortcut: full-resolution clouds and the game's own only count from inside, read _VC_CloudTexture too if that is missed.
    private bool InCloud() => WeatherState.TrySample(plane.x, plane.z, out WeatherViewSample sky) &&
        sky.Cover >= .5f && plane.y >= sky.CloudBase && plane.y <= sky.CloudTop;

    // The same light that vanishes at noon shouts at night, and goggles brighten it once more.
    private static float Daylight()
    {
        if (GameAccess.TryGetNightVisionState(out _, out bool goggles) && goggles) return 0.07f;
        Light sun = LevelInfo.i != null ? LevelInfo.i.sun : null;
        return sun == null ? 1f : Mathf.Lerp(0.22f, 1f, Mathf.InverseLerp(-0.05f, 0.45f, -sun.transform.forward.y));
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

    private static bool LocalAircraft(out Aircraft aircraft)
    {
        aircraft = null;
        if (!GameAccess.TryGetLiveLocalAircraft(out Aircraft local, allowEjected: true)) return false;
        aircraft = local;
        return local.speed >= MinSpeed && local.radarAlt > MinHeight;
    }

    /// <summary>True once the shader, the sheet and the heights of this map are there. The heights are read on a worker.</summary>
    private bool Prepare()
    {
        if (heights != null && material != null && mesh != null) return true;
        if (shaderMissing) return false;
        if (field == null)
        {
            if (Time.unscaledTime < nextField) return false;
            nextField = Time.unscaledTime + RetryInterval;
            if (!MfdTerrainRelief.TryGetHeightField(out field)) return false;
        }
        if (material == null)
        {
            Shader shader = AssetStore.Shader("BoscaliSummer.Command.relief.bundle", "Boscali/TerrainGrid", 256 * 1024);
            if (shader == null)
            {
                shaderMissing = true;
                Plugin.Logger.LogWarning("[MAP] Boscali/TerrainGrid is missing or unsupported here; there is no terrain grid.");
                return false;
            }
            material = new Material(shader) { name = "BoscaliTerrainGrid", hideFlags = HideFlags.HideAndDontSave, renderQueue = Queue };
            VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
            material.SetColor(Ink, palette.AllClear);
            material.SetColor(Caution, palette.Warning);
            holds = Picture("BoscaliTerrainHold", TerrainGridMath.HoldSide, TextureFormat.RFloat, FilterMode.Point, TextureWrapMode.Repeat);
            material.SetTexture(HoldTex, holds);
        }
        if (mesh == null) BuildMesh();
        TerrainHeightField source = field;
        reading ??= Task.Run(() => TerrainGridMath.Heights(source, HeightLimit, out _));
        if (!reading.IsCompleted) return false;
        if (reading.IsFaulted)
        {
            shaderMissing = true;
            Plugin.Logger.LogWarning("[MAP] The terrain grid could not read this map: " + reading.Exception?.GetBaseException().Message);
            return false;
        }
        heightSide = Math.Min(source.Side, HeightLimit);
        heights = Picture("BoscaliTerrainHeights", heightSide, TextureFormat.RGFloat, FilterMode.Bilinear, TextureWrapMode.Clamp);
        heights.SetPixelData(reading.Result, 0);
        heights.Apply(false, true);
        reading = null;
        material.SetTexture(HeightTex, heights);
        material.SetVector(HeightMap, new Vector4(1f / ((source.Side - 1) * source.MetresPerSample), 1f / ((source.Side - 1) * source.MetresPerSampleZ),
            source.SeaLevel, TerrainGridMath.HoldSide));
        nextWar = 0f;
        return true;
    }

    private static Texture2D Picture(string name, int side, TextureFormat format, FilterMode filter, TextureWrapMode wrap) =>
        new Texture2D(side, side, format, false, true) { name = name, filterMode = filter, wrapMode = wrap, anisoLevel = 0, hideFlags = HideFlags.HideAndDontSave };

    private void BuildMesh()
    {
        var points = new Vector3[TerrainGridMath.Side * TerrainGridMath.Side];
        for (int z = 0, at = 0; z < TerrainGridMath.Side; z++)
        for (int x = 0; x < TerrainGridMath.Side; x++)
            points[at++] = new Vector3(x * TerrainGridMath.CellMetres - TerrainGridMath.Reach, 0f, z * TerrainGridMath.CellMetres - TerrainGridMath.Reach);
        mesh = new Mesh { name = "BoscaliTerrainGrid", hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
        mesh.SetVertices(points);
        mesh.SetIndices(TerrainGridMath.BuildIndices(), MeshTopology.Triangles, 0, false);
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(2f, 0f, 2f) * (TerrainGridMath.Reach * TerrainGridMath.MostSpread) + Vector3.up * 30000f);
        mesh.UploadMeshData(true);
    }

    private void ReadWar()
    {
        nextWar = Time.unscaledTime + WarInterval * spread * spread; // as many tiles a second from high up as from low down
        bool sided = GameAccess.TryGetLocalFaction(out FactionHQ hq) && hq != null;
        ReadHold(sided ? hq.GetInstanceID() : 0, sided);
        ReadCover(sided ? hq.GetInstanceID() : 0, sided);
        ReadTowns(sided ? hq : null);
    }

    private void ReadHold(int faction, bool sided)
    {
        TerrainGridMath.TileAt(plane.x, plane.z, out int column, out int row);
        tilesHeld = 0;
        int across = Mathf.CeilToInt(TerrainGridMath.TilesOut * spread / TerrainGridMath.MostSpread), deep = Mathf.CeilToInt(TerrainGridMath.RowsOut * spread / TerrainGridMath.MostSpread);
        for (int r = row - deep; r <= row + deep; r++)
        for (int c = column - across; c <= column + across; c++)
        {
            TerrainGridMath.TileCentre(c, r, out float x, out float z);
            float hold = 0f;
            if (sided && !TheaterState.TryGetHoldStrength(faction, x, z, out hold)) hold = 0f;
            if (hold != 0f) tilesHeld++;
            holdPixels[TerrainGridMath.HoldPixel(c, r)] = Mathf.Clamp(hold, -1f, 1f);
        }
        holds.SetPixelData(holdPixels, 0);
        holds.Apply(false, false);
    }

    private void ReadCover(int faction, bool sided)
    {
        covers = 0;
        ThreatPictureService picture = ThreatPictureService.Active;
        int count = sided && picture != null && picture.IsReady(faction) ? picture.CopyAirDefence(faction, rings) : 0;
        for (int i = 0; i < count; i++)
        {
            float radius = rings[i].EffectiveRadius(height);
            if (radius < 200f) continue;
            float dx = rings[i].X - plane.x, dz = rings[i].Z - plane.z, edge = Mathf.Sqrt(dx * dx + dz * dz) - radius;
            if (edge > Reach) continue;
            int at = Slot(coverAway, ref covers, Mathf.Abs(edge));
            if (at < 0) continue;
            Shift(cover, at);
            cover[at] = new Vector4(rings[i].X, rings[i].Z, radius, edge < 0f ? 1f : 0f);
        }
        material.SetVectorArray(Cover, cover);
        material.SetFloat(CoverCount, covers);
    }

    private void ReadTowns(FactionHQ hq)
    {
        townsShown = 0;
        WarSnapshotView war = WarState.Available ? WarState.Snapshot : WarSnapshotView.Empty;
        if (war.Zones.Count > 0)
        {
            byte side = WarState.LocalSide;
            for (int i = 0; i < war.Zones.Count; i++)
            {
                WarZoneView zone = war.Zones[i];
                bool taken = zone.CandidateOwner != 0 && zone.CandidateOwner != zone.Owner && zone.CaptureHoldSeconds > 0f;
                Town(zone.X, zone.Z, zone.RadiusM, As(zone.Owner, side), taken ? As(zone.CandidateOwner, side) : 0f, zone.CaptureHoldSeconds / TakeSeconds);
            }
        }
        else if (FactionRegistry.airbaseLookup != null)
            foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
            {
                if (airbase == null || airbase.AttachedAirbase || airbase.UnitDestroyed()) continue;
                FactionHQ owner = airbase.CurrentHQ;
                Vector3 at = (airbase.center != null ? airbase.center : airbase.transform).GlobalPosition().AsVector3();
                Town(at.x, at.z, 0f, owner == null || hq == null ? 0f : owner == hq ? 1f : -1f, 0f, 0f);
            }
        material.SetVectorArray(Towns, towns);
        material.SetVectorArray(Taking, taking);
        material.SetFloat(TownCount, townsShown);
    }

    private void Town(float x, float z, float radius, float holder, float taker, float share)
    {
        float dx = x - plane.x, dz = z - plane.z, away = Mathf.Sqrt(dx * dx + dz * dz);
        if (away > Reach) return;
        int at = Slot(townAway, ref townsShown, away);
        if (at < 0) return;
        Shift(towns, at);
        Shift(taking, at);
        towns[at] = new Vector4(x, z, Mathf.Clamp(radius, 900f, 2000f), holder);
        taking[at] = new Vector4(taker, Mathf.Clamp01(share));
    }

    private static float As(byte owner, byte side) => owner == 0 || side == 0 ? 0f : owner == side ? 1f : -1f;

    /// <summary>Where something this far away goes in a list of the nearest ones, or -1 when it is full of nearer ones.</summary>
    private static int Slot(float[] nearest, ref int count, float away)
    {
        int at = count;
        while (at > 0 && nearest[at - 1] > away) at--;
        if (at >= nearest.Length) return -1;
        Array.Copy(nearest, at, nearest, at + 1, nearest.Length - at - 1);
        nearest[at] = away;
        if (count < nearest.Length) count++;
        return at;
    }

    private static void Shift(Vector4[] list, int at) => Array.Copy(list, at, list, at + 1, list.Length - at - 1);

    internal Dictionary<string, object> State() => new Dictionary<string, object>
    {
        { "ok", true },
        { "saved", false },
        { "strength", Mathf.Clamp01(StrengthOverride ?? settings?.TerrainGhost.Value ?? 0f) },
        { "supportedMap", field != null || MfdTerrainRelief.TryGetHeightField(out _) },
        { "materialFound", material != null },
        { "heightSide", heights != null ? heightSide : 0 },
        { "fade", fade },
        { "tilesHeld", drawnOn != None ? tilesHeld : 0 },
        { "covers", drawnOn != None ? covers : 0 },
        { "towns", drawnOn != None ? townsShown : 0 },
        { "camera", drawnOn },
        { "cockpitCamera", cockpitCamera != null },
    };

    private void DropField()
    {
        if (heights != null) Destroy(heights);
        heights = null;
        field = null;
        reading = null;
        nextField = 0f;
    }

    public void ResetForScene()
    {
        DropField();
        if (mesh != null) Destroy(mesh);
        if (material != null) Destroy(material);
        if (holds != null) Destroy(holds);
        mesh = null;
        material = null;
        holds = null;
        shaderMissing = seenPlane = false;
        cockpitCamera = null;
        drawnOn = None;
        fade = open = nextWar = 0f;
        covers = townsShown = tilesHeld = 0;
        StrengthOverride = null;
    }

    private void OnDestroy()
    {
        UnhookStrength();
        if (Live == this) Live = null;
        ResetForScene();
    }
}
