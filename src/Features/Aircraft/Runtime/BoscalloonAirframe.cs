using System;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// The Boscalloon: a Cricket stripped like the Palaglider's, flown as one body under a hot-air balloon by BoscalloonFlight.
internal static class BoscalloonTemplate
{
    internal static AircraftDefinition Definition { get; private set; }
    private static Encyclopedia catalogue;
    private static NetworkManagerNuclearOption registeredManager;

    internal static bool Is(Unit unit) => unit != null && unit.definition != null && unit.definition.jsonKey == BoscalloonDomain.JsonKey;

    internal static void Unlist(Encyclopedia encyclopedia) =>
        AirframePrefabBank.UnlistFromCatalogue(encyclopedia, BoscalloonDomain.JsonKey, Definition);

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (!MissionProfile.AllowsModule(BoscalloonDomain.Subsystem) || Encyclopedia.Lookup == null || encyclopedia.IndexLookup == null) return;
        if (!AssetStore.Has("BoscaliSummer.Boscalloon.boscalloon.bundle")) return;
        if (!AirframePrefabBank.TryResolveDonor(BoscalloonDomain.DonorKey, out AircraftDefinition donor)) return;
        try
        {
            catalogue = encyclopedia;
            if (Definition == null) Build(donor);
            AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);
            encyclopedia.aircraftAndVehiclesCache = null;
        }
        catch (Exception e)
        {
            Reset();
            PatchGuard.Report("Boscalloon.Registration", e);
        }
    }

    private static void Build(AircraftDefinition donor)
    {
        if (!AirframePrefabBank.TryCloneDonor(donor, BoscalloonDomain.JsonKey, BoscalloonDomain.PrefabHash,
                out GameObject prefab, out AircraftDefinition def, out AircraftParameters p, out Aircraft aircraft))
            return;
        prefab.name = donor.unitPrefab.name; // the engine display looks its engine up by the donor's name
        prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

        Definition = def;
        Definition.unitName = Definition.code = BoscalloonDomain.UnitName;
        Definition.bogeyName = "Balloon";
        Definition.description = "A hot-air balloon with a fan on its basket. Roll clear of roofs and open the throttle: the envelope fills in twelve seconds. " +
            "A third of throttle stays level, more climbs, less sinks. The stick drives the fan forward and back, roll or yaw turns the basket, the brake pulls the vent. " +
            "Unarmed. Bullets go straight through the cloth, but every hole lets hot air out.";
        Definition.mass = BoscalloonDomain.Mass;
        Definition.spawnOffset = new Vector3(0f, BoscalloonDomain.HangHeight, 0f);
        Definition.restRotation = Vector3.zero;
        Definition.length = 2.6f; // packed: this is what has to go through a hangar's door, which does not ask for the height
        Definition.width = 2f;
        Definition.height = BoscalloonDomain.HeightM;
        Definition.radarSize = .04f;
        Definition.value = .1f;
        Definition.manpower = 1;
        Definition.roleIdentity = new RoleIdentity();
        Definition.aircraftInfo = new AircraftInfo
        {
            emptyWeight = BoscalloonDomain.Mass, maxWeight = BoscalloonDomain.Mass, maxSpeed = BoscalloonDomain.FanSpeed * 3.6f, stallSpeed = 0f, maneuverability = .1f,
        };
        p.aircraftName = Definition.unitName;
        p.maxSpeed = p.cornerSpeed = p.PIDReferenceAirspeed = p.takeoffSpeed = p.approachSpeed = p.landingSpeed = p.shortLandingSpeed = BoscalloonDomain.FanSpeed;
        p.takeoffDistance = 5f;
        p.turningRadius = 10f;
        p.DefaultPlayerLoadout = new Loadout();
        p.DefaultFuelLevel = 1f;
        p.HUDExtras = p.physicalHUDExtras = null;
        p.liveries = FactionCatalog.BuildLiveries(donor.aircraftParameters, (PalagliderDomain.Liveries[0], FactionCatalog.Bdf), (PalagliderDomain.Liveries[1], FactionCatalog.Pala));
        Definition.friendlyIcon = Definition.hostileIcon = Definition.mapIcon = BoscalloonVisuals.Picture("icon");
        Definition.mapOrient = false; // round from above, so its picture stands upright
        p.StatusDisplay = PalagliderTemplate.Portrait(donor.aircraftParameters.StatusDisplay, BoscalloonVisuals.Picture("diagram"));
        p.StandardLoadouts = new[] { new StandardLoadout { Name = "Sightseeing", loadout = new Loadout(), FuelRatio = 1f } };

        PalagliderTemplate.Strip(aircraft, BoscalloonDomain.Mass, BoscalloonDomain.FuelMass);
        if (prefab.TryGetComponent(out AeroPart frame)) frame.impactDamage = new ImpactDamage { threshold = 250f, multiplier = .5f }; // m/s2: from 5 m/s it hurts
        PalagliderVisuals.Model model = BoscalloonVisuals.Build(prefab.transform);
        aircraft.exteriorRenderers = Array.Empty<Renderer>();
        aircraft.cockpitViewPoint = PalagliderVisuals.Child("Boscalloon_eye", prefab.transform, model.Points["eye"]);
        CockpitSeatControls seat = aircraft.cockpitViewPoint.gameObject.AddComponent<CockpitSeatControls>();
        seat.hasAuthoredBody = seat.openAir = true;

        MeshCollider hull = prefab.AddComponent<MeshCollider>();
        hull.convex = true;
        hull.sharedMesh = PalagliderVisuals.Shell("Boscalloon_hull", BoscalloonDomain.Outline());
        BoscalloonFlight flight = prefab.AddComponent<BoscalloonFlight>();
        BoscalloonCloth.Install(prefab, model);
        BoscalloonRig.Install(prefab, model);
        BoscalloonAudio.Install(flight, model);
        prefab.AddComponent<PalagliderView>();
        BoscalloonLiverySwapper.Install(prefab, model);
        CockpitGlass.Install(aircraft, aircraft.GetComponent<UnitPart>(), model.Nodes, BoscalloonDomain.JsonKey);
    }

    internal static void Reset()
    {
        if (Definition != null && Definition.aircraftParameters != null)
        {
            GameObject status = Definition.aircraftParameters.StatusDisplay;
            if (status != null && status.transform.parent == AirframePrefabBank.Root) Object.Destroy(status);
        }
        AircraftDefinition def = Definition;
        AirframePrefabBank.Teardown(ref catalogue, ref def, BoscalloonDomain.JsonKey, ref registeredManager);
        Definition = null;
        BoscalloonVisuals.Release();
    }
}

