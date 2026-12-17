using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal sealed class MegaplaneFx : MonoBehaviour
{
    private const float BurnPerSecond = .7f, BurnSecondFire = 1.4f;
    // An engine that keeps burning cooks off; the blast wounds whatever hangs near it, so fires spread along the wing.
    private const float CookOffChance = .06f, CookOffChanceHeavy = .2f, BlastRadius = 28f, BlastMin = 14f, BlastMax = 34f;
    private static readonly float[] Stages = { 75f, 50f, 25f };

    private Aircraft aircraft;
    private MegaplaneDamage damage;
    private GameObject fire, smoke, fireball, debris;
    private AudioClip snap;
    private readonly Dictionary<AeroPart, int> stage = new Dictionary<AeroPart, int>();
    private readonly List<KeyValuePair<AeroPart, int>> burnScan = new List<KeyValuePair<AeroPart, int>>();
    private readonly Dictionary<AeroPart, GameObject[]> trails = new Dictionary<AeroPart, GameObject[]>();
    private readonly Dictionary<AeroPart, Vector3> wound = new Dictionary<AeroPart, Vector3>();
    private readonly Dictionary<AeroPart, Vector3[]> skin = new Dictionary<AeroPart, Vector3[]>();
    private readonly Dictionary<AeroPart, Vector3> centre = new Dictionary<AeroPart, Vector3>();
    private readonly List<AeroPart> partList = new List<AeroPart>();
    private readonly HashSet<AeroPart> engines = new HashSet<AeroPart>();
    private readonly List<Vector3> blasts = new List<Vector3>();
    private readonly List<Vector3> dueBlasts = new List<Vector3>();
    private float nextBurn;
    private bool secondaries;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        damage = GetComponent<MegaplaneDamage>();
        foreach (FuelTank t in GetComponentsInChildren<FuelTank>(true))
        {
            if (fire == null) fire = t.fireEffect;
            if (smoke == null) smoke = t.leakEffect;
            if (fireball == null) fireball = t.fireball;
        }
        var surfaceVertices = new List<Vector3>();
        foreach (AeroPart p in GetComponentsInChildren<AeroPart>(true))
        {
            if (debris == null && p.disintegrationEffects is GameObject[] f && f.Length > 0) debris = f[0];
            if (snap == null && p.Joints != null)
                foreach (PartJoint j in p.Joints) if (j != null && j.breakSound != null) { snap = j.breakSound; break; }
            if (p.gameObject == gameObject) continue;
            AeroPart part = p;
            Vector3[] points = Sample(part, surfaceVertices);
            skin[part] = points;
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < points.Length; i++) sum += points[i];
            centre[part] = sum / points.Length;
            partList.Add(part);
            part.onApplyDamage += e => Hurt(part);
            // OnDetach also fires when a part further up breaks; only the piece's own break spawns its effects.
            part.OnDetach += u => { if (part.attachInfo.Broken) Broke(part); };
        }
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("Pod_") || t.name.EndsWith("_Nozzle")) continue;
            AeroPart pod = t.GetComponentInParent<AeroPart>(true);
            if (pod != null && pod.gameObject != gameObject) engines.Add(pod);
        }
    }

    private static Vector3[] Sample(AeroPart part, List<Vector3> surfaceVertices)
    {
        var points = new List<Vector3>();
        foreach (MegaplaneHitbox hitbox in part.GetComponentsInChildren<MegaplaneHitbox>(true))
        {
            if (hitbox.Owner != part || !hitbox.TryGetComponent(out MeshCollider collider)) continue;
            // The convex proxy already contains points from the outer skin. Sampling it avoids
            // copying thousands of render vertices for six smoke and damage locations.
            Mesh shell = collider.sharedMesh;
            if (shell == null || !shell.isReadable || shell.vertexCount == 0 || shell.bounds.size.magnitude < 3f) continue;
            shell.GetVertices(surfaceVertices);
            for (int i = 0; i < 6; i++)
                points.Add(part.transform.InverseTransformPoint(collider.transform.TransformPoint(surfaceVertices[i * (surfaceVertices.Count - 1) / 5])));
        }
        return points.Count > 0 ? points.ToArray() : new[] { Vector3.zero };
    }

    private void Hurt(AeroPart part)
    {
        if (part == null || part.IsDetached() || part.TryGetComponent(out MegaplaneFragment _) ||
            part.TryGetComponent(out MegaplaneForebodyPanel _)) return;
        int had = stage.TryGetValue(part, out int s) ? s : 0, now = 0;

        if (part.hitPoints <= 0f && had < 2 && MegaplaneDamage.Detachable(part))
        {
            return;
        }
        while (now < Stages.Length && part.hitPoints < Stages[now]) now++;
        if (now != had)
        {
            if (!trails.TryGetValue(part, out var trail)) trails[part] = trail = new GameObject[Stages.Length];
            Vector3[] sites = skin[part];
            if (!wound.TryGetValue(part, out Vector3 location)) wound[part] = location = sites[(part.id.Index * 13 + 1) % sites.Length];
            Vector3 hit = part.transform.TransformPoint(location);
            for (int i = had; i < now; i++) trail[i] = Spawn(i == 0 ? smoke : fire, part, i == 0 ? .80f : i == 1 ? .80f : .55f, hit);
            for (int i = now; i < had; i++)
                if (trail[i] != null) Destroy(trail[i]);
            if (now == 0) { stage.Remove(part); trails.Remove(part); wound.Remove(part); }
            else stage[part] = now;
            if (now > had && !damage.Restoring) Spawn(debris, part, .65f, hit);
        }
    }

    private void Broke(AeroPart part)
    {
        if (damage.Restoring) return;
        Vector3 root = Centre(part);
        if (part.TryGetComponent(out MegaplaneFragment _) || part.TryGetComponent(out MegaplaneForebodyPanel _))
        {
            // A skin or fairing ripping away: a puff of debris and a short wisp, no fireball.
            Spawn(debris, part, .45f, root);
            Expire(Spawn(smoke, part, .35f, root), 6f);
            Snap(part);
            return;
        }
        // Critical sections only ever detach on the dying path; the replicated disabled flag can arrive after this RPC.
        bool deathBlow = MegaplaneDamage.Critical.Contains(part.name);
        bool engine = engines.Contains(part), burning = stage.TryGetValue(part, out int s) && s >= 2;
        if (burning || deathBlow || engine) Spawn(fireball, part, engine ? 1.7f : deathBlow ? 1.4f : .90f, root);
        Spawn(debris, part, .85f, root);
        // The torn-off piece trails smoke, or flames if it carried fuel; a burning piece already has its stage fire.
        if (!burning) Expire(Spawn(engine ? fire : smoke, part, .75f, root), 30f);
        // The stump left on the hull trails what the piece carried, like a native damaged section: fire where it
        // burned or held engines, smoke otherwise, so a crippled Groza is readable from far off.
        AeroPart stump = damage.Mount(part);
        if (stump != null && !damage.Gone(stump) && !deathBlow)
            Expire(Spawn(burning || engine ? fire : smoke, stump, engine ? 1.1f : .85f, part.transform.position), 45f);
        if (trails.TryGetValue(part, out GameObject[] trail)) Expire(trail[0], 15f);
        Snap(part);
        if (engine || deathBlow) aircraft.ShakeAircraft(deathBlow ? .8f : .5f, .2f);
        if (engine) StartCoroutine(Impact(part));
        if (deathBlow && !secondaries && NearGround(root)) { secondaries = true; StartCoroutine(Secondaries()); }
        stage.Remove(part);
        trails.Remove(part);
        wound.Remove(part);
    }

    // Same recipe as AeroPart.Part_OnTensorBreak; BreakPart skips the joint break, so the Groza never played it.
    private void Snap(AeroPart part)
    {
        if (snap == null || Application.isBatchMode || aircraft.displayDetail < 1f) return;
        AudioSource audio = part.gameObject.AddComponent<AudioSource>();
        audio.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
        audio.bypassListenerEffects = true;
        audio.clip = snap;
        audio.pitch = UnityEngine.Random.Range(.6f, 1.1f);
        audio.spatialBlend = 1f;
        audio.spread = 5f;
        audio.minDistance = 5f;
        audio.maxDistance = 1500f;
        audio.volume = .8f;
        audio.Play();
        Destroy(audio, 3f);
    }

    // A falling pod still carries fuel: it goes up again where it lands.
    private System.Collections.IEnumerator Impact(AeroPart pod)
    {
        float start = Centre(pod).y;
        for (float t = 0f; t < 60f; t += .2f)
        {
            yield return new WaitForSeconds(.2f);
            if (pod == null) yield break;
            Vector3 at = Centre(pod);
            if (at.y > start - 20f) continue; // armed only once it has actually fallen, not at the detach fireball
            if (at.y < Datum.LocalSeaY + 2f) yield break;
            if (Physics.Raycast(at, Vector3.down, 14f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            {
                Spawn(fireball, pod, UnityEngine.Random.Range(1.4f, 1.9f), at);
                yield break;
            }
        }
    }

    // Server: queued where the break is decided, because a dedicated server never runs the detach callback.
    // Aircraft-local, so a floating-origin shift before the next Update cannot move it.
    internal void Breaking(AeroPart part)
    {
        if (engines.Contains(part)) blasts.Add(transform.InverseTransformPoint(Centre(part)));
    }

    private Vector3 Centre(AeroPart part) => part.transform.TransformPoint(centre.TryGetValue(part, out Vector3 c) ? c : Vector3.zero);

    // The keel sits ~12 m below a hull section's centre: 30 m means the hull is on the ground, not just low.
    internal static bool NearGround(Vector3 at) =>
        at.y - Datum.LocalSeaY < 30f || Physics.Raycast(at, Vector3.down, 30f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);

    // Damage smoke has no DamageParticles, so nothing else ends it once its piece is gone; stop emitting first so the
    // column already in the air drifts away instead of vanishing.
    private void Expire(GameObject fx, float after)
    {
        if (fx != null && fx.GetComponent<DamageParticles>() == null) StartCoroutine(Fade(fx, after));
    }

    private static System.Collections.IEnumerator Fade(GameObject fx, float after)
    {
        yield return new WaitForSeconds(after);
        if (fx == null) yield break;
        foreach (ParticleSystem ps in fx.GetComponentsInChildren<ParticleSystem>(true)) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        Destroy(fx, 10f);
    }

    // The hull hitting the ground sets off the engines still on it, one after another.
    private System.Collections.IEnumerator Secondaries()
    {
        var order = new List<AeroPart>(engines);
        for (int i = order.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            AeroPart tmp = order[i]; order[i] = order[j]; order[j] = tmp;
        }
        for (int i = 0; i < order.Count; i++)
        {
            AeroPart pod = order[i];
            yield return new WaitForSeconds(UnityEngine.Random.Range(.12f, .45f));
            if (pod != null && !pod.IsDetached()) Spawn(fireball, pod, UnityEngine.Random.Range(1.3f, 1.9f), Centre(pod));
        }
    }

    // Server only, outside the detach callback so the damage it deals cannot re-enter BreakPart.
    private void Blast(Vector3 at)
    {
        for (int i = 0; i < partList.Count; i++)
        {
            AeroPart part = partList[i];
            // The blast wounds and sets fires but never destroys a section by itself (a wing root would drop the
            // whole wing); the fire it starts finishes the job, which gives the crew time to see it coming.
            if (damage.Gone(part) || MegaplaneDamage.Critical.Contains(part.name) || part.hitPoints <= 5f ||
                (Centre(part) - at).sqrMagnitude > BlastRadius * BlastRadius) continue;
            part.TakeDamage(0f, 0f, 0f, 0f, Mathf.Min(UnityEngine.Random.Range(BlastMin, BlastMax), part.hitPoints - 5f), PersistentID.None);
            damage.AfterHit(part);
        }
    }

    internal void PlantBreach(AeroPart support, Vector3 position)
    {
        if (support == null || position.y < Datum.LocalSeaY) return;
        Spawn(fireball, support, 1.4f, position);
        GameObject plume = Spawn(smoke, support, 1.65f, position);
        if (plume != null)
        {
            plume.name = "BS_Fx_ReactorVent";
            foreach (var ps in plume.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = ps.main;
                main.startColor = new Color(.78f, .81f, .80f, .65f);
            }
            Destroy(plume, 7f);
        }
        var lamp = new GameObject("BS_Fx_ReactorFlash");
        lamp.transform.SetParent(support.transform);
        lamp.transform.position = position;
        var light = lamp.AddComponent<Light>();
        light.color = new Color(1f, .82f, .62f);
        light.range = 24f;
        light.intensity = 5f;
        Destroy(lamp, .20f);
    }

    private GameObject Spawn(GameObject prefab, AeroPart part, float size, Vector3? at = null)
    {
        if (prefab == null || part == null || part.transform.position.y < Datum.LocalSeaY) return null;
        Vector3[] points = skin.TryGetValue(part, out Vector3[] p) ? p : new[] { Vector3.zero };
        GameObject fx = Instantiate(prefab, part.transform);
        fx.name = "BS_Fx_" + prefab.name;
        fx.transform.position = at ?? part.transform.TransformPoint(points[UnityEngine.Random.Range(0, points.Length)]);
        foreach (ParticleSystem ps in fx.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule main = ps.main;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            if (prefab == fire && ps.name.IndexOf("smoke", System.StringComparison.OrdinalIgnoreCase) < 0)
            {
                main.simulationSpace = ParticleSystemSimulationSpace.Custom;
                main.customSimulationSpace = part.transform;
                main.startSizeMultiplier *= .78f;
            }
        }
        foreach (Light lamp in fx.GetComponentsInChildren<Light>(true)) lamp.range = Mathf.Min(lamp.range, 9f);
        fx.transform.localScale = Vector3.one * size / Mathf.Max(part.transform.lossyScale.x, .01f);
        if (fx.TryGetComponent(out DamageParticles dp))
        {
            dp.fireDamage = 0f;
            part.AddHostedParticles(dp);
        }
        // Damage smoke lives as long as its part; a timed Destroy would wipe the column it already left behind.
        else if (prefab != smoke) Destroy(fx, 20f);
        return fx;
    }

    private void Update()
    {
        if (blasts.Count > 0)
        {
            dueBlasts.Clear();
            dueBlasts.AddRange(blasts);
            blasts.Clear();
            for (int i = 0; i < dueBlasts.Count; i++) Blast(transform.TransformPoint(dueBlasts[i]));
        }
        if (Time.time < nextBurn || stage.Count == 0) return;
        nextBurn = Time.time + 1f;
        burnScan.Clear();
        burnScan.AddRange(stage);
        foreach (KeyValuePair<AeroPart, int> s in burnScan)
        {
            AeroPart part = s.Key;
            if (damage.Gone(part)) continue;
            if (part.hitPoints >= Stages[s.Value - 1]) { Hurt(part); continue; }

            if (!aircraft.IsServer || s.Value < 2 || !MegaplaneDamage.Detachable(part) || MegaplaneDamage.Critical.Contains(part.name)) continue;
            if (engines.Contains(part) && UnityEngine.Random.value < (s.Value >= 3 ? CookOffChanceHeavy : CookOffChance))
            {
                damage.Break(part);
                continue;
            }
            part.TakeDamage(0f, 0f, 0f, 0f, s.Value >= 3 ? BurnSecondFire : BurnPerSecond, PersistentID.None);
            damage.AfterHit(part);
        }
    }
}

internal sealed class MegaplaneLights : MonoBehaviour
{
    private const float StrobePeriod = 1.4f, BeaconPeriod = .9f;
    private static readonly int Emission = ShaderIds.EmissionColor;
    private static readonly int BaseColor = ShaderIds.BaseColor;
    private static readonly int ColorId = ShaderIds.Color;

    private enum Pattern { Steady, Strobe, Beacon }

    private sealed class Lamp
    {
        internal Renderer Fixture;
        internal AeroPart Owner;
        internal Pattern Rhythm;
        internal int Slot;
        internal MaterialPropertyBlock Unlit;
        internal bool Lit = true;
    }

    private Aircraft aircraft;
    private MegaplaneReactor reactor;
    private readonly List<Lamp> lamps = new List<Lamp>();

    internal static bool IsFixture(string name) => name.StartsWith("Det_lights_", StringComparison.Ordinal) ||
        name.StartsWith("TipLamp_", StringComparison.Ordinal);

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        reactor = GetComponent<MegaplaneReactor>();
        foreach (MeshRenderer fixture in GetComponentsInChildren<MeshRenderer>(true))
        {
            string name = fixture.name;
            if (!IsFixture(name)) continue;
            Pattern rhythm = name.EndsWith("_strobe", StringComparison.Ordinal) ? Pattern.Strobe :
                name.EndsWith("_beacon", StringComparison.Ordinal) ? Pattern.Beacon : Pattern.Steady;
            AeroPart owner = fixture.GetComponentInParent<AeroPart>(true);
            Material[] materials = fixture.sharedMaterials;
            for (int slot = 0; slot < materials.Length; slot++)
            {
                Material material = materials[slot];
                if (material == null || !material.IsKeywordEnabled("_EMISSION")) continue;
                var unlit = new MaterialPropertyBlock();
                unlit.SetColor(Emission, Color.black);

                int baseId = material.HasProperty(BaseColor) ? BaseColor : ColorId;
                if (material.HasProperty(baseId))
                {
                    Color tint = material.GetColor(baseId);
                    Color dim = tint * .18f;
                    dim.a = tint.a;
                    unlit.SetColor(baseId, dim);
                }
                lamps.Add(new Lamp { Fixture = fixture, Owner = owner, Slot = slot, Rhythm = rhythm, Unlit = unlit });
            }
        }
    }

    private void Update()
    {
        bool power = aircraft != null && !aircraft.disabled && (reactor == null || reactor.AvailablePower > 0f);
        float now = Time.time;
        float phase = now % StrobePeriod;
        bool strobe = phase < .06f || phase >= .15f && phase < .21f;
        bool beacon = (now + BeaconPeriod / 3f) % BeaconPeriod < .12f;
        foreach (Lamp lamp in lamps)
        {
            bool attached = lamp.Owner != null && !lamp.Owner.IsDetached();
            Set(lamp, power && attached && (lamp.Rhythm == Pattern.Steady ||
                (lamp.Rhythm == Pattern.Strobe ? strobe : beacon)));
        }
    }

    private void OnDisable()
    {
        foreach (Lamp lamp in lamps) Set(lamp, false);
    }

    private static void Set(Lamp lamp, bool on)
    {
        if (lamp.Lit == on || lamp.Fixture == null) return;
        lamp.Lit = on;
        lamp.Fixture.SetPropertyBlock(on ? null : lamp.Unlit, lamp.Slot);
    }
}

