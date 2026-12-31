using Mirage;
using Mirage.Serialization;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Presentation;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// The Nightjar's TAC CAMO, a countermeasure that drains power to cut radar signature and visibility; the host decides when
/// it is on, and AI pilots use it on a missile warning.
/// </summary>
internal sealed class NightjarCloak : Countermeasure, ICountermeasureActivity
{
    private const float RadarCut = .7f, SightCut = .75f, WarningHold = 4f;
    [SerializeField] private NightjarCloakSkin skin;
    [SerializeField] private float powerUsage = 25f, capacitance = 100f;
    private PowerSupply supply;
    private bool triggerHeld;
    private float rcsCut, sightCut, nextSnapshot, warnedAt = float.NegativeInfinity;
    public bool Engaged { get; private set; }

    internal static void Install(Aircraft aircraft)
    {
        var cloak = aircraft.gameObject.AddComponent<NightjarCloak>();
        cloak.aircraft = aircraft;
        cloak.displayName = "TAC CAMO";
        cloak.displayImage = AssetStore.Sprite("BoscaliSummer.Nightjar.CamoIcon");
        cloak.chargeable = true;
        cloak.ammo = 1;
        cloak.skin = aircraft.GetComponentInChildren<NightjarCloakSkin>(true);

        // The compatible jammer can be an optional store. Read its rating without requiring it to be fitted.
        foreach (HardpointSet station in aircraft.weaponManager.hardpointSets)
        foreach (WeaponMount mount in station.weaponOptions)
        {
            if (mount == null || mount.prefab == null) continue;
            RadarJammer jammer = mount.prefab.GetComponentInChildren<RadarJammer>(true);
            if (jammer == null || jammer.powerUsage <= 0f) continue;
            cloak.powerUsage = jammer.powerUsage;
            cloak.capacitance = jammer.capacitance;
            return;
        }
    }

    public override void Awake()
    {
        supply = aircraft.GetPowerSupply();
        if (supply != null)
        {
            supply.AddUser();
            supply.ModifyCapacitance(capacitance);
        }
        base.Awake();
    }

    private bool HasPower => supply != null && supply.GetChargeKJ() >= powerUsage * Time.fixedDeltaTime;

    public override void Fire()
    {
        // Aircraft deploys the selected station every physics tick while the trigger is down.
        if (!aircraft.IsServer || triggerHeld) return;
        triggerHeld = true;
        SetEngaged(!Engaged && !aircraft.disabled && HasPower);
    }

    private void FixedUpdate()
    {
        if (triggerHeld && (!aircraft.countermeasureTrigger || AircraftReadout.ActiveCountermeasure(aircraft) != this))
            triggerHeld = false;
        // The AI never picks a countermeasure with no threat type, so the host works an AI cloak from its missile
        // warning. It stays on a few seconds past the last one, and after running flat waits for a quarter charge.
        if (aircraft.IsServer && aircraft.Player == null)
        {
            MissileWarning warning = aircraft.GetMissileWarningSystem();
            if (warning != null && warning.IsWarning()) warnedAt = Time.time;
            SetEngaged(!aircraft.disabled && HasPower && Time.time - warnedAt < WarningHold && (Engaged || supply.GetCharge() > .25f));
        }
        if (!Engaged) return;

        // The native bus integrates kW over the physics step and recharges from engine RPM. Peers run the
        // same bus for their gauges, while the host decides whether the skin can stay powered.
        bool powered = !aircraft.disabled && HasPower && supply.DrawPower(powerUsage) > 0f;
        if (!aircraft.IsServer) return;
        if (!powered) SetEngaged(false);
        else if (Time.time >= nextSnapshot) Publish();
    }

    internal void Mirror(bool on, float charge)
    {
        if (supply != null) PowerSupplyCompat.SetChargeFraction(supply, charge);
        SetEngaged(on);
    }

    public override void UpdateHUD()
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (hud != null && aircraft != null && hud.aircraft == aircraft)
            hud.DisplayCountermeasures(Engaged ? "TAC CAMO ON" : "TAC CAMO OFF", displayImage, Engaged);
    }

    private void SetEngaged(bool on)
    {
        if (Engaged == on || aircraft == null) return;
        Engaged = on;
        // Radar cross-section is not synced: every player's copy takes the cut, or their own radar sees the full signature.
        if (on)
        {
            rcsCut = aircraft.RCS * RadarCut;
            sightCut = aircraft.GetVisibility() * SightCut;
        }
        aircraft.ModifyRCS(on ? -rcsCut : rcsCut);
        aircraft.ModifyVisibility(on ? -sightCut : sightCut);
        if (aircraft.IsServer) Publish();
        if (skin != null) skin.Engage(on);
        if (GameManager.IsLocalAircraft(aircraft) && AircraftReadout.ActiveCountermeasure(aircraft) == this) UpdateHUD();
    }

    private void Publish()
    {
        // A client may authenticate before the aircraft exists locally. Repeat active state for late arrivals.
        nextSnapshot = Time.time + 2f;
        if (aircraft.persistentID.IsValid && NetHub.Live != null)
            NetHub.Live.Broadcast(new NightjarCloakState { Protocol = NightjarCloakNet.ProtocolVersion,
                Owner = aircraft.persistentID.Id, Engaged = Engaged, Charge = supply != null ? supply.GetCharge() : 0f });
    }

    private void OnDisable()
    {
        triggerHeld = false;
        SetEngaged(false);
    }

    public override void OnDestroy()
    {
        if (supply != null)
        {
            supply.RemoveUser();
            supply.ModifyCapacitance(-capacitance);
        }
        base.OnDestroy();
    }
}

[NetworkMessage]
internal struct NightjarCloakState
{
    public byte Protocol;
    public uint Owner;
    public bool Engaged;
    public float Charge;
}

internal static class NightjarCloakNet
{
    internal const byte ProtocolVersion = 2;

    internal static void Write(NetworkWriter w, NightjarCloakState message)
    {
        w.WriteByte(message.Protocol);
        w.WritePackedUInt32(message.Owner);
        w.WriteBoolean(message.Engaged);
        w.WriteSingle(message.Charge);
    }

    internal static NightjarCloakState Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion ? new NightjarCloakState { Protocol = protocol } : new NightjarCloakState
        {
            Protocol = protocol, Owner = r.ReadPackedUInt32(), Engaged = r.ReadBoolean(), Charge = r.ReadSingle(),
        };
    }

    internal static void Receive(INetworkPlayer sender, NightjarCloakState message)
    {
        if (!MissionProfile.AllowsModule("nightjar") || message.Protocol != ProtocolVersion || GameAccess.IsServer() ||
            !NetHub.IsCurrentServerPeer(sender) || !float.IsFinite(message.Charge)) return;
        if (UnitRegistry.TryGetUnit(new PersistentID { Id = message.Owner }, out Unit unit) && unit is Aircraft owner &&
            owner.TryGetComponent(out NightjarCloak cloak))
            cloak.Mirror(message.Engaged, message.Charge);
    }
}
