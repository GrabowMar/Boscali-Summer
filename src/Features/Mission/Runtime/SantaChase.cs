using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Mission.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

// What climbs out of the sleigh wreck: a flat face, upright and perfectly still, that always looks at the camera and comes
// straight through anything in the way. Far off it is only a pale mark gaining on the jet. Once near, it stops chasing:
// it keeps pace, drifts round until it hangs ahead of the nose whichever way the pilot turns, and leans in ever slower.
internal static class SantaChase
{
    private const float Height = 34f;

    private static GameObject santa; // under the floating origin
    private static Material material;
    private static AudioSource voice;
    private static float started, aspect = 1f;
    private static Vector3 bearing; // unit, from the pilot to the face, while it looms

    internal static bool Active => santa != null;
    internal static bool Looming { get; private set; }
    internal static float Distance { get; private set; }

    // 0 when it starts to loom, 1 when it is as close as it comes.
    internal static float Nearness => !Looming ? 0f
        : 1f - Mathf.InverseLerp(ChristmasRules.StopDistance, ChristmasRules.LoomDistance, Distance);

    internal static void Begin(Vector3 at, float now)
    {
        End();
        santa = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Object.Destroy(santa.GetComponent<Collider>());
        santa.name = "Santa Face";
        if (Datum.origin != null) santa.transform.SetParent(Datum.origin, true);
        santa.transform.position = at;
        Texture2D picture = ChristmasArt.SantaFace();
        material = new Material(Shader.Find("Sprites/Default")) { name = "Christmas Santa", mainTexture = picture, renderQueue = 3100 };
        MeshRenderer face = santa.GetComponent<MeshRenderer>();
        face.sharedMaterial = material;
        face.shadowCastingMode = ShadowCastingMode.Off;
        face.receiveShadows = false;
        aspect = picture != null && picture.height > 0 ? picture.width / (float)picture.height : 1f;
        santa.transform.localScale = new Vector3(Height * aspect, Height, 1f);
        started = now;

        AudioClip clip = SfxClips.Get(ChristmasBoss.CueChase);
        if (clip == null) return;
        voice = santa.AddComponent<AudioSource>();
        voice.clip = clip;
        voice.loop = true;
        voice.spatialBlend = 1f;
        voice.rolloffMode = AudioRolloffMode.Linear;
        voice.minDistance = 120f;
        voice.maxDistance = 3200f;
        voice.dopplerLevel = 0f;
        voice.pitch = .55f; // the frantic carol at half speed is a slow, dragging one
        if (SoundManager.i != null) voice.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
        voice.Play();
    }

    // Moves the face for this frame; true once it is close enough to take the pilot (it keeps leaning in after that).
    internal static bool Step(float now, float dt, Transform target, float targetSpeed, Camera view)
    {
        if (santa == null) return false;
        Transform face = santa.transform;
        Vector3 to = target.position - face.position;
        if (!Looming)
        {
            Distance = to.magnitude;
            if (Distance > .001f)
                face.position += to / Distance * Mathf.Min(Distance, ChristmasRules.SantaSpeed(now - started, targetSpeed) * dt);
            if (Distance <= ChristmasRules.LoomDistance)
            {
                Looming = true;
                bearing = Distance > .001f ? -to / Distance : target.forward;
            }
        }
        else
        {
            Distance = ChristmasRules.Loom(Distance, dt);
            Vector3 ahead = (target.forward + Vector3.up * .06f).normalized;
            bearing = Vector3.RotateTowards(bearing, ahead, ChristmasRules.LoomTurn * Mathf.Deg2Rad * dt, 0f);
            face.position = target.position + bearing * Distance;
        }

        // Upright against the horizon, however the jet rolls.
        if (view != null) face.rotation = Quaternion.LookRotation(face.position - view.transform.position, Vector3.up);
        float near = Nearness;
        // Out of the haze, then full bright: as pale as an overexposed photograph while the day darkens around it.
        material.color = new Color(1f, 1f, 1f, Mathf.Lerp(1f, .45f, Mathf.InverseLerp(LoomFade, ChristmasRules.ChaseStartDistance, Distance)));
        if (voice != null)
        {
            voice.pitch = Mathf.Lerp(.55f, .4f, near);
            voice.volume = 1f - Mathf.SmoothStep(0f, 1f, (near - .6f) / .35f); // it arrives in silence
        }
        return Distance <= ChristmasRules.CatchRadius;
    }

    private const float LoomFade = 900f;

    internal static void End()
    {
        if (santa != null) Object.Destroy(santa);
        if (material != null) Object.Destroy(material);
        santa = null;
        material = null;
        voice = null;
        Looming = false;
        Distance = float.PositiveInfinity;
    }
}