[DefaultExecutionOrder(1000)]
internal sealed class MegaplaneCabinLights : MonoBehaviour
{
    private static readonly int Emission = ShaderIds.EmissionColor;
    [SerializeField] private Aircraft carrier;
    [SerializeField] private AeroPart bridge;
    [SerializeField] private Light[] lamps;
    [SerializeField] private MeshRenderer liner;
    [SerializeField] private MeshRenderer cargoFloor;
    [SerializeField] private int lensSlot = -1;
    private MaterialPropertyBlock lensBlock;
    private MegaplaneReactor plant;
    private bool lit;
    private float nextCheck;

    internal static void InstallHold(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        if (GameManager.IsHeadless || !nodes.TryGetValue("Hold_Floor", out Transform floor) ||
            !floor.TryGetComponent(out MeshRenderer deck)) return;
        var fixtures = new List<Light>(4);
        foreach (var node in nodes)
        {
            if (!node.Key.StartsWith("Detail_Bay_WorkLight_", System.StringComparison.Ordinal)) continue;
            fixtures.Add(MakeLamp(node.Value, Vector3.down, new Color(1f, .87f, .73f), 2f, 13f, 120f, 80f));
        }
        if (fixtures.Count == 0) return;
        var hold = floor.gameObject.AddComponent<MegaplaneCabinLights>();
        hold.carrier = aircraft;
        hold.bridge = floor.GetComponentInParent<AeroPart>(true);
        hold.cargoFloor = deck;
        hold.lamps = fixtures.ToArray();
    }

