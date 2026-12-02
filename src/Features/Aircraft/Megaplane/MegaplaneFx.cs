using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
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
        private readonly HashSet<AeroPart> engines = new HashSet<AeroPart>();
        private readonly List<Vector3> blasts = new List<Vector3>();
        private float nextBurn;
        private bool secondaries;

        internal int Burning => stage.Count(s => s.Value >= 2);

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
                skin[part] = Sample(part, surfaceVertices);
                centre[part] = skin[part].Aggregate(Vector3.zero, (a, b) => a + b) / skin[part].Length;
                part.onApplyDamage += e => Hurt(part);
                part.onPartDetached += u => Broke(part);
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
                if (!wound.TryGetValue(part, out Vector3 location)) wound[part] = location = sites[(part.id * 13 + 1) % sites.Length];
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

        // Same recipe as AeroPart.Part_OnTensorBreak; DetachPart skips the joint break, so the Groza never played it.
        private void Snap(AeroPart part)
        {
            if (snap == null || Application.isBatchMode || aircraft.displayDetail < 1f) return;
            AudioSource audio = part.gameObject.AddComponent<AudioSource>();
            audio.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
            audio.bypassListenerEffects = true;
            audio.clip = snap;
            audio.pitch = Random.Range(.6f, 1.1f);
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
                    Spawn(fireball, pod, Random.Range(1.4f, 1.9f), at);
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
            foreach (AeroPart pod in engines.OrderBy(_ => Random.value).ToArray())
            {
                yield return new WaitForSeconds(Random.Range(.12f, .45f));
                if (pod != null && !pod.IsDetached()) Spawn(fireball, pod, Random.Range(1.3f, 1.9f), Centre(pod));
            }
        }

        // Server only, outside the detach callback so the damage it deals cannot re-enter DetachPart.
        private void Blast(Vector3 at)
        {
            foreach (AeroPart part in centre.Keys.ToArray())
            {
                // The blast wounds and sets fires but never destroys a section by itself (a wing root would drop the
                // whole wing); the fire it starts finishes the job, which gives the crew time to see it coming.
                if (damage.Gone(part) || MegaplaneDamage.Critical.Contains(part.name) || part.hitPoints <= 5f ||
                    (Centre(part) - at).sqrMagnitude > BlastRadius * BlastRadius) continue;
                part.TakeDamage(0f, 0f, 0f, 0f, Mathf.Min(Random.Range(BlastMin, BlastMax), part.hitPoints - 5f), PersistentID.None);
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
            fx.transform.position = at ?? part.transform.TransformPoint(points[Random.Range(0, points.Length)]);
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
                Vector3[] due = blasts.ToArray();
                blasts.Clear();
                foreach (Vector3 at in due) Blast(transform.TransformPoint(at));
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
                if (engines.Contains(part) && Random.value < (s.Value >= 3 ? CookOffChanceHeavy : CookOffChance))
                {
                    damage.Break(part);
                    continue;
                }
                part.TakeDamage(0f, 0f, 0f, 0f, s.Value >= 3 ? BurnSecondFire : BurnPerSecond, PersistentID.None);
                damage.AfterHit(part);
            }
        }
    }
}