// Flies the body from BoscalloonDomain. BoscalloonRig and BoscalloonEnvelope show it.
internal sealed class BoscalloonFlight : MonoBehaviour
{
    private const float FillTime = 12f, PackTime = 9f, CollapseTime = 7f, FanTime = .8f, GustTime = 1.2f, RayUp = .3f;

    private Aircraft aircraft;
    private Rigidbody body;
    private UnitPart frame;
    private Vector3 wind;
    private BoscalloonAir air;
    private bool awake, told;
    private float sound; // the basket's hit points when it was whole

    internal readonly BoscalloonHoles Holes = new BoscalloonHoles();
    internal float Fill => air.Fill;
    internal float Heat => air.Heat;
    internal float Vent => air.Vent;
    internal bool Fire => air.Fire;
    internal float Fan { get; private set; } // -1 back to 1 forward
    internal int Contacts { get; private set; }
    internal bool Grounded => Ours ? Contacts > 0 : aircraft.radarAlt < BoscalloonDomain.Down;
    internal Vector3 Wind => wind;

    // On the selection screen the game drives nothing itself, and without its castors it would drop through the floor.
    private bool Ours => aircraft.LocalSim || !aircraft.networked;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        body = GetComponent<Rigidbody>();
        frame = GetComponent<UnitPart>();
        sound = Mathf.Max(frame.hitPoints, 1f);
    }

    // The solid parts always weigh the same; the air in the envelope has to be moved along with them.
    internal void SetMass()
    {
        body.mass = BoscalloonDomain.Mass + BoscalloonDomain.AirMass * air.Fill;
        body.automaticCenterOfMass = body.automaticInertiaTensor = false;
        body.centerOfMass = Vector3.zero;
        body.inertiaTensor = BoscalloonDomain.Inertia(air.Fill);
        body.inertiaTensorRotation = Quaternion.identity;
        body.linearDamping = body.angularDamping = 0f;
        body.interpolation = RigidbodyInterpolation.Interpolate;
    }

    // shortcut: other players' balloons work out fill, heat and tears from the synced inputs and hits; whoever joins later sees whole cloth
    private void FixedUpdate()
    {
        bool ours = Ours;
        if (ours && body.isKinematic) return;
        float dt = Time.fixedDeltaTime, density = aircraft.GetAirDensity();
        ControlInputs input = aircraft.GetInputs();
        bool alone = aircraft.disabled || aircraft.pilots[0].ejected;
        if (alone) input.throttle = input.pitch = input.roll = input.yaw = input.brake = 0f;
        Vector3 blow = aircraft.GetWindVelocity();
        if (!awake)
        {
            awake = true;
            wind = blow;
            if (aircraft.radarAlt > 1f) air = new BoscalloonAir { Fill = 1f, Heat = BoscalloonDomain.LevelHeat(density) };
        }
        wind = Vector3.Lerp(wind, blow, dt / GustTime);
        bool grounded = Grounded;
        Fan = Mathf.MoveTowards(Fan, aircraft.Ignition ? Mathf.Clamp(input.pitch, -1f, 1f) : 0f, dt / FanTime);
        float climb = body.linearVelocity.y;
        Breathe(input, density, climb, grounded, !alone && aircraft.Ignition, dt);
        if (!ours) return;

        SetMass();
        Vector3 past = body.linearVelocity - wind, fan = transform.forward * (BoscalloonDomain.Fan(Fan, Vector3.Dot(past, transform.forward)) * (grounded ? .33f : 1f));
        Vector3 push = BoscalloonDomain.Push(density, air.Heat, air.Fill, past, fan, grounded, aircraft.disabled);
        Vector3 torque = BoscalloonDomain.Right(transform.InverseTransformDirection(Vector3.up), transform.InverseTransformDirection(push - fan),
            transform.InverseTransformDirection(body.angularVelocity), input.yaw + input.roll, air.Fill, grounded);
        body.AddForce(push);
        body.AddRelativeTorque(torque);

        Contacts = 0;
        bool braked = input.brake > .5f || input.throttle < .02f && Mathf.Abs(Fan) < .05f;
        foreach (Vector3 castor in BoscalloonDomain.Castors)
        {
            Vector3 axle = transform.TransformPoint(castor);
            if (!Physics.Raycast(axle + transform.up * RayUp, -transform.up, out RaycastHit hit, RayUp + BoscalloonDomain.CastorRadius, PhysicsLayers.OnlySolid, QueryTriggerInteraction.Ignore)) continue;
            Contacts++;
            Vector3 slip = body.GetPointVelocity(hit.point);
            if (hit.rigidbody != null) slip -= hit.rigidbody.GetPointVelocity(hit.point);
            body.AddForceAtPosition(BoscalloonDomain.Castor(RayUp + BoscalloonDomain.CastorRadius - hit.distance, slip, hit.normal, braked, air.Fill), hit.point);
        }
    }

    // Filling and packing, burner and vent, and what the holes let out.
    private void Breathe(ControlInputs input, float density, float climb, bool grounded, bool manned, float dt)
    {
        bool packing = false, down = grounded || aircraft.radarAlt < BoscalloonDomain.Down;
        if (aircraft.disabled) air.Fill = Mathf.MoveTowards(air.Fill, 0f, dt / CollapseTime);
        else if (grounded && manned && input.throttle > .05f && air.Fill < 1f)
        {
            if (air.Fill > .5f || Clear()) air.Fill = Mathf.MoveTowards(air.Fill, 1f, dt / FillTime);
            else if (!told && GameManager.IsLocalAircraft(aircraft)) SceneSingleton<AircraftActionsReport>.i.ReportText("No room for the envelope: roll clear", 3f);
            told = true;
        }
        else if (down && input.throttle < .02f && input.brake > .5f && air.Fill > 0f)
        {
            packing = true;
            air.Fill = Mathf.MoveTowards(air.Fill, 0f, dt / PackTime);
            if (air.Fill == 0f) Holes.Mend(); // sewn up while it is packed
        }
        if (input.throttle < .02f) told = false;

        float wanted = BoscalloonDomain.Climb(input.throttle, input.brake, aircraft.radarAlt, grounded);
        float aim = packing || air.Fill <= 0f ? 0f : BoscalloonDomain.Aim(density, climb, wanted, air.Fill, BoscalloonDomain.Settles(wanted, aircraft.radarAlt, grounded));
        bool gas = manned && air.Fill > 0f && !packing && (!air.Fire || !Ours || aircraft.UseFuel(BoscalloonDomain.FuelFlow * dt));
        air.Step(density, aim, Holes.Leak(density, air.Heat), gas, dt);
        Holes.Tear(grounded ? 0f : air.Fill, dt);
        float hurt = 1f - Mathf.Clamp01(frame.hitPoints / sound);
        if (Ours && hurt > .2f) aircraft.UseFuel(.25f * hurt * hurt * dt); // the bottles leak
    }

    // Room over the basket for the whole balloon.
    private bool Clear()
    {
        Vector3 middle = transform.position + Vector3.up * 13.4f;
        return !Physics.CheckSphere(middle, 8.4f, PhysicsLayers.OnlySolid, QueryTriggerInteraction.Ignore) &&
            !Physics.Raycast(transform.position + Vector3.up * 2.4f, Vector3.up, 12f, PhysicsLayers.OnlySolid, QueryTriggerInteraction.Ignore);
    }
}