    internal static void Install(Aircraft aircraft, AeroPart section, Dictionary<string, Transform> nodes)
    {
        if (GameManager.IsHeadless ||
            !nodes.TryGetValue("FlightDeck_LampForward", out Transform front) ||
            !nodes.TryGetValue("FlightDeck_LampMid", out Transform mid) ||
            !nodes.TryGetValue("FlightDeck_LampAft", out Transform aft)) return;

        var cabin = mid.gameObject.AddComponent<MegaplaneCabinLights>();
        cabin.carrier = aircraft;
        cabin.bridge = section;
        if (nodes.TryGetValue("FlightDeck_CabinLiner", out Transform shell) &&
            shell.TryGetComponent(out cabin.liner))
            cabin.lensSlot = System.Array.FindIndex(cabin.liner.sharedMaterials, m => m.name == "BS_Megaplane_CrewDome_Emit");
        var fixtures = new List<Light>(8)
        {
            // Instrument flood: thrown forward-down (45 deg) from behind the seats onto the panel faces and glareshield
            // 1.7-2.5 m ahead (33-40 deg below the lamp, inside the inner cone). The 72 deg cone tops out ~9 deg below
            // horizontal so it stops short of the windscreen (~8 deg below); the mid lamp covers the floor.
            MakeLamp(front, new Vector3(0f, -1.4f, 1.4f), new Color(1f, .89f, .76f), 4.2f, 5.6f, 72f, 52f),
            MakeLamp(mid, Vector3.down, new Color(1f, .86f, .68f), 3.75f, 5.1f, 140f, 112f),
            MakeLamp(aft, Vector3.down, new Color(1f, .81f, .60f), 3.65f, 5.1f, 140f, 112f)
        };
        // Panel flood behind the overhead: a warm fill down the main panel, pedestal and side consoles (~1.3 m
        // away). The backlit legends and displays carry the night picture; brighter, it washes the deck out.
        if (nodes.TryGetValue("FlightDeck_LampPanel", out Transform flood))
        {
            fixtures.Add(MakeLamp(flood, new Vector3(0f, -1.1f, .52f), new Color(1f, .8f, .6f), .95f, 2.6f, 100f, 70f));
            // Soft upward/forward cockpit bounce fill so the overhead console, sunvisors, and brow pad hold tonal
            // modeling in daylight instead of crushing to black, without washing out the lower panel at night.
            Transform bounce = new GameObject("Cabin brow bounce").transform;
            bounce.SetParent(flood, false);
            bounce.localPosition = new Vector3(0f, -.55f, -.15f);
            fixtures.Add(MakeLamp(bounce, new Vector3(0f, 1.0f, 1.35f), new Color(.86f, .91f, 1f), 1.1f, 3.6f, 148f, 105f));
        }
        foreach (string role in new[] { "Nav", "Comms", "Engineering", "Cargo" })
        {
            if (!nodes.TryGetValue("FlightDeck_TaskLamp_" + role, out Transform lens)) continue;
            float side = role == "Nav" || role == "Engineering" ? -1f : 1f;

            fixtures.Add(MakeLamp(lens, new Vector3(.42f * side, -1f, .16f),
                new Color(.91f, .96f, 1f), 5f, 3.7f, 125f, 90f));
        }
        cabin.lamps = fixtures.ToArray();
    }

