using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal sealed class MegaplaneFx : MonoBehaviour
{
    private const float BurnPerSecond = .7f, BurnSecondFire = 1.4f;
    // An engine that keeps burning cooks off; the blast wounds whatever hangs near it, so fires spread along the wing.
    private const float CookOffChance = .06f, CookOffChanceHeavy = .2f, BlastRadius = 28f, BlastMin = 14f, BlastMax = 34f;
    private static readonly float[] Stages = { 75f, 50f, 25f };
    private static readonly WaitForSeconds WaitPodTick = new WaitForSeconds(0.2f);
    private static readonly WaitForSeconds WaitFade6 = new WaitForSeconds(6f);
    private static readonly WaitForSeconds WaitFade15 = new WaitForSeconds(15f);
    private static readonly WaitForSeconds WaitFade30 = new WaitForSeconds(30f);
    private static readonly WaitForSeconds WaitFade45 = new WaitForSeconds(45f);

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
    private readonly List<AeroPart> secondaryOrderScratch = new List<AeroPart>(8);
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
            if (p.gameObject == gameObject)
            {
                AeroPart rootPart = p;
                Vector3[] rootPoints = Sample(rootPart, surfaceVertices);
                skin[rootPart] = rootPoints;
                Vector3 rootSum = Vector3.zero;
                for (int i = 0; i < rootPoints.Length; i++) rootSum += rootPoints[i];
                centre[rootPart] = rootSum / rootPoints.Length;
                rootPart.onApplyDamage += e => Hurt(rootPart);
                continue;
            }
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
        bool deathBlow = MegaplaneDamage.IsCritical(part);
        bool engine = engines.Contains(part), burning = stage.TryGetValue(part, out int s) && s >= 2;
        if (burning || deathBlow || engine) Spawn(fireball, part, engine ? 1.7f : deathBlow ? 1.4f : .90f, root);
        Spawn(debris, part, .85f, root);
        // The torn-off piece trails smoke, or flames if it carried fuel; a burning piece already has its stage fire.
        if (!burning) Expire(Spawn(engine ? fire : smoke, part, .75f, root), 30f);
        // The stump left on the hull trails what the piece carried, like a native damaged section: fire where it
        // burned or held engines, smoke otherwise, so a crippled Groza is readable from far off.
        AeroPart stump = damage.Mount(part);
        if (stump != null && damage != null && !damage.Gone(stump) && !deathBlow)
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
        AudioKit.Route(audio, AudioMixerKind.Effects);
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
            yield return WaitPodTick;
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
        if (after == 6f) yield return WaitFade6;
        else if (after == 15f) yield return WaitFade15;
        else if (after == 30f) yield return WaitFade30;
        else if (after == 45f) yield return WaitFade45;
        else
        {
            float left = after;
            while ((left -= Time.deltaTime) > 0f) yield return null;
        }
        if (fx == null) yield break;
        foreach (ParticleSystem ps in fx.GetComponentsInChildren<ParticleSystem>(true)) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        Destroy(fx, 10f);
    }

    // The hull hitting the ground sets off the engines still on it, one after another.
    private System.Collections.IEnumerator Secondaries()
    {
        secondaryOrderScratch.Clear();
        foreach (AeroPart engine in engines) secondaryOrderScratch.Add(engine);
        for (int i = secondaryOrderScratch.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            AeroPart tmp = secondaryOrderScratch[i]; secondaryOrderScratch[i] = secondaryOrderScratch[j]; secondaryOrderScratch[j] = tmp;
        }
        for (int i = 0; i < secondaryOrderScratch.Count; i++)
        {
            AeroPart pod = secondaryOrderScratch[i];
            float wait = UnityEngine.Random.Range(.12f, .45f);
            while ((wait -= Time.deltaTime) > 0f) yield return null;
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
            if (damage.Gone(part) || MegaplaneDamage.IsCritical(part) || part.hitPoints <= 5f ||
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

            if (!aircraft.IsServer || s.Value < 2 || !MegaplaneDamage.Detachable(part) || MegaplaneDamage.IsCritical(part)) continue;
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

    private enum Pattern { Steady, Strobe, Beacon, Gear }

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
    private readonly List<Light> gearSpots = new List<Light>();
    private bool gearSpotsOn;
    private Renderer eyebrowRenderer;
    private int eyebrowAmberSlot = -1;
    private int eyebrowRedSlot = -1;
    private MaterialPropertyBlock eyebrowAmberOff;
    private MaterialPropertyBlock eyebrowRedOff;
    private bool eyebrowAmberOn = true;
    private bool eyebrowRedOn = true;

    internal static bool IsFixture(string name) => name.StartsWith("Det_lights_", StringComparison.Ordinal) ||
        name.StartsWith("TipLamp_", StringComparison.Ordinal);

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        reactor = GetComponent<MegaplaneReactor>();
        foreach (MeshRenderer fixture in GetComponentsInChildren<MeshRenderer>(true))
        {
            string name = fixture.name;
            if (name == "FlightDeck_EyebrowWarnings")
            {
                InitEyebrow(fixture);
                continue;
            }
            if (!IsFixture(name)) continue;
            bool isGearLamp = name.StartsWith("Det_lights_nosegear_", StringComparison.Ordinal);
            Pattern rhythm = isGearLamp ? Pattern.Gear :
                name.EndsWith("_strobe", StringComparison.Ordinal) ? Pattern.Strobe :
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
            if (isGearLamp && !GameManager.IsHeadless && !Application.isBatchMode)
            {
                var beamGo = new GameObject("GrozaLandingSpot_" + name);
                beamGo.transform.SetParent(fixture.transform, false);
                beamGo.transform.localPosition = fixture.bounds.center != Vector3.zero
                    ? fixture.transform.InverseTransformPoint(fixture.bounds.center)
                    : new Vector3(0f, -5.09f, 1.15f);
                beamGo.transform.localRotation = Quaternion.Euler(6f, 0f, 0f);
                var spot = beamGo.AddComponent<Light>();
                spot.type = LightType.Spot;
                spot.color = new Color(1f, 0.95f, 0.86f);
                spot.range = 90f;
                spot.spotAngle = 40f;
                spot.innerSpotAngle = 22f;
                spot.intensity = 3.2f;
                spot.shadows = LightShadows.None;
                spot.enabled = false;
                gearSpots.Add(spot);
            }
        }
    }

    private void InitEyebrow(MeshRenderer renderer)
    {
        eyebrowRenderer = renderer;
        Material[] mats = renderer.sharedMaterials;
        for (int i = 0; i < mats.Length; i++)
        {
            Material m = mats[i];
            if (m == null) continue;
            if (m.name == "BS_Megaplane_CrewAmber_Emit")
            {
                eyebrowAmberSlot = i;
                eyebrowAmberOff = BuildDimBlock(m);
            }
            else if (m.name == "BS_Megaplane_DeckWarn_Emit")
            {
                eyebrowRedSlot = i;
                eyebrowRedOff = BuildDimBlock(m);
            }
        }
    }

    private static MaterialPropertyBlock BuildDimBlock(Material material)
    {
        var block = new MaterialPropertyBlock();
        block.SetColor(Emission, Color.black);
        int baseId = material.HasProperty(BaseColor) ? BaseColor : ColorId;
        if (material.HasProperty(baseId))
        {
            Color tint = material.GetColor(baseId);
            Color dim = tint * .20f;
            dim.a = tint.a;
            block.SetColor(baseId, dim);
        }
        return block;
    }

    private void Update()
    {
        bool power = aircraft != null && !aircraft.disabled && (reactor == null || reactor.AvailablePower > 0f);
        bool gearDown = power && aircraft != null && aircraft.NetworkgearDeployed;
        float now = Time.time;
        float phase = now % StrobePeriod;
        bool strobe = phase < .06f || phase >= .15f && phase < .21f;
        bool beacon = (now + BeaconPeriod / 3f) % BeaconPeriod < .12f;
        for (int i = 0; i < lamps.Count; i++)
        {
            Lamp lamp = lamps[i];
            bool attached = lamp.Owner != null && !lamp.Owner.IsDetached();
            bool active = lamp.Rhythm == Pattern.Gear
                ? gearDown && attached
                : power && attached && (lamp.Rhythm == Pattern.Steady ||
                    (lamp.Rhythm == Pattern.Strobe ? strobe : beacon));
            Set(lamp, active);
        }
        if (gearSpotsOn != gearDown)
        {
            gearSpotsOn = gearDown;
            for (int i = 0; i < gearSpots.Count; i++)
                if (gearSpots[i] != null) gearSpots[i].enabled = gearDown;
        }
        if (eyebrowRenderer != null)
        {
            bool warnBlink = (now % 0.50f) < 0.28f;
            bool lowSink = power && aircraft != null && !aircraft.NetworkgearDeployed &&
                           aircraft.radarAlt < 140f && aircraft.rb != null && aircraft.rb.linearVelocity.y < -6f;
            bool critCore = power && reactor != null && reactor.State >= 7;
            bool amber = lowSink && warnBlink;
            bool red = critCore && warnBlink;
            if (eyebrowAmberSlot >= 0 && eyebrowAmberOn != amber)
            {
                eyebrowAmberOn = amber;
                eyebrowRenderer.SetPropertyBlock(amber ? null : eyebrowAmberOff, eyebrowAmberSlot);
            }
            if (eyebrowRedSlot >= 0 && eyebrowRedOn != red)
            {
                eyebrowRedOn = red;
                eyebrowRenderer.SetPropertyBlock(red ? null : eyebrowRedOff, eyebrowRedSlot);
            }
        }
    }

    private void OnDisable()
    {
        for (int i = 0; i < lamps.Count; i++) Set(lamps[i], false);
        gearSpotsOn = false;
        for (int i = 0; i < gearSpots.Count; i++)
            if (gearSpots[i] != null) gearSpots[i].enabled = false;
        if (eyebrowRenderer != null)
        {
            if (eyebrowAmberSlot >= 0 && eyebrowAmberOn)
            {
                eyebrowAmberOn = false;
                eyebrowRenderer.SetPropertyBlock(eyebrowAmberOff, eyebrowAmberSlot);
            }
            if (eyebrowRedSlot >= 0 && eyebrowRedOn)
            {
                eyebrowRedOn = false;
                eyebrowRenderer.SetPropertyBlock(eyebrowRedOff, eyebrowRedSlot);
            }
        }
    }

    private static void Set(Lamp lamp, bool on)
    {
        if (lamp.Lit == on || lamp.Fixture == null) return;
        lamp.Lit = on;
        lamp.Fixture.SetPropertyBlock(on ? null : lamp.Unlit, lamp.Slot);
    }
}

// The rooms' paint reads its light by place in the ship (GrozaRoom.shader), so every ship wears its own copies and tells them where it is.
// The bridge has lamps of its own: white by day, amber strips and dim screens at night, red bars at battle stations.
// The copies are never destroyed by hand: pieces that broke off may still wear them. Unity drops them with the scene.
[DefaultExecutionOrder(1000)]
internal sealed class MegaplaneRoomLight : MonoBehaviour
{
    private enum Lens { Room, White, Red, Amber, Screen }

    private const float Reach = 1500f, BridgeReach = 300f, BattleHold = 20f;
    private static readonly int Hull = Shader.PropertyToID("_HullFromWorld"), Lamps = Shader.PropertyToID("_LampPower"),
        Amber = Shader.PropertyToID("_AmberPower"), Ramp = Shader.PropertyToID("_RampOpen"), Hatch = Shader.PropertyToID("_HatchOpen"),
        Glow = Shader.PropertyToID("_Glow"), ScreenGlow = Shader.PropertyToID("_ScreenGlow"), RedGlow = Shader.PropertyToID("_RedGlow");

    private static readonly Color Slate = new Color(.88f, .96f, 1.08f), PaneLight = new Color(2.2f, 1.45f, .75f), WhiteLamp = new Color(1f, .93f, .82f),
        RedLamp = new Color(1f, .07f, .035f), AmberLamp = new Color(1f, .42f, .07f), ScreenLight = new Color(.30f, .78f, 1f);
    private readonly List<(Material Paint, Lens Kind, float Glow)> paint = new List<(Material, Lens, float)>();
    private readonly List<(Material Paint, Color Glow)> pictures = new List<(Material, Color)>(), panes = new List<(Material, Color)>();
    private readonly List<Missile> inbound = new List<Missile>();
    private Aircraft carrier;
    private MegaplaneAirDeck deck;
    private MegaplaneRamp ramp;
    private MegaplaneReactor plant;
    private MegaplaneBellyGun gun;
    private MegaplaneGlassFeed glass;
    private float power = 1f, white = .95f, red, amber = .3f, nextLook, battleUntil;
    private int faults;

    internal bool Battle => Time.time < battleUntil;
    // What the bridge's lamps give to the crew and to whatever else the baked light leaves out.
    internal Color Cabin => WhiteLamp * white + RedLamp * (red * 1.5f) + AmberLamp * (amber * .9f) + ScreenLight * (Screens * .35f);
    internal float Screens { get; private set; } = 1f;

    private void Awake()
    {
        carrier = GetComponent<Aircraft>();
        deck = GetComponent<MegaplaneAirDeck>();
        ramp = GetComponent<MegaplaneRamp>();
        plant = GetComponent<MegaplaneReactor>();
        gun = GetComponent<MegaplaneBellyGun>();
        var own = new Dictionary<(Material, Lens), Material>();
        foreach (MeshRenderer part in GetComponentsInChildren<MeshRenderer>(true))
        {
            Material[] worn = part.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < worn.Length; i++)
            {
                if (worn[i] == null) continue;
                bool port = worn[i].name == "BS_Megaplane_Ports_Emit", pane = port || worn[i].name.StartsWith("BS_Megaplane_Window", StringComparison.Ordinal);
                bool picture = worn[i].name == "BS_Megaplane_Bridge_Emit";
                bool warning = worn[i].name == "BS_Megaplane_DeckWarn_Emit" && part.name != "FlightDeck_EyebrowWarnings";     // red paint, not lamps
                if (!pane && !picture && !warning && worn[i].shader.name != "Boscali/Groza/Room") continue;
                Lens kind = !worn[i].name.EndsWith("_Bridge", StringComparison.Ordinal) ? Lens.Room
                    : part.name == "FlightDeck_BridgeShell" ? Lens.White
                    : part.name == "FlightDeck_BridgeRed" ? Lens.Red
                    : part.name == "FlightDeck_BridgeAmber" ? Lens.Amber : Lens.Screen;
                if (!own.TryGetValue((worn[i], kind), out Material copy))
                {
                    own.Add((worn[i], kind), copy = new Material(worn[i]));
                    if (pane)       // a port's picture of the rooms behind it brings its own colours
                    {
                        panes.Add((copy, port ? copy.GetColor(ShaderIds.EmissionColor) : PaneLight));
                        copy.EnableKeyword("_EMISSION");
                    }
                    else if (picture || warning) pictures.Add((copy, copy.GetColor(ShaderIds.EmissionColor) * (warning ? .2f : 1f)));
                    else
                    {
                        paint.Add((copy, kind, copy.GetFloat(Glow)));
                        if (kind != Lens.Room) copy.color *= Slate;
                    }
                }
                worn[i] = copy;
                changed = true;
            }
            if (changed) part.sharedMaterials = worn;
        }
        enabled = paint.Count > 0;
    }

    private void LateUpdate()
    {
        var view = SceneSingleton<CameraStateManager>.i;
        if (view == null || view.mainCamera == null) return;
        float away = (view.mainCamera.transform.position - transform.position).sqrMagnitude;
        if (away > Reach * Reach) return;
        bool powered = !carrier.disabled && (plant == null || plant.AvailablePower > .04f);
        float day = AircraftCockpitUiKit.Daylight();
        power = Mathf.MoveTowards(power, powered ? Mathf.Lerp(.6f, 1f, day) : 0f, Time.deltaTime * 2f);
        foreach ((Material m, Color glow) in panes) m.SetColor(ShaderIds.EmissionColor, glow * (power * (1f - day)));      // the windows shine after dusk
        LightBridge(powered, day);
        // The amber lamps turn while the air deck works.
        float turning = deck != null && deck.Working ? .3f + .8f * Mathf.Pow(.5f + .5f * Mathf.Sin(Time.time * 6f), 3f) : .3f;
        Matrix4x4 hull = transform.worldToLocalMatrix;
        float stern = ramp != null ? ramp.Open : 0f, floor = deck != null ? deck.HatchOpen : 0f;
        foreach ((Material m, Lens kind, float glow) in paint)
        {
            bool room = kind == Lens.Room;
            if (!room && away > BridgeReach * BridgeReach) continue;
            m.SetMatrix(Hull, hull);
            m.SetFloat(Lamps, room ? power : white);
            m.SetFloat(Amber, room ? power * turning : amber);
            m.SetFloat(Glow, glow * (room ? power : kind == Lens.White ? Mathf.Min(1f, white * 1.6f) : kind == Lens.Red ? red : kind == Lens.Amber ? amber * 2f : Screens));
            if (room)
            {
                m.SetFloat(Ramp, stern);
                m.SetFloat(Hatch, floor);
                continue;
            }
            m.SetColor(ScreenGlow, ScreenLight * Screens);
            m.SetColor(RedGlow, RedLamp * red);
        }
        foreach ((Material m, Color glow) in pictures) m.SetColor(ShaderIds.EmissionColor, glow * Screens);
    }

    // Cold: only the amber strips. Start-up: the lamps come on in four banks, then the screens. Battle stations: white out, red on.
    private void LightBridge(bool powered, float day)
    {
        if (glass == null) glass = GetComponent<MegaplaneGlassFeed>();
        if (Time.time >= nextLook)
        {
            nextLook = Time.time + .5f;
            ThreatScan.Inbound(carrier, inbound);
            bool hurt = glass != null && glass.Hits != faults;
            if (hurt) faults = glass.Hits;
            if (powered && (inbound.Count > 0 || hurt)) battleUntil = Time.time + BattleHold;
        }
        float lamps = 1f, screens = 1f;
        if (glass != null && glass.Booting)
        {
            BootFrameState start = glass.Boot;
            lamps = start.IsDark ? 0f : Mathf.Ceil(Mathf.Clamp01(start.NormalizedProgress * 2f) * 4f) / 4f;
            screens = start.IsDark ? 0f : start.IrisReveal01;
        }
        if (gun != null && gun.enabled)                  // the big gun draws the lamps down while its bank fills, the laser as long as it burns
            lamps *= gun.IsLaser ? gun.Firing ? .5f : 1f : 1f - .55f * Mathf.Sin(Mathf.PI * gun.Charge);
        float step = Time.deltaTime * 2.5f;
        white = Mathf.MoveTowards(white, !powered || Battle ? 0f : lamps * .95f * Dusk(.025f), step);
        red = Mathf.MoveTowards(red, powered && Battle ? Dusk(.15f) : 0f, step);
        amber = Mathf.MoveTowards(amber, carrier.disabled ? 0f : powered ? .3f : .5f, step);
        Screens = Mathf.MoveTowards(Screens, powered ? screens * Dusk(.15f) : 0f, step);

        // The game's picture opens up some three and a half times from noon to midnight, in stops like a camera.
        float Dusk(float night) => Mathf.Pow(night, 1f - day);
    }

    private void OnDestroy()
    {
        foreach ((Material m, Lens _, float _) in paint) if (m != null) Destroy(m);
        foreach ((Material m, Color _) in pictures) if (m != null) Destroy(m);
        foreach ((Material m, Color _) in panes) if (m != null) Destroy(m);
        paint.Clear();
        pictures.Clear();
        panes.Clear();
    }
}