// The envelope as something to shoot at. It has no armour and costs the balloon no hit points: a hit only leaves a hole, at the same
// place on every computer, and BoscalloonFlight loses the hot air that goes out through it.
internal sealed class BoscalloonCloth : MonoBehaviour, IDamageable
{
    private const float Centre = 13f;
    private static readonly ArmorProperties None = new ArmorProperties();

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private BoscalloonFlight flight;
    [SerializeField] private MeshCollider shape;
    private DamageableIndex index;

    // What the game is letting go off right now; IDamageable is only told how hard it hits (BoscalloonPatches).
    private static Vector3 roundAt, roundWay, blastAt;
    private static float blastPower;
    private static int roundFrame = -1, blastFrame = -1;

    internal static void Round(Vector3 at, Vector3 way) { roundAt = at; roundWay = way; roundFrame = Time.frameCount; }
    internal static void Blast(Vector3 at, float power) { blastAt = at; blastPower = Mathf.Pow(Mathf.Max(power, 0f), 1f / 3f); blastFrame = Time.frameCount; }

    internal static void Install(GameObject prefab, PalagliderVisuals.Model model)
    {
        Transform at = PalagliderVisuals.Child("Boscalloon_cloth", prefab.transform, new Vector3(0f, Centre, 0f));
        BoscalloonCloth cloth = at.gameObject.AddComponent<BoscalloonCloth>();
        cloth.aircraft = prefab.GetComponent<Aircraft>();
        cloth.flight = prefab.GetComponent<BoscalloonFlight>();
        cloth.shape = at.gameObject.AddComponent<MeshCollider>();
        cloth.shape.convex = true;
        const int Round = 16;
        int[] rows = { 0, 4, 9, 12, 14, 16, 18, 20, 22, 24, 26, 28, 30 };
        var corners = new Vector3[rows.Length * Round];
        for (int i = 0; i < corners.Length; i++) corners[i] = BoscalloonDomain.Spot(new Vector2(i % Round / (float)Round, rows[i / Round] / (BoscalloonDomain.Rows - 1f) * BoscalloonDomain.Cloth)) - Vector3.up * Centre;
        cloth.shape.sharedMesh = PalagliderVisuals.Shell("Boscalloon_cloth", corners);
        cloth.shape.enabled = false;
    }

