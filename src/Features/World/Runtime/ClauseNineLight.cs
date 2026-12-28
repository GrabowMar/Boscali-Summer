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
    private static readonly Vector3[] Up = { Vector3.up };
    private static ClauseNineLight active;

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
        RenderSettings.ambientProbe.Evaluate(Up, sky);
        float level = ByDay * sky[0].grayscale + ByNight;
        Shader.SetGlobalVector(Lamps, new Vector4(level, level, level, level * Glare));
        Shader.SetGlobalVectorArray(Zones, burning);
        Shader.SetGlobalVector(Welding, arc);
        Shader.SetGlobalMatrix(ToShip, Frame * transform.worldToLocalMatrix);
        if (platform != null && ramp != null)
            Shader.SetGlobalVector(Open, new Vector4(Mathf.Clamp01(-platform.localPosition.y / LiftWay), Quaternion.Angle(rampShut, ramp.localRotation) / RampTurn));
    }
}
