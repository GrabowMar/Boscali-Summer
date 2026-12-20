using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Light and flash the Groza's guns don't get from the game. Its eleven coil turrets fire some 800 rounds a second between
// them, so they share one copy of the ship gun's flash instead of carrying one each. Coils burn no powder: the flash is a
// pale spark and there is no smoke.
internal sealed class MegaplaneGunFx : MonoBehaviour
{
    private const float ViewRange = 9000f;
    private static readonly Color Spark = new Color(.8f, .89f, 1f), Blast = new Color(1f, .68f, .38f), Ember = new Color(1f, .4f, .14f);
    // The game's own are 128 and 192 of nearly pure red.
    private static readonly Color SparkGlow = new Color(14f, 15f, 18f), LensGlow = new Color(16f, .7f, .35f), FireGlow = new Color(90f, 30f, 7f);

    private sealed class Barrel
    {
        public Gun Gun;
        public Transform Muzzle;
        public bool Coil;
        public float Seen;
    }

    private sealed class Flash
    {
        public Light Light;
        public float At = float.NegativeInfinity, Seconds, Peak;
    }

    [SerializeField] internal ParticleSystem CoilFlash; // the ship gun's own

    private readonly List<Barrel> barrels = new();
    private readonly Flash[] flashes = new Flash[5];
    private Aircraft aircraft;
    private MegaplaneBellyGun belly;
    private ParticleSystem flash;
    private Light coilLight, burnLight;
    private Laser laser;
    private GameObject burn;
    private int nextFlash, perunShots;

    private void Start()
    {
        aircraft = GetComponent<Aircraft>();
        belly = GetComponent<MegaplaneBellyGun>();
        laser = GetComponentInChildren<Laser>(true);
        if (GameManager.IsHeadless) { enabled = false; return; }
        foreach (Gun gun in GetComponentsInChildren<Gun>(true))
        {
            if ((gun.info == MegaplaneGuns.Coil || gun.info == MegaplaneGuns.Bastion) && gun.muzzles != null && gun.muzzles.Length > 0)
                barrels.Add(new Barrel { Gun = gun, Muzzle = gun.muzzles[0], Coil = gun.info == MegaplaneGuns.Coil });
            if (gun.info != MegaplaneGuns.Bastion && gun.info != MegaplaneGuns.Perun) continue;
            foreach (ParticleSystem effect in gun.muzzleParticles)
                if (effect != null && effect.name == "muzzleFlash") Tint(effect, FireGlow);
        }
        if (CoilFlash != null) flash = Shared(CoilFlash);
        if (laser != null)
            foreach (ParticleSystem glare in laser.muzzleParticles)
            {
                ParticleSystem.MainModule main = glare.main;
                main.startSize = 1.4f; // the lens
                Tint(glare, LensGlow);
            }
        coilLight = Lamp("GrozaCoilLight", Spark, 16f);
        burnLight = Lamp("GrozaBurnLight", Ember, 60f);
        for (int i = 0; i < flashes.Length; i++) flashes[i] = new Flash { Light = Lamp("GrozaRailLight", Blast, 60f) };
    }

    private ParticleSystem Shared(ParticleSystem source)
    {
        ParticleSystem system = Instantiate(source, transform);
        system.transform.localPosition = Vector3.zero;
        system.transform.localRotation = Quaternion.identity;
        ParticleSystem.MainModule main = system.main;
        main.loop = true;
        main.maxParticles = 60;
        main.startSize = MegaplaneRailShot.Scaled(main.startSize, .6f);
        main.simulationSpace = ParticleSystemSimulationSpace.Local; // on the muzzle at any speed
        Tint(system, SparkGlow);
        ParticleSystem.EmissionModule emission = system.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = system.shape;
        shape.enabled = false;
        system.gameObject.SetActive(true);
        system.Play();
        return system;
    }

    // These particles take their colour from the material's glow; their start colour only dims it.
    private static void Tint(ParticleSystem system, Color glow)
    {
        var paint = new MaterialPropertyBlock();
        paint.SetColor(ShaderIds.EmissionColor, glow);
        ParticleSystemRenderer psr = system.GetComponent<ParticleSystemRenderer>();
        if (psr != null) psr.SetPropertyBlock(paint);
    }

