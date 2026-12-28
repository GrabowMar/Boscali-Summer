using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Wiring facade for Bait, BaitChute, Blackout, Saker, Remora and Manta.
internal static class Vanguard2EwWiring
{
    private static Sprite blackoutIcon;
    private static bool blackoutIconChecked;

    internal static Type[] PatchTypes => Array.Empty<Type>();

    internal static void AdaptContentPack(List<INetworkDefinition> entries)
    {
        BlackoutStore.Replace(entries);
    }

    internal static void RegisterStores(ModuleContext ctx)
    {
        BaitChuteStore.Register();
        ctx.AddSceneService<BlackoutService>(60);
    }

    internal static void RegisterNet(ModuleContext ctx)
    {
        ctx.AddNetMessage<BlackoutCloudMessage>(BlackoutNet.Write, BlackoutNet.Read, onClient: BlackoutNet.Receive);
        ctx.BindPeerAuth(BlackoutNet.OnClientAuthenticated);
    }

    internal static void OnTeardown()
    {
        BaitChuteRegistry.Clear();
        BaitChuteStore.Reset();
        BlackoutStore.Reset();
        BlackoutFlightRegistry.Clear();
        BlackoutVisuals.ResetScene();
        MantaStore.Reset();
        blackoutIcon = null;
        blackoutIconChecked = false;
    }

    internal static void EnsurePrefabs(bool byGame)
    {
        BaitChuteStore.EnsureRegistered(byGame);
        BlackoutStore.EnsureRegistered(byGame);
    }

    // Runs before the visuals attach (WeaponArticulation, RemoraVisuals): they bind joints of whatever art is in place.
    internal static void SwapStoreArt(Missile missile)
    {
        string key = missile.definition.jsonKey;
        if (key == VanguardKeys.Kestrel) TrySwapStoreArt(missile.transform, StoreArt.Saker);
        else if (key == VanguardKeys.Remora) TrySwapStoreArt(missile.transform, StoreArt.Remora);
    }

    // Until then their prefabs keep the content pack's older art, so a picture of the prefab would show the wrong drone.
    internal static GameObject FlownArt(UnitDefinition definition)
    {
        if (definition == null) return null;
        if (definition.jsonKey == VanguardKeys.Kestrel) return StoreArt.Prefab(StoreArt.Saker);
        return definition.jsonKey == VanguardKeys.Remora ? StoreArt.Prefab(StoreArt.Remora) : null;
    }

    internal static void AttachMissile(Missile missile)
    {
        if (missile == null || missile.definition == null) return;
        BaitVisuals.Attach(missile);
        BlackoutWingVisuals.Attach(missile);
        MantaBayVisuals.Attach(missile);
    }

    internal static void InitRole(Missile missile, VanguardRole role, Unit target, GlobalPosition aimpoint, GlobalPosition launchPos, Vector3 bearing)
    {
        if (role == VanguardRole.Blackout) BlackoutFlightRegistry.Init(missile, target, aimpoint, launchPos, bearing);
        else if (role == VanguardRole.BaitChute) BaitChuteRegistry.Init(missile);
    }

    internal static void TickRole(Missile missile, VanguardRole role)
    {
        if (role == VanguardRole.Blackout) BlackoutFlightRegistry.Tick(missile);
        else if (role == VanguardRole.BaitChute) BaitChuteRegistry.Tick(missile);
    }

    internal static void SlowCheckRole(Missile missile, VanguardRole role)
    {
        if (role == VanguardRole.Blackout) BlackoutFlightRegistry.SlowCheck(missile);
        else if (role == VanguardRole.BaitChute) BaitChuteRegistry.SlowCheck(missile);
    }

