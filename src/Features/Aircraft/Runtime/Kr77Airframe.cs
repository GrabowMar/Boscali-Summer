using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Builds the KR-77 Krechet from the stock KR-67 Ifrit (Multirole1): single 3rd-stream adaptive-cycle engine with 3D-TVC,
/// 30 structural AeroParts (12,050 kg OEW), 3-position compression-lift folding wingtips, forward-retracting tricycle gear,
/// internal ventral &amp; side bays, 6th-gen Peresvet-K / Shtit-K / Vektor-R systems, panoramic 3-MFD cockpit, and QUALITY.md damage/LOD wiring.
/// </summary>
internal static class Kr77Template
{
    internal const string Key = Kr77Domain.JsonKey;
    internal const string DonorKey = Kr77Domain.DonorKey;
    internal const string Subsystem = Kr77Domain.Subsystem;

    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static bool Is(Aircraft aircraft) =>
        aircraft != null && aircraft.definition != null && aircraft.definition.jsonKey == Key;

    internal static void PrepareAeroPart(AeroPart part) => Cb43Template.PrepareAeroPart(part);

    internal static void Unlist(Encyclopedia encyclopedia) =>
        AirframePrefabBank.UnlistFromCatalogue(encyclopedia, Key, Definition);

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Subsystem) || !Kr77Visuals.HasBundlePrefab) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!AirframePrefabBank.TryResolveDonor(DonorKey, out AircraftDefinition donor)) return;
            Build(encyclopedia, donor);
        }
        if (Definition == null) return;
        catalogue = encyclopedia;

        AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);
        Debug.Log("[KR77] Registered " + Definition.unitName + " (" + Key + ") from donor " + DonorKey + ".");
    }

    internal static void Reset()
    {
        AircraftDefinition def = Definition;
        AirframePrefabBank.Teardown(ref catalogue, ref def, Key, ref registeredManager);
        Definition = null;
        Kr77Visuals.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        if (!AirframePrefabBank.TryCloneDonor(donor, Key, Kr77Domain.PrefabHash,
                out GameObject prefab, out AircraftDefinition definition, out AircraftParameters parameters, out Aircraft aircraft))
            return;

        Describe(definition, parameters);

        Dictionary<string, Transform> nodes = Kr77Visuals.InstallModel(aircraft);
        Kr77Systems systems = prefab.AddComponent<Kr77Systems>();
        Dictionary<string, AeroPart> parts = BuildParts(aircraft, parameters, nodes, systems);
        LandingGear nose = FitGear(aircraft, parts, nodes, systems);
        Turbojet engine = FitEngine(aircraft, parts, nodes, systems);
        FitSensors(aircraft, parts, nodes);
        TuneAutopilot(aircraft, nose);
        Kr77Weapons.Fit(encyclopedia, aircraft, parameters, parts, nodes, systems);
        systems.Bind(aircraft, parts, nodes);
        Kr77Cockpit.Fit(aircraft, parameters, parts["Fuselage_Cockpit"], nodes, engine);
        Kr77Visuals.Paint(aircraft, parameters, nodes);
        FitLamps(aircraft, nodes, systems);

        AirframeSound.Give(aircraft, Kr77Domain.SoundId);
        AirframeEffects.ShowDonorParticles(aircraft);
        FixParticleMaterials(aircraft);
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_L", "Wing_TipFold_L", new Vector3(0.02f, 0.5f, 0.2f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_R", "Wing_TipFold_R", new Vector3(0.98f, 0.5f, 0.2f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "Wing_InnerDelta_L", new Vector3(0.6f, 0.9f, 0.55f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "Wing_InnerDelta_R", new Vector3(0.4f, 0.9f, 0.55f));
        AirframeDamage.Standard(aircraft, Kr77Domain.EnginePart);
        AirframeHitboxes.Wire(aircraft, balance: false);
        prefab.AddComponent<AirframeInternalCollisionFilter>().Configure(aircraft);

        definition.mass = 0f;
        foreach (AeroPart part in parts.Values) definition.mass += part.mass;
        AirframeInternals.GroupLods(aircraft); // last: replaces all LOD groups with unified near/far LOD
        Definition = definition;
    }

    private static void FixParticleMaterials(Aircraft aircraft)
    {
        // Trail-only donor vortices (wingtipvortex_L/R) leave sharedMaterial null with renderMode == None,
        // which AirframeStudio.Broken flags as a null material slot. Mirror trailMaterial safely.
        foreach (ParticleSystemRenderer psr in aircraft.GetComponentsInChildren<ParticleSystemRenderer>(true))
        {
            if (psr == null || !psr.enabled) continue;
            Material main = psr.sharedMaterial;
            Material trail = psr.trailMaterial;
            if (main == null && trail != null) psr.sharedMaterial = trail;
            else if (trail == null && main != null && psr.sharedMaterials.Length > 1) psr.trailMaterial = main;
            else if (main == null && trail == null) psr.enabled = false;
        }
    }

    private static void Describe(AircraftDefinition d, AircraftParameters p)
    {
        d.unitName = Kr77Domain.UnitName;
        d.code = Kr77Domain.Code;
        d.bogeyName = "Stealth Fighter";
        d.description =
            "Single-engine sixth-generation compression-lift stealth fighter with 3-position folding wingtips (+90 deg shelter stow, " +
            "0 deg flat agility, -60 deg supersonic droop), CFC-3 Coanda fluidic trim, ceramic 3D-TVC nozzle with Vektor-R clamshell " +
            "thrust reversers, Peresvet-K dorsal laser point defense, Shtit-K dorsal VLS, and Tuman-K defensive veil.";
        d.radarSize = Kr77Domain.RcsFlat;
        d.value = Kr77Domain.ValueM;
        d.armorTier = Kr77Domain.ArmorTier;
        d.roleIdentity = new RoleIdentity { antiSurface = 0.75f, antiAir = 0.95f };
        d.spawnOffset = new Vector3(0f, Kr77Domain.OriginHeight + 0.05f, Kr77Domain.SpawnForward);
        d.restRotation = Vector3.zero;
        d.length = Kr77Domain.LengthM;
        d.width = Kr77Domain.SpanFlatM;
        d.height = Kr77Domain.HeightM;
        if (d.aircraftInfo != null)
        {
            d.aircraftInfo.emptyWeight = Kr77Domain.EmptyKg;
            d.aircraftInfo.maxWeight = Kr77Domain.MaxKg;
            d.aircraftInfo.maxSpeed = Kr77Domain.MaxSpeedMs * 3.6f;
            d.aircraftInfo.stallSpeed = Kr77Domain.StallKmh;
            d.aircraftInfo.maneuverability = Kr77Domain.Maneuverability;
        }

        p.aircraftName = Kr77Domain.UnitName;
        p.aircraftGLimit = Kr77Domain.GLimit;
        p.DefaultFuelLevel = 0.80f;
        p.maxSpeed = Kr77Domain.MaxSpeedMs;
        p.takeoffSpeed = Kr77Domain.TakeoffSpeed;
        p.takeoffDistance = Kr77Domain.TakeoffDistance;
        p.approachSpeed = Kr77Domain.ApproachSpeed;
        p.landingSpeed = p.shortLandingSpeed = Kr77Domain.LandingSpeed;
        p.turningRadius = Kr77Domain.TurningRadius;
        p.cornerSpeed = Kr77Domain.AiCornerSpeed;
        p.PIDReferenceAirspeed = Kr77Domain.CornerSpeed;
        p.verticalLanding = false;
        Array.Resize(ref p.airfoils, p.airfoils.Length + 1);
        p.airfoils[p.airfoils.Length - 1] = WingChart();
    }

    private static Airfoil WingChart()
    {
        var lift = new List<Keyframe>();
        var drag = new List<Keyframe>();
        for (int i = -Kr77Domain.FoilDeg.Length + 1; i < Kr77Domain.FoilDeg.Length; i++)
        {
            float x = Math.Sign(i) * Kr77Domain.FoilDeg[Math.Abs(i)] * Mathf.Deg2Rad;
            lift.Add(new Keyframe(x, Math.Sign(i) * Kr77Domain.FoilLift[Math.Abs(i)]));
            drag.Add(new Keyframe(x, Kr77Domain.FoilDrag[Math.Abs(i)]));
        }
        return new Airfoil { name = "KR77_wing", liftCoef = Lines(lift), dragCoef = Lines(drag) };
    }

    private static AnimationCurve Lines(List<Keyframe> points)
    {
        Keyframe[] keys = points.ToArray();
        for (int i = 1; i < keys.Length; i++)
            keys[i - 1].outTangent = keys[i].inTangent = (keys[i].value - keys[i - 1].value) / (keys[i].time - keys[i - 1].time);
        return new AnimationCurve(keys);
    }

    private static Transform Pivot(string name, Transform parent, Vector3 at, Quaternion turn) =>
        Fs76Template.Pivot(name, parent, at, turn);

    private static Quaternion Frame(Vector3 right, Vector3 up)
    {
        Vector3 forward = Vector3.Cross(right, up).normalized;
        return Quaternion.LookRotation(forward, Vector3.Cross(forward, right));
    }

    // ---- 30 structural AeroParts ----

    private static Dictionary<string, AeroPart> BuildParts(Aircraft aircraft, AircraftParameters parameters,
        Dictionary<string, Transform> nodes, Kr77Systems systems)
    {
        Transform root = aircraft.transform;
        AeroPart body = aircraft.GetComponent<AeroPart>();
        AeroPart[] donorParts = aircraft.GetComponentsInChildren<AeroPart>(true);
        AeroPart Donor(string word)
        {
            AeroPart found = Array.Find(donorParts, p => p != null && p.name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
            return found != null ? found : body;
        }
        AudioClip tear = null;
        foreach (AeroPart old in donorParts)
            if (tear == null && old != null && old.Joints != null && old.Joints.Length > 0) tear = old.Joints[0].breakSound;

        foreach (Component keep in Kept(aircraft))
            if (keep != null && keep.transform != root) keep.transform.SetParent(root, true);
        DestroyAll<ControlSurface>(aircraft);
        DestroyAll<HighLiftDevice>(aircraft);
        DestroyAll<Airbrake>(aircraft);
        DestroyAll<BayDoor>(aircraft);
        foreach (Gun old in aircraft.GetComponentsInChildren<Gun>(true)) Object.DestroyImmediate(old.gameObject);

        Vector3 tipHingeL = nodes["TipFold_Hinge_L"].position;
        Vector3 tipHingeR = nodes["TipFold_Hinge_R"].position;
        var foldPivotsL = new List<Transform>(4);
        var foldPivotsR = new List<Transform>(4);

        var parts = new Dictionary<string, AeroPart>(Kr77Domain.Parts.Length, StringComparer.Ordinal);
        foreach (Kr77Domain.PartSpec spec in Kr77Domain.Parts)
        {
            Vector3 spot = root.TransformPoint(new Vector3(spec.X, spec.Y, spec.Z));
            AeroPart part = body;
            bool isTipFold = spec.Name.StartsWith("Wing_TipFold_", StringComparison.Ordinal);
            bool isLeft = spec.Name.EndsWith("_L", StringComparison.Ordinal);

            if (spec.Parent == null)
            {
                part.centerOfMass = Pivot("CenterOfMass", root, spot, root.rotation);
            }
            else
            {
                Transform host = Pivot(spec.Name, parts[spec.Parent].transform, spot, root.rotation);
                part = host.gameObject.AddComponent<AeroPart>();
                part.centerOfMass = host;
                if (nodes.TryGetValue(spec.Name, out Transform art) && art != null)
                {
                    if (isTipFold)
                    {
                        Vector3 hPos = isLeft ? tipHingeL : tipHingeR;
                        Transform foldBase = Pivot(spec.Name + "_FoldBase", host, hPos, root.rotation);
                        Transform foldPivot = Pivot(spec.Name + "_Fold", foldBase, hPos, foldBase.rotation);
                        art.SetParent(foldPivot, true);
                        (isLeft ? foldPivotsL : foldPivotsR).Add(foldPivot);
                    }
                    else if (!IsControlSurface(spec.Name))
                    {
                        art.SetParent(host, true);
                    }
                }
            }
            parts.Add(spec.Name, part);

            AeroPart stock = Donor(
                spec.Name == "Fuselage_Cockpit" ? "cockpit" :
                spec.Name == Kr77Domain.EnginePart || spec.Name == "Nozzle_3rdStreamShroud" ? "engine" :
                spec.X != 0f ? "wing" : body.name);
            part.parentUnit = aircraft;
            part.criticalPart = part == body || spec.Name == "Fuselage_Cockpit";
            part.mass = part.baseMass = spec.Kg;
            part.hitPoints = 100f;
            part.integrityThreshold = -50f;
            part.armorProperties = stock.armorProperties;
            part.impactDamage = stock.impactDamage;
            part.hitSound = stock.hitSound;
            part.damageEffects = new List<DamageEffect>();
            part.disintegrationEffects = Array.Empty<GameObject>();
            part.disintegrateObjects = Array.Empty<GameObject>();
            foreach (Collider old in part.GetComponents<Collider>()) Object.DestroyImmediate(old);

            FitWing(spec, part, parameters.airfoils.Length - 1, nodes, tipHingeL, tipHingeR, foldPivotsL, foldPivotsR);

            float durScale = Mathf.Clamp(spec.Hp / 100f, 0.50f, 1.45f);
            Cb43Template.ApplyDurability(
                new Cb43Domain.PartSpec(spec.Name, spec.Parent, spec.Kg, part.criticalPart, spec.ArmourMm, 1.15f, 1.15f),
                part, body, durScale);
            part.structuralThreshold = 0f; // damage weakens joint; never drops off early at a separate HP threshold
            part.Joints = part == body ? Array.Empty<PartJoint>() : new[]
            {
                new PartJoint
                {
                    connectedPart = parts[spec.Parent],
                    solverIterations = 12,
                    breakForce = spec.BreakForceN,
                    breakTorque = spec.BreakTorqueN,
                    anchor = part.transform,
                    breakSound = tear,
                },
            };
        }

        // Parent non-AeroPart exterior helpers cleanly onto their owning AeroPart if they still hang on KR77Art.
        ParentRemainingHelpers(parts, nodes);
        systems.BindFoldPivots(foldPivotsL, foldPivotsR);

        foreach (AeroPart old in donorParts)
        {
            if (old == null || parts.ContainsValue(old)) continue;
            foreach (Collider hull in old.GetComponents<Collider>()) Object.DestroyImmediate(hull);
            Object.DestroyImmediate(old);
        }

        FitTanks(aircraft, parts);
        return parts;
    }

    private static void ParentRemainingHelpers(Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        void Move(string node, string partName)
        {
            if (!nodes.TryGetValue(node, out Transform t) || t == null) return;
            if (!parts.TryGetValue(partName, out AeroPart p) || p == null) return;
            if (t.GetComponentInParent<AeroPart>(true) != p) t.SetParent(p.transform, true);
        }
        Move("CamPoint", "Fuselage_Cockpit");
        Move("pilot", "Fuselage_Cockpit");
        Move("Cockpit_Interior", "Fuselage_Cockpit");
        Move("Canopy", "Fuselage_Cockpit");
        Move("IRST_FlipTurret", "Fuselage_Cockpit");
        Move("BoardingLadder_L", "Fuselage_Cockpit");
        Move("IFR_Probe_L", "Fuselage_Cockpit");
        Move("ForebodyStrake_L", "Fuselage_Cockpit");
        Move("ForebodyStrake_R", "Fuselage_Cockpit");
        Move("GunPosition", "LERX_R");
        Move("Gun_Shutter", "LERX_R");
        Move("Nozzle_CeramicPetals", "Nozzle_3rdStreamShroud");
        Move("Reverser_Top", "Nozzle_3rdStreamShroud");
        Move("Reverser_Bot", "Nozzle_3rdStreamShroud");
        Move("Peresvet_Turret", "Fuselage_Centerbody");
        Move("VLS_Magazine", "Fuselage_Centerbody");
    }

    private static void DestroyAll<T>(Aircraft aircraft) where T : Component
    {
        foreach (T old in aircraft.GetComponentsInChildren<T>(true))
            if (old != null) Object.DestroyImmediate(old);
    }

    private static IEnumerable<Component> Kept(Aircraft aircraft)
    {
        var all = new List<Component>();
        void Keep<T>() where T : Component => all.AddRange(aircraft.GetComponentsInChildren<T>(true));
        Keep<global::Cockpit>();
        Keep<CockpitWarningLights>();
        Keep<Canopy>();
        Keep<Pilot>();
        Keep<Turbojet>();
        Keep<Downwash>();
        Keep<LandingGear>();
        Keep<TargetDetector>();
        Keep<TargetCam>();
        Keep<LaserDesignator>();
        Keep<RadarLocator>();
        Keep<NavLights>();
        Keep<Countermeasure>();
        foreach (JetNozzle nozzle in aircraft.GetComponentsInChildren<JetNozzle>(true))
            if (nozzle != null && nozzle.GetComponentInParent<Turbojet>(true) == null) all.Add(nozzle);
        return all;
    }

    private static bool IsControlSurface(string name) =>
        name.StartsWith("LEVCON_", StringComparison.Ordinal) ||
        name.StartsWith("Flaperon_", StringComparison.Ordinal) ||
        name.StartsWith("VTail_", StringComparison.Ordinal);

    private static void FitWing(in Kr77Domain.PartSpec spec, AeroPart part, int chart,
        Dictionary<string, Transform> nodes, Vector3 tipHingeL, Vector3 tipHingeR,
        List<Transform> foldPivotsL, List<Transform> foldPivotsR)
    {
        part.SetWingArea(spec.WingArea);
        part.wingEffectiveness = 1f;
        part.dragArea = 0f;
        part.streamlining = 0f;
        part.airflowChanneling = 0f;
        part.centerOfLift = Vector3.zero;
        part.airfoil = chart;

        Transform root = part.parentUnit.transform;
        Transform balance = part.centerOfMass;
        bool isLeft = spec.Name.EndsWith("_L", StringComparison.Ordinal);
        float side = isLeft ? -1f : 1f;
        bool isTipFold = spec.Name.StartsWith("Wing_TipFold_", StringComparison.Ordinal);
        bool isOuterFlap = spec.Name.StartsWith("Flaperon_Outer_", StringComparison.Ordinal);

        Transform liftParent = balance;
        if (isTipFold || isOuterFlap)
        {
            Transform foldLift = Pivot(spec.Name + "_LiftFold", balance, balance.position, root.rotation);
            (isLeft ? foldPivotsL : foldPivotsR).Add(foldLift);
            liftParent = foldLift;
        }

        if (!IsControlSurface(spec.Name))
        {
            part.liftNormal = Pivot(spec.Name + "_Lift", liftParent, balance.position, root.rotation);
            return;
        }

        Quaternion frame = SurfaceFrame(spec.Name, side, root);
        Transform lift = Pivot(spec.Name + "_Lift", liftParent, balance.position, frame);
        part.liftNormal = lift;

        if (nodes.TryGetValue(spec.Name, out Transform art) && art != null)
        {
            Transform artParent = part.transform;
            if (isOuterFlap)
            {
                Vector3 hPos = isLeft ? tipHingeL : tipHingeR;
                Transform foldBase = Pivot(spec.Name + "_FoldBase", part.transform, hPos, root.rotation);
                Transform foldPivot = Pivot(spec.Name + "_Fold", foldBase, hPos, foldBase.rotation);
                (isLeft ? foldPivotsL : foldPivotsR).Add(foldPivot);
                artParent = foldPivot;
            }
            Transform hinge = Pivot(spec.Name + "_Hinge", artParent, art.position, frame);
            art.SetParent(hinge, true);
        }

        ControlSurface surface = part.gameObject.AddComponent<ControlSurface>();
        surface.attachedSurface = part;
        surface.visibleMesh = lift.gameObject;
        surface.servoSpeed = 160f;
        if (spec.Name.StartsWith("Flaperon_Inner_", StringComparison.Ordinal))
        {
            surface.pitchRange = -Kr77Domain.InnerFlapPitch;
            surface.rollRange = Kr77Domain.InnerFlapRoll * side;
            surface.yawRange = 0f;
        }
        else if (isOuterFlap)
        {
            surface.pitchRange = -Kr77Domain.OuterFlapPitch;
            surface.rollRange = Kr77Domain.OuterFlapRoll * side;
            surface.yawRange = 0f;
        }
        else if (spec.Name.StartsWith("LEVCON_", StringComparison.Ordinal))
        {
            surface.pitchRange = Kr77Domain.LevconPitch;
            surface.rollRange = 0f;
            surface.yawRange = 0f;
        }
        else // VTail_L / VTail_R (42 deg canted all-moving ruddervators)
        {
            surface.pitchRange = -Kr77Domain.VTailPitch;
            surface.yawRange = Kr77Domain.VTailYaw * side;
            surface.rollRange = 0f;
        }
    }

    private static Quaternion SurfaceFrame(string name, float side, Transform root)
    {
        if (name.StartsWith("VTail_", StringComparison.Ordinal))
        {
            // 42 deg outward cant from vertical: both lift-ups have +Y = +sin(42) and opposing +/-X = -side*cos(42),
            // giving clean decoupled pitch (both negative) and yaw (+side on right rudder pushes tail -X -> nose right).
            float rad = Kr77Domain.VTailCantDeg * Mathf.Deg2Rad;
            float s = Mathf.Sin(rad), c = Mathf.Cos(rad);
            Vector3 rightLocal = new Vector3(s, side * c, 0f);
            Vector3 upLocal = new Vector3(-side * c, s, 0f);
            return Frame(root.TransformDirection(rightLocal), root.TransformDirection(upLocal));
        }
        if (name.StartsWith("LEVCON_", StringComparison.Ordinal))
        {
            float rad = Kr77Domain.LevconDihedralDeg * Mathf.Deg2Rad;
            Vector3 rightLocal = new Vector3(Mathf.Cos(rad), side * Mathf.Sin(rad), 0f);
            return Frame(root.TransformDirection(rightLocal), root.up);
        }
        // Inner & outer flaperons: swept hinge lines running generally starboard (+X) with W-chevron sweep.
        Vector3 flapRight = name.StartsWith("Flaperon_Inner_", StringComparison.Ordinal)
            ? new Vector3(1f, 0f, side * 0.335f).normalized
            : new Vector3(1f, 0f, -side * 0.720f).normalized;
        return Frame(root.TransformDirection(flapRight), root.up);
    }

    private static void FitTanks(Aircraft aircraft, Dictionary<string, AeroPart> parts)
    {
        FuelTank[] old = aircraft.GetComponentsInChildren<FuelTank>(true);
        if (old.Length == 0) return;
        string settings = JsonUtility.ToJson(old[0]);
        foreach ((string partName, float kg) in Kr77Domain.Tanks)
        {
            FuelTank tank = parts[partName].gameObject.AddComponent<FuelTank>();
            JsonUtility.FromJsonOverwrite(settings, tank);
            tank.aircraft = aircraft;
            tank.part = parts[partName];
            tank.connectedTanks = Array.Empty<FuelTank>();
            tank.fuelCapacity = tank.fuelMass = kg;
        }
        foreach (FuelTank tank in old) Object.DestroyImmediate(tank);
        aircraft.GetFuelTanks()?.Clear();
        aircraft.RecalcFuelCapacity();
    }

    // ---- forward-retracting tricycle landing gear ----

    private static LandingGear FitGear(Aircraft aircraft, Dictionary<string, AeroPart> parts,
        Dictionary<string, Transform> nodes, Kr77Systems systems)
    {
        LandingGear nose = null;
        var main = new LandingGear[2];
        foreach (LandingGear leg in aircraft.GetComponentsInChildren<LandingGear>(true))
        {
            if (leg.steering || leg.name.IndexOf("_F", StringComparison.OrdinalIgnoreCase) >= 0) nose = leg;
            else main[leg.name.IndexOf("_L", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1] = leg;
        }
        if (nose == null || main[0] == null || main[1] == null)
            throw new InvalidOperationException("KR-77 donor has no tricycle landing gear.");

        nose.steering = true;
        nose.braked = false;
        Transform noseWheelPivot = WrapWheelPivot(aircraft.transform, nodes["NG_Wheel"], "NG_Wheel_Steer");
        FitLeg(aircraft, nose, parts["Fuselage_Cockpit"], nodes["NoseGear"], nodes["NG_Wheel"], Kr77Domain.NoseGear);
        nose.extendedDrag = 0.28f;
        AddGearDoor(aircraft.transform, nose, nodes["NG_Door_L"], -Kr77Domain.NoseAftDoorDeg);
        AddGearDoor(aircraft.transform, nose, nodes["NG_Door_R"], Kr77Domain.NoseAftDoorDeg);

        var mainWheelPivots = new Transform[2];
        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "_L" : "_R";
            float sign = i == 0 ? -1f : 1f;
            LandingGear leg = main[i];
            leg.steering = false;
            leg.braked = true;
            mainWheelPivots[i] = WrapWheelPivot(aircraft.transform, nodes["MG_Wheel" + side], "MG_Wheel_Twist" + side);
            FitLeg(aircraft, leg, parts["Fuselage_Centerbody"], nodes["MainGear" + side], nodes["MG_Wheel" + side], Kr77Domain.MainGear);
            leg.extendedDrag = 0.48f;
            AddGearDoor(aircraft.transform, leg, nodes["MG_Door_In" + side], -sign * Kr77Domain.MainDoorInDeg);
        }

        systems.BindGear(aircraft.transform, nose, main[0], main[1], noseWheelPivot, mainWheelPivots[0], mainWheelPivots[1], nodes);
        return nose;
    }

    private static Transform WrapWheelPivot(Transform root, Transform wheel, string name)
    {
        if (wheel == null) return null;
        Transform pivot = Pivot(name, wheel.parent, wheel.position, root.rotation);
        wheel.SetParent(pivot, true);
        return pivot;
    }

    private static void FitLeg(Aircraft aircraft, LandingGear leg, AeroPart host, Transform art, Transform wheel, in Kr77Domain.GearSpec spec)
    {
        Transform root = aircraft.transform;
        Vector3 axle = wheel.position;
        // LandingGear folds by a positive local X rotation (aft). A 180-deg Y-flipped basis makes that exact forward retraction.
        Quaternion basisRot = root.rotation * Quaternion.Euler(0f, spec.FoldDeg < 0f ? 180f : 0f, 0f);
        Transform basis = Pivot(art.name + "_Basis", host.transform, art.position, basisRot);
        Transform hinge = Pivot(art.name + "_Hinge", basis, art.position, basis.rotation);
        hinge.localRotation = Quaternion.identity;
        Transform level = Pivot(art.name + "_Level", hinge, art.position, root.rotation);
        art.SetParent(hinge, true);
        Transform moving = Pivot(art.name + "_Axle", level, axle, root.rotation);

        foreach (Animator old in leg.GetComponentsInChildren<Animator>(true)) old.enabled = false;
        foreach (Collider old in leg.GetComponentsInChildren<Collider>(true)) old.enabled = false;
        leg.transform.SetParent(level, false);
        leg.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

        BoxCollider wreck = moving.gameObject.AddComponent<BoxCollider>();
        wreck.size = new Vector3(spec.Width, 2f * spec.Radius, 2f * spec.Radius);
        wreck.enabled = false;
        leg.gearCollider = wreck;
        leg.attachedPart = host;
        leg.unsprung = moving.gameObject;
        leg.axle = moving;
        leg.strutRotationTransform = moving;
        leg.strutRotation = 0f;
        leg.wheels = new[] { wheel };
        leg.joints = Array.Empty<LandingGear.IKJoint>();
        leg.movingParts = Array.Empty<GearPart>();
        leg.gearDoors = new List<LandingGear.GearDoor>();
        leg.wheelRadius = spec.Radius;
        leg.suspensionTravel = spec.Travel;
        leg.maxCompression = spec.MaxCompression;
        leg.springRate = spec.Spring;
        leg.dampingRate = spec.Damping;
        leg.contactArea = spec.ContactArea;
        leg.steeringSpeed = 60f;
        leg.steeringLock = 0f; // Kr77Systems schedules by ground speed

        Transform stop = Pivot(art.name + "_Stop", level, axle + root.up * (spec.Travel - spec.Radius - spec.Sag), root.rotation);
        leg.bumpStop = stop.gameObject;
        leg.castPoint = stop;
        if (leg.dust != null)
        {
            leg.dust.transform.SetParent(moving, true);
            leg.dust.transform.position = axle - root.up * spec.Radius;
            if (leg.dust.TryGetComponent(out ParticleSystemRenderer dust)) dust.enabled = true;
        }

        leg.gearHinge = hinge;
        leg.hingeBaseAngles = Vector3.zero;
        leg.hingeFoldMotion = Vector3.zero;
        leg.foldDegrees = Mathf.Abs(spec.FoldDeg);
        leg.foldSpeed = leg.foldDegrees / Kr77Domain.GearSeconds;
    }

    // Orient door frame so local +X points along +/-Z_root -> always a positive local-X openAngle for LandingGear.GearDoor.
    private static void AddGearDoor(Transform root, LandingGear leg, Transform door, float zDeg)
    {
        if (door == null) return;
        Vector3 hingeAxis = zDeg >= 0f ? root.forward : -root.forward;
        Quaternion frameRot = Frame(hingeAxis, root.up);
        Transform frame = Pivot(door.name + "_Frame", door.parent, door.position, frameRot);
        Transform hinge = Pivot(door.name + "_Hinge", frame, door.position, frameRot);
        door.SetParent(hinge, true);
        leg.gearDoors.Add(new LandingGear.GearDoor
        {
            transform = hinge,
            closedAngle = Vector3.zero,
            openAngle = new Vector3(Mathf.Abs(zDeg), 0f, 0f),
        });
    }

    // ---- single 3rd-stream adaptive-cycle engine + 3D-TVC ----

    private static Turbojet FitEngine(Aircraft aircraft, Dictionary<string, AeroPart> parts,
        Dictionary<string, Transform> nodes, Kr77Systems systems)
    {
        Turbojet[] stockJets = aircraft.GetComponentsInChildren<Turbojet>(true);
        JetNozzle[] stockNozzles = aircraft.GetComponentsInChildren<JetNozzle>(true);
        if (stockJets.Length == 0 || stockNozzles.Length == 0)
            throw new InvalidOperationException("KR-77 donor has no Turbojet/JetNozzle.");

        AeroPart enginePart = parts[Kr77Domain.EnginePart];
        Turbojet jet = stockJets[0];
        JetNozzle nozzle = stockNozzles[0];

        // Gather flame/haze under the kept nozzle before destroying the donor's second engine & nozzle.
        void Gather(Component piece)
        {
            if (piece != null && !piece.transform.IsChildOf(nozzle.transform)) piece.transform.SetParent(nozzle.transform, true);
        }
        if (nozzle.afterburners != null)
            foreach (JetNozzle.Afterburner stage in nozzle.afterburners)
            {
                Gather(stage.flameRenderer);
                Gather(stage.nozzleGlowRenderer);
            }
        Gather(nozzle.heatHaze.system);

        for (int i = 1; i < stockNozzles.Length; i++)
        {
            if (stockNozzles[i] == null || stockNozzles[i] == nozzle) continue;
            if (stockNozzles[i].gameObject != aircraft.gameObject && stockNozzles[i].gameObject != jet.gameObject)
                Object.DestroyImmediate(stockNozzles[i].gameObject);
            else Object.DestroyImmediate(stockNozzles[i]);
        }
        for (int i = 1; i < stockJets.Length; i++)
        {
            if (stockJets[i] == null || stockJets[i] == jet) continue;
            if (stockJets[i].gameObject != aircraft.gameObject) Object.DestroyImmediate(stockJets[i].gameObject);
            else Object.DestroyImmediate(stockJets[i]);
        }

        if (jet.gameObject != aircraft.gameObject)
        {
            foreach (Collider old in jet.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(old);
            jet.transform.SetParent(enginePart.transform, false);
            jet.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        }
        jet.name = "Turbojet_Center";

        Vector3 exitPos = nodes["thrust_direction"].position;
        Transform rest = Pivot("Jet_Center", enginePart.transform, exitPos, aircraft.transform.rotation);
        Transform thrustAim = Pivot("JetAim_Center", rest, exitPos, rest.rotation);
        nozzle.transform.SetParent(thrustAim, false);
        nozzle.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        nozzle.part = enginePart;
        nozzle.turbojet = jet;
        nozzle.engine = jet.gameObject;
        nozzle.thrustTransform = thrustAim;
        nozzle.thrustProportion = 1f;
        nozzle.vectorTransforms = Array.Empty<Transform>();
        if (nozzle.heatHaze.system != null && nozzle.heatHaze.system.TryGetComponent(out ParticleSystemRenderer haze))
            haze.enabled = true;
        // Cool third-stream bypass shroud reduces rear IR signature significantly in dry cruise.
        nozzle.IRMin *= 0.55f;
        nozzle.IRMax *= 0.65f;

        if (nozzle.afterburners != null && nozzle.afterburners.Length > 0)
        {
            JetNozzle.Afterburner stage = nozzle.afterburners[0];
            nozzle.afterburners = new[] { stage };
            float wetDelta = Kr77Domain.WetThrustN - Kr77Domain.DryThrustN;
            stage.fuelConsumption *= wetDelta / Mathf.Max(1f, stage.thrust);
            stage.thrust = wetDelta;
            stage.thrustDirection = thrustAim;

            Transform fit = new GameObject("KR77_FlameFit").transform;
            fit.SetParent(thrustAim, false);
            fit.localPosition = new Vector3(0f, 0f, 0.25f);
            float scale = Kr77Domain.NozzleExitDiameterM / 1.04f;
            fit.localScale = new Vector3(scale, scale, 1.0f);
            if (stage.flameRenderer != null)
            {
                Transform flame = stage.flameRenderer.transform;
                flame.SetParent(fit, false);
                Bounds b = flame.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null ? mf.sharedMesh.bounds : default;
                flame.SetLocalPositionAndRotation(new Vector3(-b.center.x, -b.center.y, -b.max.z), Quaternion.identity);
                stage.flameRenderer.enabled = false;
            }
            if (stage.nozzleGlowRenderer != null && stage.nozzleGlowRenderer.TryGetComponent(out MeshFilter liner))
                liner.sharedMesh = null; // model has its own Afterburner_Glow mesh
        }

        float share = Kr77Domain.DryThrustN / Mathf.Max(1f, jet.maxThrust);
        jet.fuelConsumptionMin *= share * 0.85f; // 3rd-stream adaptive-cycle efficiency
        jet.fuelConsumptionMax *= share * 0.88f;
        jet.maxThrust = Kr77Domain.DryThrustN;
        jet.maxSpeed = Kr77Domain.MaxSpeedMs;
        jet.splitThrustFactor = 0f;
        jet.thrustVectoring = new Vector3(Kr77Domain.TvcPitchDeg, Kr77Domain.TvcYawDeg, 0f);
        jet.nozzles = new[] { nozzle };
        jet.vectoringTransforms = new[] { thrustAim };
        jet.criticalParts = new UnitPart[] { enginePart, parts["Fuselage_Centerbody"] };
        jet.controlInputs = aircraft.GetInputs();

        aircraft.nozzles = new[] { nozzle };
        PowerSupply power = aircraft.GetComponent<PowerSupply>();
        if (power != null) power.powerSources = new[] { jet.gameObject };

        Downwash wash = aircraft.GetComponentInChildren<Downwash>(true);
        if (wash != null)
        {
            wash.downwashSources = new[]
            {
                new Downwash.DownwashSource
                {
                    thrustSourceObject = jet.gameObject,
                    castTransform = thrustAim,
                    maxThrust = Kr77Domain.WetThrustN,
                },
            };
            foreach (Transform dust in new[] { wash.transform, wash.dustTransform, wash.waterSprayTransform })
                if (dust != null)
                    foreach (ParticleSystemRenderer spray in dust.GetComponentsInChildren<ParticleSystemRenderer>(true))
                        spray.enabled = true;
        }

        systems.BindEngine(aircraft.transform, jet, nozzle, thrustAim, nodes);
        return jet;
    }

    // ---- 360 deg sensors, Tuman-K Veil & lights ----

    private static void FitSensors(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        AeroPart cockpit = parts["Fuselage_Cockpit"];
        AeroPart radome = parts["Fuselage_Radome"];
        AeroPart body = parts["Fuselage_Centerbody"];
        AeroPart boomL = parts["Tailboom_L"], boomR = parts["Tailboom_R"];

        Transform At(string name, Transform parent, Vector3 at, float pitch = 0f, float yaw = 0f) =>
            Pivot(name, parent, root.TransformPoint(at), root.rotation * Quaternion.Euler(pitch, yaw, 0f));

        Transform scanner = At("Scanner", radome.transform, new Vector3(0f, -0.10f, 9.10f));
        Transform eye = Pivot("SightEye", cockpit.transform, nodes["IRST_Mount"].position, root.rotation);
        foreach (TargetDetector detector in aircraft.GetComponentsInChildren<TargetDetector>(true))
        {
            detector.SetAttachedUnit(aircraft);
            detector.part = detector is Radar ? radome : cockpit;
            detector.scanner = detector is Radar ? scanner : eye;
            detector.rotators = Array.Empty<TargetDetector.Rotator>();
        }
        Radar radar = aircraft.GetComponentInChildren<Radar>(true);
        if (radar != null) aircraft.radar = radar;

        TargetCam camera = aircraft.GetComponentInChildren<TargetCam>(true);
        if (camera != null)
        {
            camera.attachedPart = cockpit;
            camera.transform.SetParent(eye, false);
            camera.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            camera.currentMount = camera.camMountForward = eye;
            camera.camMountLanding = At("CamLanding", cockpit.transform, new Vector3(0f, -0.78f, 6.20f), 10f);
            camera.camMountRear = At("CamRear", boomR.transform, new Vector3(0f, 0.20f, -7.60f), 0f, 180f);
        }

        LaserDesignator laser = aircraft.GetComponentInChildren<LaserDesignator>(true);
        if (laser != null)
        {
            laser.unitPart = cockpit;
            laser.transform.SetParent(eye, false);
            laser.transform.localPosition = Vector3.zero;
        }
        RadarLocator locator = aircraft.GetComponentInChildren<RadarLocator>(true);
        if (locator != null) locator.essentialParts = new UnitPart[] { body, cockpit };

        FlareEjector.EjectionPoint Point(string node, AeroPart part, Vector3 way) => new FlareEjector.EjectionPoint
        {
            part = part,
            transform = Pivot(node + "_Out", part.transform, nodes[node].position, Quaternion.LookRotation(root.TransformDirection(way), root.up)),
        };
        foreach (Countermeasure counter in aircraft.GetComponentsInChildren<Countermeasure>(true))
        {
            counter.aircraft = aircraft;
            if (!(counter is FlareEjector flares)) continue;
            flares.ammo = flares.maxAmmo = Kr77Domain.VeilBursts;
            flares.flareDoors = Array.Empty<FlareEjector.FlareDoor>();
            flares.ejectionPoints = new[]
            {
                Point("TumanK_Veil_L", boomL, new Vector3(-0.45f, -0.72f, -0.52f)),
                Point("TumanK_Veil_R", boomR, new Vector3(0.45f, -0.72f, -0.52f)),
            };
        }

        foreach (GameObject prop in aircraft.groundEquipment)
            if (prop != null) prop.SetActive(false);
        aircraft.groundEquipment = Array.Empty<GameObject>();
    }

    private static void FitLamps(Aircraft aircraft, Dictionary<string, Transform> nodes, Kr77Systems systems)
    {
        if (!nodes.ContainsKey("NavLight_Port") && nodes.TryGetValue("NavLight_L", out Transform nl)) nodes["NavLight_Port"] = nl;
        if (!nodes.ContainsKey("NavLight_Stbd") && nodes.TryGetValue("NavLight_R", out Transform nr)) nodes["NavLight_Stbd"] = nr;
        Transform root = aircraft.transform;
        Vector3 port = root.InverseTransformPoint(nodes["NavLight_Port"].position);
        Vector3 tail = root.InverseTransformPoint(nodes["NavLight_Tail"].position);
        // Dual LED taxi/landing light bar on NoseGear steering collar (kr77-assets #10).
        Vector3 landing = new Vector3(0.0f, -1.010f, 6.498f);
        GameObject landingLight = AirframeLights.Refit(aircraft, nodes, port, tail, landing);
        if (systems != null) systems.BindLandingLight(landingLight);
    }

    private static void TuneAutopilot(Aircraft aircraft, LandingGear nose)
    {
        ControlsFilter cf = aircraft.GetComponentInChildren<ControlsFilter>(true);
        if (cf == null) return;
        ControlsFilter.FlyByWire wire = cf.flyByWire;
        wire.Enabled = true;
        wire.gLimitPositive = Kr77Domain.GLimit;
        wire.cornerSpeed = Kr77Domain.CornerSpeed;
        wire.takeoffSpeed = Kr77Domain.TakeoffSpeed - 10f;
        wire.alphaLimiter = Kr77Domain.AlphaLimit;
        wire.noseGear = nose;
    }
}