    private Light Lamp(string name, Color color, float range)
    {
        var lamp = new GameObject(name).AddComponent<Light>();
        lamp.transform.SetParent(transform, false);
        lamp.type = LightType.Point;
        lamp.color = color;
        lamp.range = range;
        lamp.shadows = LightShadows.None;
        lamp.enabled = false;
        return lamp;
    }

    private void LateUpdate()
    {
        CameraStateManager view = SceneSingleton<CameraStateManager>.i;
        if (view == null || aircraft == null) return;
        Vector3 eye = view.transform.position;
        bool seen = (eye - transform.position).sqrMagnitude < ViewRange * ViewRange;

        Transform lit = null;
        float nearest = float.MaxValue;
        foreach (Barrel barrel in barrels)
        {
            if (barrel.Gun == null) continue;
            float energy = barrel.Gun.recoilEnergy;
            bool fired = energy > barrel.Seen;
            barrel.Seen = energy;
            if (barrel.Coil) barrel.Gun.recoilEnergy = barrel.Seen = 0f; // the coils have no recoil to animate: their count is ours
            if (!fired || !seen) continue;
            if (!barrel.Coil) { Flare(barrel.Muzzle, 1f); continue; }
            Coil(barrel.Muzzle);
            float distance = (barrel.Muzzle.position - eye).sqrMagnitude;
            if (distance < nearest) { nearest = distance; lit = barrel.Muzzle; }
        }
        Shine(coilLight, lit, Random.Range(3f, 7f));
        if (belly != null && belly.enabled && !belly.IsLaser && belly.Shots != perunShots)
        {
            perunShots = belly.Shots;
            if (seen && belly.Weapon is Gun perun && perun.muzzles != null && perun.muzzles.Length > 0 && perun.muzzles[0] != null)
                Flare(perun.muzzles[0], 2.4f);
        }
        Beam(seen);
        foreach (Flash shot in flashes)
        {
            float left = 1f - (Time.time - shot.At) / Mathf.Max(shot.Seconds, .01f);
            shot.Light.enabled = left > 0f;
            if (left > 0f) shot.Light.intensity = shot.Peak * left * left;
        }
    }

    private static void Shine(Light light, Transform at, float intensity)
    {
        light.enabled = at != null;
        if (at == null) return;
        light.transform.position = at.position + at.forward * .6f;
        light.intensity = intensity;
    }

    private void Coil(Transform muzzle)
    {
        if (flash != null)
            flash.Emit(new ParticleSystem.EmitParams
            {
                position = transform.InverseTransformPoint(muzzle.position),
                velocity = transform.InverseTransformDirection(muzzle.forward * Random.Range(20f, 40f)),
            }, 1);
    }

    // The fireball of a rail shot on the hull and the clouds around it.
    private void Flare(Transform muzzle, float size)
    {
        Flash shot = flashes[nextFlash++ % flashes.Length];
        shot.At = Time.time;
        shot.Seconds = .1f + .08f * size;
        shot.Peak = 40f * size;
        shot.Light.range = 55f * size;
        shot.Light.transform.position = muzzle.position + muzzle.forward * (2f * size);
    }

    private void Beam(bool seen)
    {
        if (laser == null) return;
        bool on = seen && laser.beamRenderer != null && laser.beamRenderer.enabled;
        GameObject hit = laser.hitEffectSpawn;
        if (hit != null && hit != burn) Enlarge(burn = hit);
        Shine(burnLight, on && hit != null && laser.hitTransform != null ? hit.transform : null, Random.Range(28f, 36f));
        AudioSource[] sources = laser.sources;
        if (!on || sources == null || sources.Length == 0 || sources[0] == null || sources[0].minDistance > 50f) return;
        foreach (AudioSource source in sources) // the game's laser is a hand-sized one: this is heard from the cockpit and the ground
        {
            source.minDistance = 90f;
            source.maxDistance = 2500f;
        }
    }

    private static void Enlarge(GameObject hit)
    {
        hit.transform.localScale *= 2f;
        foreach (ParticleSystem system in hit.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule main = system.main;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        }
    }
}
