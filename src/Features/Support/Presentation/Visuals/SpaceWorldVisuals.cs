using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Features.Support.Visuals;

internal sealed class LaunchPadArt : MonoBehaviour, IDamageable
{
    internal const string PadPrefix = SupportNaming.Prefix + "LaunchBay:";
    internal const float DeckHeight = 0.55f;
    internal static readonly Vector3 DeckOffset = new Vector3(0f, 0f, 14f);

    private const string ModelName = "BoscaliLaunchPad";
    private const int Concrete = 0, Steel = 1, Paint = 2, Amber = 3;
    private static readonly Vector3 DeckSize = new Vector3(16f, DeckHeight, 16f);
    private static readonly Vector3 DeckCenter = Vector3.up * (DeckHeight * 0.5f);

    private Building building;
    private UnitPart part;
    private BoxCollider deck;
    private Mesh fallbackMesh;
    private Renderer[] fallbackRenderers;
    private Material[] fallbackMaterials;
    private GameObject tierModel;
    private Light beacon;
    private int shownTier = 0, padSlot = -1;
    private float nextSync;
    private bool activeCountdown;

    internal static void Attach(Building building)
    {
        if (building == null || building.disabled ||
            building.NetworkUniqueName?.StartsWith(PadPrefix, StringComparison.Ordinal) != true ||
            building.transform.Find(ModelName) != null) return;
        var go = new GameObject(ModelName);
        go.transform.SetParent(building.transform, false);
        try
        {
            go.transform.SetPositionAndRotation(Ground(building), Quaternion.identity);
            go.AddComponent<LaunchPadArt>().Build(building);
        }
        catch
        {
            go.SetActive(false);
            Destroy(go);
            throw;
        }
    }

    private static Vector3 Ground(Building building)
    {
        Vector3 center = building.transform.position + DeckOffset;
        if (GroundPlacement.DryGround(center, out Vector3 ground)) return ground;
        SupportTargeting.TryMapPoint(center.ToGlobalPosition(), out ground);
        return ground;
    }

    private static int ParsePadSlot(string unique)
    {
        if (string.IsNullOrEmpty(unique)) return -1;
        string[] parts = unique.Split(':');
        // Format: BoscaliSummer:Support:LaunchBay:<owner>:<pad>:<serial>
        if (parts.Length >= 5 && int.TryParse(parts[4], out int slot)) return Mathf.Clamp(slot, 0, SpaceProgression.MaxPads - 1);
        return -1;
    }

    private void Build(Building donor)
    {
        building = donor;
        padSlot = ParsePadSlot(donor.NetworkUniqueName);
        part = donor.GetComponent<UnitPart>();
        if (part == null) part = donor.GetComponentInChildren<UnitPart>();
        if (part != null)
        {
            gameObject.layer = part.gameObject.layer;
            deck = gameObject.AddComponent<BoxCollider>();
            deck.center = DeckCenter;
            deck.size = DeckSize;
            Collider surface = part.GetComponent<Collider>();
            if (surface != null) deck.sharedMaterial = surface.sharedMaterial;
        }
        donor.onDisableUnit += Hide;
        if (GameManager.IsHeadless) return;

        var bGo = new GameObject("PadStatusBeacon");
        bGo.transform.SetParent(transform, false);
        bGo.transform.localPosition = new Vector3(-3.8f, 15.5f, 0.2f);
        beacon = bGo.AddComponent<Light>();
        beacon.type = LightType.Point;
        beacon.color = new Color(1f, 0.58f, 0.14f);
        beacon.range = 42f;
        beacon.intensity = 6f;
        beacon.enabled = false;

        ApplyTier(1);
    }

    private void Update()
    {
        if (GameManager.IsHeadless || building == null || building.disabled) return;
        if (activeCountdown && beacon != null)
        {
            float s = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6.5f);
            beacon.enabled = true;
            beacon.intensity = 3f + 8f * s;
        }
        else if (beacon != null && beacon.enabled) beacon.enabled = false;