// The work lights of the hold: real lamps for the loads and the fighters, which the baked light of the rooms leaves out.
[DefaultExecutionOrder(1000)]
internal sealed class MegaplaneHoldLights : MonoBehaviour
{
    [SerializeField] private Aircraft carrier;
    [SerializeField] private AeroPart section;
    [SerializeField] private Light[] lamps;
    [SerializeField] private MeshRenderer cargoFloor;
    private MegaplaneReactor plant;
    private bool lit;
    private float nextCheck;

    internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        if (GameManager.IsHeadless || !nodes.TryGetValue("Hold_Floor", out Transform floor) ||
            !floor.TryGetComponent(out MeshRenderer deck)) return;
        aircraft.gameObject.AddComponent<MegaplaneRoomLight>();
        var fixtures = new List<Light>(4);
        foreach (var node in nodes)
        {
            if (!node.Key.StartsWith("Detail_Bay_WorkLight_", System.StringComparison.Ordinal)) continue;
            fixtures.Add(MakeLamp(node.Value, Vector3.down, new Color(1f, .87f, .73f), 2f, 13f, 120f, 80f));
        }
        if (fixtures.Count == 0) return;
        var hold = floor.gameObject.AddComponent<MegaplaneHoldLights>();
        hold.carrier = aircraft;
        hold.section = floor.GetComponentInParent<AeroPart>(true);
        hold.cargoFloor = deck;
        hold.lamps = fixtures.ToArray();
    }

    internal static Light MakeLamp(Transform lens, Vector3 direction, Color tint, float intensity,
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

    private void Start() => plant = carrier.GetComponent<MegaplaneReactor>();

    private void LateUpdate()
    {
        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + .15f;
        var view = SceneSingleton<CameraStateManager>.i;
        bool powered = carrier != null && !carrier.disabled && section != null && !section.IsDetached() &&
                       (plant == null || plant.AvailablePower > .04f);
        SetLit(powered && view != null && view.mainCamera != null && cargoFloor.isVisible &&
               cargoFloor.bounds.SqrDistance(view.mainCamera.transform.position) < 25f * 25f);
    }

    private void SetLit(bool value)
    {
        if (lit == value) return;
        lit = value;
        foreach (Light lamp in lamps)
            if (lamp != null) lamp.enabled = value;
    }

    private void OnDisable() => SetLit(false);
}