    private static Light MakeLamp(Transform lens, Vector3 direction, Color tint, float intensity,
        float range, float outerAngle, float innerAngle)
    {
        var lamp = new GameObject("Cabin downlight").AddComponent<Light>();
        lamp.transform.SetParent(lens, false);
        lamp.transform.localRotation = Quaternion.FromToRotation(Vector3.forward, direction);
        lamp.type = LightType.Spot;
        lamp.spotAngle = outerAngle;
        lamp.innerSpotAngle = innerAngle;
        lamp.range = range;
        lamp.color = tint;
        lamp.intensity = intensity;
        lamp.shadows = LightShadows.None;
        lamp.enabled = false;
        return lamp;
    }

    private void Start()
    {
        plant = carrier.GetComponent<MegaplaneReactor>();
        if (lensSlot < 0) return;
        lensBlock = new MaterialPropertyBlock();
        SetLens(false);
    }

    private void LateUpdate()
    {
        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + .15f;
        var view = SceneSingleton<CameraStateManager>.i;
        bool powered = carrier != null && !carrier.disabled && bridge != null && !bridge.IsDetached() &&
                       (plant == null || plant.AvailablePower > .04f);
        if (!powered || view == null || view.mainCamera == null) { SetLit(false); return; }

        Vector3 cameraPosition = view.mainCamera.transform.position;
        if (cargoFloor != null)
        {
            SetLit(cargoFloor.isVisible && cargoFloor.bounds.SqrDistance(cameraPosition) < 25f * 25f);
            return;
        }
        Vector3 eye = transform.InverseTransformPoint(cameraPosition);
        SetLit(Mathf.Abs(eye.x) < 4.6f && eye.y > -2.95f && eye.y < .65f && eye.z > -4.8f && eye.z < 6.9f);
    }