        if (Time.unscaledTime < nextSync) return;
        nextSync = Time.unscaledTime + 0.5f;
        QuerySiteState(out int liveTier, out bool busy);
        activeCountdown = busy;
        if (liveTier > 0 && liveTier != shownTier) ApplyTier(liveTier);
    }

    private void QuerySiteState(out int tier, out bool countdownOrAscent)
    {
        tier = shownTier > 0 ? shownTier : 1;
        countdownOrAscent = false;
        if (building == null) return;
        if (GameAccess.IsServer() && SpaceService.Active != null && building.NetworkHQ != null &&
            SpaceService.Active.TryGetFleet(building.NetworkHQ, out SpaceFleet fleet) && padSlot >= 0)
        {
            tier = Mathf.Max(1, fleet.PadTier(padSlot));
            PadPhase ph = fleet.Pad(padSlot).Phase;
            countdownOrAscent = ph == PadPhase.Countdown || ph == PadPhase.Ascent;
            return;
        }
        SupportManager mgr = SupportManager.Active;
        if (mgr == null || !mgr.OpsMirror.Known || !mgr.OpsMirror.State.Active) return;
        Vector3 pos = transform.position;
        float bestSq = 2500f * 2500f;
        OpsStateData ops = mgr.OpsMirror.State;
        void Scan(System.Collections.Generic.List<OpsSiteRow> list, ref int bestTier, ref bool bestBusy)
        {
            for (int i = 0; list != null && i < list.Count; i++)
            {
                OpsSiteRow r = list[i];
                if (padSlot >= 0 && r.Slot == padSlot && ((r.X - pos.x) * (r.X - pos.x) + (r.Z - pos.z) * (r.Z - pos.z) < bestSq))
                {
                    bestSq = (r.X - pos.x) * (r.X - pos.x) + (r.Z - pos.z) * (r.Z - pos.z);
                    bestTier = Mathf.Max(1, (int)r.Tier);
                    bestBusy = r.Phase == PadPhase.Countdown || r.Phase == PadPhase.Ascent;
                }
            }
        }
        Scan(ops.Sites, ref tier, ref countdownOrAscent);
        Scan(ops.EnemySites, ref tier, ref countdownOrAscent);
    }

    private void ApplyTier(int tier)
    {
        tier = Mathf.Clamp(tier, 1, SpaceProgression.MaxPadTier);
        shownTier = tier;
        if (tierModel != null) { Destroy(tierModel); tierModel = null; }
        tierModel = SpaceModelArt.Spawn(SpaceModelArt.PadPrefab(tier), transform, "PadComplex_T" + tier, stripColliders: true);
        if (tierModel != null)
        {
            if (fallbackRenderers != null)
                foreach (Renderer r in fallbackRenderers) if (r != null) r.enabled = false;
            if (beacon != null) beacon.transform.localPosition = new Vector3(-5.4f, tier == 3 ? 25f : tier == 2 ? 22f : 15f, 0.5f);
            return;
        }
        if (fallbackMesh == null) EnsureFallbackMesh();
        if (fallbackRenderers != null)
            foreach (Renderer r in fallbackRenderers) if (r != null) r.enabled = true;
    }

    private void EnsureFallbackMesh()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) return;
        fallbackMaterials = new[]
        {
            new Material(shader) { name = "LaunchPadConcrete", color = new Color(.46f, .47f, .45f) },
            new Material(shader) { name = "LaunchPadSteel", color = new Color(.16f, .19f, .2f) },
            new Material(shader) { name = "LaunchPadPaint", color = new Color(.8f, .81f, .76f) },
            new Material(shader) { name = "LaunchPadAmber", color = new Color(.89f, .53f, .1f) }
        };
        var kit = new SatelliteModels.Kit();
        kit.Box(Concrete, DeckCenter, DeckSize);
        kit.Box(Steel, new Vector3(0f, DeckHeight + .015f, 0f), new Vector3(4.5f, .03f, 4.5f));
        fallbackMesh = kit.Build(ModelName);
        gameObject.AddComponent<MeshFilter>().sharedMesh = fallbackMesh;
        var mr = gameObject.AddComponent<MeshRenderer>();
        mr.sharedMaterials = fallbackMaterials;
        fallbackRenderers = new Renderer[] { mr };
    }

    private void Hide(Unit _)
    {
        if (deck != null) deck.enabled = false;
        if (beacon != null) beacon.enabled = false;
        if (tierModel != null) tierModel.SetActive(false);
        if (fallbackRenderers != null)
            foreach (Renderer r in fallbackRenderers) if (r != null) r.enabled = false;
    }

    private void OnDestroy()
    {
        if (building != null) building.onDisableUnit -= Hide;
        if (tierModel != null) Destroy(tierModel);
        if (fallbackMesh != null) Destroy(fallbackMesh);
        if (fallbackMaterials != null)
            foreach (Material material in fallbackMaterials)
                if (material != null) Destroy(material);
    }

    public void TakeDamage(float pierce, float blast, float affected, float fire, float impact, PersistentID dealer) =>
        part.TakeDamage(pierce, blast, affected, fire, impact, dealer);

    public void ApplyDamage(float pierce, float blast, float fire, float impact) => part.ApplyDamage(pierce, blast, fire, impact);
    public void TakeShockwave(Vector3 origin, float overpressure, float blastPower) => part.TakeShockwave(origin, overpressure, blastPower);
    public void Detach(Vector3 velocity, Vector3 relativePos) => part.Detach(velocity, relativePos);
    public ArmorProperties GetArmorProperties() => part.GetArmorProperties();
    public Unit GetUnit() => building;
    public float GetMass() => part.GetMass();
    public Transform GetTransform() => part.GetTransform();
}

