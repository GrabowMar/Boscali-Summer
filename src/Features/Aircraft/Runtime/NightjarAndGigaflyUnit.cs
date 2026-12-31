using System;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Patches;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Switches on the XF-72 Nightjar's patches, cloak message and orbital flight ports, the GIGAFLY's atmosphere effect, and
/// the own-view camera keys of the CH-56 and Groza.
/// </summary>
internal sealed class NightjarAndGigaflyUnit : ExtensionUnit
{
    public override string UnitId => "nightjar-and-gigafly";

    public override Type[] PatchTypes =>
    [
        // XF-72 Nightjar
        typeof(NightjarTaxiSteeringPatch),
        typeof(NightjarHookStrutPatch),
        typeof(NightjarSpeedCheckPatch),
        typeof(NightjarSimplePhysicsPatch),
        typeof(NightjarComplexPhysicsPatch),
        typeof(NightjarTankEffectsPatch),
        typeof(NightjarTankFirePatch),
        typeof(NightjarDetachPatch),
        typeof(NightjarMassPatch),
    ];

    public override void Install(ModuleContext ctx)
    {
        // XF-72 Nightjar & custom camera keys
        Predicate<Aircraft> orbitalCapable = a => a != null && a.definition != null && a.definition.jsonKey == NightjarTemplate.Key;
        Predicate<Aircraft> orbitalBooster = a => orbitalCapable(a) && NightjarBooster.IsFitted(a);
        Func<Aircraft, KeyCode> ownView = a => a == null || a.definition == null ? KeyCode.None
            : a.definition.jsonKey == Ch56Domain.JsonKey && Ch56Settings.Current != null ? Ch56Settings.Current.CraneViewKey.Value
            : MegaplaneTemplate.Is(a) && MegaplaneSettings.Current != null && CameraStateManager.cameraMode == CameraMode.cockpit
                ? MegaplaneSettings.Current.BridgeViewKey.Value : KeyCode.None;
        ctx.BindState(
            () =>
            {
                AircraftCapabilityState.OrbitalCapableProvider = orbitalCapable;
                AircraftCapabilityState.OrbitalBoosterFittedProvider = orbitalBooster;
                AircraftCapabilityState.IsOrbitalSortie = orbitalBooster;
                AircraftCapabilityState.OwnViewKey = ownView;
                MenuReturnCleanup.Register("aircraft.nightjar-cloak", NightjarCloakSkin.ReleaseBundle, order: 50);
            },
            () =>
            {
                MenuReturnCleanup.Unregister("aircraft.nightjar-cloak");
                NightjarCloakSkin.ReleaseBundle();
                if (AircraftCapabilityState.OrbitalCapableProvider == orbitalCapable) AircraftCapabilityState.OrbitalCapableProvider = null;
                if (AircraftCapabilityState.OrbitalBoosterFittedProvider == orbitalBooster) AircraftCapabilityState.OrbitalBoosterFittedProvider = null;
                if (AircraftCapabilityState.IsOrbitalSortie == orbitalBooster) AircraftCapabilityState.IsOrbitalSortie = null;
                if (AircraftCapabilityState.OwnViewKey == ownView) AircraftCapabilityState.OwnViewKey = null;
            });
        ctx.AddNetMessage<NightjarCloakState>(NightjarCloakNet.Write, NightjarCloakNet.Read, onClient: NightjarCloakNet.Receive);

        // GIGAFLY
        if (!Application.isBatchMode) ctx.AddClientEffect(ctx.AddSceneService<GigaflyAtmosphere>(58));
    }
}
