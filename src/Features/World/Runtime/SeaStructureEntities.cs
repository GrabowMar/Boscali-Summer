using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace BoscaliSummer.Features.World.Runtime;

internal static class SeaFacility
{
    internal const ShipType PlatformType = (ShipType)0x4253;
    internal const string CategoryLabel = "SEA PLATFORMS";

    internal static float LandingRadius(SeaKind kind) => kind == SeaKind.SeaFort ? 10f : 12f;

    internal static bool Fits(SeaKind kind, AircraftDefinition definition)
    {
        if (definition == null || definition.aircraftParameters == null || !definition.aircraftParameters.verticalLanding) return false;
        float length = definition.length, width = definition.width, height = definition.height;
        if (!float.IsFinite(length) || !float.IsFinite(width) || !float.IsFinite(height) || length <= 0f || width <= 0f || height <= 0f) return false;
        if (Mathf.Max(length, width, height) * .5f >= LandingRadius(kind)) return false;
        return kind == SeaKind.SeaFort ? length <= 44f && width <= 20f : length * length + width * width <= 25f * 25f;
    }

    internal static void Configure(Encyclopedia encyclopedia, GameObject template, SeaLayout layout, ShipDefinition donor, Transform pad, UnitPart deckPart)
    {
        Ship ship = template.GetComponent<Ship>();
        Airbase airbase = template.GetComponent<Airbase>();
        Hangar[] hangars = template.GetComponentsInChildren<Hangar>(true);
        if (airbase == null || hangars.Length != 1 || deckPart == null)
            throw new InvalidOperationException(layout.Key + " needs one native attached airbase, hangar and flight-deck part.");

        ShipDefinition definition = Object.Instantiate(donor);
        definition.name = definition.jsonKey = layout.Key;
        definition.unitName = layout.UnitName;
        definition.bogeyName = "PLATFORM";
        definition.description = layout.Kind == SeaKind.SeaFort
            ? "A fixed offshore defensive fortress with native gun and missile batteries and a compact helicopter/VTOL landing deck."
            : "A fixed offshore oil platform with defensive weapons and a helicopter/VTOL landing deck.";
        definition.shipType = PlatformType;
        definition.code = "SHP";
        definition.shipInfo = new ShipInfo { mass = definition.mass, topSpeed = 0f };
        definition.mapOrient = false;
        definition.unitPrefab = template;
        ship.definition = definition;

        SeaSection padSection = Array.Find(layout.Sections, s => s.Pad);
        Transform point = new GameObject("Sea platform vertical landing point").transform;
        point.SetParent(pad, false);
        point.SetPositionAndRotation(padSection.At + Vector3.up * .05f, Quaternion.Euler(0f, layout.Kind == SeaKind.SeaFort ? 270f : 225f, 0f));
        airbase.center = point;
        airbase.aircraftSelectionTransform = point;

        Transform previewCamera = new GameObject("Sea platform aircraft preview camera").transform;
        previewCamera.SetParent(pad, false);
        previewCamera.position = padSection.At + (layout.Kind == SeaKind.SeaFort
            ? new Vector3(-30f, 16f, -24f) : new Vector3(-26f, 16f, -26f));
        previewCamera.rotation = Quaternion.LookRotation(point.position + Vector3.up * 3f - previewCamera.position, Vector3.up);
        airbase.fixedCameraTransform = previewCamera;
        airbase.runways = Array.Empty<Airbase.Runway>();
        airbase.verticalLandingPoints = new[] { new Airbase.VerticalLandingPoint
        {
            point = point, unitPart = deckPart, approachAngleRange = 80f, size = LandingRadius(layout.Kind)
        } };
        var settings = airbase.airbaseSettings;
        settings.DisplayName = layout.UnitName;
        settings.Disabled = false;

        var aircraft = new List<AircraftDefinition>();
        foreach (AircraftDefinition candidate in encyclopedia.aircraft)
            if (Fits(layout.Kind, candidate)) aircraft.Add(candidate);
        aircraft.Sort((a, b) => string.CompareOrdinal(a.jsonKey, b.jsonKey));
        if (aircraft.Count == 0) throw new InvalidOperationException(layout.Key + " has no compatible vertical aircraft.");
        Hangar hangar = hangars[0];
        hangar.attachedUnit = ship;
        hangar.availableAircraft = aircraft.ToArray();
        hangar.spawnTransform = point;
        hangar.criticalPart = deckPart;
        hangar.waitForOpenBeforeSpawn = false;
        hangar.doors = Array.Empty<HangarDoor>();
        hangar.lights = Array.Empty<HangarLighting>();
    }