internal static class SatelliteLaunchVisuals
{
    private static readonly List<GameObject> active = new List<GameObject>();

    public static void Reset()
    {
        foreach (GameObject effect in active) if (effect != null) UnityEngine.Object.Destroy(effect);
        active.Clear();
    }

    public static void Play(Vector3 launchPoint, float duration, OpsFlightKind kind = OpsFlightKind.OrbitalLaunch)
    {
        if (GameManager.IsHeadless || Datum.origin == null || !float.IsFinite(duration)) return;
        active.RemoveAll(effect => effect == null);

        var go = new GameObject(kind == OpsFlightKind.GroundAsat ? "BoscaliAsatLaunch" : "BoscaliSatelliteLaunch");
        active.Add(go);
        go.SetActive(false);
        go.transform.position = launchPoint;

        string prefabName = kind == OpsFlightKind.GroundAsat ? "Asat_Ground" : "Slv_Orbital";
        GameObject rocket = SpaceModelArt.Spawn(prefabName, go.transform, "Rocket");
        if (rocket != null)
        {
            float scale = kind == OpsFlightKind.GroundAsat ? 2.4f : 3.2f;
            rocket.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(90f, 0f, 0f));
            rocket.transform.localScale = Vector3.one * scale;
        }

        CreatePlume(go.transform, new Vector3(0f, 0f, -4f));
        Rigidbody body = go.AddComponent<Rigidbody>();
        body.useGravity = false;
        body.detectCollisions = false;
        body.interpolation = RigidbodyInterpolation.Interpolate;

        SatelliteLaunchEffect effect = go.AddComponent<SatelliteLaunchEffect>();
        go.SetActive(true);
        effect.Begin(body, Mathf.Clamp(duration, 3f, 90f), kind, rocket != null ? rocket.transform : null);
    }

    // The parent is inactive while the donor's gameplay components are removed.
    internal static void CreatePlume(Transform parent, Vector3 offset)
    {
        VLSBooster source = GameAccess.VlsBoosterOrNull();
        if (source == null) return;
        GameObject plume = UnityEngine.Object.Instantiate(source.gameObject, parent);
        foreach (MonoBehaviour part in plume.GetComponentsInChildren<MonoBehaviour>(true))
            if (part != null && !(part is TrailEmitter)) UnityEngine.Object.DestroyImmediate(part);
        foreach (Collider collider in plume.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(collider);
        if (plume.TryGetComponent(out MeshRenderer casing)) UnityEngine.Object.DestroyImmediate(casing);
        plume.transform.SetLocalPositionAndRotation(offset, Quaternion.Inverse(source.transform.root.rotation) * source.transform.rotation);
    }
}

