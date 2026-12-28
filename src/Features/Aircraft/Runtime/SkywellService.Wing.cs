using UnityEngine;
using NuclearOption.Networking;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// The part of the Skywell service that wingmen use: books a tanker to refuel and rearm one receiver, holds the tanker on
/// station, and cancels or times out the rendezvous.
/// </summary>
internal sealed partial class SkywellService
{
    private const float RendezvousSeconds = 150f;

    public bool Equipped(Aircraft tanker) => MissionProfile.AllowsModule("vanguard") &&
        tanker != null && !tanker.disabled && SkywellBoard.KitStation(tanker) != null;

    public Vector3 ServiceOffset(Aircraft tanker) => tanker == null ? Vector3.zero :
        tanker.transform.InverseTransformDirection(SkywellBoard.Anchor(tanker) - tanker.transform.position) + SkywellZone.HoldSlot;

    public float ServiceSpeed(Aircraft tanker) => tanker == null ? 0f :
        SkywellZone.MaxTankerSpeed + SkywellBoard.SpeedMargin(tanker);

    public bool FlyTender(Aircraft tanker, Vector3 position, Vector3 velocity) =>
        GameAccess.IsServer() && tanker != null && MegaplaneFlight.FlyTender(tanker, position, velocity);

    // Runs each physics step the wing flies a C-75 carrier towards its station (position and velocity in local space).
    public void HoldStation(Aircraft tanker, Vector3 position, Vector3 velocity)
    {
        if (!GameAccess.IsServer() || tanker == null || tanker.rb == null || !SkywellCargo.Carries(tanker)) return;
        Vector3 trim = SkywellZone.StationTrim(position - tanker.rb.position, tanker.rb.linearVelocity - velocity);
        if (trim == Vector3.zero) return;
        // In complex physics rb.mass is only the root part: push the whole jointed airframe.
        float mass = 0f;
        foreach (UnitPart part in tanker.partLookup)
            if (part != null && !part.IsDetached()) mass += part.mass;
        tanker.rb.AddForce(trim * Mathf.Max(mass, tanker.rb.mass), ForceMode.Force);
    }

    // Wing selects an owned member. Keep its booking separate from Receiver until the
    // tender actually approaches, so a distant order never starts a transfer or a tow.
    public string RequestRearm(Aircraft tanker, Aircraft receiver)
    {
        if (!GameAccess.IsServer() || !Equipped(tanker) || tanker.Player != null || receiver == null ||
            receiver.disabled || tanker == receiver || tanker.NetworkHQ == null || tanker.NetworkHQ != receiver.NetworkHQ)
            return "SKYWELL UNAVAILABLE";
        if (SkywellBoard.KitStation(receiver) != null) return "SKYWELL CARRIER CANNOT DOCK";
        if (receiver.radarAlt < SkywellZone.DeployAltitude) return "CLIMB ABOVE " + UnitConverter.AltitudeReading(SkywellZone.DeployAltitude) + " AGL";

        Kit kit = KitOf(tanker);
        float now = Time.timeSinceLevelLoad;
        if (kit.ReservedFor == receiver) return null;
        if (kit.ReservedFor != null || kit.Receiver != null || Busy(receiver, kit) || now < kit.HotUntil)
            return "SKYWELL BUSY";
        if (cooldown.TryGetValue(receiver, out float until) && now < until)
            return $"SKYWELL READY IN {Mathf.CeilToInt(until - now)} S";

        // A wing booking gets the full service: fuel and stores.
        SkywellStations.Collect(receiver, stationScratch);
        Player player = receiver.Player;
        if (PitPlan.Plan(PitOrder.Both, PlannedFuelKg(receiver), FuelFraction(receiver), kit.FuelKg, stationScratch, -1, kit.Rounds,
                player != null ? player.Allocation : 0f, player == null, planScratch, out _) == 0)
            return kit.Rounds <= 0 && HasMissingStores() ? "SKYWELL MAGAZINE EMPTY"
                : HasMissingStores() ? "INSUFFICIENT ALLOCATION" : "NOTHING TO RESUPPLY";

        kit.Caller = null;
        kit.InZone.Clear();
        kit.ReservedFor = receiver;
        kit.RendezvousUntil = now + RendezvousSeconds;
        if (kit.State == TenderState.Stowed) TryDeploy(kit, now, false);
        return null;
    }

    public bool Rearming(Aircraft tanker, Aircraft receiver) => tanker != null && receiver != null &&
        kits.TryGetValue(tanker, out Kit kit) && kit.ReservedFor == receiver;

    public void CancelRearm(Aircraft tanker, Aircraft receiver)
    {
        if (!GameAccess.IsServer() || !Rearming(tanker, receiver)) return;
        ReleaseReservation(kits[tanker]);
    }

    private void ReleaseReservation(Kit kit)
    {
        kit.ReservedFor = null;
        kit.InZone.Clear();
        if (SkywellTender.Serving(kit.State)) Drop(kit, PitRelease.Aborted);
    }

    private void CheckReservation(Kit kit, float now)
    {
        Aircraft r = kit.ReservedFor;
        if (ReferenceEquals(r, null)) return;
        if (r == null || r.disabled || kit.Tanker.Player != null || r.NetworkHQ != kit.Tanker.NetworkHQ ||
            (kit.Receiver == null && now >= kit.RendezvousUntil))
        {
            if (r != null && !r.disabled && now >= kit.RendezvousUntil && GameManager.IsLocalAircraft(r))
                HudBus.Notice("vg.skywell", HudTone.Caution, "SKYWELL  RENDEZVOUS TIMED OUT");
            ReleaseReservation(kit);
        }
    }

    internal static Aircraft ReservedTanker(Aircraft receiver)
    {
        if (instance != null && receiver != null)
            foreach (Kit kit in instance.kits.Values)
                if (kit.ReservedFor == receiver) return kit.Tanker;
        return null;
    }
}