    private void Awake() => index = aircraft.RegisterDamageable(this);

    private void FixedUpdate()
    {
        bool full = flight.Fill > .6f;
        if (shape.enabled != full) shape.enabled = full;
    }

    public void TakeDamage(float pierce, float blast, float affected, float fire, float impact, PersistentID dealer)
    {
        if (!aircraft.IsServer || flight.Fill < .5f) return;
        if (dealer.IsValid && dealer != aircraft.persistentID) aircraft.RecordDamage(dealer, .5f);
        Transform root = aircraft.transform;
        if (pierce > 0f && roundFrame == Time.frameCount)
        {
            float half = BoscalloonDomain.ShotHole(pierce);
            if (!BoscalloonDomain.Pierce(root.InverseTransformPoint(roundAt), root.InverseTransformDirection(roundWay), 60f, out Vector2 enters, out Vector2 leaves)) return;
            Open(enters, half, false);
            if (leaves != default) Open(leaves, half * 1.4f, false);
            return;
        }
        blast *= affected;
        if (blast > 0f && blastFrame == Time.frameCount)
        {
            Vector3 from = root.InverseTransformPoint(blastAt);
            Vector2 at = BoscalloonDomain.Facing(from);
            Open(at, BoscalloonDomain.BlastHole(blastPower, Vector3.Distance(BoscalloonDomain.Spot(at), from)), true);
            return;
        }
        // a shock wave from far away, a laser, or fire: only the attacker's direction is known
        float strength = blast + fire;
        if (strength <= 0f) return;
        Vector3 side = UnitRegistry.TryGetUnit(dealer, out Unit unit) && unit != null ? root.InverseTransformPoint(unit.transform.position) : UnityEngine.Random.onUnitSphere * 30f + Vector3.up * Centre;
        Open(BoscalloonDomain.Facing(side), Mathf.Clamp(.05f * Mathf.Sqrt(strength), .03f, 2.5f), true);
    }

