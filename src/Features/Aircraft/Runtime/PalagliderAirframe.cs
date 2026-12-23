using System;
using System.Collections.Generic;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.PhysicalHUD;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// The Palaglider: a Cricket with its art, wings, engine and gear switched off, flown as one light body by PalagliderFlight.
internal static class PalagliderTemplate
{
    internal static AircraftDefinition Definition { get; private set; }
    private static Encyclopedia catalogue;
    private static ClientObjectManager registeredManager;
    private static GameObject holder;

    internal static bool Is(Unit unit) => unit != null && unit.definition != null && unit.definition.jsonKey == PalagliderDomain.JsonKey;

    internal static void Unlist(Encyclopedia encyclopedia) =>
        encyclopedia.aircraft.RemoveAll(d => d != null && d.jsonKey == PalagliderDomain.JsonKey);

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (!MissionProfile.AllowsModule(PalagliderDomain.Subsystem) || Encyclopedia.Lookup == null || encyclopedia.IndexLookup == null) return;
        if (!Encyclopedia.Lookup.TryGetValue(PalagliderDomain.DonorKey, out UnitDefinition found) || found is not AircraftDefinition donor) return;
        try
        {
            catalogue = encyclopedia;
            if (Definition == null) Build(donor);
            NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
            ClientObjectManager objects = manager != null ? manager.ClientObjectManager : null;
            if (objects != null && registeredManager != objects)
            {
                objects.RegisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
                registeredManager = objects;
            }
            if (!encyclopedia.aircraft.Contains(Definition)) encyclopedia.aircraft.Add(Definition);
            if (!encyclopedia.IndexLookup.Contains(Definition))
            {
                ((INetworkDefinition)Definition).LookupIndex = encyclopedia.IndexLookup.Count;
                encyclopedia.IndexLookup.Add(Definition);
            }
            Encyclopedia.Lookup[PalagliderDomain.JsonKey] = Definition;
            encyclopedia.aircraftAndVehiclesCache = null;
        }
        catch (Exception e)
        {
            Reset();
            PatchGuard.Report("Palaglider.Registration", e);
        }
    }

    private static void Build(AircraftDefinition donor)
    {
        holder = new GameObject("PalagliderTemplates");
        holder.SetActive(false);
        Object.DontDestroyOnLoad(holder);
        GameObject prefab = Object.Instantiate(donor.unitPrefab, holder.transform);
        prefab.name = donor.unitPrefab.name; // the engine display looks its engine up by the donor's name
        prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        prefab.GetComponent<NetworkIdentity>().PrefabHash = PalagliderDomain.PrefabHash;

        Definition = Object.Instantiate(donor);
        Definition.name = Definition.jsonKey = Definition.WorkshopTag = PalagliderDomain.JsonKey;
        Definition.unitName = Definition.code = PalagliderDomain.UnitName;
        Definition.bogeyName = "Paraglider";
        Definition.description = "A paramotor on three wheels. Slow and unarmed: it is for looking at the view. " +
            "Full power to roll, pull a little to lift off, ease back to a third to stay level.";
        Definition.unitPrefab = prefab;
        Definition.mass = PalagliderDomain.Mass;
        Definition.spawnOffset = new Vector3(0f, PalagliderDomain.HangHeight, 0f);
        Definition.restRotation = Vector3.zero;
        Definition.length = PalagliderDomain.LengthM;
        Definition.width = PalagliderDomain.SpanM;
        Definition.height = PalagliderDomain.HeightM;
        Definition.radarSize = .05f;
        Definition.value = .1f;
        Definition.manpower = 1;
        Definition.roleIdentity = new RoleIdentity();
        Definition.aircraftInfo = new AircraftInfo
        {
            emptyWeight = PalagliderDomain.Mass, maxWeight = PalagliderDomain.Mass, maxSpeed = PalagliderDomain.FastSpeed * 3.6f,
            stallSpeed = PalagliderDomain.StallSpeed * 3.6f, maneuverability = 1f,
        };
        AircraftParameters p = Definition.aircraftParameters = Object.Instantiate(donor.aircraftParameters);
        p.name = PalagliderDomain.JsonKey + "_Parameters";
        p.aircraftName = Definition.unitName;
        p.airfoils = donor.aircraftParameters.airfoils; // the jobs system numbers the original instances
        p.maxSpeed = PalagliderDomain.FastSpeed;
        p.cornerSpeed = p.PIDReferenceAirspeed = PalagliderDomain.TrimSpeed;
        p.takeoffSpeed = p.approachSpeed = p.landingSpeed = p.shortLandingSpeed = PalagliderDomain.TrimSpeed;
        p.takeoffDistance = 40f;
        p.turningRadius = 25f;
        p.DefaultPlayerLoadout = new Loadout();
        p.DefaultFuelLevel = 1f;
        p.HUDExtras = p.physicalHUDExtras = null; // no head-up display, and with it no radar receiver and no stall voice
        p.liveries = new List<AircraftParameters.Livery> { new AircraftParameters.Livery { name = "White and blue", assetReference = donor.aircraftParameters.liveries[0].assetReference } };
        Definition.friendlyIcon = Definition.hostileIcon = Definition.mapIcon = PalagliderVisuals.Picture("icon");
        Definition.mapOrient = true;
        p.StatusDisplay = Portrait(donor.aircraftParameters.StatusDisplay);
        p.StandardLoadouts = new[] { new StandardLoadout { Name = "Sightseeing", loadout = new Loadout(), FuelRatio = 1f } };

        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        ((Unit)aircraft).definition = Definition;
        Strip(aircraft);
        PalagliderVisuals.Model model = PalagliderVisuals.Build(prefab.transform);
        aircraft.exteriorRenderers = Array.Empty<Renderer>(); // the pilot's helmet hides itself: from inside it still throws its shadow
        Transform eye = PalagliderVisuals.Child("Palaglider_eye", prefab.transform, model.Points["eye"]);
        aircraft.cockpitViewPoint = eye;
        CockpitSeatControls seat = eye.gameObject.AddComponent<CockpitSeatControls>();
        seat.hasAuthoredBody = seat.openAir = true;

        MeshCollider hull = prefab.AddComponent<MeshCollider>();
        hull.convex = true;
        hull.sharedMesh = PalagliderVisuals.Shell();
        PalagliderFlight flight = prefab.AddComponent<PalagliderFlight>();
        PalagliderAudio.Install(flight, PalagliderRig.Install(prefab, model, flight), model.Nodes["rotor"]);
        prefab.AddComponent<PalagliderView>();
    }

    // The status display shows it whole: it has no parts to lose one by one.
    private static GameObject Portrait(GameObject donor)
    {
        GameObject display = Object.Instantiate(donor, holder.transform);
        StatusDisplay status = display.GetComponent<StatusDisplay>();
        foreach (PartStatusDisplay part in status.statusDisplays)
            if (part.partImage != null && part.partImage != status.aircraftBackground) part.partImage.enabled = false;
        status.statusDisplays = new List<PartStatusDisplay>();
        status.aircraftBackground.sprite = PalagliderVisuals.Picture("diagram");
        status.aircraftBackground.preserveAspect = true;
        return display;
    }

    // The donor keeps its scripts, which the HUD, crew and damage code expect, but shows, lifts, drives and hits nothing.
    private static void Strip(Aircraft aircraft)
    {
        GameObject root = aircraft.gameObject;
        foreach (LODGroup lod in root.GetComponentsInChildren<LODGroup>(true)) lod.enabled = false;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            // Without a mesh it stays hidden when the crew, view or damage code switches renderers back on.
            r.enabled = false;
            if (r is SkinnedMeshRenderer skinned) skinned.sharedMesh = null;
            if (r.TryGetComponent(out MeshFilter filter)) filter.sharedMesh = null;
        }
        foreach (Light light in root.GetComponentsInChildren<Light>(true)) light.range = 0f; // switched off, the gear code turns it on again
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true)) c.enabled = false;
        foreach (AeroPart part in root.GetComponentsInChildren<AeroPart>(true))
        {
            part.SetWingArea(0f);
            part.dragArea = 0f;
            part.centerOfLift = Vector3.zero;
        }
        // The one collider left is the hull on the root, and no Cricket part is critical: without this nothing downs it.
        if (root.TryGetComponent(out AeroPart frame))
        {
            frame.criticalPart = true;
            frame.armorProperties = new ArmorProperties(); // cloth, tubes and a pilot: none of the Cricket's armour
            frame.impactDamage = new ImpactDamage(); // a hard landing still costs nothing
        }
        // Gone, not disabled: a leg switches itself back on at spawn, 0.7 m deep in the runway, and throws the frame into the sky.
        foreach (LandingGear leg in root.GetComponentsInChildren<LandingGear>(true)) Object.DestroyImmediate(leg);
        // The donor's cockpit screen would start up with its jingle, and its lamps would shout about the ground.
        foreach (global::Cockpit panel in root.GetComponentsInChildren<global::Cockpit>(true)) Object.DestroyImmediate(panel);
        foreach (CockpitWarningLights lamps in root.GetComponentsInChildren<CockpitWarningLights>(true)) Object.DestroyImmediate(lamps);
        foreach (Behaviour part in root.GetComponentsInChildren<Behaviour>(true))
            if (part is ConstantSpeedProp || part is TurbineEngine || part is Transmission || part is ControlSurface ||
                part is HighLiftDevice || part is Animator || part is VaporEffect || part is NavLights) part.enabled = false;
        foreach (FlareEjector flare in root.GetComponentsInChildren<FlareEjector>(true)) flare.ammo = 0; // disabling it does not stop Fire
        FuelTank[] tanks = root.GetComponentsInChildren<FuelTank>(true);
        foreach (FuelTank tank in tanks) tank.fuelCapacity = PalagliderDomain.FuelMass / tanks.Length;
        GroundBinding.SetMass(root, PalagliderDomain.Mass - PalagliderDomain.FuelMass); // what the selection screen adds up
        aircraft.weaponManager.hardpointSets = Array.Empty<HardpointSet>();
        aircraft.groundEquipment = Array.Empty<GameObject>();
        aircraft.cockpitRenderers = Array.Empty<Renderer>();
        if (aircraft.pilots.Length > 1)
        {
            for (int i = 1; i < aircraft.pilots.Length; i++) aircraft.pilots[i].gameObject.SetActive(false);
            aircraft.pilots = new[] { aircraft.pilots[0] };
        }
        aircraft.pilots[0].ejectionSeat = false; // the pilot jumps off by hand
    }

    // Offered wherever the Cricket is, to players only (AircraftCapabilityState.PlayersOnly).
    internal static void IncludeInHangar(Hangar hangar)
    {
        AircraftDefinition[] available = hangar != null ? hangar.availableAircraft : null;
        if (Definition == null || available == null) return;
        bool offered = MissionProfile.AllowsModule(PalagliderDomain.Subsystem) &&
            Array.Exists(available, d => d != null && d.jsonKey == PalagliderDomain.DonorKey);
        hangar.availableAircraft = AirframeAvailability.SetListed(available, Definition, offered);
    }

    internal static void Reset()
    {
        if (Definition != null)
        {
            if (catalogue != null)
            {
                Unlist(catalogue);
                catalogue.aircraftAndVehiclesCache = null;
                Cb43Template.DropIndex(catalogue, Definition);
            }
            Encyclopedia.Lookup?.Remove(PalagliderDomain.JsonKey);
            if (registeredManager != null && Definition.unitPrefab != null)
                registeredManager.UnregisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
            Object.Destroy(Definition.aircraftParameters);
            Object.Destroy(Definition);
            Definition = null;
        }
        if (holder != null) Object.Destroy(holder);
        holder = null;
        registeredManager = null;
        catalogue = null;
        PalagliderVisuals.Release();
    }
}

