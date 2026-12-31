using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

// The light aboard the company's ship and on the coast behind her is baked (ClauseNine.hlsl in the kit). This says, frame by frame, how
// much of it there is: her lamps follow the game's exposure and her switchboard, and daylight falls in as far as her lift and her stern
// ramp stand open. It sits on the map's Coast, on every machine; the host's rooms add what stands open and what is switched on.
internal sealed class ClauseNineLight : MonoBehaviour
{
    internal enum Zone { Below, MainDeck, House, Bridge }

    private const int Across = 4, Sizes = 9;            // her sheet of surfaces: tiles side by side, and sizes of each down to 4 texels
    private const float LiftWay = 8.9f, RampTurn = 93f;
    // The camera's exposure follows the sky, so lamps of a fixed strength would vanish by day.
    private const float ByDay = 1.6f, ByNight = .3f, Glare = 2.6f, Dimming = 3.5f;
    private static readonly int Surfaces = Shader.PropertyToID("_Surfaces"), Tiles = Shader.PropertyToID("_CN9_Tiles"), ToShip = Shader.PropertyToID("_CN9_ToShip"), Lamps = Shader.PropertyToID("_CN9_Lamps"),
        Open = Shader.PropertyToID("_CN9_Open"), Zones = Shader.PropertyToID("_CN9_Zones"), Welding = Shader.PropertyToID("_CN9_Arc");
    // From the frame of the rooms to the one she is drawn in: x aft from the stem, y to starboard, z up from the keel.
    private static readonly Matrix4x4 Frame = new Matrix4x4(new Vector4(0f, 1f, 0f, 0f), new Vector4(0f, 0f, 1f, 0f), new Vector4(-1f, 0f, 0f, 0f), new Vector4(103f, 0f, 13.166f, 1f));
    // What the game brought aboard: how much of her lamps falls on it from all round and from above, and between which heights her lift takes it out to the sky.
    private const float AllRound = .4f, FromAbove = .55f, InWell = .5f, LiftX = 61f, LiftY = 6.5f, LiftHalf = 7f, HangarZ = 10.6f, OutsideZ = 18f, GuestSeconds = .2f;
    private static readonly Vector3[] Up = { Vector3.up };
    private static ClauseNineLight active;

    // Looks of the game's own, such as a parked aircraft: the game lights them by the sky alone, which does not shine below deck.
    private sealed class Guest
    {
        public Transform At;
        public List<Renderer> Looks;
        public Color Lit;
        public bool Below;
        public readonly Dictionary<Renderer, (LightProbeUsage Usage, MaterialPropertyBlock Block)> Before = new Dictionary<Renderer, (LightProbeUsage, MaterialPropertyBlock)>();
    }

    private readonly List<Guest> guests = new List<Guest>();
    private readonly SphericalHarmonicsL2[] around = new SphericalHarmonicsL2[1];
    private readonly Color[] shone = new Color[1];
    private MaterialPropertyBlock block;
    private float nextGuests;

    private readonly Color[] sky = new Color[1];
    private readonly Vector4[] burning = { Vector4.one, Vector4.one, Vector4.one, Vector4.one };
    private readonly Color[] wanted = { Color.white, Color.white, Color.white, Color.white };
    private Texture2DArray tiles;
    private Transform platform, ramp;
    private Quaternion rampShut;
    private Vector4 arc;

    // For the map as it is built; the one that is played on is a copy.
    internal static void Attach(Transform map, string mapId)
    {
        Transform coast = mapId == ClauseNineLayout.Map ? map.Find("Coast") : null;
        if (coast != null) coast.gameObject.AddComponent<ClauseNineLight>();
    }

    // The coast's, or one on the rooms for a bundle without a coast.
    internal static ClauseNineLight Over(Transform rooms, Transform liftPlatform, Transform sternRamp)
    {
        ClauseNineLight light = active != null ? active : rooms.gameObject.AddComponent<ClauseNineLight>();
        if (light.tiles == null) light.Cut(rooms.Find("rooms"));
        light.platform = liftPlatform;
        light.ramp = sternRamp;
        light.rampShut = sternRamp.localRotation;
        return light;
    }

    // How brightly and in what colour the lamps of one part of her burn; they take a moment to follow.
    internal void Set(Zone zone, Color colour) => wanted[(int)zone] = colour;

    // At once, for a lamp that flickers.
    internal void Flicker(Zone zone, Color colour) => burning[(int)zone] = wanted[(int)zone] = colour;

    // The one light that is not baked: a welder's arc at a place of her drawings. Nothing at strength 0.
    internal void Arc(Vector3 drawn, float strength) => arc = new Vector4(drawn.x, drawn.y, drawn.z, strength);

    // Lights it by her lamps for as long as it stands below deck.
    internal void Welcome(Transform at, List<Renderer> looks) => guests.Add(new Guest { At = at, Looks = looks });

    private void OnEnable()
    {
        active = this;
        if (tiles == null) Cut(transform);
        else Shader.SetGlobalTexture(Tiles, tiles);
        RenderPipelineManager.beginContextRendering += Shine;    // after the world has shifted, if it does
    }

