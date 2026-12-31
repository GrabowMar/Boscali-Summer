using BoscaliSummer.Core.Math;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Take-off help for aircraft whose main wheels sit far behind the mass centre: the tail alone would raise the nose much too late.</summary>
internal static class RotationAssist
{
    /// <summary>While the pilot pulls on the ground, takes over the weight on this lever arm, fading as the nose rises.</summary>
    internal static void LiftNose(LandingGear gear, float armM, float fromSpeed, float fullSpeed)
    {
        Aircraft aircraft = gear.aircraft;
        float pullUp = aircraft != null ? -aircraft.GetInputs().pitch : 0f;
        if (pullUp <= 0f || gear.foldAmount > 0f || aircraft.radarAlt > 1f || (aircraft.remoteSim && aircraft.NetId != 0)) return;
        float noseUp = Mathf.Asin(Mathf.Clamp(aircraft.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        float moment = pullUp * Mathf.Clamp01((10f - noseUp) / 4f) * Mathf.InverseLerp(fromSpeed, fullSpeed, aircraft.speed) *
            aircraft.GetMass() * Scalar.Pull * armM;
        aircraft.rb.AddTorque(-aircraft.transform.right * moment);
    }
}