    private void SetLit(bool value)
    {
        if (lit == value) return;
        lit = value;
        foreach (Light lamp in lamps)
            if (lamp != null) lamp.enabled = value;
        SetLens(value);
    }

    private void SetLens(bool on)
    {
        if (liner == null || lensBlock == null) return;
        liner.GetPropertyBlock(lensBlock, lensSlot);
        lensBlock.SetColor(Emission, on ? new Color(.42f, .40f, .34f) : Color.black);
        liner.SetPropertyBlock(lensBlock, lensSlot);
    }

    private void OnDisable() => SetLit(false);
}

internal sealed class MegaplaneFans : MonoBehaviour
{
    private const float BigRate = 420f, SmallRate = 640f, Idle = .22f, SpoolUp = .12f, SpoolDown = .08f;
    private static readonly int BaseColorId = ShaderIds.BaseColor;
    private static readonly int EmissionColorId = ShaderIds.EmissionColor;
    private static readonly Color GlowTint = new Color(1f, .42f, .12f, 1f);
    private Aircraft aircraft;
    private MegaplaneReactor reactor;
    private Transform[] fans;
    private Quaternion[] rest, blurRest;
    private AeroPart[] engines;
    private Renderer[] blurRenderers, glowRenderers;
    private MaterialPropertyBlock propBlock;
    private float[] rate, angle, rotorSpeed;

    internal float Spool { get; private set; }
    internal int Count => fans?.Length ?? 0;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        reactor = GetComponent<MegaplaneReactor>();
        var fanList = new List<Transform>(8);
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
            if (t.name.StartsWith("Fan_Pod_")) fanList.Add(t);
        fans = fanList.ToArray();
        engines = new AeroPart[fans.Length];
        rest = new Quaternion[fans.Length];
        rate = new float[fans.Length];
        for (int i = 0; i < fans.Length; i++)
        {
            Transform t = fans[i];
            engines[i] = t.GetComponentInParent<AeroPart>(true);
            rest[i] = t.localRotation;
            rate[i] = t.name.EndsWith("1") || t.name.EndsWith("2") ? BigRate : SmallRate;
        }
        angle = new float[fans.Length];
        rotorSpeed = new float[fans.Length];
        propBlock = new MaterialPropertyBlock();

