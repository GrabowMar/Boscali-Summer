using BoscaliSummer.Core.Effects.Fx;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Local to the occupied Nightjar. Leave the game's atlas and the adjacent
// flight display live underneath the temporary video surface.
internal sealed class NightjarTaxiDisplay
{
    private static readonly Vector3 Nose = new Vector3(0f, .10f, 10.32f);
    private static readonly Quaternion Down = Quaternion.Euler(15f, 0f, 0f);
    private readonly FeedCamera video = new FeedCamera("Nightjar taxi", 640, 360, FeedLook.Eo, pointFilter: false)
    {
        FieldOfView = 50f,
        Fps = 24f
    };
    private readonly MeshRenderer face;
    private readonly Material glass;

    internal bool Live { get; private set; }

    internal NightjarTaxiDisplay(MeshRenderer map)
    {
        // Reuse the center glass quad. Its UVs address the upper left
        // three quarters of the stock atlas on both axes.
        var panel = new GameObject("TaxiDisplay") { layer = map.gameObject.layer };
        panel.transform.SetParent(map.transform, false);
        panel.transform.localPosition = Vector3.back * .0008f;
        panel.AddComponent<MeshFilter>().sharedMesh = map.GetComponent<MeshFilter>().sharedMesh;
        face = panel.AddComponent<MeshRenderer>();
        face.enabled = false;
        face.shadowCastingMode = ShadowCastingMode.Off;
        face.receiveShadows = false;
        glass = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Nightjar taxi glass" };
        glass.SetTextureScale("_BaseMap", Vector2.one * (4f / 3f));
        glass.SetTextureOffset("_BaseMap", new Vector2(0f, -1f / 3f));
        glass.SetColor("_BaseColor", Color.black);
        glass.SetFloat("_Cull", (float)CullMode.Off);
        glass.SetFloat("_Smoothness", 0f);
        glass.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
        glass.EnableKeyword("_EMISSION");
        face.sharedMaterial = glass;
    }

    internal void Tick(Transform airframe, float brightness)
    {
        Live = true;
        if (!video.Shoot(airframe.TransformPoint(Nose), airframe.rotation * Down, Time.unscaledTime))
        {
            face.enabled = false;
            return;
        }
        if (!face.enabled)
        {
            glass.mainTexture = video.Texture;
            glass.SetTexture("_EmissionMap", video.Texture);
            face.enabled = true;
        }
        glass.SetColor("_EmissionColor", Color.white * brightness);
    }

    // Parks the surface between taxi runs; rebuilding it costs a GameObject, a material and a render texture each time.
    internal void Idle()
    {
        if (!Live) return;
        Live = false;
        face.enabled = false;
        video.Idle();
    }

    internal void Release()
    {
        if (face != null)
        {
            face.enabled = false;
            Object.Destroy(face.gameObject);
        }
        Object.Destroy(glass);
        video.Release();
    }
}