internal sealed class MegaplaneFans : MonoBehaviour
{
    private const float BigRate = 420f, SmallRate = 640f, Idle = .22f, SpoolUp = .12f, SpoolDown = .08f;
    private const int LiftGroupBase = 8;
    private const int NoseGroupBase = 12;
    private static readonly int BaseColorId = ShaderIds.BaseColor;
    private static readonly int EmissionColorId = ShaderIds.EmissionColor;
    private static readonly Quaternion DownwardExhaust = Quaternion.LookRotation(Vector3.up);

    private Aircraft aircraft;
    private MegaplaneReactor reactor;
    private MegaplaneFlight flight;
    private AircraftThrustFx thrustFx;
    private Transform[] fans;
    private Quaternion[] rest, blurRest;
    private AeroPart[] engines;
    private bool[] fanAttached;
    private bool attachmentDirty;
    private Renderer[] blurRenderers, glowRenderers;
    private Renderer[] liftGlowRenderers;
    private AeroPart[] liftOwners;
    private MegaplaneNoseFan[] noseFans;
    private MaterialPropertyBlock propBlock;
    private Color glowTint;
    private Color liftGlowTint;
    private float[] rate, angle, rotorSpeed;
    private int liftCount, noseCount;

    internal float Spool { get; private set; }
    internal int Count => fans?.Length ?? 0;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        reactor = GetComponent<MegaplaneReactor>();
        flight = GetComponent<MegaplaneFlight>();
        var fanList = new List<Transform>(8);
        var liftGlowList = new List<Renderer>(4);
        var noseFanList = new List<MegaplaneNoseFan>(2);
        Transform[] allTransforms = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < allTransforms.Length; i++)
        {
            Transform t = allTransforms[i];
            if (t == null) continue;
            if (t.name.StartsWith("Fan_Pod_", StringComparison.Ordinal)) fanList.Add(t);
            else if (t.name.StartsWith("LiftGlow_", StringComparison.Ordinal) && t.TryGetComponent(out Renderer lg))
                liftGlowList.Add(lg);
            else if (t.TryGetComponent(out MegaplaneNoseFan nf))
                noseFanList.Add(nf);
        }
        fans = fanList.ToArray();
        engines = new AeroPart[fans.Length];
        fanAttached = new bool[fans.Length];
        rest = new Quaternion[fans.Length];
        rate = new float[fans.Length];
        for (int i = 0; i < fans.Length; i++)
        {
            Transform t = fans[i];
            engines[i] = t.GetComponentInParent<AeroPart>(true);
            if (engines[i] != null) engines[i].OnDetach += OnEngineDetach;
            fanAttached[i] = t != null && t.IsChildOf(transform);
            rest[i] = t.localRotation;
            bool inner = t.name.EndsWith("1", StringComparison.Ordinal) || t.name.EndsWith("2", StringComparison.Ordinal);
            rate[i] = inner ? BigRate : SmallRate;
        }
        angle = new float[fans.Length];
        rotorSpeed = new float[fans.Length];
        liftGlowRenderers = liftGlowList.ToArray();
        liftOwners = new AeroPart[liftGlowRenderers.Length];
        for (int i = 0; i < liftGlowRenderers.Length; i++)
        {
            liftOwners[i] = liftGlowRenderers[i].GetComponentInParent<AeroPart>(true);
            liftGlowRenderers[i].enabled = false;
        }
        noseFans = noseFanList.ToArray();
        propBlock = new MaterialPropertyBlock();
        if (!GameManager.IsHeadless && !Application.isBatchMode)
        {
            CockpitThemePalette pal = CockpitThemePalette.Resolve(CockpitThemePreset.GrozaHeavy);
            glowTint = pal.Caution;
            liftGlowTint = pal.Accent;
        }

        Renderer[] allRenderers = GetComponentsInChildren<Renderer>(true);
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

    private void Start()
    {
        if (aircraft == null || Application.isBatchMode || GameManager.IsHeadless) return;
        InstallThrustFx();
        if (aircraft.speed > 20f && !aircraft.disabled)
        {
            float reactorPower = reactor != null ? Mathf.Clamp01(reactor.AvailablePower) : 1f;
            float rawThrottle = Mathf.Clamp01(aircraft.GetInputs().throttle);
            float initSpool = Mathf.Lerp(Idle, 1f, rawThrottle) * reactorPower;
            for (int i = 0; i < fans.Length; i++)
                rotorSpeed[i] = fanAttached[i] ? initSpool * MegaplaneFlight.PodHealth(engines[i]) : 0f;
        }
    }

    private void InstallThrustFx()
    {
        var specs = new List<AircraftThrustEmitterSpec>(8);

        // Groza's 8 wing turbofans are high-bypass non-afterburning pods: never emit jet flame plumes on them.
        // 4 lift banks — wash-only helical airflow rings pointing straight down (-Y via DownwardExhaust local -Z).
        liftCount = 0;
        for (int i = 0; i < liftGlowRenderers.Length && liftCount < 4; i++)
        {
            Renderer lg = liftGlowRenderers[i];
            if (lg == null) continue;
            float washRadius = 2.8f;
            Vector3 washOffset = Vector3.zero;
            if (lg.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null)
            {
                Bounds b = mf.sharedMesh.bounds;
                washOffset = new Vector3(b.center.x, b.min.y - 0.15f, b.center.z);
                washRadius = Mathf.Clamp(0.55f * Mathf.Max(b.size.x, b.size.z), 1.4f, 6.0f);
            }
            AircraftThrustProfile liftProfile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.HeavyTurbofan)
                .WithPlumeEnabled(false, false, false, false)
                .WithWashRing(true, washRadius);
            var liftSpec = AircraftThrustEmitterSpec.Create(
                lg.transform,
                liftProfile,
                groupId: LiftGroupBase + liftCount,
                scale: 1f,
                localOffset: washOffset,
                localRotation: DownwardExhaust);
            specs.Add(liftSpec);
            liftCount++;
        }

        // Bow thrusters: one flame for each pair of nozzles, two a side; both pairs of a side burn as one group.
        noseCount = Mathf.Min(noseFans.Length, 2);
        for (int i = 0; i < noseCount; i++)
        {
            MegaplaneNoseFan nf = noseFans[i];
            if (nf == null) continue;
            AircraftThrustProfile flame = AircraftThrustProfile.ForPreset(AircraftThrustPreset.OrbitalBooster)
                .WithTint(
                    new AircraftThrustColor(1.00f, 0.90f, 0.62f),
                    new AircraftThrustColor(1.00f, 0.48f, 0.14f),
                    new AircraftThrustColor(1.00f, 0.50f, 0.14f));
            for (int m = 0; m < nf.Mouths.Length; m++)
                specs.Add(AircraftThrustEmitterSpec.Create(
                    nf.Mouths[m],
                    flame,
                    groupId: NoseGroupBase + i,
                    scale: 2f,
                    localOffset: Vector3.zero,
                    localRotation: nf.ExhaustRotation,
                    externalGlowRenderer: m == 0 ? nf.GlowRenderer : null));
        }

        if (specs.Count > 0)
            thrustFx = AircraftThrustFx.Install(aircraft, specs.ToArray(), autoSampleThrottle: false);
    }

    private void OnEngineDetach(UnitPart _) => attachmentDirty = true;

    private void RefreshAttached()
    {
        attachmentDirty = false;
        for (int i = 0; i < fans.Length; i++)
            fanAttached[i] = fans[i] != null && fans[i].IsChildOf(transform);
    }

    private void OnDestroy()
    {
        if (engines == null) return;
        for (int i = 0; i < engines.Length; i++)
            if (engines[i] != null) engines[i].OnDetach -= OnEngineDetach;
    }

    private void Update()
    {
        if (aircraft == null || fans.Length == 0) return;
        if (attachmentDirty) RefreshAttached();
        float dt = Time.deltaTime;
        float rawThrottle = aircraft.disabled ? 0f : Mathf.Clamp01(aircraft.GetInputs().throttle);
        float reactorPower = reactor != null ? Mathf.Clamp01(reactor.AvailablePower) : 1f;
        float throttle = aircraft.disabled ? 0f : Mathf.Lerp(Idle, 1f, rawThrottle) * reactorPower;
        bool hasFx = thrustFx != null;
        float sum = 0f;
        for (int i = 0; i < fans.Length; i++)
        {
            Transform f = fans[i];
            if (f == null) continue;
            bool attached = fanAttached[i];
            float health = attached ? MegaplaneFlight.PodHealth(engines[i]) : 0f;
            float target = attached ? throttle * health : 0f;
            float change = target > rotorSpeed[i] ? SpoolUp : attached ? SpoolDown : .6f; // a torn-off fan stops fast
            rotorSpeed[i] = Mathf.MoveTowards(rotorSpeed[i], target, change * dt);
            sum += rotorSpeed[i];
            angle[i] = Mathf.Repeat(angle[i] + rate[i] * rotorSpeed[i] * dt, 360f);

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
                    Color blurTint = Color.white;
                    blurTint.a = alpha;
                    propBlock.Clear();
                    propBlock.SetColor(BaseColorId, blurTint);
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
                    propBlock.SetColor(EmissionColorId, glowTint * intensity);
                    glow.SetPropertyBlock(propBlock);
                }
            }
        }
        Spool = sum / fans.Length;

        // Smooth lift-bank glow & wash rings (eliminates binary LiftGlow pop)
        float liftLevel = flight != null && !aircraft.disabled ? Mathf.Clamp01(flight.Lift) * reactorPower : 0f;
        for (int i = 0; i < liftGlowRenderers.Length; i++)
        {
            Renderer lg = liftGlowRenderers[i];
            if (lg == null) continue;
            float lh = MegaplaneFlight.PodHealth(liftOwners[i]);
            float power = liftLevel * lh;
            float intensity = power * power * 2.8f;
            bool showGlow = intensity > 0.004f;
            if (lg.enabled != showGlow) lg.enabled = showGlow;
            if (showGlow)
            {
                propBlock.Clear();
                propBlock.SetColor(EmissionColorId, liftGlowTint * intensity);
                lg.SetPropertyBlock(propBlock);
            }
            if (hasFx && i < liftCount)
            {
                bool dead = aircraft.disabled || power <= 0.02f;
                AircraftThrustInput liftInput = new AircraftThrustInput(
                    power, 0f, power, airDensity: 0f, suppression: 1f, powerFactor: power, isShutDown: dead);
                thrustFx.SetGroup(LiftGroupBase + i, in liftInput);
            }
        }

        // Bow thrusters: flames and the glow in their nozzles
        if (hasFx)
        {
            for (int i = 0; i < noseFans.Length && i < noseCount; i++)
            {
                MegaplaneNoseFan nf = noseFans[i];
                float np = nf != null && !aircraft.disabled ? Mathf.Clamp01(nf.Power) * reactorPower : 0f;
                bool dead = aircraft.disabled || np <= 0.02f;
                if (nf != null && nf.GlowRenderer != null && nf.GlowRenderer.enabled == dead)
                    nf.GlowRenderer.enabled = !dead;
                AircraftThrustInput noseInput = new AircraftThrustInput(
                    throttle: np,
                    afterburner: np,
                    rpmRatio: np,
                    airDensity: 0f,
                    suppression: 1f,
                    powerFactor: np,
                    isShutDown: dead);
                thrustFx.SetGroup(NoseGroupBase + i, in noseInput);
            }
        }
    }
}