        var allRenderers = GetComponentsInChildren<Renderer>(true);
        blurRenderers = new Renderer[fans.Length];
        blurRest = new Quaternion[fans.Length];
        glowRenderers = new Renderer[fans.Length];
        for (int i = 0; i < fans.Length; i++)
        {
            string key = fans[i].name.Substring("Fan_Pod_".Length);
            string blurName = "Detail_FanBlur_Pod_" + key;
            string glowName = "Detail_NozzleGlow_Pod_" + key;
            for (int r = 0; r < allRenderers.Length; r++)
            {
                Renderer cand = allRenderers[r];
                if (cand == null) continue;
                if (blurRenderers[i] == null && cand.name == blurName)
                {
                    blurRenderers[i] = cand;
                    blurRest[i] = cand.transform.localRotation;
                    cand.enabled = false;
                }
                else if (glowRenderers[i] == null && cand.name == glowName)
                {
                    glowRenderers[i] = cand;
                    cand.enabled = false;
                }
            }
        }
    }

    private void Update()
    {
        if (aircraft == null || fans.Length == 0) return;
        float throttle = aircraft.disabled ? 0f : Mathf.Lerp(Idle, 1f, Mathf.Clamp01(aircraft.GetInputs().throttle));
        if (reactor != null) throttle *= reactor.AvailablePower;
        float sum = 0f;
        for (int i = 0; i < fans.Length; i++)
        {
            Transform f = fans[i];
            if (f == null) continue;
            float target = f.IsChildOf(transform) ? throttle * MegaplaneFlight.PodHealth(engines[i]) : 0f;
            float change = target > rotorSpeed[i] ? SpoolUp : f.IsChildOf(transform) ? SpoolDown : .6f; // a torn-off fan stops fast
            rotorSpeed[i] = Mathf.MoveTowards(rotorSpeed[i], target, change * Time.deltaTime);
            angle[i] = Mathf.Repeat(angle[i] + rate[i] * rotorSpeed[i] * Time.deltaTime, 360f);

            f.localRotation = rest[i] * Quaternion.AngleAxis(angle[i], Vector3.forward);

            Renderer blur = blurRenderers[i];
            if (blur != null)
            {
                float alpha = Mathf.Clamp01((rotorSpeed[i] - .14f) / .55f) * .65f;
                bool show = alpha > .01f;
                if (blur.enabled != show) blur.enabled = show;
                if (show)
                {
                    blur.transform.localRotation = blurRest[i] * Quaternion.AngleAxis(angle[i] * .35f, Vector3.forward);
                    propBlock.Clear();
                    propBlock.SetColor(BaseColorId, new Color(1f, 1f, 1f, alpha));
                    blur.SetPropertyBlock(propBlock);
                }
            }

            Renderer glow = glowRenderers[i];
            if (glow != null)
            {
                float heat = Mathf.Clamp01((rotorSpeed[i] - .24f) / .70f);
                float intensity = heat * heat * 3.0f;
                bool show = intensity > .01f;
                if (glow.enabled != show) glow.enabled = show;
                if (show)
                {
                    propBlock.Clear();
                    propBlock.SetColor(EmissionColorId, GlowTint * intensity);
                    glow.SetPropertyBlock(propBlock);
                }
            }
        }
        Spool = sum / fans.Length;
    }
}

internal sealed class MegaplaneNoseFan : MonoBehaviour
{
    [SerializeField] private AeroPart owner;
    [SerializeField] private Transform innerLid, outerLid, rotor;
    [SerializeField] private float side;
    private Quaternion innerRest, outerRest, rotorRest;
    private float opening, spool, angle;

    internal AeroPart Owner => owner;
    internal float Power { get; private set; }
    internal float LidAngle => innerLid == null ? 0f : Quaternion.Angle(innerRest, innerLid.localRotation);

    internal void Bind(Dictionary<string, Transform> nodes, string suffix)
    {
        owner = GetComponentInParent<AeroPart>(true);
        innerLid = nodes["Detail_AssistLidInner_" + suffix];
        outerLid = nodes["Detail_AssistLidOuter_" + suffix];
        rotor = nodes["Detail_AssistFan_" + suffix];
        side = suffix == "L" ? -1f : 1f;
    }

    private void Awake()
    {
        innerRest = innerLid.localRotation;
        outerRest = outerLid.localRotation;
        rotorRest = rotor.localRotation;
    }

    internal void Step(float demand, float dt)
    {
        bool mounted = owner != null && !owner.IsDetached();
        float health = mounted ? Mathf.Clamp01(owner.hitPoints * .01f) : 0f;
        float target = demand * health;

        float lidTarget = Mathf.Clamp01(3f * Mathf.Max(target, spool));
        opening = Mathf.MoveTowards(opening, lidTarget, dt / 2f);
        spool = Mathf.MoveTowards(spool, Mathf.Min(target, opening), dt / 3f);
        float degrees = 68f * side * opening;
        innerLid.localRotation = innerRest * Quaternion.AngleAxis(degrees, Vector3.forward);
        outerLid.localRotation = outerRest * Quaternion.AngleAxis(-degrees, Vector3.forward);
        angle = Mathf.Repeat(angle + side * 510f * spool * dt, 360f);
        rotor.localRotation = rotorRest * Quaternion.AngleAxis(angle, Vector3.up);
        Power = Mathf.Min(spool, health);
    }
}

/// <summary>
/// Installs basegame <c>Shader Graphs/glass</c> exterior glazing and flipped-normal
/// <c>Shader Graphs/canopy_int5</c> interior canopy glass cloned from the Darkreach donor.
/// </summary>
internal static class MegaplaneGlazing
{
    private static readonly int SmoothnessId = ShaderIds.Smoothness;
    private static readonly int GrimeId = Shader.PropertyToID("_Grime_Intensity");
    private static readonly int ScratchesId = Shader.PropertyToID("_Scratches_Intensity");
    private static readonly int CrackedId = Shader.PropertyToID("_Cracked_Amount");