// Flies the body from PalagliderDomain. PalagliderRig shows it.
internal sealed class PalagliderFlight : MonoBehaviour
{
    private const float SpoolTime = 1.5f, GustTime = .5f, RayUp = .3f, RoofAbove = 9f, Neck = .09f; // from the neck's axis forward to the eyes

    private Aircraft aircraft;
    private Rigidbody body;
    private Transform eye;
    private Vector3 wind, eyeAt;
    private PalagliderEngine engine;
    private bool awake;

    internal float Power { get; private set; }
    internal float Wing { get; private set; }
    internal float OnWheels { get; private set; }
    internal int Contacts { get; private set; }
    internal float Left { get; private set; } // brakes and speed bar, 0 to 1
    internal float Right { get; private set; }
    internal float Bar { get; private set; }
    internal bool OnTarmac { get; private set; }
    internal PalagliderEngine Engine => engine;

    // On the selection screen the game drives nothing itself, and without its wheels it would drop through the floor.
    private bool Ours => aircraft.LocalSim || !aircraft.networked;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        body = GetComponent<Rigidbody>();
        eye = aircraft.cockpitViewPoint;
        eyeAt = eye.localPosition;
    }

    // The game sums the donor's part masses whenever it changes physics detail; the airframe weighs what the blueprint says.
    internal void SetMass()
    {
        body.mass = PalagliderDomain.Mass;
        body.automaticCenterOfMass = body.automaticInertiaTensor = false;
        body.centerOfMass = PalagliderDomain.CenterOfMass;
        body.inertiaTensor = PalagliderDomain.Inertia;
        body.inertiaTensorRotation = Quaternion.identity;
        body.linearDamping = body.angularDamping = 0f;
        body.interpolation = RigidbodyInterpolation.Interpolate;
    }

    private void FixedUpdate()
    {
        if (!Ours || body.isKinematic) return;
        if (body.mass != PalagliderDomain.Mass || body.centerOfMass != PalagliderDomain.CenterOfMass) SetMass();
        float dt = Time.fixedDeltaTime;
        ControlInputs input = aircraft.GetInputs();
        if (aircraft.disabled || aircraft.pilots[0].ejected) input.throttle = input.pitch = input.roll = input.yaw = 0f; // nobody holds anything
        Vector3 blow = aircraft.GetWindVelocity();
        if (!awake)
        {
            awake = true;
            wind = blow;
            bool flying = aircraft.radarAlt > 1f;
            Wing = flying ? 1f : 0f;
            Power = flying ? input.throttle : 0f;
            if (flying) engine = PalagliderEngine.Turning;
        }
        // Lying on its side or back: the propeller has hit the ground and the wing comes down.
        bool tipped = Contacts == 0 && transform.up.y < .5f && aircraft.radarAlt < .5f;
        Throttle(input.throttle, !tipped && aircraft.Ignition, dt);
        wind = Vector3.Lerp(wind, blow, dt / GustTime); // a gust fills or empties the wing over half a second

        Vector3 up = transform.InverseTransformDirection(Vector3.up);
        Vector3 spin = transform.InverseTransformDirection(body.angularVelocity);
        Vector3 air = transform.InverseTransformDirection(body.linearVelocity - wind);
        float speed = air.magnitude;
        float turn = Steer(input);
        PalagliderDomain.Load load = PalagliderDomain.Forces(air, spin, aircraft.GetAirDensity(), Power, Left, Right, Bar, Wing, OnWheels);
        Vector3 force = load.Force;
        Vector3 torque = load.Torque + PalagliderDomain.Servos(spin, up, speed, turn, Power, Wing * (1f - OnWheels));

        Contacts = 0;
        float rolling = 0f; // over the ground, not through the air: wind alone must not lift the wing of a parked trike
        for (int i = 0; i < 3; i++)
        {
            Vector3 axle = transform.TransformPoint(PalagliderDomain.Wheels[i]);
            if (!Physics.Raycast(axle + transform.up * RayUp, -transform.up, out RaycastHit hit, RayUp + PalagliderDomain.WheelRadius,
                PhysicsLayers.OnlySolid, QueryTriggerInteraction.Ignore)) continue;
            Contacts++;
            OnTarmac = hit.collider.sharedMaterial != GameAssets.i.terrainMaterial;
            Vector3 slip = body.GetPointVelocity(hit.point);
            if (hit.rigidbody != null) slip -= hit.rigidbody.GetPointVelocity(hit.point);
            rolling = Mathf.Max(rolling, slip.magnitude);
            Vector3 push = PalagliderDomain.WheelForce(RayUp + PalagliderDomain.WheelRadius - hit.distance, transform.InverseTransformDirection(slip),
                transform.InverseTransformDirection(hit.normal), i == PalagliderDomain.NoseWheel ? PalagliderDomain.Steer(input.yaw, speed) : 0f,
                i == PalagliderDomain.NoseWheel ? 0f : Mathf.Clamp01(input.brake));
            force += push;
            torque += Vector3.Cross(transform.InverseTransformPoint(hit.point) - PalagliderDomain.CenterOfMass, push);
        }
        OnWheels = Mathf.MoveTowards(OnWheels, Contacts > 0 ? 1f : 0f, dt / .5f);
        // under a hangar's roof the wing stays down, however fast it rolls
        bool roof = Contacts > 0 && Wing < 1f && Physics.Raycast(transform.position, Vector3.up, RoofAbove, PhysicsLayers.OnlySolid, QueryTriggerInteraction.Ignore);
        Wing = PalagliderDomain.Inflate(Wing, roof || tipped ? 0f : rolling, Contacts > 0 || tipped, dt);
        body.AddRelativeForce(force);
        body.AddRelativeTorque(torque);
    }

    // The game's engine key is the kill switch.
    private void Throttle(float asked, bool on, float dt)
    {
        bool fuel = on && (!engine.Running || aircraft.UseFuel(PalagliderDomain.FuelFlow(Power) * dt));
        Power = Mathf.MoveTowards(Power, engine.Step(asked, fuel, dt), dt / SpoolTime);
    }

    private float Steer(ControlInputs input)
    {
        float turn = PalagliderDomain.Turning(input.pitch, input.roll);
        PalagliderDomain.Controls(input.pitch, turn, out float left, out float right, out float bar);
        Left = left;
        Right = right;
        Bar = bar;
        return turn;
    }

    private void Update()
    {
        // shortcut: other players' gliders guess power, wing and wheels from the synced inputs and speed; sync them if a mismatch shows
        if (!Ours)
        {
            ControlInputs input = aircraft.GetInputs();
            Steer(input);
            Power = Mathf.MoveTowards(Power, engine.Step(input.throttle, aircraft.Ignition, Time.deltaTime), Time.deltaTime / SpoolTime);
            OnWheels = Mathf.MoveTowards(OnWheels, aircraft.radarAlt < .3f ? 1f : 0f, Time.deltaTime / .5f);
            Wing = PalagliderDomain.Inflate(Wing, aircraft.speed, aircraft.radarAlt < .3f, Time.deltaTime);
        }
        TurnHead();
    }

    // The cockpit camera hangs on the eye. The head stays level while power tips the frame back, but leans with it in turns.
    private void TurnHead()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.followingUnit != aircraft || cam.currentState != cam.cockpitState) return;
        Quaternion view = cam.transform.localRotation;
        float pan = Mathf.DeltaAngle(0f, view.eulerAngles.y), tilt = Mathf.DeltaAngle(0f, view.eulerAngles.x);
        float nose = Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg * Mathf.Clamp01(1f + tilt / 65f); // looking up, follow the wing
        eye.localRotation = Quaternion.Euler(nose, 0f, 0f) * Quaternion.Euler(PalagliderDomain.HeadTilt(tilt, pan), pan, 0f) * Quaternion.Inverse(view);
        // Looking aside, the game moves the head up to 20 cm that way, into the risers. Here it turns on its neck instead.
        float aside = .2f * Mathf.Clamp01(Mathf.Abs(pan * .015f) - .5f) * Mathf.Sign(pan), turned = pan * Mathf.Deg2Rad;
        eye.localPosition = eyeAt + new Vector3(Mathf.Sin(turned), 0f, Mathf.Cos(turned) - 1f) * Neck - eye.localRotation * new Vector3(aside, 0f, 0f);
    }
}

// No jet's glass in front of the eyes: a paramotor pilot has the view and the instrument on the knee. The game puts its own
// displays back by itself as soon as another camera or aircraft takes over.
[DefaultExecutionOrder(1000)]
internal sealed class PalagliderView : MonoBehaviour
{
    private Aircraft aircraft;

    private void Awake() => aircraft = GetComponent<Aircraft>();

    private void LateUpdate()
    {
        CombatHUD combat = SceneSingleton<CombatHUD>.i;
        if (combat != null && combat.threatList.currentAircraft == aircraft) combat.threatList.Clear(); // nothing on board to sound a missile alarm
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.followingUnit != aircraft || cam.currentState != cam.cockpitState) return;
        PhysicalHUDRoot glass = SceneSingleton<PhysicalHUDRoot>.i;
        if (glass != null && glass.HUDOverlayCamera != null) glass.HUDOverlayCamera.enabled = false;
        FlightHud hud = SceneSingleton<FlightHud>.i;
        if (hud != null && hud.canvas.gameObject.activeSelf) FlightHud.EnableCanvas(false);
    }
}