    internal static void ApplyLabels(Encyclopedia encyclopedia, WeaponInfo[] allWeaponInfos)
    {
        if (encyclopedia == null) return;

        for (int i = 0; i < encyclopedia.missiles.Count; i++)
        {
            MissileDefinition def = encyclopedia.missiles[i];
            if (def == null || def.unitPrefab == null || !def.unitPrefab.TryGetComponent(out Missile m)) continue;
            WeaponInfo info = m.GetWeaponInfo();
            switch (def.jsonKey)
            {
                case VanguardKeys.MaldX:
                    ApplyMetadata(def, info, BaitRules.Name, BaitRules.ShortName, BaitRules.Description, BaitRules.Price);
                    m.gLimit = BaitRules.GLimit;
                    break;

                case VanguardKeys.Blackout:
                    ApplyMetadata(def, info, BlackoutRules.Name, BlackoutRules.ShortName, BlackoutRules.Description, BlackoutRules.Price);
                    ApplyBlackoutIcon(info);
                    break;

                case VanguardKeys.Kestrel:
                    ApplyMetadata(def, info, KestrelProfile.Name, KestrelProfile.ShortName, KestrelProfile.Description, KestrelProfile.Price);
                    def.mass = KestrelProfile.Mass;
                    def.radarSize = KestrelProfile.RadarSize;
                    if (info != null) info.massPerRound = KestrelProfile.Mass;
                    KestrelDrone.ApplySakerPhysics(m);
                    break;

                case VanguardKeys.Remora:
                    ApplyMetadata(def, info, "XQ-58V Remora", "XQ-58V", RemoraArcher.Description, RemoraArcher.Price);
                    def.mass = RemoraArcher.Mass;
                    def.radarSize = RemoraArcher.RadarSize;
                    if (info != null) info.massPerRound = RemoraArcher.Mass;
                    m.mass = RemoraArcher.Mass;
                    m.finArea = RemoraArcher.FinArea;
                    m.supersonicDrag = RemoraArcher.SupersonicDrag;
                    m.gLimit = RemoraArcher.GLimit;
                    m.maxTurnRate = RemoraArcher.TurnRate;
                    if (m.motors != null)
                        for (int k = 0; k < m.motors.Length; k++)
                        {
                            m.motors[k].thrust = RemoraArcher.Thrust;
                            m.motors[k].burnTime = RemoraArcher.BurnTime;
                        }
                    break;

                case VanguardKeys.Manta:
                    ApplyMetadata(def, info, "XQ-90 Manta", "XQ-90", MantaRules.Description, MantaRules.Price);
                    def.mass = MantaRules.Mass;
                    def.radarSize = MantaRules.RadarSize;
                    def.length = MantaRules.Length;
                    def.width = MantaRules.Span;
                    def.height = MantaRules.Height;
                    if (info != null) info.massPerRound = MantaRules.Mass;
                    m.mass = MantaRules.Mass;
                    m.finArea = MantaRules.FinArea;
                    m.supersonicDrag = MantaRules.SupersonicDrag;
                    m.gLimit = MantaRules.GLimit;
                    m.maxTurnRate = MantaRules.TurnRate;
                    if (m.motors != null)
                        for (int k = 0; k < m.motors.Length; k++)
                        {
                            m.motors[k].thrust = MantaRules.Thrust;
                            m.motors[k].burnTime = MantaRules.BurnTime;
                            m.motors[k].fuelMass = MantaRules.Mass * MantaRules.FuelFraction;
                        }
                    break;
            }
        }

        for (int i = 0; i < encyclopedia.weaponMounts.Count; i++)
        {
            WeaponMount mount = encyclopedia.weaponMounts[i];
            if (mount == null || mount.info == null) continue;
            if (mount.jsonKey == VanguardKeys.KestrelMount)
            {
                mount.mountName = KestrelProfile.Name;
                mount.info.weaponName = KestrelProfile.Name;
                mount.info.shortName = KestrelProfile.ShortName;
                mount.info.description = KestrelProfile.Description;
                mount.info.costPerRound = KestrelProfile.Price;
                mount.info.massPerRound = KestrelProfile.Mass;
            }
            else if (mount.jsonKey == VanguardKeys.BlackoutSingle || mount.jsonKey == VanguardKeys.BlackoutBay)
            {
                ApplyBlackoutIcon(mount.info);
            }
            else if (mount.jsonKey == VanguardKeys.MantaMount)
            {
                mount.info.description = MantaRules.Description;
                mount.info.costPerRound = MantaRules.Price;
                mount.info.massPerRound = MantaRules.Mass;
            }
            // Mount weights were cached when the content pack initialized, before these three airframe masses were labelled.
            if (mount.info.weaponPrefab != null &&
                (mount.info.name == "WI_VG_Kestrel" || mount.info.name == "WI_VG_Remora" || mount.info.name == "WI_VG_Manta"))
                mount.mass = mount.emptyMass + mount.info.massPerRound * Mathf.Max(1, mount.ammo);
        }

        if (allWeaponInfos != null)
        {
            for (int i = 0; i < allWeaponInfos.Length; i++)
            {
                WeaponInfo wi = allWeaponInfos[i];
                if (wi == null) continue;
                if (wi.name == "WI_VG_Kestrel")
                {
                    wi.weaponName = KestrelProfile.Name;
                    wi.shortName = KestrelProfile.ShortName;
                    wi.description = KestrelProfile.Description;
                    wi.costPerRound = KestrelProfile.Price;
                }
                else if (wi.name == "WI_VG_MaldX")
                {
                    wi.description = BaitRules.Description;
                    wi.costPerRound = BaitRules.Price;
                }
                else if (wi.name == "WI_VG_Remora")
                {
                    wi.description = RemoraArcher.Description;
                    wi.costPerRound = RemoraArcher.Price;
                }
                else if (wi.name == "WI_VG_Manta")
                {
                    wi.description = MantaRules.Description;
                    wi.costPerRound = MantaRules.Price;
                }
                else if (wi.name == VanguardKeys.BlackoutInfo)
                {
                    wi.weaponName = BlackoutRules.Name;
                    wi.shortName = BlackoutRules.ShortName;
                    wi.description = BlackoutRules.Description;
                    wi.costPerRound = BlackoutRules.Price;
                    ApplyBlackoutIcon(wi);
                }
            }
        }

        EnforceMantaHeavyCarriers(encyclopedia);
        EnforceFighterRemora(encyclopedia);
    }