internal sealed class SatelliteLaunchEffect : MonoBehaviour
{
    private const float ClimbHeight = 45000f;
    private const float Downrange = 30000f;
    private const float SmokeLinger = 30f;

    private Rigidbody body;
    private Transform rocketVisual;
    private ParticleSystem[] smoke;
    private TrailEmitter[] trails;
    private Light[] lamps;
    private AudioSource[] sound;
    private float elapsed;
    private float duration;
    private bool burnedOut;
    private bool staged;
    private Vector3 origin;
    private Vector3 heading;

    public void Begin(Rigidbody rb, float durationSeconds, OpsFlightKind kind, Transform rocket)
    {
        body = rb;
        duration = durationSeconds;
        rocketVisual = rocket;
        origin = transform.position - Datum.origin.position;

        var outward = new Vector3(origin.x, 0f, origin.z);
        heading = outward.sqrMagnitude > 1f ? outward.normalized : Vector3.forward;
        transform.rotation = Quaternion.LookRotation(Vector3.up, heading);

        smoke = GetComponentsInChildren<ParticleSystem>(true);
        trails = GetComponentsInChildren<TrailEmitter>(true);
        lamps = GetComponentsInChildren<Light>(true);
        sound = GetComponentsInChildren<AudioSource>(true);
        foreach (ParticleSystem system in smoke) system.Play();
        foreach (Light lamp in lamps)
        {
            lamp.enabled = true;
            lamp.color = kind == OpsFlightKind.GroundAsat ? new Color(1f, 0.42f, 0.18f) : new Color(1f, 0.78f, 0.42f);
        }
        foreach (AudioSource source in sound) source.Play();
        foreach (TrailEmitter trail in trails)
        {
            trail.emitLifetime = duration + 1f;
            trail.rb = body;
            trail.StartTrail();
        }
    }

    private Vector3 At(float seconds)
    {
        float t = Mathf.Clamp01(seconds / duration);
        float climb = t * t * (2f - t);
        return origin + Vector3.up * (ClimbHeight * climb) + heading * (Downrange * t * t * t);
    }

    private void FixedUpdate()
    {
        if (burnedOut || body == null) return;
        float dt = Time.fixedDeltaTime;
        elapsed = Mathf.Min(duration, elapsed + dt);
        Vector3 target = Datum.origin.position + At(elapsed);
        Vector3 velocity = (target - body.position) / dt;
        body.velocity = velocity;
        if (velocity.sqrMagnitude > 1f) body.MoveRotation(Quaternion.LookRotation(velocity));
        if (!staged && elapsed >= duration * 0.45f)
        {
            staged = true;
            if (lamps != null)
                foreach (Light lamp in lamps) if (lamp != null) lamp.intensity *= 1.8f;
        }
        if (elapsed < duration) return;

        burnedOut = true;
        body.velocity = Vector3.zero;
        if (rocketVisual != null) rocketVisual.gameObject.SetActive(false);
        foreach (ParticleSystem system in smoke) system.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        foreach (TrailEmitter trail in trails) trail.StopTrail();
        foreach (Light lamp in lamps) lamp.enabled = false;
        foreach (AudioSource source in sound) source.Stop();
        Destroy(gameObject, SmokeLinger);
    }
}

internal static class OpsFlightVisuals
{
    private static int lastPlayed;

    public static void Reset() => lastPlayed = 0;

    public static void Tick(OpsMirror mirror, float now)
    {
        if (mirror == null || !mirror.Known || !mirror.State.Active) return;
        foreach (OpsFlightRow flight in mirror.State.Flights)
        {
            // Orbital launch vehicles and air-ASAT missiles carry their own networked visuals.
            if (flight.Kind != OpsFlightKind.GroundAsat || flight.Id <= lastPlayed) continue;
            lastPlayed = flight.Id;
            float remaining = flight.EndsAt - now;
            if (remaining < 3f || !SupportTargeting.TryMapPoint(new GlobalPosition(flight.X, 0f, flight.Z), out Vector3 ground)) continue;
            SatelliteLaunchVisuals.Play(ground, remaining, flight.Kind);
        }
    }
}
