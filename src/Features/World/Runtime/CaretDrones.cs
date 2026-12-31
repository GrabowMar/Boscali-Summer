using System.Collections.Generic;
using System.Linq;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.World.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

// The Q-4D Hammerheads of a Caret: the game's own drone. Aboard she carries only its skin; what leaves the catapult is the aircraft itself,
// flown by the game's AI until it has nothing left to do and comes home.
internal static class CaretDrones
{
    internal const string Key = "UCAV1";

    internal static AircraftDefinition Definition =>
        Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(Key, out UnitDefinition unit) ? unit as AircraftDefinition : null;

    // The skin on its wheels, with the outer wings on hinges of their own. holder is inactive, so nothing of the copy it is taken from runs.
    internal static GameObject Skin(AircraftDefinition definition, Transform holder)
    {
        Transform craft = Object.Instantiate(definition.unitPrefab, holder).transform;
        craft.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        foreach (LandingGear gear in craft.GetComponentsInChildren<LandingGear>(true)) Lower(gear);
        var body = new GameObject("Hammerhead");
        body.transform.SetParent(holder, false);
        foreach (FoldingWing wing in craft.GetComponentsInChildren<FoldingWing>(true))
        {
            Transform hinge = new GameObject("hinge").transform;
            hinge.SetParent(body.transform, false);
            hinge.SetPositionAndRotation(wing.anchor.position, wing.anchor.parent.rotation);
            hinge.gameObject.AddComponent<CaretWing>().Set(wing.minAngle, wing.maxAngle);
            Transform panel = SkinCopy.Of(wing.transform, hinge, "panel").transform;
            panel.SetLocalPositionAndRotation(wing.anchor.InverseTransformPoint(wing.transform.position), Quaternion.Inverse(wing.anchor.rotation) * wing.transform.rotation);
            wing.gameObject.SetActive(false);
        }
        SkinCopy.Of(craft, body.transform, "body");
        Object.DestroyImmediate(craft.gameObject);
        return body;
    }

    // The prefab lies with its wheels up; this is what the game does when they lock down.
    private static void Lower(LandingGear gear)
    {
        foreach (LandingGear.IKJoint joint in gear.joints) joint.Initialize();
        if (gear.hingeBaseAngles != Vector3.zero) gear.gearHinge.localEulerAngles = gear.hingeBaseAngles;
        (gear.strutRotationTransform != null ? gear.strutRotationTransform : gear.unsprung.transform).localEulerAngles = Vector3.zero;
        foreach (LandingGear.GearDoor door in gear.gearDoors) door.Animate(1f);
        gear.UpdateMovingParts();
        foreach (LandingGear.IKJoint joint in gear.joints) joint.Update();
    }

    internal static void Wings(Transform drone, float folded)
    {
        foreach (CaretWing wing in drone.GetComponentsInChildren<CaretWing>()) wing.Fold(folded);
    }

    internal static Aircraft Launch(AircraftDefinition definition, Unit owner, Unit target, Transform from, float speed)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !spawner.IsServer) return null;
        var liveries = new List<(LiveryKey Key, string Name)>();
        if (owner.NetworkHQ != null && owner.NetworkHQ.faction != null) LoadoutSelector.GetLiveryOptions(liveries, definition, owner.NetworkHQ.faction.factionName, true);
        Aircraft craft = spawner.SpawnAircraft(null, definition.unitPrefab, Arms(definition, target is Aircraft), 1f, liveries.Count > 0 ? liveries[0].Key : default,
            from.position.ToGlobalPosition(), from.rotation, owner.rb.linearVelocity + from.forward * speed, null, owner.NetworkHQ, null, 0.85f, 0.85f);
        if (craft == null) return null;
        craft.SetGear(LandingGear.GearState.LockedRetracted);
        craft.SetGear(false);
        if (!craft.Ignition) craft.CmdToggleIgnition();
        // So low over a deck the game takes it for parked, and its pilot would look for a runway.
        Pilot pilot = craft.pilots[0];
        if (pilot.AICombatState != null) pilot.SwitchState(pilot.AICombatState);
        // The game brings it folded; on the catapult its wings were out already.
        foreach (FoldingWing wing in craft.GetComponentsInChildren<FoldingWing>(true))
        {
            Transform panel = wing.transform, anchor = wing.anchor;
            Vector3 at = anchor.InverseTransformPoint(panel.position);
            Quaternion turned = Quaternion.Inverse(anchor.rotation) * panel.rotation;
            anchor.localEulerAngles = new Vector3(0f, 0f, wing.maxAngle);
            panel.SetPositionAndRotation(anchor.TransformPoint(at), anchor.rotation * turned);
            wing.progress = 1f;
        }
        return craft;
    }

    // Against aircraft every bay holds air to air missiles, against anything else ground attack ones.
    private static Loadout Arms(AircraftDefinition definition, bool air)
    {
        string[] keys = air ? new[] { "AAM2_single_internal", "AAM3_single_internal" } : new[] { "AGM1_double_internal_inline", "AGM1_single_internal" };
        HardpointSet[] bays = definition.unitPrefab.GetComponentInChildren<WeaponManager>(true).hardpointSets;
        return new Loadout(bays.Select((bay, i) => Loadout.Mount.FromWeaponMountSafe(i < keys.Length ? bay.weaponOptions.Find(m => m != null && m.jsonKey == keys[i]) : null)).ToList());
    }
}

