using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Registers VG_Hadrian (clip-on stealth glide wing + parachute drop kit carrying crouched Q-UGV-4 Fenrir)
/// and its four deterministic hardpoint / bay / cargo-pallet mounts in fixed RuntimeStores order.
/// </summary>
internal static class HadrianStore
{
    private const string DisplayName = "Q-UGV-4 Fenrir (Glide)";
    private const string ShortName = "FENRIR";
    private const string Description =
        "Clip-on stealth glide wing and tactical parachute carrying a Q-UGV-4 Fenrir armed robodog. " +
        "Glides up to 24 km at 10:1 L/D, jettisons its wings near the drop zone, descends by parachute, " +
        "and lands directly on all four legs on slopes up to 35 degrees.";

    private const float TwinSpacingHalfM = 0.68f;
    private const float TwinClearanceM = 1.45f;
    private const float WingStowYawDeg = 82f;

    private static readonly string[] SingleCarriers = { "AGM_heavy_single", "ARM1_single", "BallisticMissile1_single" };
    private static readonly string[] TwinCarriers = { "AGM_heavy_triple", "ARM1_double", "BallisticMissile1_single" };
    private static readonly string[] BayCarriers = { "CruiseMissile1_internalx2" };
    private static readonly string[] PalletCarriers = { "VG_Hamilcar_AGM_heavy_single" };

    private static MissileDefinition definition;
    private static WeaponInfo info;
    private static GameObject prefab;
    private static ClientObjectManager registeredWith;
    private static Sprite cachedIcon;
    private static bool iconAttempted;
    private static bool failed;

    private static readonly Dictionary<HardpointSet, (AircraftDefinition Aircraft, int SetIndex)> SetOwners =
        new Dictionary<HardpointSet, (AircraftDefinition, int)>();