    internal static void RegisterDefinitions(Encyclopedia encyclopedia, GameObject[] templates)
    {
        if (Encyclopedia.Lookup == null || encyclopedia.IndexLookup == null) return;
        string categoryKey = PlatformType.ToString();
        Encyclopedia.UnitType category = encyclopedia.shipTypes.Find(t => t.typeName == categoryKey);
        if (category == null)
        {
            category = new Encyclopedia.UnitType { typeName = categoryKey };
            encyclopedia.shipTypes.Add(category);
        }
        GameAssets assets = GameAccess.GameAssetsOrNull;
        if (assets != null) category.typeSprite = assets.hangarSprite_helipad;

        foreach (GameObject template in templates)
        {
            if (template == null) continue;
            var definition = (ShipDefinition)template.GetComponent<Ship>().definition;
            if (category.typeSprite != null) definition.mapIcon = category.typeSprite;
            if (Encyclopedia.Lookup.TryGetValue(definition.jsonKey, out var existing))
            {
                if (existing != definition) throw new InvalidOperationException("Duplicate platform definition " + definition.jsonKey);
                continue;
            }
            if (!encyclopedia.ships.Contains(definition)) encyclopedia.ships.Add(definition);
            ((INetworkDefinition)definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(definition);
            Encyclopedia.Lookup.Add(definition.jsonKey, definition);
        }
    }

    internal static void Disable(GameObject structure)
    {
        foreach (Hangar hangar in structure.GetComponentsInChildren<Hangar>(true)) hangar.selfDisabled = true;
        if (GameAccess.IsServer() && structure.TryGetComponent(out Airbase airbase)) airbase.SetDisabled(true);
    }
}

internal sealed class SeaFire
{
    private readonly GameObject fire, smoke, ball;

    private SeaFire(GameObject fire, GameObject smoke, GameObject ball)
    {
        this.fire = fire;
        this.smoke = smoke;
        this.ball = ball;
    }

    internal static SeaFire Bind(GameObject structure)
    {
        GameObject fire = null, smoke = null, ball = null;
        foreach (FuelTank tank in structure.GetComponentsInChildren<FuelTank>(true))
        {
            fire = fire != null ? fire : tank.fireEffect;
            smoke = smoke != null ? smoke : tank.leakEffect;
            ball = ball != null ? ball : tank.fireball;
        }
        return new SeaFire(fire, smoke, ball);
    }

    internal GameObject Attach(Transform parent, Vector3 local, float scale, bool flame, UnitPart part = null)
    {
        GameObject prefab = flame ? fire : smoke;
        if (prefab == null || parent == null) return null;
        GameObject fx = Object.Instantiate(prefab, parent, false);
        fx.name = flame ? "BS_SeaFlame" : "BS_SeaSmoke";
        fx.transform.SetLocalPositionAndRotation(local, Quaternion.identity);
        fx.transform.localScale = Vector3.one * scale;
        foreach (ParticleSystem system in fx.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule main = system.main;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        }
        if (fx.TryGetComponent(out DamageParticles damage)) damage.fireDamage = 0f;
        damage = fx.GetComponentInChildren<DamageParticles>(true);
        if (damage != null)
        {
            damage.fireDamage = 0f;
            if (part != null) part.AddHostedParticles(damage);
        }
        return fx;
    }

    internal GameObject Ball(Vector3 world, float scale)
    {
        if (ball != null && Datum.origin != null)
        {
            GameObject fx = Object.Instantiate(ball, Datum.origin, false);
            fx.name = "BS_SeaFireball";
            fx.transform.SetPositionAndRotation(world, Quaternion.identity);
            fx.transform.localScale = Vector3.one * scale;
            foreach (DamageParticles damage in fx.GetComponentsInChildren<DamageParticles>(true))
                damage.fireDamage = 0f;
            Object.Destroy(fx, 12f);
            return fx;
        }
        GameObject spawned = ParticleFx.Spawn("fx-fuel-fireball", world, Quaternion.identity, scale);
        if (spawned != null)
            foreach (DamageParticles damage in spawned.GetComponentsInChildren<DamageParticles>(true))
                damage.fireDamage = 0f;
        return spawned;
    }
}

internal sealed class SeaChunk : MonoBehaviour
{
    internal const int MaxLive = 240;
    private const float Life = 240f;
    private static int live;
    private Mesh mesh;
    private float born, life = Life;

    internal static int Live => live;

    internal static void Spawn(Vector3 at, Quaternion rotation, Mesh mesh, Material material, Vector3 velocity,
        float mass, float lifetime = Life)
    {
        if (mesh == null) return;
        if (live >= MaxLive) { Object.Destroy(mesh); return; }
        var go = new GameObject("SeaChunk");
        go.transform.SetParent(Datum.origin, false);
        go.transform.SetPositionAndRotation(at, rotation);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = material;
        Rigidbody body = go.AddComponent<Rigidbody>();
        body.mass = Mathf.Clamp(mass, 20f, 4000f);
        body.drag = 0.05f;
        body.angularDrag = 0.4f;
        body.velocity = velocity;
        body.angularVelocity = Random.insideUnitSphere * 1.2f;
        var chunk = go.AddComponent<SeaChunk>();
        chunk.mesh = mesh;
        chunk.born = Time.time;
        chunk.life = lifetime;
        live++;
    }

