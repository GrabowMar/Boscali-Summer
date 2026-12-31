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

/// <summary>Makes the FF-12 Lance out of the game's Revoker, as the Dagger is made. It has no legs: it starts in the air and never lands.</summary>
internal static class Ff12Template
{
    internal static readonly SpaceshipArt Art = new(Ff12Domain.JsonKey, "FF12_Skin", Ff12Domain.BundleName, Ff12Domain.InternalsBundleName);

    private static NetworkManagerNuclearOption registeredManager;
    private static Encyclopedia catalogue;

    internal static AircraftDefinition Definition { get; private set; }

    internal static void Unlist(Encyclopedia encyclopedia) => AirframePrefabBank.UnlistFromCatalogue(encyclopedia, Ff12Domain.JsonKey, Definition);

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(Ff12Domain.Subsystem) || !Art.HasPrefab) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!AirframePrefabBank.TryResolveDonor(Ff12Domain.DonorKey, out AircraftDefinition donor)) return;
            Build(encyclopedia, donor);
        }
        if (Definition == null) return;
        catalogue = encyclopedia;
        Ff12Weapons.Register(encyclopedia); // before the ship, as in the first build: host and client must count alike
        AirframePrefabBank.RegisterInCatalogue(encyclopedia, Definition, ref registeredManager);
        Debug.Log("[FF12] Registered " + Definition.unitName + " from donor " + Ff12Domain.DonorKey + ".");
    }

    internal static void Reset()
    {
        Encyclopedia last = catalogue;
        AircraftDefinition def = Definition;
        AirframePrefabBank.Teardown(ref catalogue, ref def, Ff12Domain.JsonKey, ref registeredManager);
        Definition = null;
        Ff12Weapons.Reset(last);
        Art.Release();
    }

    private static void Build(Encyclopedia encyclopedia, AircraftDefinition donor)
    {
        GameObject prefab = Object.Instantiate(donor.unitPrefab, AirframePrefabBank.Root, false);
        prefab.name = Ff12Domain.JsonKey;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = Ff12Domain.PrefabHash;
        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        AircraftDefinition definition = Describe(donor, prefab);
        AircraftParameters parameters = definition.aircraftParameters;
        ((Unit)aircraft).definition = definition;

        foreach (LandingGear leg in prefab.GetComponentsInChildren<LandingGear>(true)) Object.DestroyImmediate(leg);
        Dictionary<string, Transform> nodes = Art.Install(aircraft);
        SpaceFlight flight = prefab.AddComponent<SpaceFlight>();
        Ff12Systems systems = prefab.AddComponent<Ff12Systems>();
        Dictionary<string, AeroPart> parts = Jf45Template.BuildParts(aircraft, parameters, nodes, Ff12Domain.Parts, Ff12Domain.Tanks);
        Turbojet[] jets = Sf92Template.FitEngines(aircraft, parts, nodes, 0f);
        Sf92Template.FitSensors(aircraft, parts, new Vector3(0f, -5.2f, 42f), new Vector3(0f, -5.2f, 30f), new Vector3(0f, 7.8f, -34.7f), new Vector3(2.8f, 1.2f, -37f));
        (Transform[] mounts, BayDoor[] cells) = Ff12Weapons.Fit(encyclopedia, aircraft, parameters, parts, nodes);
        flight.Bind(aircraft, parts.Values, parts["Fuselage_M"], jets, Array.Empty<LandingGear>(), Ff12Domain.Hull, Ff12Domain.BurnKgS, Ff12Domain.ExhaustMs);
        systems.Bind(aircraft, mounts, cells, nodes);
        SpaceshipCockpit.Fit(aircraft, parameters, parts["Fuselage_F"], nodes, jets, SpaceshipCockpit.Lance);
        Art.Paint(aircraft, parameters);
        FitLamps(aircraft, parts, nodes);
        FitFlames(aircraft, flight, parts, nodes);

        AirframeSound.Give(aircraft, "hx42");
        AirframeEffects.DropVapour(aircraft);
        AirframeEffects.ShowDonorParticles(aircraft);
        AirframeDamage.Standard(aircraft, Ff12Domain.EnginePart + "_L", Ff12Domain.EnginePart + "_R");
        AirframeHitboxes.Wire(aircraft, balance: false);
        prefab.AddComponent<AirframeInternalCollisionFilter>().Configure(aircraft);

        definition.mass = 0f;
        foreach (AeroPart part in parts.Values) definition.mass += part.mass;
        AirframeInternals.GroupLods(aircraft); // last: it replaces every LOD group
        Definition = definition;
    }

    private static AircraftDefinition Describe(AircraftDefinition donor, GameObject prefab)
    {
        AircraftDefinition d = Object.Instantiate(donor);
        d.name = d.jsonKey = d.WorkshopTag = Ff12Domain.JsonKey;
        d.unitName = Ff12Domain.UnitName;
        d.code = Ff12Domain.Code;
        d.bogeyName = "Unknown Contact";
        d.description =
            "A frigate for places without air, 110 metres long and flown from a cupola on its back. Seven reactor engines push it, and half a circle " +
            "takes it half a minute: point it early. A coilgun runs through half its length and hits whatever the bow points at. Two turrets shoot " +
            "for themselves, two lasers burn what you pick, and twenty-four cells in its flanks hold torpedoes and interceptors. The radiators " +
            "fold in when missiles come. It is too big for any hangar and starts in flight; it cannot land.";
        d.radarSize = Ff12Domain.RadarSize;
        d.value = Ff12Domain.ValueM;
        d.armorTier = Ff12Domain.ArmorTier;
        d.roleIdentity = new RoleIdentity { antiSurface = .9f, antiAir = .7f, antiMissile = .4f };
        d.spawnOffset = new Vector3(0f, Ff12Domain.HeightM * .5f, 0f);
        d.restRotation = Vector3.zero;
        d.length = Ff12Domain.LengthM;
        d.width = Ff12Domain.SpanM;
        d.height = Ff12Domain.HeightM;
        d.unitPrefab = prefab;
        d.aircraftInfo.emptyWeight = Ff12Domain.DryKg;
        d.aircraftInfo.maxWeight = Ff12Domain.MaxKg;
        d.aircraftInfo.maxSpeed = Ff12Domain.Hull.TopMs * 3.6f;
        d.aircraftInfo.stallSpeed = 0f;
        d.aircraftInfo.maneuverability = 1f;

        AircraftParameters p = Object.Instantiate(donor.aircraftParameters);
        p.name = Ff12Domain.JsonKey + "_Parameters";
        p.aircraftName = Ff12Domain.UnitName;
        p.maxSpeed = Ff12Domain.Hull.TopMs;
        p.takeoffSpeed = p.approachSpeed = p.landingSpeed = p.shortLandingSpeed = Ff12Domain.StartMs;
        p.turningRadius = 2500f;
        p.cornerSpeed = 120f;
        d.aircraftParameters = p;
        return d;
    }

    private static void FitLamps(Aircraft aircraft, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        var tail = new Vector3(0f, 7.45f, -34.7f); // on the rim of the shield disc
        nodes["NavLight_Port"] = nodes["NavLight_L"];
        nodes["NavLight_Stbd"] = nodes["NavLight_R"];
        nodes["NavLight_Tail"] = Sf92Template.At("NavLight_Tail", root, parts["Fuselage_A"].transform, tail, Quaternion.identity);
        AirframeLights.Refit(aircraft, nodes, root.InverseTransformPoint(nodes["NavLight_L"].position), tail, new Vector3(0f, -4.5f, 41f), parts["Fuselage_F"].transform);
    }

    private static void FitFlames(Aircraft aircraft, SpaceFlight flight, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        var bells = new Transform[Ff12Domain.Engines];
        for (int i = 0; i < bells.Length; i++)
        {
            Transform mouth = nodes["Exhaust_" + (i + 1)];
            bells[i] = Fs76Template.Pivot("Flame_" + (i + 1), mouth.parent, mouth.position, root.rotation);
        }
        var mouths = new List<Transform>();
        foreach ((float x, float y, float z, float dx, float dy, float dz) in Ff12Domain.Jets())
            mouths.Add(Sf92Template.At("SteeringJet_" + mouths.Count, root, parts[z > 0f ? "Fuselage_F" : "Truss"].transform, new Vector3(x, y, z),
                Quaternion.LookRotation(-new Vector3(dx, dy, dz)))); // the ship is pushed the other way
        SpaceshipFlames.Fit(aircraft, flight, bells, mouths.ToArray(), Ff12Domain.FlameScale, Ff12Domain.PuffScale);
    }
}
