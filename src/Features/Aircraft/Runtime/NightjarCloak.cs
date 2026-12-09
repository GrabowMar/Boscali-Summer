using Mirage;
using Mirage.Serialization;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Presentation;

namespace BoscaliSummer.Features.Airframes.Runtime;

// The XF-72's adaptive hex skin as a countermeasure station. Each press spends a charge on a few seconds of low
// radar and visual signature. The server owns charges and timing; clients flip the skin when it says so.
internal sealed class NightjarCloak : Countermeasure, ICountermeasureCapacity
{
    private const int Charges = 3;
    private const float Hold = 8f, Rest = 4f;
    // Fractions of the radar cross-section and of the visual spotting range taken away while engaged.
    private const float RadarCut = .7f, SightCut = .75f;

    [SerializeField] private NightjarCloakSkin skin;
    private float lastCall = -1f, until, readyAt, rcsCut, sightCut;
    private bool engaged;

    public int MaxAmmo => Charges;

    internal static void Install(Aircraft aircraft)
    {
        // Set on the inactive template only: each spawned copy registers with its own manager in Awake.
        var cloak = aircraft.gameObject.AddComponent<NightjarCloak>();
        cloak.aircraft = aircraft;
        cloak.displayName = "TAC CAMO";
        cloak.chargeable = true;
        cloak.ammo = Charges;
        cloak.skin = aircraft.GetComponentInChildren<NightjarCloakSkin>(true);
        cloak.enabled = false;
        foreach (Countermeasure native in aircraft.GetComponentsInChildren<Countermeasure>(true))
            if (native is RadarJammer && native.displayImage != null) cloak.displayImage = native.displayImage;
    }

    public override void Fire()
    {
        // The station calls Fire every physics step while the button is held: act on the press only.
        float now = Time.timeSinceLevelLoad;
        bool press = now - lastCall > .1f;
        lastCall = now;
        if (!press || aircraft == null || !aircraft.IsServer || engaged || ammo <= 0 || now < readyAt) return;
        ammo--;
        Engage(true);
        NightjarCloakNet.Publish(aircraft, ammo);
    }

    internal void Mirror(int charges)
    {
        ammo = charges;
        Engage(true);
    }

    public override void Rearm(Aircraft carrier, Unit rearmer) => ammo = Charges;

    public override void UpdateHUD()
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (hud == null || aircraft == null || hud.aircraft != aircraft) return;
        if (engaged) hud.DisplayCountermeasures(displayName, displayImage, true);
        else hud.DisplayCountermeasures(displayName, displayImage, ammo);
    }

    private void Update()
    {
        if (Time.timeSinceLevelLoad >= until) Engage(false);
    }

    private void Engage(bool on)
    {
        if (on == engaged || aircraft == null) return;
        engaged = enabled = on;
        float now = Time.timeSinceLevelLoad;
        if (on) until = now + Hold;
        else readyAt = now + Rest;
        if (aircraft.IsServer)
        {
            if (on)
            {
                rcsCut = aircraft.RCS * RadarCut;
                sightCut = aircraft.GetVisibility() * SightCut;
            }
            aircraft.ModifyRCS(on ? -rcsCut : rcsCut);
            aircraft.ModifyVisibility(on ? -sightCut : sightCut);
        }
        if (skin != null) skin.Engage(on);
        if (GameManager.IsLocalAircraft(aircraft) && AircraftReadout.ActiveCountermeasure(aircraft) == this)
            aircraft.countermeasureManager.UpdateHUD();
    }
}

[NetworkMessage]
internal struct NightjarCloakState
{
    public byte Protocol, Charges;
    public uint Owner;
}

// shortcut: only the engage edge is sent, so a client that joins mid-cloak sees the skin a few seconds late; send state on join if cloaks get longer.
internal static class NightjarCloakNet
{
    internal const byte ProtocolVersion = 1;

    internal static void Write(NetworkWriter w, NightjarCloakState message)
    {
        w.WriteByte(message.Protocol);
        w.WritePackedUInt32(message.Owner);
        w.WriteByte(message.Charges);
    }

    internal static NightjarCloakState Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion ? new NightjarCloakState { Protocol = protocol } : new NightjarCloakState
        {
            Protocol = protocol, Owner = r.ReadPackedUInt32(), Charges = r.ReadByte(),
        };
    }

    internal static void Publish(Aircraft owner, int charges)
    {
        if (owner != null && GameAccess.IsServer() && NetHub.Live != null)
            NetHub.Live.Broadcast(new NightjarCloakState { Protocol = ProtocolVersion, Owner = owner.persistentID.Id, Charges = (byte)charges }, excludeLocalPlayer: true);
    }

    internal static void Receive(INetworkPlayer _, NightjarCloakState message)
    {
        if (!MissionProfile.AllowsModule("nightjar") || message.Protocol != ProtocolVersion || GameAccess.IsServer()) return;
        if (UnitRegistry.TryGetUnit(new PersistentID { Id = message.Owner }, out Unit unit) && unit is Aircraft owner &&
            owner.TryGetComponent(out NightjarCloak cloak))
            cloak.Mirror(message.Charges);
    }
}