    internal static void Install(Aircraft aircraft, GameObject donorPrefab, Dictionary<string, Transform> nodes)
    {
        if (aircraft == null || donorPrefab == null || nodes == null) return;

        FindDonorShaders(donorPrefab, out Material donorExt, out Material donorInt);
        if (donorExt == null) return;

        var extGlass = new Material(donorExt)
        {
            name = "GrozaGlass_Ext",
            hideFlags = HideFlags.HideAndDontSave
        };

        if (nodes.TryGetValue("Glass_Canopy", out Transform canopy) && canopy != null &&
            canopy.TryGetComponent(out MeshRenderer canopyRenderer))
        {
            Material[] mats = canopyRenderer.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = extGlass;
            canopyRenderer.sharedMaterials = mats;
            aircraft.exteriorRenderers = new Renderer[] { canopyRenderer };

            Renderer interior = null;
            if (donorInt != null && canopy.TryGetComponent(out MeshFilter canopyFilter) && canopyFilter.sharedMesh != null)
            {
                interior = CreateInteriorCanopy(canopy, canopyFilter.sharedMesh, donorInt);
                if (interior != null)
                {
                    var cockpit = new List<Renderer>(aircraft.cockpitRenderers ?? Array.Empty<Renderer>()) { interior };
                    aircraft.cockpitRenderers = cockpit.ToArray();
                }
            }

            if (!GameManager.IsHeadless)
            {
                MeshRenderer hullNear = null;
                if (nodes.TryGetValue("Fuselage_Cockpit", out Transform hull) && hull != null)
                    hull.TryGetComponent(out hullNear);
                nodes.TryGetValue("BridgeCrown", out Transform crown);
                MegaplaneCockpitViewSync.Attach(canopy.gameObject, aircraft, canopyRenderer, interior, hullNear, crown);
            }
        }

        // Apply exterior glass to fuselage cabin portholes & hatch windows.
        foreach (KeyValuePair<string, Transform> pair in nodes)
        {
            if (!pair.Key.StartsWith("Detail_CrewAccess_", StringComparison.Ordinal) || pair.Value == null) continue;
            if (!pair.Value.TryGetComponent(out MeshRenderer accRenderer)) continue;
            Material[] accMats = accRenderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < accMats.Length; i++)
            {
                if (accMats[i] != null && accMats[i].name.StartsWith("BS_Megaplane_Window", StringComparison.Ordinal))
                {
                    accMats[i] = extGlass;
                    changed = true;
                }
            }
            if (changed) accRenderer.sharedMaterials = accMats;
        }
    }

    private static Renderer CreateInteriorCanopy(Transform canopy, Mesh extMesh, Material donorInt)
    {
        var intMat = new Material(donorInt)
        {
            name = "GrozaCanopy_Int",
            hideFlags = HideFlags.HideAndDontSave
        };
        if (intMat.HasProperty(SmoothnessId)) intMat.SetFloat(SmoothnessId, 0.92f);
        if (intMat.HasProperty(GrimeId)) intMat.SetFloat(GrimeId, 0.08f);
        if (intMat.HasProperty(ScratchesId)) intMat.SetFloat(ScratchesId, 0.06f);
        if (intMat.HasProperty(CrackedId)) intMat.SetFloat(CrackedId, 0f);

        Mesh intMesh = BuildInvertedMesh(extMesh);
        var go = new GameObject("GrozaCanopy_Int") { layer = canopy.gameObject.layer };
        go.transform.SetParent(canopy, false);
        go.AddComponent<MeshFilter>().sharedMesh = intMesh;
        MeshRenderer r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = intMat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.enabled = false;
        return r;
    }

    private static Mesh BuildInvertedMesh(Mesh src)
    {
        Vector3[] verts = src.vertices;
        Vector3[] normals = src.normals;
        var shifted = new Vector3[verts.Length];
        var flippedNormals = new Vector3[normals.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            Vector3 n = i < normals.Length && normals[i].sqrMagnitude > 1e-6f ? normals[i].normalized : Vector3.up;
            shifted[i] = verts[i] - n * 0.008f;
            if (i < flippedNormals.Length) flippedNormals[i] = -n;
        }

        var mesh = new Mesh
        {
            name = src.name + "_Int",
            indexFormat = src.indexFormat,
            vertices = shifted,
            normals = flippedNormals,
            uv = src.uv,
            subMeshCount = src.subMeshCount
        };
        for (int s = 0; s < src.subMeshCount; s++)
        {
            int[] tris = src.GetTriangles(s);
            for (int i = 0; i < tris.Length; i += 3)
            {
                int tmp = tris[i + 1];
                tris[i + 1] = tris[i + 2];
                tris[i + 2] = tmp;
            }
            mesh.SetTriangles(tris, s, false);
        }
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void FindDonorShaders(GameObject donorPrefab, out Material extMat, out Material intMat)
    {
        extMat = null;
        intMat = null;
        foreach (Renderer r in donorPrefab.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            foreach (Material m in r.sharedMaterials)
            {
                if (m == null || m.shader == null) continue;
                string sname = m.shader.name;
                if (extMat == null && sname == "Shader Graphs/glass") extMat = m;
                else if (intMat == null && sname == "Shader Graphs/canopy_int5") intMat = m;
                if (extMat != null && intMat != null) return;
            }
        }
    }
}

[DefaultExecutionOrder(1000)]
internal sealed class MegaplaneCockpitViewSync : MonoBehaviour
{
    private const float CockpitNearClip = .2f;
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Renderer extCanopy;
    [SerializeField] private Renderer intCanopy;
    [SerializeField] private Renderer hullNear;
    [SerializeField] private Transform crown;
    private readonly List<Renderer> crownParts = new List<Renderer>();
    private bool synced;
    private bool lastInCockpit;

    internal static void Attach(GameObject host, Aircraft aircraft, Renderer extCanopy, Renderer intCanopy, Renderer hullNear, Transform crown)
    {
        if (host == null) return;
        var sync = host.AddComponent<MegaplaneCockpitViewSync>();
        sync.aircraft = aircraft;
        sync.extCanopy = extCanopy;
        sync.intCanopy = intCanopy;
        sync.hullNear = hullNear;
        sync.crown = crown;
    }

    // The cockpit camera draws the hull's layer within 5 m over the layer-0 cabin, so the crown skin above the deck
    // (and the damage marks built on its first hit) showed through the cabin roof on a look back.
    private void ShowCrown(bool show)
    {
        if (crown == null) return;
        crown.GetComponentsInChildren(true, crownParts);
        for (int i = 0; i < crownParts.Count; i++)
            if (crownParts[i].enabled != show) crownParts[i].enabled = show;
    }

