using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Airframes.Patches;

internal static class SharedAirframeHooks
{
    internal static void RegisterAll()
    {
        AirframeHookRegistry.Clear();

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = SkylarkTemplate.Key,
            Subsystem = "skylark",
            DefinitionProvider = () => SkylarkTemplate.Definition,
            OnAeroPartInitialize = part =>
            {
                if (part.parentUnit != null &&
                    part.parentUnit.TryGetComponent(out SkylarkAerodynamics aero) && aero != null)
                    aero.Prepare(part);
            },
            OnApplyLivery = (_, ac) => !ac.TryGetComponent(out SkylarkDamage _),
            OnHangarInclude = (hangar, _) => SkylarkHangars.Include(hangar),
            OnMatchSupply = (hq, _) => SkylarkHangars.MatchSupply(hq),
            IsSilentElectricDrive = SkylarkDrive.IsSilent,
            OnControlsFilter = (ac, raw) =>
            {
                if (GameManager.IsLocalAircraft(ac) && ac.TryGetComponent(out SkylarkFlightMode fm) && fm != null)
                    fm.CaptureCommand(raw);
            },
            OnPostControlsFilter = ac =>
            {
                if (ac.TryGetComponent(out SkylarkFlightMode fm) && fm != null)
                {
                    fm.ApplyDroneMix();
                    fm.HoldAiFans();
                }
            },
            OnToggleAutoHover = (_, ac) =>
            {
                if (!ac.TryGetComponent(out SkylarkFlightMode flight) || flight == null) return true;
                if (SkylarkControl.FansHeld) SkylarkControl.Say("MODE LOCKED: AUTOPILOT");
                else flight.Toggle();
                return false;
            },
            PreventSelfGearBreak = true,
            OnSelfGearContact = (gear, _) =>
            {
                Collider contact = gear.contactCollider;
                AircraftModule.Log?.LogInfo("[Skylark] wheel " + gear.name + " kept: its ground line touched its own " + (contact != null ? contact.name : "part"));
                return false;
            },
            OnGunFireCheck = SkylarkCoilsDryPatch.CheckFire,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = MegaplaneTemplate.Key,
            Subsystem = "megaplane",
            DefinitionProvider = () => MegaplaneTemplate.Definition,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out MegaplaneLivery livery)) livery.SyncFromNetworkKey();
                return false;
            },
            OnHangarInclude = (hangar, _) => MegaplaneHangars.Include(hangar),
            BypassVanillaFilterInputs = true,
            OnSelectAiLoadout = (WeaponManager wm, Aircraft _, Airbase airbase, ref Loadout loadout) =>
            {
                Loadout preset = MegaplaneStores.AiPreset(wm, airbase);
                if (preset != null) loadout = preset;
            },
            OnStatusInitialize = (display, ac) =>
            {
                if (display.statusDisplays == null || ac.partLookup == null) return;
                bool damaged = false;
                for (int i = 0; i < display.statusDisplays.Count; i++)
                {
                    PartStatusDisplay tile = display.statusDisplays[i];
                    if (tile == null || tile.partImage == null) continue;
                    UnitPart part = ac.partLookup.Find(p => p != null && p.name == tile.partImage.name);
                    if (part == null || (!part.IsDetached() && part.hitPoints >= 100f)) continue;
                    if (part.IsDetached())
                    {
                        tile.DamageUnsubscribe();
                        tile.displayCondition = 0f;
                        tile.partImage.color = new Color(.7f, 0f, .25f, 1f);
                    }
                    else
                    {
                        tile.displayCondition = Mathf.InverseLerp(tile.redStatusThreshold, 100f, part.hitPoints);
                        tile.partImage.color = new Color(1f, Mathf.Min(1f, tile.displayCondition * 2f), 0f, 1f - tile.displayCondition);
                    }
                    damaged = true;
                }
                if (damaged) display.DisplayDamage();
            },
            OnAssignLoadoutMenu = MegaplanePresets.AttachToLoadoutSelector,
            OnWeaponDropdownChanged = MegaplanePresets.OnWeaponDropdownChanged,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = NightjarTemplate.Key,
            Subsystem = "nightjar",
            DefinitionProvider = () => NightjarTemplate.Definition,
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, "nightjar",
                available => Array.Exists(available, d => d != null && d.jsonKey == NightjarTemplate.DonorKey) &&
                             Array.Exists(available, d => d != null && !string.IsNullOrEmpty(d.jsonKey) &&
                                                          !d.jsonKey.StartsWith("BS_", StringComparison.Ordinal) &&
                                                          d.length >= def.length)),
            OnMatchSupply = (hq, def) => HangarSupplyHelper.MatchSupply(hq, def, "nightjar", NightjarTemplate.DonorKey, limit: 1),
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out NightjarLiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            OnStatusInitializePrefix = (display, ac) =>
            {
                Image back = display.aircraftBackground;
                if (back == null || ac.definition == null || ac.definition.mapIcon == null) return;
                if (display.statusDisplays != null)
                {
                    for (int i = 0; i < display.statusDisplays.Count; i++)
                    {
                        PartStatusDisplay donor = display.statusDisplays[i];
                        if (donor != null && donor.partImage != null && donor.partImage != back)
                            donor.partImage.gameObject.SetActive(false);
                    }
                }
                back.sprite = PartDamageMarks.Schematic(ac.definition.mapIcon);
                back.type = Image.Type.Simple;
                back.preserveAspect = true;
                display.statusDisplays = PartDamageMarks.Build(ac, back, false);
            },
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Sv78Template.Key,
            Subsystem = Sv78Template.Subsystem,
            DefinitionProvider = () => Sv78Template.Definition,
            OnAeroPartInitialize = Sv78Template.PrepareAeroPart,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Sv78LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Sv78Template.Subsystem,
                available => Array.Exists(available, d => d != null && string.Equals(d.jsonKey, "UtilityHelo1", StringComparison.Ordinal))),
            OnMatchSupply = (hq, def) => HangarSupplyHelper.MatchSupply(
                hq, def, Sv78Template.Subsystem, "UtilityHelo1", Sv78Template.DonorKey),
            OnControlsFilter = (ac, raw) =>
            {
                if (GameManager.IsLocalAircraft(ac) && ac.TryGetComponent(out Sv78Propulsion prop) && prop != null)
                    prop.CaptureCommand(raw);
            },
            OnPostControlsFilter = ac =>
            {
                if (GameManager.IsLocalAircraft(ac) && ac.TryGetComponent(out Sv78Propulsion prop) && prop != null)
                    prop.ApplyHoverMix();
            },
            OnToggleAutoHover = (_, ac) =>
            {
                if (!ac.TryGetComponent(out Sv78Propulsion prop) || prop == null) return true;
                prop.ToggleHoverOrCruise();
                return false;
            },
            OnSelfGearContact = (gear, _) =>
            {
                if (gear.attachedPart != null && !gear.attachedPart.IsDetached() &&
                    gear.gearHinge != null && gear.gearHinge.TryGetComponent(out Sv78GearRig rig) && rig != null)
                {
                    rig.IgnoreSelfContact();
                    return false;
                }
                return true;
            },
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Rh68Template.Key,
            Subsystem = Rh68Template.Subsystem,
            DefinitionProvider = () => Rh68Template.Definition,
            OnAeroPartInitialize = Rh68Template.PrepareAeroPart,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Rh68LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            RefreshDamageOnReport = true,
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Rh68Template.Subsystem,
                available => Array.Exists(available, d => d != null && string.Equals(d.jsonKey, Rh68Specs.HangarReferenceKey, StringComparison.Ordinal))),
            OnMatchSupply = (hq, def) => HangarSupplyHelper.MatchSupply(
                hq, def, Rh68Template.Subsystem, Rh68Specs.HangarReferenceKey, Rh68Template.DonorKey, Rh68Specs.SupplyLimit),
            OnSelfGearContact = (gear, _) =>
            {
                if (gear.attachedPart != null && !gear.attachedPart.IsDetached() &&
                    gear.gearHinge != null && gear.gearHinge.TryGetComponent(out Rh68GearRig rig) && rig != null)
                {
                    rig.IgnoreSelfContact();
                    return false;
                }
                return true;
            },
            OnGunFireCheck = (_, ac) => !(ac.TryGetComponent(out Rh68Damage damage) && damage.NoseLost),
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Km24Domain.JsonKey,
            Subsystem = Km24Domain.Subsystem,
            DefinitionProvider = () => Km24Template.Definition,
            OnAeroPartInitialize = Cb43Template.PrepareAeroPart,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Km24LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            RefreshDamageOnReport = true,
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Km24Domain.Subsystem,
                available => Array.Exists(available, d => d != null && Km24Domain.IsHangarHostKey(d.jsonKey))),
            OnSelectAiLoadout = SelectStandardPresetWithoutCargo,
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Kr37Domain.JsonKey,
            Subsystem = Kr37Template.Subsystem,
            DefinitionProvider = () => Kr37Template.Definition,
            OnAeroPartInitialize = Kr37Template.PrepareAeroPart,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Kr37LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            RefreshDamageOnReport = true,
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Kr37Template.Subsystem,
                available => Array.Exists(available, d => d != null && Kr37Domain.IsHangarHostKey(d.jsonKey))),
            OnMatchSupply = (hq, def) => HangarSupplyHelper.MatchSupply(
                hq, def, Kr37Template.Subsystem, Kr37Domain.IfritKey),
            OnControlsFilter = (ac, raw) =>
            {
                if (Kr37Net.Active.Count > 0 && ac.TryGetComponent(out Kr37Propulsion prop) && prop != null)
                    prop.CaptureCommand(raw);
            },
            OnToggleAutoHover = (cf, ac) =>
            {
                if ((cf.HasAutoHover() && !ac.IsLanded()) || !ac.TryGetComponent(out Kr37Propulsion prop) || prop == null)
                    return true;
                prop.ToggleVectoring();
                return false;
            },
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
            SubscribeChildDamageReporters = true,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Hx42Domain.JsonKey,
            Subsystem = Hx42Template.Subsystem,
            DefinitionProvider = () => Hx42Template.Definition,
            OnAeroPartInitialize = Hx42Template.PrepareAeroPart,
            OnWeaponsSpawned = ac =>
            {
                if (ac.TryGetComponent(out Hx42WeaponState weapons) && weapons != null)
                    weapons.OnWeaponsSpawned();
            },
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Hx42LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Hx42Template.Subsystem,
                available =>
                {
                    if (!Array.Exists(available, d => d != null && Hx42Domain.IsHangarHostKey(d.jsonKey))) return false;
                    float maxHostLen = 0f;
                    for (int i = 0; i < available.Length; i++)
                    {
                        AircraftDefinition d = available[i];
                        if (d == null || d == def) continue;
                        if (!string.IsNullOrEmpty(d.jsonKey) && d.jsonKey.StartsWith("BS_", StringComparison.Ordinal)) continue;
                        if (d.length > maxHostLen) maxHostLen = d.length;
                    }
                    return Hx42Domain.FitsHangarLength(maxHostLen);
                }),
            OnMatchSupply = (hq, def) => HangarSupplyHelper.MatchSupply(
                hq, def, Hx42Template.Subsystem, Hx42Domain.DonorKey, limit: Hx42Domain.SupplyLimit),
            OnStatusInitializePrefix = (display, ac) =>
            {
                if (display.statusDisplays == null) return;
                AeroPart rootPart = ac.GetComponent<AeroPart>();
                if (rootPart == null) return;
                string liveRootName = rootPart.gameObject.name;
                for (int i = 0; i < display.statusDisplays.Count; i++)
                {
                    PartStatusDisplay disp = display.statusDisplays[i];
                    if (disp == null || disp.partImage == null) continue;
                    string tileName = disp.partImage.gameObject.name;
                    if (tileName == Hx42Domain.JsonKey || tileName == Hx42Domain.JsonKey + "(Clone)")
                    {
                        disp.partImage.gameObject.name = liveRootName;
                        break;
                    }
                }
            },
            SubscribeChildDamageReporters = true,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Qv7Domain.JsonKey,
            Subsystem = Qv7Domain.Subsystem,
            DefinitionProvider = () => Qv7Template.Definition,
            OnAeroPartInitialize = Cb43Template.PrepareAeroPart,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Qv7LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            RefreshDamageOnReport = true,
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Qv7Domain.Subsystem,
                available => Array.Exists(available, d => d != null && Qv7Domain.IsHangarHostKey(d.jsonKey))),
            OnControlsFilter = (ac, raw) =>
            {
                if (GameManager.IsLocalAircraft(ac) && ac.TryGetComponent(out Qv7Flight flight) && flight != null)
                    flight.CaptureCommand(raw);
            },
            OnPostControlsFilter = ac =>
            {
                if (ac.TryGetComponent(out Qv7Flight flight) && flight != null) flight.WriteInputs();
            },
            OnToggleAutoHover = (_, ac) =>
            {
                if (!ac.TryGetComponent(out Qv7Flight flight) || flight == null) return true;
                flight.Toggle();
                return false;
            },
            OnSelectAiLoadout = SelectStandardPresetWithoutCargo,
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Cb43Domain.JsonKey,
            Subsystem = Cb43Domain.Subsystem,
            DefinitionProvider = () => Cb43Template.Definition,
            OnAeroPartInitialize = Cb43Template.PrepareAeroPart,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Cb43LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            RefreshDamageOnReport = true,
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Cb43Domain.Subsystem,
                available => Array.Exists(available, d => d != null && Cb43Domain.IsLargeHangarHostKey(d.jsonKey))),
            OnMatchSupply = (hq, def) => HangarSupplyHelper.MatchSupply(
                hq, def, Cb43Domain.Subsystem, Cb43Domain.DonorKey),
            OnSelectAiLoadout = SelectStandardPresetWithoutCargo,
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Uc48Domain.JsonKey,
            Subsystem = Uc48Domain.Subsystem,
            DefinitionProvider = () => Uc48Template.Definition,
            OnAeroPartInitialize = Cb43Template.PrepareAeroPart,
            RefreshDamageOnReport = true,
            OnHangarInclude = (hangar, _) => Uc48Hangars.Include(hangar),
            OnMatchSupply = (hq, _) => Uc48Hangars.MatchSupply(hq),
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Fs9Domain.JsonKey,
            Subsystem = Fs9Domain.Subsystem,
            DefinitionProvider = () => Fs9Template.Definition,
            OnAeroPartInitialize = Cb43Template.PrepareAeroPart,
            RefreshDamageOnReport = true,
            OnHangarInclude = (hangar, _) => Fs9Hangars.Include(hangar),
            OnMatchSupply = (hq, _) => Fs9Hangars.MatchSupply(hq),
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Vx77Domain.JsonKey,
            Subsystem = Vx77Domain.Subsystem,
            DefinitionProvider = () => Vx77Template.Definition,
            OnAeroPartInitialize = Cb43Template.PrepareAeroPart,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Vx77LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            RefreshDamageOnReport = true,
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Vx77Domain.Subsystem,
                available => Array.Exists(available, d => d != null && Vx77Domain.IsHangarHostKey(d.jsonKey))),
            OnSelectAiLoadout = SelectStandardPresetWithoutCargo,
            OnGunFireCheck = (gun, ac) =>
            {
                if (gun.info != Vx77Weapons.RailInfo || !ac.LocalSim) return true;
                return !ac.TryGetComponent(out Vx77Systems systems) || systems == null || systems.GunOut;
            },
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Tr59Domain.JsonKey,
            Subsystem = Tr59Domain.Subsystem,
            DefinitionProvider = () => Tr59Template.Definition,
            OnAeroPartInitialize = Tr59Template.PrepareAeroPart,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Tr59LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            RefreshDamageOnReport = true,
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Tr59Domain.Subsystem,
                available => Array.Exists(available, d => d != null && string.Equals(d.jsonKey, Tr59Domain.HangarReferenceKey, StringComparison.Ordinal))),
            OnMatchSupply = (hq, def) => HangarSupplyHelper.MatchSupply(
                hq, def, Tr59Domain.Subsystem, Tr59Domain.HangarReferenceKey, Tr59Domain.DonorKey, Tr59Domain.SupplyLimit),
            OnControlsFilter = (ac, raw) =>
            {
                if (GameManager.IsLocalAircraft(ac) && ac.TryGetComponent(out Tr59Propulsion flight) && flight != null)
                    flight.CaptureCommand(raw);
            },
            OnPostControlsFilter = ac =>
            {
                if (GameManager.IsLocalAircraft(ac) && ac.TryGetComponent(out Tr59Propulsion flight) && flight != null)
                    flight.ApplyHoverMix();
            },
            OnToggleAutoHover = (_, ac) =>
            {
                if (!ac.TryGetComponent(out Tr59Propulsion flight) || flight == null) return true;
                flight.ToggleHoverOrCruise();
                return false;
            },
            OnSelfGearContact = (gear, _) =>
            {
                if (gear.attachedPart == null || gear.attachedPart.IsDetached() || gear.gearHinge == null ||
                    !gear.gearHinge.TryGetComponent(out Tr59GearRig rig) || rig == null) return true;
                rig.IgnoreSelfContact();
                return false;
            },
            OnSelectAiLoadout = SelectStandardPresetWithoutCargo,
            OnGunFireCheck = (_, ac) => !ac.TryGetComponent(out Tr59Systems systems) || systems == null || !systems.NoseLost,
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Ch56Domain.JsonKey,
            Subsystem = Ch56Domain.Subsystem,
            DefinitionProvider = () => Ch56Template.Definition,
            OnAeroPartInitialize = Ch56Template.PrepareAeroPart,
            OnWeaponsSpawned = ac =>
            {
                if (ac.TryGetComponent(out Ch56PodController pods) && pods != null)
                    pods.RefreshFromWeapons();
            },
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Ch56LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Ch56Domain.Subsystem,
                available => Array.Exists(available, d => d != null && string.Equals(d.jsonKey, Ch56Domain.DonorKey, StringComparison.Ordinal))),
            OnMatchSupply = (hq, def) => HangarSupplyHelper.MatchSupply(
                hq, def, Ch56Domain.Subsystem, Ch56Domain.DonorKey),
            OnSelectAiLoadout = (WeaponManager wm, Aircraft _, Airbase _, ref Loadout loadout) => SanitizeCh56AiLoadout(wm, loadout),
            OnAssignLoadoutMenu = Ch56HangarPodStrip.AttachToLoadoutSelector,
            OnWeaponDropdownChanged = Ch56HangarPodStrip.OnWeaponDropdownChanged,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Uh14Domain.JsonKey,
            Subsystem = Uh14Domain.Subsystem,
            DefinitionProvider = () => Uh14Template.Definition,
            OnAeroPartInitialize = Cb43Template.PrepareAeroPart,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Uh14LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            RefreshDamageOnReport = true,
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Uh14Domain.Subsystem,
                available => Array.Exists(available, d => d != null && Uh14Domain.IsHangarHostKey(d.jsonKey))),
            OnSelectAiLoadout = SelectStandardPresetWithoutCargo,
            OnGunFireCheck = (gun, ac) =>
            {
                if (gun.info != Uh14Weapons.GunInfo || !ac.LocalSim) return true;
                return !ac.TryGetComponent(out Uh14Systems systems) || systems == null || systems.GunsOut;
            },
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Fs76Domain.JsonKey,
            Subsystem = Fs76Domain.Subsystem,
            DefinitionProvider = () => Fs76Template.Definition,
            OnApplyLivery = (part, ac) =>
            {
                if (!Fs76Visuals.Owns(part)) return true;
                Fs76Visuals.PaintPart(part, ac.NetworkLiveryKey);
                return false;
            },
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Fs76Domain.Subsystem,
                available => !(hangar.attachedUnit is Ship) &&
                             Array.Exists(available, d => d != null && d.jsonKey == Fs76Domain.DonorKey)),
            OnMatchSupply = (hq, def) => HangarSupplyHelper.MatchSupply(
                hq, def, Fs76Domain.Subsystem, Fs76Domain.DonorKey),
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Jf45Domain.JsonKey,
            Subsystem = Jf45Domain.Subsystem,
            DefinitionProvider = () => Jf45Template.Definition,
            OnAeroPartInitialize = Cb43Template.PrepareAeroPart,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Jf45LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            RefreshDamageOnReport = true,
            // No tail hook and no catapult fittings: airfields only.
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Jf45Domain.Subsystem,
                available => !(hangar.attachedUnit is Ship) &&
                             Array.Exists(available, d => d != null && d.jsonKey == Jf45Domain.DonorKey)),
            OnSelectAiLoadout = SelectStandardPresetWithoutCargo,
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        foreach ((string key, string subsystem, Func<AircraftDefinition> made) in new (string, string, Func<AircraftDefinition>)[]
                 {
                     (Sf92Domain.JsonKey, Sf92Domain.Subsystem, () => Sf92Template.Definition), (Ff12Domain.JsonKey, Ff12Domain.Subsystem, () => Ff12Template.Definition),
                 })
        {
            AirframeHookRegistry.Register(new AirframeHookSpec
            {
                JsonKey = key,
                Subsystem = subsystem,
                DefinitionProvider = made,
                OnAeroPartInitialize = Cb43Template.PrepareAeroPart,
                OnApplyLivery = SwapSpaceshipLivery,
                RefreshDamageOnReport = true,
                // Once it is listed the donor is gone from the hangar: only spacecraft stay on an airless map.
                OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                    hangar, def, subsystem,
                    available => WeatherState.Airless && !(hangar.attachedUnit is Ship) &&
                                 Array.Exists(available, d => d == def || (d != null && d.jsonKey == Sf92Domain.DonorKey))),
                OnMatchSupply = (hq, def) =>
                {
                    if (WeatherState.Airless) HangarSupplyHelper.MatchSupply(hq, def, subsystem, Sf92Domain.DonorKey);
                },
                OnToggleAutoHover = ToggleSpaceFlight,
                BypassVanillaFilterInputs = true,
                OnSelectAiLoadout = SelectStandardPresetWithoutCargo,
                OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
            });
        }

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Kr41Domain.JsonKey,
            Subsystem = Kr41Domain.Subsystem,
            DefinitionProvider = () => Kr41Template.Definition,
            OnAeroPartInitialize = Cb43Template.PrepareAeroPart,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Kr41LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            RefreshDamageOnReport = true,
            // No tail hook and no catapult fittings: airfields only.
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Kr41Domain.Subsystem,
                available => !(hangar.attachedUnit is Ship) &&
                             Array.Exists(available, d => d != null && d.jsonKey == Kr41Domain.DonorKey)),
            OnSelectAiLoadout = SelectStandardPresetWithoutCargo,
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Fs83Domain.JsonKey,
            Subsystem = Fs83Domain.Subsystem,
            DefinitionProvider = () => Fs83Template.Definition,
            OnAeroPartInitialize = Cb43Template.PrepareAeroPart,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Fs83LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            RefreshDamageOnReport = true,
            // No tail hook and no catapult fittings: airfields only.
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Fs83Domain.Subsystem,
                available => !(hangar.attachedUnit is Ship) &&
                             Array.Exists(available, d => d != null && d.jsonKey == Fs83Domain.DonorKey)),
            OnSelectAiLoadout = SelectStandardPresetWithoutCargo,
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        // Its drone has no hangar: it only leaves an FS-83.
        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Fs83dDomain.JsonKey,
            Subsystem = Fs83Domain.Subsystem,
            DefinitionProvider = () => Fs83dTemplate.Definition,
            OnAeroPartInitialize = Cb43Template.PrepareAeroPart,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Fs83LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            RefreshDamageOnReport = true,
            OnSelectAiLoadout = SelectStandardPresetWithoutCargo,
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = PalagliderDomain.JsonKey,
            Subsystem = PalagliderDomain.Subsystem,
            DefinitionProvider = () => PalagliderTemplate.Definition,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out PalagliderLiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, PalagliderDomain.Subsystem,
                available => Array.Exists(available, d => d != null && d.jsonKey == PalagliderDomain.DonorKey)),
            BypassVanillaFilterInputs = true,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = BoscalloonDomain.JsonKey,
            Subsystem = BoscalloonDomain.Subsystem,
            DefinitionProvider = () => BoscalloonTemplate.Definition,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out BoscalloonLiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            // Open sky above it, so helicopter pads only; a deck may be under way faster than the fan can follow.
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, BoscalloonDomain.Subsystem,
                _ => hangar.attachedUnit is Building pad && pad.definition != null && pad.definition.jsonKey == "Helipad"),
            BypassVanillaFilterInputs = true,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Hc90Domain.JsonKey,
            Subsystem = Hc90Domain.Subsystem,
            DefinitionProvider = () => Hc90Template.Definition,
            OnAeroPartInitialize = Hc90Template.PrepareAeroPart,
            OnApplyLivery = (_, ac) =>
            {
                if (ac.TryGetComponent(out Hc90LiverySwapper swapper) && swapper != null)
                    swapper.SyncFromNetworkKey();
                return false;
            },
            RefreshDamageOnReport = true,
            OnHangarInclude = (hangar, def) => HangarSupplyHelper.IncludeInHangar(
                hangar, def, Hc90Domain.Subsystem,
                available => !(hangar.attachedUnit is Ship) &&
                             Array.Exists(available, d => d != null && Hc90Domain.IsHangarHostKey(d.jsonKey))),
            OnMatchSupply = (hq, def) => HangarSupplyHelper.MatchSupply(
                hq, def, Hc90Domain.Subsystem, Hc90Domain.DonorKey, limit: 1),
            OnToggleAutoHover = (_, ac) =>
            {
                if (!ac.TryGetComponent(out Hc90Flight flight) || flight == null) return true;
                flight.ToggleHoverLock();
                return false;
            },
            BypassVanillaFilterInputs = true,
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        AirframeHookRegistry.Register(new AirframeHookSpec
        {
            JsonKey = Kr77Template.Key,
            Subsystem = Kr77Template.Subsystem,
            DefinitionProvider = () => Kr77Template.Definition,
            OnAeroPartInitialize = Kr77Template.PrepareAeroPart,
            OnApplyLivery = Kr77Hooks.OnApplyLivery,
            RefreshDamageOnReport = true,
            OnHangarInclude = Kr77Hooks.OnHangarInclude,
            OnMatchSupply = Kr77Hooks.OnMatchSupply,
            OnToggleAutoHover = Kr77Hooks.OnToggleAutoHover,
            OnGunFireCheck = Kr77Hooks.OnGunFireCheck,
            OnSelectAiLoadout = SelectStandardPresetWithoutCargo,
            OnStatusInitializePrefix = BuildSilhouetteDamageMarks,
        });

        AirframeHookSpec sb91 = Sb91Hooks.BuildSpec();
        sb91.OnStatusInitializePrefix = BuildSilhouetteDamageMarks;
        AirframeHookRegistry.Register(sb91);
    }

    private static bool SwapSpaceshipLivery(object _, Aircraft aircraft)
    {
        if (aircraft.TryGetComponent(out SpaceshipLiverySwapper swapper)) swapper.SyncFromNetworkKey();
        return false;
    }

    private static bool ToggleSpaceFlight(ControlsFilter _, Aircraft aircraft)
    {
        if (aircraft.TryGetComponent(out SpaceFlight flight)) flight.Toggle();
        return false;
    }

    private static void BuildSilhouetteDamageMarks(StatusDisplay display, Aircraft aircraft)
    {
        if (display.statusDisplays == null || display.statusDisplays.Count != 0) return;
        display.statusDisplays = PartDamageMarks.Build(aircraft, display.aircraftBackground, Sv78Template.Is(aircraft));
    }

    private static void SelectStandardPresetWithoutCargo(
        WeaponManager manager,
        Aircraft aircraft,
        Airbase airbase,
        ref Loadout loadout)
    {
        if (aircraft.definition == null || aircraft.definition.aircraftParameters == null) return;
        StandardLoadout preset = aircraft.definition.aircraftParameters.GetRandomStandardLoadout(aircraft.definition, aircraft.NetworkHQ);
        if (preset == null)
        {
            StationFitGate.DropBlocked(manager.hardpointSets, loadout, stockToo: true);
            return;
        }
        loadout = preset.loadout.Clone();
        for (int i = 0; i < loadout.mounts.Count; i++)
            if (loadout.mounts[i].MountType == MountType.Cargo) loadout.mounts[i] = Loadout.Mount.Empty;
    }

    internal static void SanitizeCh56AiLoadout(WeaponManager manager, Loadout loadout)
    {
        if (manager == null || loadout == null || loadout.mounts == null ||
            manager.hardpointSets == null || manager.hardpointSets.Length != Ch56Domain.HardpointSetCount ||
            !Ch56PodRules.IsCh56HardpointSetName(manager.hardpointSets[0].name))
            return;

        var keys = new string[Ch56Domain.HardpointSetCount];
        for (int i = 0; i < Ch56Domain.HardpointSetCount && i < loadout.mounts.Count; i++)
        {
            WeaponMount m = loadout.mounts[i].WeaponMount;
            keys[i] = m != null ? m.jsonKey : null;
        }
        List<int> invalid = Ch56PodRules.FindInvalidSlots(keys);
        for (int i = 0; i < invalid.Count; i++)
        {
            int slot = invalid[i];
            if (slot >= 0 && slot < loadout.mounts.Count)
                loadout.mounts[slot] = Loadout.Mount.Empty;
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeAeroInitializePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.AeroPartOnInitialize;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(AeroPart __instance)
    {
        try
        {
            if (__instance != null &&
                AirframeHookRegistry.TryGet(__instance.parentUnit, out _, out AirframeHookSpec spec) &&
                spec.OnAeroPartInitialize != null)
            {
                spec.OnAeroPartInitialize(__instance);
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeAeroInitializePatch), e);
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeComplexPhysicsPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftSetComplexPhysics;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Aircraft __instance)
    {
        try
        {
            if (__instance == null || !AirframeHookRegistry.TryGet(__instance, out AirframeHookSpec spec, checkSubsystem: false))
                return;
            if (__instance.TryGetComponent(out AirframeInternalCollisionFilter filter) && filter != null)
                filter.IgnoreInternalContacts();
            spec.OnComplexPhysics?.Invoke(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeComplexPhysicsPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeSpawnWeaponsPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponManagerSpawnWeapons;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Aircraft ___aircraft)
    {
        try
        {
            if (___aircraft == null || !AirframeHookRegistry.TryGet(___aircraft, out AirframeHookSpec spec, checkSubsystem: false))
                return;
            if (___aircraft.TryGetComponent(out AirframeInternalCollisionFilter filter) && filter != null)
                filter.IgnoreInternalContacts();
            spec.OnWeaponsSpawned?.Invoke(___aircraft);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeSpawnWeaponsPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeControlsFilterPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterFilter;
    private static bool Prepare() => TargetMethod() != null && GameRefs.AircraftRefs.ControlsFilterAircraft?.FieldType == typeof(Aircraft);

    [HarmonyPrefix]
    private static void Prefix(Aircraft ___aircraft, Vector3 __1, out AirframeHookSpec __state)
    {
        __state = null;
        try
        {
            if (___aircraft != null && AirframeHookRegistry.TryGet(___aircraft, out AirframeHookSpec spec))
            {
                __state = spec;
                spec.OnControlsFilter?.Invoke(___aircraft, __1);
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeControlsFilterPatch) + ".Prefix", e);
        }
    }

    [HarmonyPostfix]
    private static void Postfix(Aircraft ___aircraft, AirframeHookSpec __state)
    {
        if (__state == null || __state.OnPostControlsFilter == null || ___aircraft == null) return;
        try
        {
            __state.OnPostControlsFilter(___aircraft);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeControlsFilterPatch) + ".Postfix", e);
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeModeButtonPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterToggleAutoHover;
    private static bool Prepare() => TargetMethod() != null && GameRefs.AircraftRefs.ControlsFilterAircraft?.FieldType == typeof(Aircraft);

    [HarmonyPrefix]
    private static bool Prefix(ControlsFilter __instance, Aircraft ___aircraft)
    {
        try
        {
            if (___aircraft != null &&
                GameManager.IsLocalAircraft(___aircraft) &&
                !___aircraft.IsAutoHoverEnabled() &&
                AirframeHookRegistry.TryGet(___aircraft, out AirframeHookSpec spec) &&
                spec.OnToggleAutoHover != null)
            {
                return spec.OnToggleAutoHover(__instance, ___aircraft);
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeModeButtonPatch), e);
        }
        return true;
    }
}

[HarmonyPatch]
internal static class SharedAirframeGearBreakPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.LandingGearBreakWheel;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(LandingGear __instance)
    {
        try
        {
            Aircraft ac = __instance != null ? __instance.aircraft : null;
            if (ac == null || !AirframeHookRegistry.TryGet(ac, out AirframeHookSpec spec)) return true;
            if (!spec.PreventSelfGearBreak && spec.OnSelfGearContact == null) return true;
            if (!AirframeHookRegistry.IsSelfGearContact(__instance, ac)) return true;
            return spec.OnSelfGearContact != null ? spec.OnSelfGearContact(__instance, ac) : false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeGearBreakPatch), e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeSilentRunningPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitHasIRSignature;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Unit __instance, ref bool __result)
    {
        if (!__result || __instance == null) return;
        try
        {
            if (AirframeHookRegistry.TryGet(__instance, out Aircraft ac, out AirframeHookSpec spec) &&
                AirframeHookRegistry.CheckSilentRunning(ac, spec))
            {
                __result = false;
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeSilentRunningPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeElectricFuelPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftUseFuel;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    [HarmonyAfter("com.marci.boscalisummer.module.mission")]
    private static bool Prefix(Aircraft __instance, float fuelDrawn, ref bool __result)
    {
        if (__instance == null) return true;
        try
        {
            if (!AirframeHookRegistry.TryGet(__instance, out AirframeHookSpec spec) ||
                !AirframeHookRegistry.CheckConsumeElectricFuel(__instance, fuelDrawn, spec))
            {
                return true;
            }
            __result = true;
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeElectricFuelPatch), e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeStatusInitializePatch
{
    private static MethodBase TargetMethod() => GameRefs.UiRefs.StatusDisplayInitialize;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(StatusDisplay __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance != null && aircraft != null &&
                AirframeHookRegistry.TryGet(aircraft, out AirframeHookSpec spec, checkSubsystem: false) &&
                spec.OnStatusInitializePrefix != null)
            {
                spec.OnStatusInitializePrefix(__instance, aircraft);
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeStatusInitializePatch) + ".Prefix", e);
        }
    }

    [HarmonyPostfix]
    private static void Postfix(StatusDisplay __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || aircraft == null ||
                !AirframeHookRegistry.TryGet(aircraft, out AirframeHookSpec spec, checkSubsystem: false))
                return;
            if (spec.SubscribeChildDamageReporters)
                AirframeHookRegistry.SubscribeChildDamageReporters(__instance, aircraft);
            spec.OnStatusInitialize?.Invoke(__instance, aircraft);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeStatusInitializePatch) + ".Postfix", e);
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeAiLoadoutPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponManagerSelectAiAircraftWeapons;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(WeaponManager __instance, Airbase parentAirbase, ref Loadout __result)
    {
        try
        {
            if (__result != null && __result.mounts != null)
            {
                for (int i = 0; i < __result.mounts.Count; i++)
                {
                    WeaponMount pick = __result.mounts[i].WeaponMount;
                    if (pick != null && pick.jsonKey == NightjarBooster.Key)
                        __result.mounts[i] = Loadout.Mount.Empty;
                }
            }
            if (__instance == null) return;
            if (AirframeHookRegistry.TryGet(__instance.aircraft, out AirframeHookSpec spec) && spec.OnSelectAiLoadout != null)
            {
                spec.OnSelectAiLoadout(__instance, __instance.aircraft, parentAirbase, ref __result);
            }
            else if (__instance.aircraft == null && MissionProfile.AllowsModule(Ch56Domain.Subsystem))
            {
                SharedAirframeHooks.SanitizeCh56AiLoadout(__instance, __result);
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeAiLoadoutPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeGunFirePatch
{
    private static IEnumerable<MethodBase> TargetMethods() =>
        new MethodBase[] { GameRefs.AircraftRefs.GunFire, GameRefs.AircraftRefs.LaserFire }.Where(m => m != null);
    private static bool Prepare() => TargetMethods().Any();

    [HarmonyPrefix]
    [HarmonyAfter("com.marci.boscalisummer.module.support")]
    private static bool Prefix(Weapon __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        try
        {
            if (__instance == null || !(__instance.attachedUnit is Aircraft ac)) return true;
            // A turret points past its own wing, a pod hangs behind a sponson: hold fire until the way is clear.
            if (AircraftParts.InTheWay(__instance) != null) return false;
            if (__instance is Gun gun && AirframeHookRegistry.TryGet(ac, out AirframeHookSpec spec) && spec.OnGunFireCheck != null)
                return spec.OnGunFireCheck(gun, ac);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeGunFirePatch), e);
        }
        return true;
    }
}

/// <summary>Rolls the game's scatter for an aircraft's round, and rolls again when that round would strike the aircraft itself: beside a pod
/// stands a nose, an intake or a tank, well inside a wide cone. With no way clear the round flies straight, as SharedAirframeGunFirePatch allowed it.</summary>
[HarmonyPatch]
internal static class SharedAirframeScatterPatch
{
    private const int Rolls = 8;

    private static MethodBase TargetMethod() => GameRefs.NativeCore.BulletSimAddBullet;
    private static bool Prepare() => TargetMethod() != null;

    // After the HX-42's own aim has bent the way of its rounds.
    [HarmonyPrefix]
    [HarmonyPriority(Priority.Last)]
    private static bool Prefix(Transform muzzle, ref Vector3 inheritedVelocity, ref float spread, Unit ___owner)
    {
        if (!(___owner is Aircraft)) return true;
        try
        {
            for (int i = 0; i < Rolls; i++)
            {
                Vector3 way = inheritedVelocity + UnityEngine.Random.insideUnitSphere.normalized * UnityEngine.Random.Range(0f, spread * 1.2f);
                if (AircraftParts.InTheWay(___owner, muzzle, way) != null) continue;
                inheritedVelocity = way;
                spread = 0f;
                return true;
            }
            // A gun fires on for two frames after its trigger, and its turret may have turned into the hull by then.
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeScatterPatch), e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
internal static class SharedAirframeFilterInputsPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Aircraft __instance)
    {
        try
        {
            return !AirframeHookRegistry.TryGet(__instance, out AirframeHookSpec spec, checkSubsystem: false) ||
                   !spec.BypassVanillaFilterInputs;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeFilterInputsPatch), e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeLoadoutMenuPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.LoadoutSelectorAssignAircraft;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(
        LoadoutSelector __instance,
        Aircraft ___aircraft,
        Transform ___backgroundTransform,
        List<WeaponSelector> ___weaponSelectors)
    {
        try
        {
            IReadOnlyList<AirframeHookSpec> specs = AirframeHookRegistry.Specs;
            for (int i = 0; i < specs.Count; i++)
                specs[i].OnAssignLoadoutMenu?.Invoke(__instance, ___aircraft, ___backgroundTransform, ___weaponSelectors);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeLoadoutMenuPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeLoadoutDropdownPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponSelectorDropdownChanged;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(WeaponSelector __instance, Aircraft ___aircraft)
    {
        try
        {
            if (AirframeHookRegistry.TryGet(___aircraft, out AirframeHookSpec spec, checkSubsystem: false) &&
                spec.OnWeaponDropdownChanged != null)
            {
                spec.OnWeaponDropdownChanged(__instance, ___aircraft);
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeLoadoutDropdownPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeTurbojetFixedUpdatePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.TurbojetFixedUpdate;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(Turbojet __instance)
    {
        if (Hx42Propulsion.Jets.Count == 0 || __instance == null) return;
        try
        {
            if (Hx42Propulsion.Jets.TryGetValue(__instance, out Hx42Propulsion prop) && prop != null)
                prop.OnTurbojetFixedUpdate(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeTurbojetFixedUpdatePatch) + ".Prefix", e);
        }
    }

    [HarmonyPostfix]
    private static void Postfix(Turbojet __instance)
    {
        if (Kr37Propulsion.Jets.Count == 0 || __instance == null) return;
        try
        {
            Kr37Propulsion.EnforceHoverAfterburnerLockout(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeTurbojetFixedUpdatePatch) + ".Postfix", e);
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeLiveryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartSetLivery;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(UnitPart __instance)
    {
        try
        {
            if (__instance != null &&
                AirframeHookRegistry.TryGet(__instance.parentUnit, out Aircraft ac, out AirframeHookSpec spec, checkSubsystem: false) &&
                spec.OnApplyLivery != null)
            {
                return spec.OnApplyLivery(__instance, ac);
            }
            return true;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeLiveryPatch), e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeStatusReportPatch
{
    private static MethodBase TargetMethod() => GameRefs.UiRefs.StatusDisplayOnReportDamage;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(StatusDisplay __instance)
    {
        try
        {
            if (__instance == null || !AirframeHookRegistry.TryGet(__instance.aircraft, out AirframeHookSpec spec, checkSubsystem: false))
                return;
            if (spec.RefreshDamageOnReport ||
                ((spec.JsonKey == Hx42Domain.JsonKey || spec.JsonKey == Ch56Domain.JsonKey) &&
                 __instance.statusDisplays != null && __instance.statusDisplays.Count == 0))
            {
                __instance.DisplayDamage();
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeStatusReportPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeNozzleGaugePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.NozzleGaugeInitialize;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(NozzleGauge __instance, Aircraft aircraft, ref string ___sourceName, ref float ___inputRange)
    {
        try
        {
            if (__instance == null || aircraft == null || aircraft.definition == null) return;
            string key = aircraft.definition.jsonKey;
            if (key == SkylarkTemplate.Key)
            {
                if (!MissionProfile.AllowsModule("skylark")) return;
                ___sourceName = SkylarkTemplate.Key;
                ___inputRange = -90f;
                if (__instance.TryGetComponent(out SkylarkTacticalVector sv) && sv != null) sv.Bind(aircraft);
            }
            else if (key == Sv78Template.Key)
            {
                ___sourceName = Sv78Template.Key;
                ___inputRange = -90f;
                if (__instance.TryGetComponent(out Sv78TacticalVector tv) && tv != null) tv.Bind(aircraft);
            }
            else if (key == Tr59Template.Key)
            {
                ___sourceName = aircraft.gameObject.name;
                ___inputRange = -90f;
            }
            else if (key == Kr37Domain.JsonKey)
            {
                ___sourceName = aircraft.gameObject.name;
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeNozzleGaugePatch) + ".Prefix", e);
        }
    }
    [HarmonyPostfix]
    private static void Postfix(NozzleGauge __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || aircraft == null || aircraft.definition == null) return;
            if (aircraft.definition.jsonKey == Tr59Template.Key)
            {
                if (aircraft.TryGetComponent(out Tr59Propulsion flight) && flight != null) __instance.system = flight;
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeNozzleGaugePatch) + ".Postfix", e);
        }
    }
}

[HarmonyPatch]
internal static class SharedAirframeNozzleCaptionPatch
{
    private static bool skylarkAllowedChecked;
    private static bool skylarkAllowed;

    static SharedAirframeNozzleCaptionPatch()
    {
        MissionProfile.Changed += () => skylarkAllowedChecked = false;
    }

    private static bool IsSkylarkAllowed()
    {
        if (!skylarkAllowedChecked)
        {
            skylarkAllowed = MissionProfile.AllowsModule("skylark");
            skylarkAllowedChecked = true;
        }
        return skylarkAllowed;
    }

    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.NozzleGaugeRefresh;
    private static bool Prepare() => TargetMethod() != null && GameRefs.AircraftRefs.NozzleGaugeSourceName?.FieldType == typeof(string);

    [HarmonyPostfix]
    private static void Postfix(NozzleGauge __instance, string ___sourceName)
    {
        if ((SkylarkTacticalVector.ActiveCount == 0 && Sv78TacticalVector.ActiveCount == 0) ||
            __instance == null || string.IsNullOrEmpty(___sourceName)) return;
        try
        {
            if (___sourceName == SkylarkTemplate.Key)
            {
                if (SkylarkTacticalVector.ActiveCount > 0 && IsSkylarkAllowed() &&
                    __instance.TryGetComponent(out SkylarkTacticalVector sv) && sv != null)
                    sv.RefreshCaption();
            }
            else if (___sourceName == Sv78Template.Key)
            {
                if (Sv78TacticalVector.ActiveCount > 0 &&
                    __instance.TryGetComponent(out Sv78TacticalVector tv) && tv != null)
                    tv.RefreshCaption();
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(SharedAirframeNozzleCaptionPatch), e);
        }
    }
}

[HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[] { })]
internal static class AirframesEncyclopediaPatch
{
    [HarmonyPrefix]
    private static void Prefix(Encyclopedia __instance)
    {
        try
        {
            if (__instance == null) return;
            ContentPack.Unlist(__instance);
            __instance.aircraft.RemoveAll(d => d != null && d.jsonKey == SkylarkTemplate.Key);
            __instance.weaponMounts.RemoveAll(m => m != null && m.jsonKey == SkylarkWeapons.TurretKey);

            __instance.aircraft.RemoveAll(d => d != null && d.jsonKey == MegaplaneTemplate.Key);
            __instance.weaponMounts.RemoveAll(MegaplaneStores.IsSpecialMount);

            // Vanilla rebuilds the network index from sorted lists. Re-append our entries after that rebuild.
            if (NightjarTemplate.Definition != null) __instance.aircraft.Remove(NightjarTemplate.Definition);
            __instance.weaponMounts.RemoveAll(m => m != null && m.jsonKey == NightjarBooster.Key);
            GigaflyArsenal.Unlist(__instance);
            Sv78Template.Unlist(__instance);
            Rh68Template.Unlist(__instance);
            Km24Template.Unlist(__instance);
            Kr37Template.Unlist(__instance);
            Hx42Template.Unlist(__instance);
            Qv7Template.Unlist(__instance);
            Cb43Template.Unlist(__instance);
            Vx77Template.Unlist(__instance);
            Uc48Template.Unlist(__instance);
            Fs9Template.Unlist(__instance);
            Tr59Template.Unlist(__instance);
            Ch56Template.Unlist(__instance);
            Uh14Template.Unlist(__instance);
            Fs76Template.Unlist(__instance);
            Jf45Template.Unlist(__instance);
            Kr41Template.Unlist(__instance);
            Sf92Template.Unlist(__instance);
            Ff12Template.Unlist(__instance);
            Fs83Template.Unlist(__instance);
            Fs83dTemplate.Unlist(__instance);
            PalagliderTemplate.Unlist(__instance);
            BoscalloonTemplate.Unlist(__instance);
            Hc90Template.Unlist(__instance);
            Kr77Template.Unlist(__instance);
            Sb91Template.Unlist(__instance);
            Vanguard2GroundWiring.Unlist(__instance);
            GroundTemplates.Unlist(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(AirframesEncyclopediaPatch) + ".Prefix", e);
        }
    }

    // The order below is the network index order, identical on host and clients: content pack, Skylark, Groza,
    // Nightjar, Gigafly, SV-78, RH-68, KR-37, HX-42, CB-43, CH-56, FS-76, Palaglider, Vanguard 2.0 ground units, ground vehicles, drone airframes, VX-77, JF-45, KM-24, QV-7, TR-59, UH-14, UC-48, FS-9B, KR-41, SF-92, FF-12, Boscalloon, SD-83, FS-83. Hardpoint options come last so
    // the templates clone their donors first. A Blueprinter kept for other mods appends its entries after ours.
    [HarmonyPostfix]
    [HarmonyAfter("com.marci.boscalisummer.module.world")]
    [HarmonyBefore("com.nikkorap.blueprinter")]
    private static void Postfix(Encyclopedia __instance)
    {
        try
        {
            if (__instance == null) return;
            ContentPack.Register(__instance, AdaptContentPack);
            GlaiveDispenserStore.RegisterAliases();
            BlackoutStore.RegisterAliases();
            foreach (Action<Encyclopedia> register in new Action<Encyclopedia>[]
                     {
                         SkylarkTemplate.Register, MegaplaneTemplate.Register, NightjarTemplate.Register, GigaflyTemplate.Register,
                         Sv78Template.Register, Rh68Template.Register, Kr37Template.Register, Hx42Template.Register, Cb43Template.Register,
                         Ch56Template.Register, Fs76Template.Register, PalagliderTemplate.Register,
                         Vanguard2GroundWiring.Register, GroundTemplates.Register, DroneAirframeTemplate.Register,
                         Vx77Template.Register, Jf45Template.Register, Km24Template.Register, Qv7Template.Register, Tr59Template.Register, Uh14Template.Register, Uc48Template.Register, Fs9Template.Register, Kr41Template.Register, Sf92Template.Register, Ff12Template.Register, BoscalloonTemplate.Register, Fs83dTemplate.Register, Fs83Template.Register, Hc90Template.Register, Kr77Template.Register, Sb91Template.Register,
                     })
            {
                // An aircraft that cannot be put together must not take the ones after it along.
                try { register(__instance); }
                catch (Exception e) { PatchGuard.Report(register.Method.DeclaringType.Name + ".Register", e); }
            }
            ContentPack.ApplyHardpoints(StationFitGate.Admits);
            SkywellCargo.Register(__instance);
            AirframesHangarAvailabilityPatch.InvalidateCache();
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(AirframesEncyclopediaPatch) + ".Postfix", e);
        }
    }

    private static void AdaptContentPack(List<INetworkDefinition> entries)
    {
        GlaiveDispenserStore.Replace(entries);
        Vanguard2EwWiring.AdaptContentPack(entries);
    }
}

[HarmonyPatch]
internal static class GigaflyPrefabRegistrationPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.NetworkManagerRegisterPrefabs;
    private static bool Prepare() => TargetMethod() != null;

    // Gigafly is absent from the aircraft list that the game registers on each connection.
    private static void Postfix(NetworkManagerNuclearOption __instance)
    {
        try { GigaflyTemplate.RegisterPrefab(__instance.ClientObjectManager); }
        catch (Exception e) { PatchGuard.Report(nameof(GigaflyPrefabRegistrationPatch), e); }
    }
}

[HarmonyPatch]
internal static class AirframesHangarAvailabilityPatch
{
    private sealed class CacheEntry
    {
        public AircraftDefinition[] Array;
        public int Version;
        public int SpecCount;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Hangar, CacheEntry> cache = new();
    private static int cacheVersion;

    internal static void InvalidateCache() => cacheVersion++;

    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (GameRefs.TheaterAndAiRefs.HangarGetAvailableAircraft != null)
            yield return GameRefs.TheaterAndAiRefs.HangarGetAvailableAircraft;
        if (GameRefs.TheaterAndAiRefs.HangarCanSpawnAircraft != null)
            yield return GameRefs.TheaterAndAiRefs.HangarCanSpawnAircraft;
    }

    [HarmonyPrepare]
    private static bool Prepare()
    {
        int count = 0;
        foreach (MethodBase _ in TargetMethods()) count++;
        return count == 2;
    }

    [HarmonyPrefix]
    private static void Prefix(Hangar __instance)
    {
        try
        {
            if (__instance == null) return;
            int version = cacheVersion;
            int specCount = AirframeHookRegistry.Specs.Count;
            if (cache.TryGetValue(__instance, out CacheEntry entry) &&
                entry.Version == version && entry.SpecCount == specCount &&
                ReferenceEquals(entry.Array, __instance.availableAircraft))
                return;

            // The mod's own aircraft do not fit this ship's lift (kit docs/design/clause-nine, 4.2).
            if (__instance.attachedUnit != null && __instance.attachedUnit.definition != null &&
                __instance.attachedUnit.definition.jsonKey == "BS_ClauseNine")
            {
                Record(__instance, entry, version, specCount);
                return;
            }
            AirframeHookRegistry.IncludeAllInHangar(__instance);
            if (WeatherState.Airless && __instance != null && __instance.availableAircraft != null)
                __instance.availableAircraft = Array.FindAll(__instance.availableAircraft, d => d != null && SpaceflightLaw.IsSpacecraft(d.jsonKey));
            Record(__instance, entry, version, specCount);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(AirframesHangarAvailabilityPatch), e);
        }
    }

    private static void Record(Hangar hangar, CacheEntry entry, int version, int specCount)
    {
        if (entry == null)
        {
            entry = new CacheEntry();
            cache.Add(hangar, entry);
        }
        entry.Array = hangar.availableAircraft;
        entry.Version = version;
        entry.SpecCount = specCount;
    }
}

[HarmonyPatch]
internal static class AirframesSupplyPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.FactionHqOnMissionLoad;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(FactionHQ __instance)
    {
        try
        {
            if (!GameAccess.IsServer()) return;
            AirframeHookRegistry.MatchAllSupply(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(AirframesSupplyPatch), e);
        }
    }
}

// Ensures deferred ground-vehicle BSC3 textures are bound before CarriedUnit clones sharedMaterials from unitPrefab.
[HarmonyPatch(typeof(CarriedUnit), nameof(CarriedUnit.Initialize))]
internal static class CarriedUnitGroundArtPatch
{
    private static void Prefix(UnitDefinition definition)
    {
        try
        {
            if (definition != null && definition.unitPrefab != null)
                GroundArt.EnsureTexturesForPrefab(definition.unitPrefab);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(CarriedUnitGroundArtPatch), e);
        }
    }
}
