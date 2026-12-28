using System;
using BoscaliSummer.Features.Airframes.Domain;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Builds the BAIT CHUTE, the parachute radar decoy dropped by the ADM-160X Bait, by cloning that decoy missile without
/// motor or warhead and registering it for network spawning.
/// </summary>
internal static class BaitChuteStore
{
    private static MissileDefinition definition;
    private static WeaponInfo info;
    private static GameObject prefab;
    private static bool failed;
    private static ClientObjectManager registeredWith;

    internal static void Reset() => registeredWith = null;

    internal static MissileDefinition Definition => definition;

    internal static void Register()
    {
        RuntimeStores.AddStep(VanguardKeys.BaitChute, BuildMissile);
    }

    private static bool BuildMissile()
    {
        if (definition != null) return true;
        if (failed || Encyclopedia.Lookup == null ||
            !Encyclopedia.Lookup.TryGetValue(VanguardKeys.MaldX, out UnitDefinition donor) ||
            donor is not MissileDefinition maldx || maldx.unitPrefab == null)
            return false;
        try
        {
            prefab = RuntimeStores.Template(maldx.unitPrefab, VanguardKeys.BaitChute);
            Missile missile = prefab.GetComponent<Missile>();
            Transform oldVisual = prefab.transform.Find("VanguardVisual");
            if (StoreArt.Prefab(StoreArt.BaitChute) != null)
            {
                if (oldVisual != null) Object.DestroyImmediate(oldVisual.gameObject);
                GameObject art = StoreArt.Spawn(StoreArt.BaitChute, prefab.transform);
                art.name = "VanguardVisual";
            }
            else if (oldVisual != null)
            {
                oldVisual.localScale *= 0.28f;
                BuildPlaceholderCanopy(oldVisual);
            }

            info = Object.Instantiate(missile.GetWeaponInfo());
            info.name = VanguardKeys.BaitChuteInfo;
            info.weaponName = "ADM-160X Parachute Decoy";
            info.shortName = "BAIT CHUTE";
            info.description = "Parachute-retarded ECM/radar decoy dispensed by ADM-160X Bait to concentrate enemy air-defense fire and expose shooters.";
            info.massPerRound = BaitRules.ChuteMass;
            info.costPerRound = 0f;
            info.blastDamage = 0f;
            info.pierceDamage = 0f;
            info.weaponPrefab = prefab;

            definition = Object.Instantiate(maldx);
            definition.name = definition.jsonKey = VanguardKeys.BaitChute;
            definition.unitName = info.weaponName;
            definition.description = info.description;
            definition.value = 0f;
            definition.mass = BaitRules.ChuteMass;
            definition.radarSize = BaitRules.ChuteRcs;
            definition.length = 0.65f;
            definition.width = 0.30f;
            definition.height = 0.30f;
            definition.unitPrefab = prefab;

            missile.definition = definition;
            missile.info = info;
            missile.mass = BaitRules.ChuteMass;
            missile.blastYield = 0f;
            missile.pierceDamage = 0f;
            missile.impactFuse = false;
            missile.motors = Array.Empty<Missile.Motor>();
            missile.flightSound = null;
            missile.finArea = 0f;
            missile.torque = 0f;
            if (missile.seeker != null) missile.seeker.triggerMissileWarning = false;
            Rigidbody rb = prefab.GetComponent<Rigidbody>();
            if (rb != null) rb.useGravity = false;
            prefab.GetComponent<NetworkIdentity>().PrefabHash = VanguardPrefabHashes.BaitChute;

            RuntimeStores.AppendMissile(definition);
            EnsureRegistered(false);
            return true;
        }
        catch (Exception error)
        {
            failed = true;
            PatchGuard.Report("Vanguard.BaitChuteStore", error);
            return false;
        }
    }

    private static void BuildPlaceholderCanopy(Transform parent)
    {
        GameObject canopy = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        canopy.name = "Canopy";
        Collider col = canopy.GetComponent<Collider>();
        if (col != null) Object.DestroyImmediate(col);
        canopy.transform.SetParent(parent, false);
        canopy.transform.localPosition = new Vector3(0f, 3.6f, 0f);
        canopy.transform.localScale = new Vector3(5.2f, 2.2f, 5.2f);
        Renderer renderer = canopy.GetComponent<Renderer>();
        if (renderer != null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader != null)
            {
                var mat = new Material(shader) { color = new Color(0.86f, 0.44f, 0.14f, 1f) };
                renderer.sharedMaterial = mat;
            }
        }
    }

    internal static void EnsureRegistered(bool byGame)
    {
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        ClientObjectManager objects = manager != null ? manager.ClientObjectManager : null;
        if (objects == null || prefab == null) return;
        if (byGame)
        {
            Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
            if (definition != null && encyclopedia != null && encyclopedia.missiles.Contains(definition)) registeredWith = objects;
            return;
        }
        if (objects == registeredWith || manager.Client == null || !manager.Client.Active) return;
        registeredWith = objects;
        objects.RegisterPrefab(prefab.GetComponent<NetworkIdentity>());
    }
}