    private void Update()
    {
        float age = Time.time - born;
        if (transform.position.y < Datum.LocalSeaY - 1.5f) transform.position += Vector3.down * (Time.deltaTime * 1.2f);
        if (age > life) Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
        mesh = null;
        live--;
    }
}

internal sealed class SeaWreck : MonoBehaviour
{
    private Mesh mesh;
    private float born, seconds, depth, tilt;
    private Vector3 from;
    private Quaternion rotation;

    internal void Configure(SeaStructure owner, SeaFire fire, Mesh mesh, float seconds, float depth, float tilt)
    {
        this.mesh = mesh;
        this.seconds = Mathf.Max(1f, seconds);
        this.depth = depth;
        this.tilt = tilt;

        transform.localPosition += Vector3.down * 8f;
        from = transform.localPosition;
        rotation = transform.localRotation;
        born = Time.time;

        SeaLayout layout = owner != null ? owner.Layout : null;
        if (layout == null || fire == null) return;
        for (int s = 0; s < layout.Sections.Length; s += 4)
        {
            SeaSection section = layout.Sections[s];
            SeaPiece piece = null;
            foreach (SeaPiece candidate in section.Pieces)
                if (candidate.Core) { piece = candidate; break; }
            if (piece == null) continue;
            Vector3 local = section.At + piece.Centre;
            float scale = Mathf.Clamp(piece.Size.magnitude * 0.16f, 2f, 7f);
            fire.Attach(transform, local, scale, true);
            fire.Attach(transform, local + Vector3.up * 2f, scale * 0.8f, false);
        }
    }

    private void Update()
    {
        float age = Time.time - born;
        if (age > seconds + 45f) { Destroy(gameObject); return; }
        float k = Mathf.Clamp01(age / seconds);
        transform.SetLocalPositionAndRotation(from + Vector3.down * (depth * k), rotation * Quaternion.Euler(tilt * k, 8f * k, tilt * 0.6f * k));
    }

    internal void Skip(float seconds) => born -= Mathf.Max(0f, seconds);
    internal float Age => Time.time - born;
    internal float Sink => Mathf.Clamp01((Time.time - born) / seconds);

    private void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
        mesh = null;
    }
}

[DisallowMultipleComponent]
internal sealed class MultiHitPoint : MonoBehaviour
{
    private const float Tick = 0.2f;

    private readonly HitPointModel model = new HitPointModel();
    private readonly List<UnitPart> parts = new List<UnitPart>(64);
    private float next;
    private bool announced;

    public HitPointModel Model => model;
    public IReadOnlyList<HitPoint> Points => model.Points;
    public int Count => model.Count;
    public int BrokenCount => model.BrokenCount;
    public bool AllBroken => model.AllBroken;

    public event Action<int> PointChanged;
    public event Action<int> PointBroken;
    public event Action AllBrokenReached;

    public int Add(string name, UnitPart part, float capacity = 100f, int parent = -1, bool required = true)
    {
        int index = model.Add(name, capacity, parent, required);
        parts.Add(part);
        return index;
    }

    public HitPoint Point(int index) => index >= 0 && index < model.Count ? model.Points[index] : null;
    public UnitPart Part(int index) => index >= 0 && index < parts.Count ? parts[index] : null;

    public float Fraction(int index)
    {
        HitPoint point = Point(index);
        return point != null ? point.Fraction : 0f;
    }

    public void Break(int index)
    {
        if (!model.Break(index)) return;
        PointChanged?.Invoke(index);
        PointBroken?.Invoke(index);
        Announce();
    }

    private void Update()
    {
        if (model.Count == 0 || Time.time < next) return;
        next = Time.time + Tick;
        for (int i = 0; i < model.Count; i++)
        {
            HitPoint point = model.Points[i];
            UnitPart part = parts[i];
            float health = part != null ? part.hitPoints : 0f;
            bool changed = point.Health != health;
            bool broke = model.Observe(i, health);
            if (changed) PointChanged?.Invoke(i);
            if (!broke) continue;
            PointBroken?.Invoke(i);
            Announce();
        }
    }

    private void Announce()
    {
        if (announced || !model.AllBroken) return;
        announced = true;
        AllBrokenReached?.Invoke();
    }
}

internal sealed class SeaPointTag : MonoBehaviour
{
    public int Index;
}