    private static void ApplyMetadata(MissileDefinition def, WeaponInfo info, string name, string shortName, string description, float price)
    {
        def.unitName = name;
        def.description = description;
        def.value = price;
        if (info == null) return;
        info.weaponName = name;
        info.shortName = shortName;
        info.description = description;
        info.costPerRound = price;
    }

    private static void ApplyBlackoutIcon(WeaponInfo info)
    {
        if (info == null) return;
        if (!blackoutIconChecked)
        {
            blackoutIconChecked = true;
            blackoutIcon = AssetStore.Sprite("BoscaliSummer.Vanguard.Icons.Blackout_Icon.png", 100f, 1024 * 1024);
        }
        if (blackoutIcon != null) info.weaponIcon = blackoutIcon;
    }

    // Option A Heavy Carriers Only: remove VG_Manta_Wing from light jets/trainers/helos (< 14,000 kg),
    // and offer it on the heavy carriers that do not already inherit an ARM1 station (Alkyon wing pylons, etc.).
    private static readonly string[] MantaHeavyStationStores =
    {
        "ARM1_single", "ARM1_double", "ARM1_internalx4", "ARM1_internalx2",
        "CruiseMissile1_internalx2", "AGM_heavy_single", "AGM_heavy_internalx2", "BallisticMissile1_single",
    };

