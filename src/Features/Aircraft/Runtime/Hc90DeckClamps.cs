using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// The captive deck: an aircraft that has settled on the HC-90 is clamped to it, as RAST and ASIST hold helicopters on
/// frigates, so wind, a bank or a turn cannot walk it over the edge into the rotors. Take-off power opens the clamps.
/// Each game clamps the aircraft it simulates itself.
/// </summary>
internal sealed class Hc90DeckClamps : MonoBehaviour
{
    private const float CheckS = 0.1f;

    private sealed class Guest
    {
        public LandingGear[] Gear;
        public FixedJoint Clamp;
        public float SettledS;
    }

    private readonly Dictionary<Aircraft, Guest> guests = new Dictionary<Aircraft, Guest>();
    private readonly List<Aircraft> gone = new List<Aircraft>();
    private Aircraft ship;
    private float nextCheck;

    internal int Clamped
    {
        get
        {
            int held = 0;
            foreach (Guest guest in guests.Values) if (guest.Clamp != null) held++;
            return held;
        }
    }

    private void Awake() => ship = GetComponent<Aircraft>();

    private void OnDisable()
    {
        foreach (Guest guest in guests.Values) Open(guest);
        guests.Clear();
    }

    private void FixedUpdate()
    {
        if (Time.time < nextCheck || ship == null || ship.rb == null) return;
        nextCheck = Time.time + CheckS;
        List<Aircraft> all = UnitRegistry.allAircraft;
        for (int i = 0; i < all.Count; i++)
        {
            Aircraft other = all[i];
            if (other == null || other == ship || !other.LocalSim || other.rb == null || other.rb.isKinematic || Hc90Template.Is(other)) continue;
            Vector3 at = transform.InverseTransformPoint(other.transform.position);
            bool known = guests.TryGetValue(other, out Guest guest);
            if (!Hc90Domain.OverDeck(at.x, at.y, at.z))
            {
                if (known) { Open(guest); guests.Remove(other); }
                continue;
            }
            if (!known) guests[other] = guest = new Guest { Gear = other.GetComponentsInChildren<LandingGear>(true) };
            Tend(other, guest);
        }

        gone.Clear();
        foreach (Aircraft key in guests.Keys) if (key == null) gone.Add(key);
        foreach (Aircraft key in gone) guests.Remove(key);
    }

    private void Tend(Aircraft other, Guest guest)
    {
        float throttle = other.GetInputs()?.throttle ?? 0f;
        if (guest.Clamp != null)
        {
            // A wreck stays clamped: loose on the deck it is what the clamps are there to stop
            if (other.disabled || throttle < Hc90Domain.ClampReleaseThrottle) return;
            Open(guest);
            Say(other, "HC-90 DECK: CLAMPS OPEN");
            return;
        }

        float slip = (other.rb.linearVelocity - ship.rb.GetPointVelocity(other.rb.worldCenterOfMass)).magnitude;
        bool settled = !other.disabled && throttle < Hc90Domain.ClampCloseThrottle && slip < Hc90Domain.ClampMaxSlipMs && OnWheels(guest.Gear);
        guest.SettledS = settled ? guest.SettledS + CheckS : 0f;
        if (guest.SettledS < Hc90Domain.ClampSettleS) return;
        guest.SettledS = 0f;
        guest.Clamp = other.rb.gameObject.AddComponent<FixedJoint>();
        guest.Clamp.enableCollision = true;
        guest.Clamp.connectedBody = ship.rb;
        Say(other, "HC-90 DECK: CLAMPED");
    }

    private static bool OnWheels(LandingGear[] gear)
    {
        foreach (LandingGear leg in gear) if (leg != null && leg.WeightOnWheel(0.02f)) return true;
        return false;
    }

    private static void Open(Guest guest)
    {
        if (guest.Clamp != null) Destroy(guest.Clamp);
        guest.Clamp = null;
    }

    private static void Say(Aircraft other, string text)
    {
        if (GameManager.IsLocalAircraft(other) && SceneSingleton<AircraftActionsReport>.i != null)
            SceneSingleton<AircraftActionsReport>.i.ReportText(text, 2f);
    }
}