    internal static void Register(ModuleContext context)
    {
        // Fixed deterministic RuntimeStores registration order across all peers:
        // Single external hardpoint -> Custom wide-spaced Twin -> Internal Bay x2 -> Cargo Hold 3x Pallet.
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.HadrianSingle,
            Donor = "AGM_heavy_single",
            Carriers = SingleCarriers,
            Ready = BuildMissile,
            Build = BuildSingleMount,
        });
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.HadrianTwin,
            Donor = "AGM_heavy_single",
            Carriers = TwinCarriers,
            Ready = BuildMissile,
            Build = BuildTwinMount,
        });
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.HadrianBay,
            Donor = "CruiseMissile1_internalx2",
            Carriers = BayCarriers,
            Ready = BuildMissile,
            Build = BuildBayMount,
        });
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.HadrianPallet,
            Donor = "VG_Hamilcar_AGM_heavy_single",
            Carriers = PalletCarriers,
            Ready = BuildMissile,
            Build = BuildPalletMount,
        });
        _ = context;
    }

    internal static void EnsureRegistered(bool byGame)
    {
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        ClientObjectManager objects = manager != null ? manager.ClientObjectManager : null;
        if (objects == null || prefab == null) return;
        if (byGame)
        {
            Encyclopedia e = GameAccess.EncyclopediaOrNull;
            if (definition != null && e != null && e.missiles.Contains(definition)) registeredWith = objects;
            return;
        }
        if (objects == registeredWith || manager.Client == null || !manager.Client.Active) return;
        registeredWith = objects;
        if (prefab.TryGetComponent(out NetworkIdentity id)) objects.RegisterPrefab(id);
    }

    internal static void ApplyLabels(Encyclopedia encyclopedia, WeaponInfo[] allWeaponInfos)
    {
        Sprite icon = LoadHadrianIcon();
        if (info != null) WriteInfo(info, icon);
        if (definition != null)
        {
            definition.unitName = DisplayName;
            definition.description = Description;
            definition.value = VanguardPrices.Munition(VanguardKeys.Hadrian);
        }
        if (encyclopedia != null)
        {
            for (int i = 0; i < encyclopedia.weaponMounts.Count; i++)
            {
                WeaponMount m = encyclopedia.weaponMounts[i];
                if (m == null || m.info == null || m.info.name != VanguardKeys.HadrianInfo) continue;
                WriteInfo(m.info, icon);
                m.mountName = m.ammo > 1 ? DisplayName + " x" + m.ammo : DisplayName;
            }
        }
        if (allWeaponInfos != null)
        {
            for (int i = 0; i < allWeaponInfos.Length; i++)
            {
                WeaponInfo wi = allWeaponInfos[i];
                if (wi != null && wi.name == VanguardKeys.HadrianInfo) WriteInfo(wi, icon);
            }
        }
    }

    /// <summary>
    /// Prevents wide-spaced VG_Hadrian_Twin racks from clipping with adjacent wing pylons closer than 1.45 m.
    /// </summary>
    internal static bool Blocks(HardpointSet set, Loadout loadout)
    {
        if (set == null || loadout == null || loadout.mounts == null) return false;
        WeaponMount twin = RuntimeStores.Mount(VanguardKeys.HadrianTwin);
        if (twin == null || !loadout.mounts.Exists(m => m.WeaponMount == twin)) return false;

        if (!TryResolveOwner(set, out AircraftDefinition aircraft, out int thisIndex) ||
            aircraft == null || aircraft.unitPrefab == null)
            return false;

        WeaponManager wm = aircraft.unitPrefab.GetComponentInChildren<WeaponManager>(true);
        if (wm == null || wm.hardpointSets == null || thisIndex < 0 || thisIndex >= wm.hardpointSets.Length) return false;

        float minSq = TwinClearanceM * TwinClearanceM;
        HardpointSet thisPrefabSet = wm.hardpointSets[thisIndex];
        for (int other = 0; other < loadout.mounts.Count && other < wm.hardpointSets.Length; other++)
        {
            if (other == thisIndex || loadout.mounts[other].WeaponMount != twin) continue;
            if (SetsCloserThan(thisPrefabSet, wm.hardpointSets[other], minSq)) return true;
        }
        return false;
    }

    internal static void Reset()
    {
        registeredWith = null;
        SetOwners.Clear();
    }

    private static bool BuildMissile()
    {
        if (definition != null) return true;
        if (failed || Encyclopedia.Lookup == null) return false;

        MissileDefinition donor = FindGliderDonor();
        if (donor == null || donor.unitPrefab == null) return false;

        try
        {
            prefab = RuntimeStores.Template(donor.unitPrefab, VanguardKeys.Hadrian);
            Missile missile = prefab.GetComponent<Missile>();
            if (missile == null)
            {
                Object.DestroyImmediate(prefab);
                prefab = null;
                failed = true;
                return false;
            }

            // Strip donor visuals & colliders cleanly; replace with clip-on WingKit + crouched Fenrir Payload.
            Transform oldVisual = prefab.transform.Find("VanguardVisual");
            if (oldVisual != null) Object.DestroyImmediate(oldVisual.gameObject);
            Transform oldPayload = prefab.transform.Find("Payload");
            if (oldPayload != null) Object.DestroyImmediate(oldPayload.gameObject);
            foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
                if (r != null && !(r is ParticleSystemRenderer)) r.enabled = false;
            foreach (Collider c in prefab.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(c);

            BoxCollider hull = prefab.AddComponent<BoxCollider>();
            hull.center = new Vector3(0f, 0.55f, 0f);
            hull.size = new Vector3(0.95f, 0.90f, 2.00f);

            BuildDropVisual(prefab.transform, stowed: false);

            WeaponInfo donorInfo = missile.GetWeaponInfo();
            info = donorInfo != null ? Object.Instantiate(donorInfo) : ScriptableObject.CreateInstance<WeaponInfo>();
            WriteInfo(info, LoadHadrianIcon());
            info.name = VanguardKeys.HadrianInfo;
            info.massPerRound = HadrianProfile.TotalMassKg;
            info.blastDamage = 0f;
            info.pierceDamage = 0f;
            info.missile = true;
            info.glideBomb = true;
            info.bomb = info.nuclear = info.strategic = info.cargo = info.troops = info.sling = false;
            info.boresight = false;
            info.laserGuided = false;
            info.overHorizon = true;
            info.useWeaponDoors = true;
            info.targetRequirements = new TargetRequirements
            {
                lineOfSight = false,
                minRange = 250f,
                maxRange = HadrianProfile.MaxReach,
            };
            info.effectiveness = new RoleIdentity { antiSurface = 0.55f, antiRadar = 0.45f };
            info.weaponPrefab = prefab;

            definition = Object.Instantiate(donor);
            definition.name = definition.jsonKey = VanguardKeys.Hadrian;
            definition.unitName = DisplayName;
            definition.description = Description;
            definition.value = VanguardPrices.Munition(VanguardKeys.Hadrian);
            definition.mass = HadrianProfile.TotalMassKg;
            definition.radarSize = HadrianProfile.RadarSize;
            definition.length = 2.25f;
            definition.width = 0.96f;
            definition.height = 1.05f;
            definition.unitPrefab = prefab;

            missile.definition = definition;
            missile.info = info;
            missile.mass = HadrianProfile.TotalMassKg;
            missile.blastYield = 0f;
            missile.pierceDamage = 0f;
            missile.finArea = 1.6f;
            missile.gLimit = 8f;
            missile.maxTurnRate = HadrianProfile.MaxTurnRate;
            missile.impactFuse = false;
            if (missile.proxyFuse != null) missile.proxyFuse.enabled = false;
            missile.foldingFins = Array.Empty<Missile.FoldingFin>();

            if (missile.TryGetComponent(out OpticalSeekerCruiseMissile cruise))
                cruise.triggerMissileWarning = false;
            else if (missile.seeker != null)
                missile.seeker.triggerMissileWarning = false;

            if (missile.motors != null)
            {
                for (int i = 0; i < missile.motors.Length; i++)
                {
                    missile.motors[i].thrust = 0f;
                    missile.motors[i].burnTime = 0f;
                    missile.motors[i].fuelMass = 0f;
                    missile.motors[i].IR_intensity = HadrianProfile.IrIntensity;
                    missile.motors[i].particleSystems = Array.Empty<ParticleSystem>();
                    missile.motors[i].trailEmitters = Array.Empty<TrailEmitter>();
                    missile.motors[i].audioSources = Array.Empty<AudioSource>();
                    missile.motors[i].lights = Array.Empty<Light>();
                    missile.motors[i].startupSource = null;
                }
            }

            if (prefab.TryGetComponent(out NetworkIdentity id))
                id.PrefabHash = VanguardPrefabHashes.Hadrian;

            RuntimeStores.AppendMissile(definition);
            EnsureRegistered(false);
            Debug.Log("[Vanguard] VG_Hadrian (Q-UGV-4 Fenrir Glide Drop) built from " + donor.jsonKey);
            return true;
        }
        catch (Exception error)
        {
            failed = true;
            PatchGuard.Report("Vanguard.HadrianStore.Missile", error);
            return false;
        }
    }

    private static void BuildSingleMount(WeaponMount mount)
    {
        mount.info = info;
        mount.mountName = DisplayName;
        mount.ammo = 1;
        mount.emptyMass = 25f;
        mount.mass = mount.emptyMass + HadrianProfile.TotalMassKg;
        mount.drag = 0.08f;
        mount.emptyDrag = 0.015f;
        mount.RCS = HadrianProfile.RadarSize;
        mount.emptyRCS = 0.015f;
        mount.Cargo = false;

        foreach (MountedMissile station in mount.prefab.GetComponentsInChildren<MountedMissile>(true))
            ConfigureStation(station, dropDown: true, backwardRail: false, localOffset: null, hang: true);
    }

    private static void BuildTwinMount(WeaponMount mount)
    {
        mount.info = info;
        mount.mountName = DisplayName + " x2";
        mount.ammo = 2;
        mount.emptyMass = 55f;
        mount.mass = mount.emptyMass + HadrianProfile.TotalMassKg * 2f;
        mount.drag = 0.16f;
        mount.emptyDrag = 0.03f;
        mount.RCS = HadrianProfile.RadarSize * 1.85f;
        mount.emptyRCS = 0.025f;
        mount.Cargo = false;

        MountedMissile[] existing = mount.prefab.GetComponentsInChildren<MountedMissile>(true);
        if (existing.Length == 0) return;

        MountedMissile leftStation = existing[0];
        Vector3 basePos = leftStation.transform.localPosition;
        Quaternion baseRot = leftStation.transform.localRotation;

        // Destroy any extra donor stations beyond the first so we always create an exact symmetric wide-spaced pair.
        for (int i = 1; i < existing.Length; i++)
            if (existing[i] != null) Object.DestroyImmediate(existing[i].gameObject);

        GameObject rightGo = Object.Instantiate(leftStation.gameObject, leftStation.transform.parent);
        rightGo.name = leftStation.gameObject.name + "_R";
        rightGo.transform.localRotation = baseRot;
        MountedMissile rightStation = rightGo.GetComponent<MountedMissile>();

        // Spreader cross-beam between the two +/-0.68 m wing stations (1.36 m spacing clears 0.96 m stowed width).
        AddRackBar(mount.prefab.transform, basePos + new Vector3(0f, 0.22f, 0f), new Vector3(TwinSpacingHalfM * 2f + 0.14f, 0.09f, 0.42f));

        ConfigureStation(leftStation, dropDown: true, backwardRail: false, localOffset: basePos + new Vector3(-TwinSpacingHalfM, -0.06f, 0f), hang: true);
        ConfigureStation(rightStation, dropDown: true, backwardRail: false, localOffset: basePos + new Vector3(TwinSpacingHalfM, -0.06f, 0f), hang: true);
    }

    private static void BuildBayMount(WeaponMount mount)
    {
        mount.info = info;
        mount.mountName = DisplayName + " x2";
        mount.ammo = 2;
        mount.emptyMass = 40f;
        mount.mass = mount.emptyMass + HadrianProfile.TotalMassKg * 2f;
        mount.drag = 0f;
        mount.emptyDrag = 0f;
        mount.RCS = 0f;
        mount.emptyRCS = 0f;
        mount.missileBay = true;
        mount.Cargo = false;

        MountedMissile[] stations = mount.prefab.GetComponentsInChildren<MountedMissile>(true);
        mount.ammo = Mathf.Max(1, stations.Length);
        for (int i = 0; i < stations.Length; i++)
            ConfigureStation(stations[i], dropDown: true, backwardRail: false, localOffset: null);
    }

    private static void BuildPalletMount(WeaponMount mount)
    {
        mount.info = info;
        mount.mountName = DisplayName + " x3";
        mount.ammo = 3;
        mount.emptyMass = 90f;
        mount.mass = mount.emptyMass + HadrianProfile.TotalMassKg * 3f;
        mount.drag = 0f;
        mount.emptyDrag = 0f;
        mount.RCS = 0f;
        mount.emptyRCS = 0f;
        mount.Cargo = false;

        // Hide donor pylon/cargo visuals on the pallet root.
        foreach (Renderer r in mount.prefab.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;

        MountedMissile[] existing = mount.prefab.GetComponentsInChildren<MountedMissile>(true);
        if (existing.Length == 0) return;

        MountedMissile lead = existing[0];
        for (int i = 1; i < existing.Length; i++)
            if (existing[i] != null) Object.DestroyImmediate(existing[i].gameObject);

        lead.transform.localPosition = Vector3.zero;
        lead.transform.localRotation = Quaternion.identity;

        GameObject midGo = Object.Instantiate(lead.gameObject, lead.transform.parent);
        midGo.name = lead.gameObject.name + "_2";
        GameObject aftGo = Object.Instantiate(lead.gameObject, lead.transform.parent);
        aftGo.name = lead.gameObject.name + "_3";

        // Staggered 3-pack inside Tarantula / Groza cargo bay (3x 2.25 m units fit cleanly along hold deck).
        ConfigureStation(lead, dropDown: false, backwardRail: true, localOffset: new Vector3(0f, 0.35f, 2.2f));
        ConfigureStation(midGo.GetComponent<MountedMissile>(), dropDown: false, backwardRail: true, localOffset: new Vector3(0f, 0.35f, 0f));
        ConfigureStation(aftGo.GetComponent<MountedMissile>(), dropDown: false, backwardRail: true, localOffset: new Vector3(0f, 0.35f, -2.2f));
    }

    private static void ConfigureStation(MountedMissile station, bool dropDown, bool backwardRail, Vector3? localOffset, bool hang = false)
    {
        if (station == null) return;
        station.info = info;
        if (localOffset.HasValue) station.transform.localPosition = localOffset.Value;

        if (backwardRail)
        {
            station.railDirection = MountedMissile.RailDirection.Backward;
            station.railLength = 10f;
            station.railSpeed = 7f;
            station.railDelay = 1.6f;
        }
        else if (dropDown)
        {
            station.railDirection = MountedMissile.RailDirection.Down;
            station.railLength = 0.55f;
            station.railSpeed = 4.2f;
            station.railDelay = 0f;
        }

        // Remove donor missile mesh visuals under station and attach stowed clip-on WingKit + crouched Fenrir.
        Transform oldVisual = station.transform.Find("VanguardVisual");
        if (oldVisual != null) Object.DestroyImmediate(oldVisual.gameObject);
        Transform oldPayload = station.transform.Find("Payload");
        if (oldPayload != null) Object.DestroyImmediate(oldPayload.gameObject);
        bool hasDonor = StoreArt.Bounds(station.transform, station.transform, out Bounds donor);
        foreach (Renderer r in station.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;

        BuildDropVisual(station.transform, stowed: true);

        // External racks: hang the store (its origin is at the crouched dog's feet, 1.1 m under the lugs) with its top
        // where the donor missile's was, and no higher than the rack's own rail. Bays and the cargo pallet keep their station.
        Transform kit = station.transform.Find("VanguardVisual"), dog = station.transform.Find("Payload");
        Transform canopy = kit != null ? StoreArt.Joint(kit, "Parachute") : null;
        if (hang && hasDonor && kit != null &&
            StoreArt.Bounds(station.transform, station.transform, out Bounds store, f =>
                !(f.transform.IsChildOf(kit) || (dog != null && f.transform.IsChildOf(dog))) || (canopy != null && f.transform.IsChildOf(canopy))))
        {
            float top = donor.max.y;
            Transform rack = station.transform.parent;
            if (rack != null && StoreArt.Bounds(station.transform, rack, out Bounds rail, f => f.GetComponentInParent<MountedMissile>(true) != null))
                top = Mathf.Min(top, rail.min.y);
            station.transform.position -= station.transform.up * (store.max.y - top);
        }
    }

    /// <summary>
    /// Builds Hadrian's visual assembly: clip-on dorsal WingKit (saddle harness, folding diamond wings, compact V-tail,
    /// ChutePack) with the Q-UGV-4 Fenrir payload slung crouched directly beneath (no enclosing pod fuselage).
    /// </summary>
    internal static void BuildDropVisual(Transform parent, bool stowed)
    {
        GameObject visual;
        if (StoreArt.Prefab(StoreArt.Hadrian) != null)
        {
            visual = StoreArt.Spawn(StoreArt.Hadrian, parent);
            visual.name = "VanguardVisual";
            Transform canopy = StoreArt.Joint(visual.transform, "Parachute");
            if (canopy != null) canopy.gameObject.SetActive(false); // the art rests open; HadrianVisuals opens it in flight
            if (stowed) FoldWingJoints(visual.transform);
        }
        else
        {
            visual = BuildWingKitFallback(parent, stowed);
        }

        // Attach crouched Fenrir payload sibling so HadrianVisuals can articulate legs during Chute & Touchdown.
        if (parent.Find("Payload") == null)
        {
            GameObject payload = FenrirVehicleStore.BuildPayloadModel(parent, "Payload");
            if (payload != null)
            {
                Transform seat = StoreArt.Joint(visual.transform, "VehicleSeat");
                payload.transform.localPosition = seat != null
                    ? parent.InverseTransformPoint(seat.position)
                    : new Vector3(0f, -0.32f, 0f);
                payload.transform.localRotation = Quaternion.identity;

                // Crouch the mounted payload now; the flying one stays at rest so HadrianVisuals binds the true rest pose.
                if (stowed) RobodogGaitRig.ApplyStaticPose(payload.transform, RobodogGaitDomain.StowedCrouchPose());
            }
        }
    }

    private static GameObject BuildWingKitFallback(Transform parent, bool stowed)
    {
        var visual = new GameObject("VanguardVisual") { layer = parent.gameObject.layer };
        visual.transform.SetParent(parent, false);

        Material harnessMat = MakeMat(new Color(0.24f, 0.26f, 0.25f, 1f), 0.35f);
        Material wingMat = MakeMat(new Color(0.32f, 0.35f, 0.33f, 1f), 0.42f);
        Material chutePackMat = MakeMat(new Color(0.45f, 0.36f, 0.22f, 1f), 0.25f);

        // Detachable dorsal WingKit saddle harness (jettisoned cleanly as tumbling debris at Separate -> Chute).
        var wingKit = new GameObject("WingKit") { layer = visual.layer };
        wingKit.transform.SetParent(visual.transform, false);
        wingKit.transform.localPosition = new Vector3(0f, 0.22f, 0f);

        // Saddle spine & lug bridge
        AddPartBox(wingKit.transform, "SaddleSpine", new Vector3(0f, 0.06f, 0f), new Vector3(0.44f, 0.12f, 1.55f), harnessMat);
        AddPartBox(wingKit.transform, "ClampFront", new Vector3(0f, -0.05f, 0.48f), new Vector3(0.58f, 0.14f, 0.12f), harnessMat);
        AddPartBox(wingKit.transform, "ClampRear", new Vector3(0f, -0.05f, -0.48f), new Vector3(0.58f, 0.14f, 0.12f), harnessMat);

        // Folding high-aspect diamond glide wings (4.2 m deployed span, fold aft on WingL/WingR pivots)
        var wingL = new GameObject("WingL") { layer = visual.layer };
        wingL.transform.SetParent(wingKit.transform, false);
        wingL.transform.localPosition = new Vector3(-0.22f, 0.09f, 0.18f);
        AddPartBox(wingL.transform, "WingL_Panel", new Vector3(-0.98f, 0f, -0.14f), new Vector3(1.96f, 0.045f, 0.36f), wingMat);

        var wingR = new GameObject("WingR") { layer = visual.layer };
        wingR.transform.SetParent(wingKit.transform, false);
        wingR.transform.localPosition = new Vector3(0.22f, 0.09f, 0.18f);
        AddPartBox(wingR.transform, "WingR_Panel", new Vector3(0.98f, 0f, -0.14f), new Vector3(1.96f, 0.045f, 0.36f), wingMat);

        // Compact V-tail boom + folding V-tail stabilizers
        var tailBoom = new GameObject("TailBoom") { layer = visual.layer };
        tailBoom.transform.SetParent(wingKit.transform, false);
        tailBoom.transform.localPosition = new Vector3(0f, 0.08f, -0.78f);
        AddPartBox(tailBoom.transform, "BoomShaft", new Vector3(0f, 0f, -0.45f), new Vector3(0.11f, 0.09f, 0.92f), harnessMat);

        var tailL = new GameObject("TailL") { layer = visual.layer };
        tailL.transform.SetParent(tailBoom.transform, false);
        tailL.transform.localPosition = new Vector3(-0.04f, 0.03f, -0.84f);
        tailL.transform.localRotation = Quaternion.Euler(0f, 0f, 34f);
        AddPartBox(tailL.transform, "TailL_Fin", new Vector3(-0.28f, 0f, -0.05f), new Vector3(0.56f, 0.03f, 0.22f), wingMat);

        var tailR = new GameObject("TailR") { layer = visual.layer };
        tailR.transform.SetParent(tailBoom.transform, false);
        tailR.transform.localPosition = new Vector3(0.04f, 0.03f, -0.84f);
        tailR.transform.localRotation = Quaternion.Euler(0f, 0f, -34f);
        AddPartBox(tailR.transform, "TailR_Fin", new Vector3(0.28f, 0f, -0.05f), new Vector3(0.56f, 0.03f, 0.22f), wingMat);

        // Dorsal parachute pack mounted on Fenrir's back (stays with Fenrir when WingKit detaches!)
        var chutePack = new GameObject("ChutePack") { layer = visual.layer };
        chutePack.transform.SetParent(visual.transform, false);
        chutePack.transform.localPosition = new Vector3(0f, 0.14f, -0.22f);
        AddPartBox(chutePack.transform, "ChuteCanister", Vector3.zero, new Vector3(0.32f, 0.16f, 0.44f), chutePackMat);

        if (stowed) FoldWingJoints(visual.transform);
        return visual;
    }

    private static void FoldWingJoints(Transform visual)
    {
        Transform wingL = StoreArt.Joint(visual, "WingL");
        Transform wingR = StoreArt.Joint(visual, "WingR");
        Transform tailL = StoreArt.Joint(visual, "TailL");
        Transform tailR = StoreArt.Joint(visual, "TailR");
        // RigJoint takes store axes: the bundle joints keep Blender's frame under the FBX root.
        RigJoint.Of(wingL, visual.up).Turn(-WingStowYawDeg);
        RigJoint.Of(wingR, visual.up).Turn(WingStowYawDeg);
        RigJoint.Of(tailL, visual.forward).Turn(-HadrianVisuals.TailStowRollLDeg);
        RigJoint.Of(tailR, visual.forward).Turn(HadrianVisuals.TailStowRollRDeg);
    }

    private static void AddRackBar(Transform parent, Vector3 localPos, Vector3 scale)
    {
        AddPartBox(parent, "HadrianTwinBridge", localPos, scale, MakeMat(new Color(0.22f, 0.24f, 0.26f, 1f), 0.4f));
    }

    private static void AddPartBox(Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.layer = parent.gameObject.layer;
        Collider col = box.GetComponent<Collider>();
        if (col != null) Object.DestroyImmediate(col);
        box.transform.SetParent(parent, false);
        box.transform.localPosition = localPos;
        box.transform.localScale = scale;
        if (mat != null && box.TryGetComponent(out Renderer r)) r.sharedMaterial = mat;
    }

    private static readonly int BaseColorPropId = Shader.PropertyToID("_BaseColor");
    private static readonly int SmoothnessPropId = Shader.PropertyToID("_Smoothness");

    private static Material MakeMat(Color color, float smoothness)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) return null;
        var mat = new Material(shader) { color = color };
        if (mat.HasProperty(BaseColorPropId)) mat.SetColor(BaseColorPropId, color);
        if (mat.HasProperty(SmoothnessPropId)) mat.SetFloat(SmoothnessPropId, smoothness);
        return mat;
    }

    private static MissileDefinition FindGliderDonor()
    {
        if (Encyclopedia.Lookup.TryGetValue(VanguardKeys.Hamilcar, out UnitDefinition h) && h is MissileDefinition hm)
            return hm;
        if (Encyclopedia.Lookup.TryGetValue("CruiseMissile1", out UnitDefinition c) && c is MissileDefinition cm)
            return cm;
        return null;
    }

    private static void WriteInfo(WeaponInfo target, Sprite icon)
    {
        target.weaponName = DisplayName;
        target.shortName = ShortName;
        target.description = Description;
        target.costPerRound = VanguardPrices.Munition(VanguardKeys.Hadrian);
        if (icon != null) target.weaponIcon = icon;
    }

    private static Sprite LoadHadrianIcon()
    {
        if (iconAttempted) return cachedIcon;
        iconAttempted = true;
        cachedIcon = AssetStore.Sprite("BoscaliSummer.Vanguard.Icons.Hadrian_Icon.png", 100f, 1024 * 1024);
        return cachedIcon;
    }

    internal static bool TryResolveOwner(HardpointSet set, out AircraftDefinition aircraft, out int index)
    {
        if (SetOwners.TryGetValue(set, out var cached))
        {
            aircraft = cached.Aircraft;
            index = cached.SetIndex;
            return aircraft != null && index >= 0;
        }
        Encyclopedia e = GameAccess.EncyclopediaOrNull;
        if (e != null)
        {
            for (int i = 0; i < e.aircraft.Count; i++)
            {
                AircraftDefinition ad = e.aircraft[i];
                if (ad == null || ad.unitPrefab == null) continue;
                WeaponManager wm = ad.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                if (wm == null || wm.hardpointSets == null) continue;
                int found = Array.IndexOf(wm.hardpointSets, set);
                if (found >= 0)
                {
                    SetOwners[set] = (ad, found);
                    aircraft = ad;
                    index = found;
                    return true;
                }
            }
        }
        for (int i = 0; i < UnitRegistry.allAircraft.Count; i++)
        {
            Aircraft live = UnitRegistry.allAircraft[i];
            if (live == null || live.definition == null || live.weaponManager == null || live.weaponManager.hardpointSets == null) continue;
            int found = Array.IndexOf(live.weaponManager.hardpointSets, set);
            if (found >= 0)
            {
                SetOwners[set] = (live.definition, found);
                aircraft = live.definition;
                index = found;
                return true;
            }
        }
        aircraft = null;
        index = -1;
        return false;
    }

    internal static bool SetsCloserThan(HardpointSet a, HardpointSet b, float minDistSq)
    {
        if (a == null || b == null || a.hardpoints == null || b.hardpoints == null) return false;
        for (int i = 0; i < a.hardpoints.Count; i++)
        {
            Hardpoint ha = a.hardpoints[i];
            if (ha == null || ha.transform == null) continue;
            for (int j = 0; j < b.hardpoints.Count; j++)
            {
                Hardpoint hb = b.hardpoints[j];
                if (hb == null || hb.transform == null) continue;
                if ((ha.transform.position - hb.transform.position).sqrMagnitude < minDistSq) return true;
            }
        }
        return false;
    }
}