    private static void EnforceMantaHeavyCarriers(Encyclopedia encyclopedia)
    {
        WeaponMount mantaMount = RuntimeStores.Mount(VanguardKeys.MantaMount);
        if (mantaMount == null) return;
        for (int i = 0; i < encyclopedia.aircraft.Count; i++)
        {
            AircraftDefinition ad = encyclopedia.aircraft[i];
            if (ad == null || ad.unitPrefab == null) continue;
            WeaponManager wm = ad.unitPrefab.GetComponentInChildren<WeaponManager>(true);
            if (wm == null || wm.hardpointSets == null) continue;

            if (!MantaRules.IsEligibleCarrier(ad.jsonKey, ad.mass))
            {
                for (int s = 0; s < wm.hardpointSets.Length; s++)
                    wm.hardpointSets[s].weaponOptions.Remove(mantaMount);
                PruneLiveAircraft(ad.jsonKey, mantaMount);
            }
            else if (ad.jsonKey == "BS_Megaplane")
            {
                MegaplaneStores.CompletePreset(ad);
            }
            else
            {
                EnsureHeavyManta(ad, wm, mantaMount);
                List<Aircraft> live = UnitRegistry.allAircraft;
                for (int k = 0; k < live.Count; k++)
                {
                    Aircraft ac = live[k];
                    if (ac != null && ac.definition == ad && ac.weaponManager != null)
                        EnsureHeavyManta(ad, ac.weaponManager, mantaMount);
                }
            }
        }
    }

    private static void PruneLiveAircraft(string aircraftKey, WeaponMount mantaMount)
    {
        List<Aircraft> live = UnitRegistry.allAircraft;
        for (int i = 0; i < live.Count; i++)
        {
            Aircraft ac = live[i];
            if (ac == null || ac.definition == null || ac.definition.jsonKey != aircraftKey || ac.weaponManager == null) continue;
            HardpointSet[] sets = ac.weaponManager.hardpointSets;
            if (sets == null) continue;
            for (int s = 0; s < sets.Length; s++) sets[s].weaponOptions.Remove(mantaMount);
        }
    }

    private static void EnsureHeavyManta(AircraftDefinition aircraft, WeaponManager wm, WeaponMount mantaMount)
    {
        if (wm == null || wm.hardpointSets == null) return;
        for (int s = 0; s < wm.hardpointSets.Length; s++)
        {
            HardpointSet set = wm.hardpointSets[s];
            if (set == null || set.weaponOptions == null || set.weaponOptions.Contains(mantaMount)) continue;
            bool heavyStation = false;
            for (int j = 0; j < set.weaponOptions.Count; j++)
            {
                WeaponMount opt = set.weaponOptions[j];
                if (opt == null || opt.jsonKey == null) continue;
                for (int k = 0; k < MantaHeavyStationStores.Length; k++)
                    if (opt.jsonKey == MantaHeavyStationStores[k]) { heavyStation = true; break; }
                if (heavyStation) break;
            }
            if (heavyStation && StationFitGate.Admits(aircraft, set, mantaMount))
                set.weaponOptions.Add(mantaMount);
        }
    }

