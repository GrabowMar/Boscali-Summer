using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Mission.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

// What climbs out of the sleigh wreck: a flat, screaming face that always turns to the camera and flies straight at the
// pilot through anything in the way, slower than the jet at first and faster in the end.
internal static class SantaChase
{
    private const float Height = 34f;

    // The anchor sits under the floating origin and carries the true position; the face jitters around it.
    private static GameObject anchor, santa;
    private static Material material;
    private static MeshRenderer face;
    private static float started, aspect = 1f;

    internal static bool Active => santa != null;
    internal static float Distance { get; private set; }
    internal static float Elapsed(float now) => now - started;

    internal static void Begin(Vector3 at, float now)
    {
        End();
        anchor = new GameObject("Santa");
        if (Datum.origin != null) anchor.transform.SetParent(Datum.origin, true);
        anchor.transform.position = at;
        santa = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Object.Destroy(santa.GetComponent<Collider>());
        santa.name = "Santa Face";
        santa.transform.SetParent(anchor.transform, false);
        Texture2D picture = ChristmasArt.SantaFace();
        material = new Material(Shader.Find("Sprites/Default")) { name = "Christmas Santa", mainTexture = picture, renderQueue = 3100 };
        face = santa.GetComponent<MeshRenderer>();
        face.sharedMaterial = material;
        face.shadowCastingMode = ShadowCastingMode.Off;
        face.receiveShadows = false;
        aspect = picture != null && picture.height > 0 ? picture.width / (float)picture.height : 1f;
        santa.transform.localScale = new Vector3(Height * aspect, Height, 1f);
        started = now;
        Distance = float.PositiveInfinity;

        AudioClip clip = SfxClips.Get(ChristmasBoss.CueChase);
        if (clip == null) return;
        AudioSource loop = anchor.AddComponent<AudioSource>();
        loop.clip = clip;
        loop.loop = true;
        loop.spatialBlend = 1f;
        loop.rolloffMode = AudioRolloffMode.Linear;
        loop.minDistance = 120f;
        loop.maxDistance = 3200f;
        loop.dopplerLevel = .25f;
        loop.volume = 1f;
        if (SoundManager.i != null) loop.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
        loop.Play();
    }

    // Moves toward the target; true once it is close enough to take the pilot.
    internal static bool Step(float now, float dt, Vector3 target, float targetSpeed, Camera view)
    {
        if (santa == null) return false;
        Vector3 body = anchor.transform.position;
        Vector3 to = target - body;
        float distance = to.magnitude;
        Distance = distance;
        float speed = ChristmasRules.SantaSpeed(now - started, targetSpeed);
        if (distance > .001f) anchor.transform.position = body + to / distance * Mathf.Min(distance, speed * dt);

        float near = 1f - Mathf.Clamp01(distance / 1500f);
        santa.transform.localPosition = Random.insideUnitSphere * (1f + 5f * near);
        if (view != null)
            santa.transform.rotation = Quaternion.LookRotation(santa.transform.position - view.transform.position, view.transform.up);
        float pulse = Height * (1f + .08f * Mathf.Sin(now * 31f) * near);
        santa.transform.localScale = new Vector3(pulse * aspect, pulse, 1f);
        face.enabled = Random.value > .03f + .1f * near;
        return distance <= ChristmasRules.CatchRadius;
    }

    internal static void End()
    {
        if (anchor != null) Object.Destroy(anchor);
        if (material != null) Object.Destroy(material);
        anchor = santa = null;
        material = null;
        face = null;
        Distance = float.PositiveInfinity;
    }
}
