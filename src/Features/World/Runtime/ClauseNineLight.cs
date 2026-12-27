using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.World.Runtime;

// The light aboard the company's ship is baked (ClauseNine.hlsl in the kit). This says, frame by frame, how much of it there is: her
// lamps follow the game's exposure, and daylight falls in as far as her lift and her stern ramp stand open.
internal sealed class ClauseNineLight : MonoBehaviour
{
    private const int Across = 4, Sizes = 9;            // her sheet of surfaces: tiles side by side, and sizes of each down to 4 texels
    private const float LiftWay = 8.9f, RampTurn = 93f;
    // The camera's exposure follows the sky, so lamps of a fixed strength would vanish by day.
    private const float ByDay = 1.6f, ByNight = .3f, Glare = 2.6f;
    private static readonly int Surfaces = Shader.PropertyToID("_Surfaces"), Tiles = Shader.PropertyToID("_CN9_Tiles"), ToShip = Shader.PropertyToID("_CN9_ToShip"), Lamps = Shader.PropertyToID("_CN9_Lamps"), Open = Shader.PropertyToID("_CN9_Open");
    // From the frame of the rooms to the one she is drawn in: x aft from the stem, y to starboard, z up from the keel.
    private static readonly Matrix4x4 Frame = new Matrix4x4(new Vector4(0f, 1f, 0f, 0f), new Vector4(0f, 0f, 1f, 0f), new Vector4(-1f, 0f, 0f, 0f), new Vector4(103f, 0f, 13.166f, 1f));
    private static readonly Vector3[] Up = { Vector3.up };

    private readonly Color[] sky = new Color[1];
    private Texture2DArray tiles;
    private Transform platform, ramp;
    private Quaternion rampShut;
    private readonly List<GameObject> holdThings = new List<GameObject>(), houseThings = new List<GameObject>();

    internal void Fit(Transform rooms, Transform liftPlatform, Transform sternRamp)
    {
        platform = liftPlatform;
        ramp = sternRamp;
        rampShut = ramp.localRotation;
        foreach (Renderer look in rooms.GetComponentsInChildren<Renderer>())
            foreach (Material paint in look.sharedMaterials)
                if (tiles == null && paint.HasProperty(Surfaces) && paint.GetTexture(Surfaces) is Texture2D sheet) tiles = Cut(sheet);
        if (tiles == null) ModLog.WarnOnce("ClauseNineLight", "the map's bundle has no sheet of surfaces");
        else Shader.SetGlobalTexture(Tiles, tiles);
    }

    // What stands about below and in the house, hundreds of things, is drawn only for somebody who can see it. Those of the open deck always are.
    internal void Hide(Transform props, Transform stock)
    {
        if (stock != null) holdThings.Add(stock.gameObject);
        if (props == null) return;
        foreach (Transform place in props)
            if (place.name == "hangar" || place.name == "garage" || place.name == "shop") holdThings.Add(place.gameObject);
            else if (place.name != "deck") houseThings.Add(place.gameObject);
    }

    private void LateUpdate()
    {
        Camera eye = Camera.main;
        if (eye == null) return;
        Vector3 at = (Frame * transform.worldToLocalMatrix).MultiplyPoint3x4(eye.transform.position);
        bool aboard = at.x > -5f && at.x < 250f && Mathf.Abs(at.y) < 25f;
        bool byTheWell = at.x > 40f && at.x < 95f && at.z < 45f;
        Show(holdThings, aboard && (at.z < 19.4f || at.x > 206f || byTheWell));
        Show(houseThings, at.x > 100f && at.x < 152f && at.y > -8f && at.y < 28f && at.z < 45f);
    }

    private static void Show(List<GameObject> things, bool shown)
    {
        foreach (GameObject thing in things)
            if (thing != null && thing.activeSelf != shown) thing.SetActive(shown);
    }

    private void OnEnable() => RenderPipelineManager.beginContextRendering += Shine;    // after the world has shifted, if it does

    private void OnDisable() => RenderPipelineManager.beginContextRendering -= Shine;

    private void OnDestroy()
    {
        if (tiles != null) Destroy(tiles);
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
        if (platform == null || ramp == null) return;
        RenderSettings.ambientProbe.Evaluate(Up, sky);
        float level = ByDay * sky[0].grayscale + ByNight;
        Shader.SetGlobalVector(Lamps, new Vector4(level, level, level, level * Glare));
        Shader.SetGlobalVector(Open, new Vector4(Mathf.Clamp01(-platform.localPosition.y / LiftWay), Quaternion.Angle(rampShut, ramp.localRotation) / RampTurn));
        Shader.SetGlobalMatrix(ToShip, Frame * transform.worldToLocalMatrix);
    }
}