    private static void EnforceFighterRemora(Encyclopedia encyclopedia)
    {
        WeaponMount remoraMount = RuntimeStores.FindMount(RemoraCarrierRules.MountKey);
        if (remoraMount == null) return;
        for (int i = 0; i < encyclopedia.aircraft.Count; i++)
        {
            AircraftDefinition ad = encyclopedia.aircraft[i];
            if (ad == null || ad.unitPrefab == null) continue;
            WeaponManager wm = ad.unitPrefab.GetComponentInChildren<WeaponManager>(true);
            if (wm == null || wm.hardpointSets == null) continue;

            bool changed = false;
            for (int s = 0; s < wm.hardpointSets.Length; s++)
            {
                HardpointSet set = wm.hardpointSets[s];
                if (set == null || set.weaponOptions == null) continue;
                if (RemoraCarrierRules.ShouldPruneStation(ad.jsonKey, s))
                {
                    if (set.weaponOptions.Remove(remoraMount)) changed = true;
                }
                else if (RemoraCarrierRules.IsAddedFighterStation(ad.jsonKey, s) &&
                         !set.weaponOptions.Contains(remoraMount) &&
                         StationFitGate.Admits(ad, set, remoraMount))
                {
                    set.weaponOptions.Add(remoraMount);
                    changed = true;
                }
            }
            if (!changed) continue;
            List<Aircraft> live = UnitRegistry.allAircraft;
            for (int k = 0; k < live.Count; k++)
            {
                Aircraft ac = live[k];
                if (ac == null || ac.definition != ad || ac.weaponManager == null || ac.weaponManager.hardpointSets == null) continue;
                HardpointSet[] liveSets = ac.weaponManager.hardpointSets;
                for (int s = 0; s < liveSets.Length && s < wm.hardpointSets.Length; s++)
                {
                    HardpointSet ls = liveSets[s];
                    if (ls == null || ls.weaponOptions == null) continue;
                    if (RemoraCarrierRules.ShouldPruneStation(ad.jsonKey, s))
                        ls.weaponOptions.Remove(remoraMount);
                    else if (wm.hardpointSets[s].weaponOptions.Contains(remoraMount) && !ls.weaponOptions.Contains(remoraMount))
                        ls.weaponOptions.Add(remoraMount);
                }
            }
        }
    }

    private static void TrySwapStoreArt(Transform missileRoot, string artName)
    {
        Transform old = missileRoot.Find("VanguardVisual");
        GameObject art = StoreArt.Spawn(artName, missileRoot);
        if (art == null) return;
        // The content prefab owns the live component. Both art rigs supply an
        // anchor, but the store prefab only contains renderers and transforms.
        if (artName == StoreArt.Remora && old != null && art.GetComponentInChildren<Gun>(true) == null)
        {
            Gun component = old.GetComponentInChildren<Gun>(true);
            if (component != null)
            {
                Transform anchor = StoreArt.Joint(art.transform, "Muzzle");
                if (anchor != null) component.transform.SetParent(anchor, false);
                else component.transform.SetParent(art.transform, true);
            }
        }
        else if (artName == StoreArt.Saker)
        {
            StripSakerLaunchSled(art);
        }
        if (old != null) Object.DestroyImmediate(old.gameObject);
        art.name = "VanguardVisual";
    }

    // StoreArt.Saker carries the full stowed cargo sled (Deck, LatchL/R, roller tracks) for the hold mount.
    // In flight, lift Kite onto VanguardVisual, center Kite's pivot on the missile origin, drop the sled, and
    // rebuild the LODGroup so no destroyed sled renderers remain referenced.
    internal static void StripSakerLaunchSled(GameObject art)
    {
        Transform kite = StoreArt.Joint(art.transform, "Kite");
        if (kite == null) return;
        kite.SetParent(art.transform, worldPositionStays: true);
        kite.localPosition = Vector3.zero;
        for (int i = art.transform.childCount - 1; i >= 0; i--)
        {
            Transform child = art.transform.GetChild(i);
            if (child != kite) Object.DestroyImmediate(child.gameObject);
        }
        if (!art.TryGetComponent(out LODGroup group)) return;
        var lod0 = new List<Renderer>();
        var lod1 = new List<Renderer>();
        var lod2 = new List<Renderer>();
        foreach (MeshRenderer mr in kite.GetComponentsInChildren<MeshRenderer>(true))
        {
            string n = mr.gameObject.name;
            if (n.EndsWith("_LOD1", StringComparison.Ordinal)) lod1.Add(mr);
            else if (n.EndsWith("_LOD2", StringComparison.Ordinal)) lod2.Add(mr);
            else lod0.Add(mr);
        }
        group.SetLODs(new[]
        {
            new LOD(0.06f, lod0.ToArray()),
            new LOD(0.015f, lod1.ToArray()),
            new LOD(0.002f, lod2.ToArray()),
        });
        group.RecalculateBounds();
    }
}