// The hinge of an outer wing: degrees folded and spread.
internal sealed class CaretWing : MonoBehaviour
{
    [SerializeField] private float folded, spread;
    [SerializeField] private Quaternion rest;

    internal void Set(float folded, float spread)
    {
        rest = transform.localRotation;
        this.folded = folded;
        this.spread = spread;
        Fold(1f);
    }

    internal void Fold(float amount) => transform.localRotation = rest * Quaternion.Euler(0f, 0f, Mathf.Lerp(spread, folded, amount));
}

// The catapult as a weapon station: a round is a whole aircraft.
internal sealed class HammerheadLauncher : FathomLauncher
{
    internal readonly List<(Aircraft Craft, float Since)> Flown = new List<(Aircraft, float)>(); // the host's

    protected override void Loose(Unit owner, Unit target, WeaponStation station)
    {
        AircraftDefinition definition = CaretDrones.Definition;
        if (definition == null || ammo <= 0 || Time.timeSinceLevelLoad - lastFired < fireInterval) return;
        lastFired = Time.timeSinceLevelLoad;
        Aircraft craft = CaretDrones.Launch(definition, owner, target, launchTransforms[0], ejectionVelocity.z);
        if (craft == null) return;
        Flown.Add((craft, Time.time));
        station.UpdateLastFired(1);
        Count(-1);
    }

    internal void Count(int more)
    {
        ammo += more;
        weaponStation.AccountAmmo();
        weaponStation.Updated();
        attachedUnit.SendRpcSyncAmmoCount(weaponStation.Number);
    }
}

// Flies a Hammerhead home on the host: round to a gate astern of the ship, then up her wake with its wheels down, which also tells every
// machine to swing the arm out. CaretRig takes it in; if the deck stays busy too long it goes to an airfield instead.
internal sealed class CaretReturn : PilotBaseState
{
    private const float Patience = 300f;
    private static readonly Vector3 Gate = new Vector3(-20f, 250f, -3500f), Hook = new Vector3(-20f, 60f, 400f);

    internal readonly Ship Ship;
    private bool final;
    private float since;

    internal CaretReturn(Ship ship)
    {
        Ship = ship;
        stateDisplayName = "returning to the ship";
    }

    public override void EnterState(Pilot pilot)
    {
        this.pilot = pilot;
        Initialize(pilot);
        since = Time.time;
    }

    public override void UpdateState(Pilot pilot) { }
    public override void LeaveState() { }

    public override void FixedUpdateState(Pilot pilot)
    {
        if (Ship == null || Ship.disabled || Time.time - since > Patience)
        {
            aircraft.SetGear(false);
            pilot.SwitchState(pilot.AILandingState ?? (pilot.AILandingState = new AIPilotLandingState()));
            return;
        }
        Quaternion heading = Quaternion.Euler(0f, Ship.transform.eulerAngles.y, 0f);
        Vector3 at = Quaternion.Inverse(heading) * (aircraft.transform.position - Ship.transform.position);
        if (final) final = at.z < -60f;
        else if ((at - Gate).sqrMagnitude < 900f * 900f)
        {
            final = true;
            if (!aircraft.gearDeployed) aircraft.SetGear(true);
        }
        GlobalPosition aim = (Ship.transform.position + heading * (final ? Hook : Gate)).ToGlobalPosition();
        if (final) aircraft.autopilot.AutoAim(aim, false, true, false, 1f, 65f, false, 0f, Vector3.zero);
        else aircraft.autopilot.AutoAim(aim, false, false, false, 0.9f, 135f, true, 200f, Vector3.zero);
        controlInputs.throttle = Mathf.Clamp01(0.5f + ((final ? 100f : 180f) - aircraft.speed) * 0.03f);
    }
}