// Four thrusters in one side of the bow. In level flight two doors lie flush over them. When the ship is pulled up or pushed down the doors fold back,
// a yoke swings the pack out and the pack turns on its shaft: flames down lift the nose, flames up press it down. Angles and order are those the model
// was checked with (bow_thrusters.py, verify_assist.py): nothing touches as long as they stay as they are.
internal sealed class MegaplaneNoseFan : MonoBehaviour
{
    private const float DoorTravel = 165f, YokeSwing = 72f, FlamesDown = -73f, FlamesUp = 62f;
    private const float WayOut = 1f / .9f, WayIn = 1f / 1.3f, PackTurn = 260f, Ignite = 4f, Fade = 5f;

    [SerializeField] private AeroPart owner;
    [SerializeField] private Transform innerLid, outerLid, yoke, pack;
    [SerializeField] private Transform[] mouths = Array.Empty<Transform>();
    [SerializeField] private Renderer[] inside = Array.Empty<Renderer>();
    [SerializeField] private Renderer glowRenderer;
    [SerializeField] private float side;
    private Quaternion innerRest, outerRest, yokeRest, packRest;
    private Vector3 innerAxis, outerAxis, yokeAxis, packAxis;
    private float extended, aim, spool;

    internal AeroPart Owner => owner;
    internal Transform[] Mouths => mouths;
    internal Renderer GlowRenderer => glowRenderer;
    // Plumes burn along local -Z of what carries them.
    internal Quaternion ExhaustRotation { get; private set; } = Quaternion.identity;
    internal float Power { get; private set; }
    internal float LidAngle => innerLid == null ? 0f : Quaternion.Angle(innerRest, innerLid.localRotation);
    internal float Aim => aim;                                    // degrees of the pack on its yoke: below zero the flames point down