    private void LateUpdate()
    {
        if (aircraft == null) return;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        bool inCockpit = cam != null && CameraStateManager.cameraMode == CameraMode.cockpit && cam.followingUnit == aircraft;
        bool showExt = !inCockpit && (hullNear == null || hullNear.enabled);
        if (extCanopy != null && extCanopy.enabled != showExt) extCanopy.enabled = showExt;
        if (intCanopy != null && intCanopy.enabled != inCockpit) intCanopy.enabled = inCockpit;
        if (inCockpit && cam.mainCamera != null && cam.mainCamera.nearClipPlane > CockpitNearClip)
            cam.mainCamera.nearClipPlane = CockpitNearClip;
        if (inCockpit || lastInCockpit) ShowCrown(!inCockpit);   // every cockpit frame: damage marks can appear any time

        if (synced && inCockpit == lastInCockpit) return;
        synced = true;
        lastInCockpit = inCockpit;

        if (aircraft.cockpitRenderers != null)
        {
            for (int i = 0; i < aircraft.cockpitRenderers.Length; i++)
            {
                Renderer r = aircraft.cockpitRenderers[i];
                if (r != null && r.enabled != inCockpit) r.enabled = inCockpit;
            }
        }
        if (aircraft.exteriorRenderers != null)
        {
            for (int i = 0; i < aircraft.exteriorRenderers.Length; i++)
            {
                Renderer r = aircraft.exteriorRenderers[i];
                if (r == null) continue;
                bool visible = r == extCanopy ? showExt : !inCockpit;
                if (r.enabled != visible) r.enabled = visible;
            }
        }
        if (inCockpit)
        {
            if (cam.cockpitCamRender != null && !cam.cockpitCamRender.enabled) cam.cockpitCamRender.enabled = true;
            if (aircraft.pilots != null)
            {
                for (int i = 0; i < aircraft.pilots.Length; i++)
                {
                    Pilot p = aircraft.pilots[i];
                    if (p != null) p.TogglePilotVisibility(false);
                }
            }
        }
    }
}

internal sealed class MegaplaneForebodyPanel : MonoBehaviour
{
    internal static readonly (string name, float share, Vector3 face)[] Sections = {
        ("foreCheek_L", .036f, new Vector3(-.94f, .09f, .32f)),
        ("foreCheek_R", .036f, new Vector3( .94f, .09f, .32f)),
        ("bridgeCrown", .027f, new Vector3(0f, .97f, .24f)),
        ("noseChin", .101f, new Vector3(0f, -.93f, .37f))
    };

    [SerializeField] private Vector3 face;
    private readonly List<Mesh> foldedMeshes = new List<Mesh>();
    private Rigidbody body;
    private AeroPart part;

    internal void SetFace(Vector3 normal) => face = normal.normalized;

    private void Awake()
    {
        part = GetComponent<AeroPart>();
        part.OnDetach += OnDetach;
        enabled = false;
    }

    // OnDetach also fires when a part further up breaks; only the panel's own release lets it fly free.
    private void OnDetach(UnitPart _)
    {
        if (part.attachInfo.Broken) enabled = true;
    }

    internal Vector3 ReleaseVelocity(Vector3 inherited)
    {
        float airflow = Mathf.Max(0f, Vector3.Dot(inherited, transform.forward));
        return inherited + transform.TransformDirection(face) * Mathf.Min(airflow * .039f, 6.5f);
    }

    private void FixedUpdate()
    {
        if (body == null)
        {
            body = GetComponent<Rigidbody>();
            if (body == null) return;
            body.linearDamping = .045f;
            body.angularDamping = .17f;
            if (!GameManager.IsHeadless) FoldReleasedSkin();
        }
        if (body.isKinematic || body.IsSleeping()) return;

        Vector3 faceWorld = transform.TransformDirection(face);
        Vector3 pressurePoint = body.worldCenterOfMass - transform.forward * 1.35f;
        float across = Vector3.Dot(body.GetPointVelocity(pressurePoint), faceWorld);
        float deceleration = Mathf.Clamp(across * Mathf.Abs(across) * .0022f, -24f, 24f);
        body.AddForceAtPosition(-faceWorld * (deceleration * body.mass), pressurePoint, ForceMode.Force);
    }

    // The surviving pressure wall has its own mesh. Fold just the released cover
    // and its ribs about a common transverse crease, including both LODs.
    private void FoldReleasedSkin()
    {
        MegaplaneHitbox plate = GetComponentInChildren<MegaplaneHitbox>();
        if (plate == null || !plate.TryGetComponent(out MeshFilter outer) || outer.sharedMesh == null) return;
        Vector3 axis = Vector3.Cross(Vector3.forward, face).normalized;
        Vector3 hinge = transform.InverseTransformPoint(outer.transform.TransformPoint(outer.sharedMesh.bounds.center));
        hinge.z -= outer.sharedMesh.bounds.size.z * .16f;
        var rotation = Quaternion.AngleAxis(-32f, axis);
        foreach (MeshFilter filter in outer.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh source = filter.sharedMesh;
            if (source == null || !source.isReadable) continue;
            Matrix4x4 toPart = transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            Matrix4x4 toMesh = toPart.inverse;
            Vector3[] points = source.vertices;
            Vector3[] normals = source.normals;
            Vector4[] tangents = source.tangents;
            bool folded = false;
            for (int i = 0; i < points.Length; i++)
            {
                Vector3 p = toPart.MultiplyPoint3x4(points[i]);
                if (p.z >= hinge.z) continue;
                points[i] = toMesh.MultiplyPoint3x4(hinge + rotation * (p - hinge));
                if (normals.Length == points.Length)
                    normals[i] = toMesh.MultiplyVector(rotation * toPart.MultiplyVector(normals[i])).normalized;
                if (tangents.Length == points.Length)
                {
                    Vector3 t = toMesh.MultiplyVector(rotation * toPart.MultiplyVector(tangents[i])).normalized;
                    tangents[i] = new Vector4(t.x, t.y, t.z, tangents[i].w);
                }
                folded = true;
            }
            if (!folded) continue;
            Mesh bent = Instantiate(source);
            bent.vertices = points;
            if (normals.Length == points.Length) bent.normals = normals;
            if (tangents.Length == points.Length) bent.tangents = tangents;
            bent.RecalculateBounds();
            filter.sharedMesh = bent;
            foldedMeshes.Add(bent);
        }
    }

    private void OnDestroy()
    {
        if (part != null) part.OnDetach -= OnDetach;
        foreach (Mesh mesh in foldedMeshes) Destroy(mesh);
    }
}