    // The four numbers a damage message has room for carry the hole. ApplyDamage reads them back on every computer.
    private void Open(Vector2 at, float half, bool burnt)
    {
        if (half >= .02f) aircraft.RpcDamage(index, new DamageInfo(half, burnt ? 1f : 0f, at.x, at.y));
    }

    public void ApplyDamage(float half, float burnt, float turn, float along)
    {
        if (burnt > 0f) flight.Holes.Burst(new Vector2(turn, along), half);
        else flight.Holes.Shot(new Vector2(turn, along), half);
        if (TryGetComponent(out BoscalloonRip rip)) rip.Play(half);
    }

    // Fourteen storeys of cloth catch every shock wave: it is pushed away and the basket swings after it.
    public void TakeShockwave(Vector3 origin, float overpressure, float power)
    {
        Rigidbody body = aircraft.rb;
        if (!aircraft.LocalSim || flight.Fill < .5f || body == null || body.isKinematic) return;
        float shove = Mathf.Min(Mathf.Min(power * power * 3f, 105f) * overpressure, 3.5f * body.mass);
        body.AddForceAtPosition((transform.position - origin).normalized * shove, transform.position - transform.up * (Centre * .75f), ForceMode.Impulse);
    }

    public void Break(Vector3 velocity, Vector3 relativePos) { }
    public ArmorProperties GetArmorProperties() => None;
    public Unit GetUnit() => aircraft;
    public float GetMass() => 120f;
    public Transform GetTransform() => transform;
}