    internal void Bind(Dictionary<string, Transform> nodes, string suffix)
    {
        owner = GetComponentInParent<AeroPart>(true);
        nodes.TryGetValue("Detail_AssistLidInner_" + suffix, out innerLid);
        nodes.TryGetValue("Detail_AssistLidOuter_" + suffix, out outerLid);
        nodes.TryGetValue("Detail_AssistArm_" + suffix, out yoke);
        nodes.TryGetValue("Detail_AssistDuct_" + suffix, out pack);
        var found = new List<Transform>(2);
        foreach (string pair in new[] { "A_", "F_" })
            if (nodes.TryGetValue("Detail_AssistMouth_" + pair + suffix, out Transform mouth)) found.Add(mouth);
        mouths = found.ToArray();
        var hidden = new List<Renderer>(2);
        foreach (Transform part in new[] { yoke, pack })
            if (part != null && part.TryGetComponent(out Renderer skin)) hidden.Add(skin);
        inside = hidden.ToArray();
        if (nodes.TryGetValue("Detail_JatoGlow_" + suffix, out Transform glowTf) && glowTf != null)
        {
            glowTf.TryGetComponent(out glowRenderer);
            if (glowRenderer != null) glowRenderer.enabled = false;
        }
        side = suffix == "L" ? -1f : 1f;
    }

