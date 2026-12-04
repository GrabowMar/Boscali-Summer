using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal sealed class TorchFx : MonoBehaviour
    {
        private ParticleSystem[] smoke;
        private TrailEmitter[] trails;
        private Light[] lamps;
        private AudioSource[] sound;
        private float[] rates, glow, volume;
        private Renderer[] casings;
        private Transform art;
        private IRSource heat;
        private Aircraft craft;
        private float flash, dustAt;

        public static void Quiet(GameObject bottle)
        {
            foreach (ParticleSystem system in bottle.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = system.main;
                main.playOnAwake = false;
            }
            foreach (Light lamp in bottle.GetComponentsInChildren<Light>(true)) lamp.enabled = false;
            foreach (AudioSource source in bottle.GetComponentsInChildren<AudioSource>(true)) source.playOnAwake = false;
            foreach (TrailEmitter trail in bottle.GetComponentsInChildren<TrailEmitter>(true)) trail.enabled = false;
        }

        private void Awake()
        {
            smoke = GetComponentsInChildren<ParticleSystem>(true);
            trails = GetComponentsInChildren<TrailEmitter>(true);
            lamps = GetComponentsInChildren<Light>(true);
            sound = GetComponentsInChildren<AudioSource>(true);
            art = transform.Find("StoreArt_" + StoreArt.Torch);
            casings = art != null ? art.GetComponentsInChildren<Renderer>(true) : GetComponents<MeshRenderer>();
            rates = new float[smoke.Length];
            for (int i = 0; i < smoke.Length; i++) rates[i] = smoke[i].emission.rateOverTimeMultiplier;
            glow = new float[lamps.Length];
            for (int i = 0; i < lamps.Length; i++) glow[i] = lamps[i].intensity;
            volume = new float[sound.Length];
            for (int i = 0; i < sound.Length; i++) volume[i] = sound[i].volume;
        }

        private void OnDestroy()
        {
            if (heat != null && craft != null) craft.RemoveIRSource(heat);
        }

        public void Ignite(Aircraft aircraft)
        {
            craft = aircraft;
            flash = 1f;
            foreach (ParticleSystem system in smoke) system.Play();
            foreach (Light lamp in lamps) lamp.enabled = true;
            foreach (AudioSource source in sound) source.Play();
            foreach (TrailEmitter trail in trails)
            {
                trail.emitLifetime = TorchProfile.BurnSeconds + 5f;
                trail.rb = aircraft.rb;
                trail.StartTrail();
            }
            heat = new IRSource(transform, TorchProfile.IrIntensity, false);
            aircraft.AddIRSource(heat);
            if (Mine && SceneSingleton<CameraStateManager>.i != null) SceneSingleton<CameraStateManager>.i.ShakeCamera(.5f, .9f);
            Dust();
        }

        public void Tick(float throttle)
        {
            flash = Mathf.MoveTowards(flash, 0f, Time.deltaTime * 2.5f);
            for (int i = 0; i < lamps.Length; i++) lamps[i].intensity = glow[i] * (throttle + 3f * flash);
            for (int i = 0; i < smoke.Length; i++)
            {
                ParticleSystem.EmissionModule emission = smoke[i].emission;
                emission.rateOverTimeMultiplier = rates[i] * throttle;
            }
            for (int i = 0; i < sound.Length; i++) sound[i].volume = volume[i] * Mathf.Clamp01(throttle + .3f);
            if (Mine && SceneSingleton<CameraStateManager>.i != null) SceneSingleton<CameraStateManager>.i.ShakeCamera(.03f * throttle, .07f * throttle);
            Dust();
        }

        public void Out()
        {
            if (smoke == null) return;
            foreach (ParticleSystem system in smoke) system.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            foreach (TrailEmitter trail in trails) trail.StopTrail();
            foreach (Light lamp in lamps) lamp.enabled = false;
            foreach (AudioSource source in sound) source.Stop();
            if (heat != null && craft != null) craft.RemoveIRSource(heat);
            heat = null;
        }

        public void Separate()
        {
            if (casings.Length == 0 || !casings[0].enabled || craft == null) return;
            GameObject drop;
            if (art != null)
            {
                drop = Instantiate(art.gameObject, art.position, art.rotation);
                drop.name = "TorchCasing";
            }
            else
            {
                if (!TryGetComponent<MeshFilter>(out var shape)) return;
                drop = new GameObject("TorchCasing");
                drop.transform.SetPositionAndRotation(transform.position, transform.rotation);
                drop.transform.localScale = transform.lossyScale;
                drop.AddComponent<MeshFilter>().sharedMesh = shape.sharedMesh;
                drop.AddComponent<MeshRenderer>().sharedMaterials = casings[0].sharedMaterials;
            }
            foreach (Renderer casing in casings) casing.enabled = false;
            Rigidbody body = drop.AddComponent<Rigidbody>();
            body.mass = TorchProfile.EmptyKg * .5f;
            body.drag = .3f;
            body.angularDrag = .05f;
            Vector3 inherited = craft.rb != null ? craft.rb.GetPointVelocity(transform.position) : Vector3.zero;
            body.velocity = inherited + (transform.position - craft.transform.position).normalized * 4f + Vector3.down * 2f;
            body.angularVelocity = Random.insideUnitSphere * 2f;
            Destroy(drop, TorchProfile.CasingLife);
        }

        public void Restore()
        {
            if (casings != null) foreach (Renderer casing in casings) casing.enabled = true;
            flash = 0f;
        }

        private bool Mine => GameManager.GetLocalAircraft(out Aircraft me) && me == craft;

        private void Dust()
        {
            if (craft == null || craft.radarAlt > TorchProfile.DustAgl || Time.time < dustAt) return;
            dustAt = Time.time + .5f;
            Vector3 from = transform.position;
            Vector3 at = Physics.Raycast(from, Vector3.down, out RaycastHit hit, TorchProfile.DustAgl * 2f, PhysicsLayers.StaticsMask)
                ? hit.point : from + Vector3.down * craft.radarAlt;
            ParticleFx.Spawn("fx-collapse-dust", at, Quaternion.identity, 2.5f);
        }
    }

    internal sealed class TorchHud : MonoBehaviour, ISceneService
    {
        private const string Owner = "vanguard.torch";
        private const float Interval = .25f;
        private IHudBoard board;
        private IHudLine line;
        private Aircraft observed;
        private bool burning;
        private float next;

        public void ResetForScene()
        {
            observed = null;
            burning = false;
            Drop();
        }

        private void OnDestroy() => ResetForScene();

        private void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + Interval;
            if (board == null && !ModuleServices.TryGet(out board)) return;
            VanguardHudFeeds.DeclareChannel(TorchProfile.Channel, "TORCH");
            GameManager.GetLocalAircraft(out Aircraft me);
            if (me != observed || me == null || me.disabled)
            {
                observed = me;
                burning = false;
            }
            bool shown = TorchPod.ReadBurn(me, out int lit, out float left, out float thrust);
            bool now = lit > 0;
            if (burning && !now) board.Notice(TorchProfile.Channel, HudTone.Info, left > 0f ? "TORCH HOLD" : "TORCH SPENT",
                left > 0f ? TorchProfile.Words(left) + " LEFT" : "CASINGS AWAY");
            if (!burning && now) board.Notice(TorchProfile.Channel, HudTone.Info, "TORCH LIT", "HOLD FIRE TO BURN");
            burning = now;
            if (!shown)
            {
                Drop();
                return;
            }
            line ??= VanguardHudFeeds.Acquire(board, Owner, TorchProfile.Channel, "burn");
            if (now) line?.Set(HudTone.Caution, TorchProfile.Words(left), TorchProfile.Detail(thrust, lit), left / TorchProfile.BurnSeconds);
            else if (left > 0f) line?.Set(HudTone.Info, TorchProfile.Words(left), "HOLD FIRE", left / TorchProfile.BurnSeconds);
            else line?.Set(HudTone.Info, "SPENT", "REARM REQUIRED", 0f);
        }

        private void Drop()
        {
            line?.Release();
            line = null;
        }
    }
}