    private void OnDisable()
    {
        if (ReferenceEquals(active, this)) active = null;
        RenderPipelineManager.beginContextRendering -= Shine;
        Shader.SetGlobalVector(Welding, Vector4.zero);
    }

    private void OnDestroy()
    {
        if (tiles != null) Destroy(tiles);
    }

    private void Update()
    {
        for (int i = 0; i < burning.Length; i++) burning[i] = Vector4.MoveTowards(burning[i], wanted[i], Dimming * Time.deltaTime);
        if (Time.time < nextGuests || guests.Count == 0) return;
        nextGuests = Time.time + GuestSeconds;
        guests.RemoveAll(g => g.At == null);
        Matrix4x4 toShip = Frame * transform.worldToLocalMatrix;
        float level = Level();
        foreach (Guest guest in guests) Shade(guest, toShip.MultiplyPoint3x4(guest.At.position), level);
    }

    private float Level()
    {
        RenderSettings.ambientProbe.Evaluate(Up, sky);
        return ByDay * sky[0].grayscale + ByNight;
    }

    private void Shade(Guest guest, Vector3 drawn, float level)
    {
        if (drawn.z > OutsideZ)
        {
            if (guest.Below) Release(guest);
            return;
        }
        bool well = platform != null && Mathf.Abs(drawn.x - LiftX) < LiftHalf && Mathf.Abs(drawn.y - LiftY) < LiftHalf;
        float risen = well ? Mathf.InverseLerp(HangarZ, OutsideZ, drawn.z) : 0f;
        Color lamps = (Color)burning[(int)Zone.MainDeck] * (level * (1f - risen));
        var light = new SphericalHarmonicsL2();
        light.AddAmbientLight(lamps * AllRound);
        light.AddDirectionalLight(Vector3.up, lamps, FromAbove);
        if (well) light += RenderSettings.ambientProbe * Mathf.Lerp(InWell, 1f, risen);
        light.Evaluate(Up, shone);
        Color d = shone[0] - guest.Lit;
        if (guest.Below && Mathf.Abs(d.r) + Mathf.Abs(d.g) + Mathf.Abs(d.b) < .02f * (guest.Lit.maxColorComponent + .01f)) return;
        guest.Below = true;
        guest.Lit = shone[0];
        around[0] = light;
        block ??= new MaterialPropertyBlock();
        foreach (Renderer look in guest.Looks)
        {
            if (look == null) continue;
            look.GetPropertyBlock(block);
            if (!guest.Before.ContainsKey(look))
            {
                MaterialPropertyBlock had = null;
                if (look.HasPropertyBlock()) look.GetPropertyBlock(had = new MaterialPropertyBlock());
                guest.Before[look] = (look.lightProbeUsage, had);
            }
            block.CopySHCoefficientArraysFrom(around);
            look.lightProbeUsage = LightProbeUsage.CustomProvided;
            look.SetPropertyBlock(block);
        }
    }

    private static void Release(Guest guest)
    {
        foreach (var kept in guest.Before)
        {
            if (kept.Key == null) continue;
            kept.Key.lightProbeUsage = kept.Value.Usage;
            kept.Key.SetPropertyBlock(kept.Value.Block);
        }
        guest.Before.Clear();
        guest.Below = false;
    }

    private void Cut(Transform painted)
    {
        foreach (Renderer look in painted.GetComponentsInChildren<Renderer>(true))
            foreach (Material paint in look.sharedMaterials)
                if (tiles == null && paint != null && paint.HasProperty(Surfaces) && paint.GetTexture(Surfaces) is Texture2D sheet) tiles = Cut(sheet);
        if (tiles == null) ModLog.WarnOnce("ClauseNineLight", "the map's bundle has no sheet of surfaces");
        else Shader.SetGlobalTexture(Tiles, tiles);
    }

    // The bundle keeps the tiles on one sheet, which packs far smaller; a tile repeats only as a texture of its own.
    private static Texture2DArray Cut(Texture2D sheet)
    {
        int side = sheet.width / Across;
        var cut = new Texture2DArray(side, side, Across * Across, sheet.graphicsFormat, TextureCreationFlags.MipChain, Sizes)
            { name = "ClauseNineSurfaces", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8 };
        for (int tile = 0; tile < cut.depth; tile++)
            for (int size = 0; size < Sizes; size++)
            {
                int n = side >> size;
                Graphics.CopyTexture(sheet, 0, size, tile % Across * n, (Across - 1 - tile / Across) * n, n, n, cut, tile, size, 0, 0);
            }
        return cut;
    }

    private void Shine(ScriptableRenderContext context, List<Camera> cameras)
    {
        float level = Level();
        Shader.SetGlobalVector(Lamps, new Vector4(level, level, level, level * Glare));
        Shader.SetGlobalVectorArray(Zones, burning);
        Shader.SetGlobalVector(Welding, arc);
        Shader.SetGlobalMatrix(ToShip, Frame * transform.worldToLocalMatrix);
        if (platform != null && ramp != null)
            Shader.SetGlobalVector(Open, new Vector4(Mathf.Clamp01(-platform.localPosition.y / LiftWay), Quaternion.Angle(rampShut, ramp.localRotation) / RampTurn));
    }
}