    private void Awake()
    {
        Rest(innerLid, out innerRest, out innerAxis);
        Rest(outerLid, out outerRest, out outerAxis);
        Rest(yoke, out yokeRest, out yokeAxis);
        Rest(pack, out packRest, out packAxis);
        foreach (Renderer part in inside) if (part != null) part.enabled = false;
        Vector3 exhaust = Vector3.zero;
        foreach (Transform mouth in mouths) exhaust += mouth.localPosition;
        if (exhaust.sqrMagnitude > .01f) ExhaustRotation = Quaternion.LookRotation(-exhaust.normalized, Vector3.forward);
    }

    private static void Rest(Transform part, out Quaternion rest, out Vector3 axis)
    {
        rest = part != null ? part.localRotation : Quaternion.identity;
        axis = part != null ? MegaplaneSurfaces.Hinge(part, Vector3.forward) : Vector3.forward;
    }

    // push: how hard to lift (+) or press down (-) the nose; ready: stay out even without a push.
    internal void Step(float push, bool ready, float dt)
    {
        bool mounted = owner != null && !owner.IsDetached();
        float health = mounted ? Mathf.Clamp01(owner.hitPoints * .01f) : 0f;
        push *= health;
        bool wanted = health > 0f && (ready || Mathf.Abs(push) > .02f);

        // Out: doors, then yoke, then pack. In: the same way back, the pack first.
        float home = wanted ? 1f : Mathf.Abs(aim) > .5f || spool > 0f ? extended : 0f;
        extended = Mathf.MoveTowards(extended, home, (home > extended ? WayOut : WayIn) * dt);
        float goal = !wanted ? 0f : push > 0f ? FlamesDown : push < 0f ? FlamesUp : aim;
        if (extended > .85f && (wanted || spool <= 0f)) aim = Mathf.MoveTowards(aim, goal, PackTurn * dt);
        bool lit = wanted && extended >= 1f && Mathf.Abs(push) > .02f && Mathf.Abs(aim - goal) < 6f;
        float burn = lit ? Mathf.Abs(push) : 0f;
        spool = Mathf.MoveTowards(spool, burn, (burn > spool ? Ignite : Fade) * dt);

        float door = DoorTravel * Soft(extended / .55f) * side, swing = YokeSwing * Soft((extended - .35f) / .5f) * side;
        if (innerLid != null) innerLid.localRotation = innerRest * Quaternion.AngleAxis(door, innerAxis);
        if (outerLid != null) outerLid.localRotation = outerRest * Quaternion.AngleAxis(-door, outerAxis);
        if (yoke != null) yoke.localRotation = yokeRest * Quaternion.AngleAxis(-swing, yokeAxis);
        if (pack != null) pack.localRotation = packRest * Quaternion.AngleAxis(aim * side, packAxis);
        bool open = extended > .001f;                             // behind shut doors nobody sees them
        foreach (Renderer part in inside) if (part != null && part.enabled != open) part.enabled = open;
        Power = Mathf.Min(spool, health);
    }

    private static float Soft(float t) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));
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
                Renderer standbyScreens = null;
                if (nodes.TryGetValue("FlightDeck_StandbyScreens", out Transform standby) && standby != null)
                    standby.TryGetComponent(out standbyScreens);
                MegaplaneCockpitViewSync.Attach(canopy.gameObject, aircraft, canopyRenderer, interior, hullNear, standbyScreens);
            }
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
    [SerializeField] private Renderer standbyScreens;
    private bool synced;
    private bool lastInCockpit;

    internal static void Attach(GameObject host, Aircraft aircraft, Renderer extCanopy, Renderer intCanopy, Renderer hullNear, Renderer standbyScreens = null)
    {
        if (host == null) return;
        var sync = host.AddComponent<MegaplaneCockpitViewSync>();
        sync.aircraft = aircraft;
        sync.extCanopy = extCanopy;
        sync.intCanopy = intCanopy;
        sync.hullNear = hullNear;
        sync.standbyScreens = standbyScreens;
    }

    private void LateUpdate()
    {
        if (aircraft == null) return;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        bool inCockpit = cam != null && CameraStateManager.cameraMode == CameraMode.cockpit && cam.followingUnit == aircraft;
        bool showExt = !inCockpit && (hullNear == null || hullNear.enabled);
        if (extCanopy != null && extCanopy.enabled != showExt) extCanopy.enabled = showExt;
        if (intCanopy != null && intCanopy.enabled != inCockpit) intCanopy.enabled = inCockpit;
        if (standbyScreens != null && standbyScreens.enabled != !inCockpit) standbyScreens.enabled = !inCockpit;
        if (inCockpit && cam.mainCamera != null && cam.mainCamera.nearClipPlane > CockpitNearClip)
            cam.mainCamera.nearClipPlane = CockpitNearClip;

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

    private bool bodyProbed;

    private bool AcquireBody()
    {
        if (bodyProbed) return body != null;
        bodyProbed = true;
        body = GetComponent<Rigidbody>();
        if (body == null)
        {
            enabled = false;
            return false;
        }
        body.linearDamping = .045f;
        body.angularDamping = .17f;
        if (!GameManager.IsHeadless) FoldReleasedSkin();
        return true;
    }

    private void FixedUpdate()
    {
        if (body == null && !AcquireBody()) return;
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
