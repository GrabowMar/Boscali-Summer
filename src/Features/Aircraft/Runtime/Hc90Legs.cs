using System;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// The HC-90's eight jack-up legs. The gear key lowers them; each foot finds its own ground, so the deck stays level on a slope.
/// Runs from the synced gear state and a local look at the ground, so every machine shows the same.
/// </summary>
[DefaultExecutionOrder(240)]
internal sealed class Hc90Legs : MonoBehaviour
{
    private const float LookS = 0.1f, LookBelowM = 120f, FootTiltDeg = 12f, ReachM = 0.4f;
    private static readonly string[] Ids = { "L1", "L2", "L3", "L4", "R1", "R2", "R3", "R4" };

    private struct Leg
    {
        public Transform Node, Foot;
        public Vector3 Rest, At, Normal;   // rest in the hull part's frame; At above the foot, on the origin's level, in the ship's
        public Quaternion FootRest;
        public float GroundY, Out;
    }

    private readonly Leg[] legs = new Leg[Ids.Length];
    private Light[] lamps = Array.Empty<Light>();
    private Aircraft ship;
    private float nextLook;
    private bool seeded;

    internal float Low { get; private set; }        // global height of the lowest and highest ground under a foot, sea level at least
    internal float High { get; private set; }
    internal bool OverWater { get; private set; }
    internal bool CanStand { get; private set; }
    internal bool OnGround { get; private set; }
    internal bool Kneeling { get; private set; }
    internal bool Down => ship != null && (ship.gearDeployed || OnGround) && !OverWater;
    /// <summary>Metres the bow legs are out, for the ramps between them and the bow.</summary>
    internal float BowGroundM { get; private set; } = 99f;
    internal float Extension(int leg) => legs[leg].Out;

    private void Awake()
    {
        ship = GetComponent<Aircraft>();
        ship.RegisterGearTiming(Hc90Domain.LegStandM / Hc90Domain.LegRateMs);
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            bool foot = t.name.StartsWith("LandingFoot_", StringComparison.Ordinal);
            if (!foot && !t.name.StartsWith("LandingLeg_", StringComparison.Ordinal)) continue;
            int i = Array.IndexOf(Ids, t.name.Substring(t.name.IndexOf('_') + 1));
            if (i < 0) continue;
            if (foot) { legs[i].Foot = t; legs[i].FootRest = t.localRotation; continue; }
            legs[i].Node = t;
            legs[i].Rest = t.localPosition;
            Vector3 at = transform.InverseTransformPoint(t.position);
            legs[i].At = new Vector3(at.x, 0f, at.z);
            legs[i].Normal = Vector3.up;
        }
        lamps = Array.ConvertAll(new[] { 0, 3, 4, 7 }, Lamp);
    }

    // A floodlight under each corner well: it shows the pilot, and anyone below, where the feet will come down.
    private Light Lamp(int i)
    {
        Light lamp = new GameObject("LegFlood_" + Ids[i]).AddComponent<Light>();
        lamp.transform.SetParent(transform, false);
        lamp.transform.localPosition = legs[i].At + new Vector3(0f, -Hc90Domain.LegStowedM - 0.3f, 2.1f);
        lamp.transform.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
        lamp.type = LightType.Spot;
        lamp.spotAngle = 110f;
        lamp.innerSpotAngle = 60f;
        lamp.range = 45f;
        lamp.intensity = 6f;
        lamp.color = new Color(0.94f, 0.97f, 1f);
        lamp.shadows = LightShadows.None;
        lamp.enabled = false;
        return lamp;
    }

    private bool Fitted(in Leg leg) => leg.Node != null && leg.Node.IsChildOf(transform);

    private void Look()
    {
        nextLook = Time.time + LookS;
        float here = transform.position.GlobalY();
        if (ship.radarAlt > LookBelowM)
        {
            Low = High = here - ship.radarAlt - Hc90Domain.SpawnOffsetY;
            OverWater = false;
            CanStand = false;
            for (int i = 0; i < legs.Length; i++) legs[i].GroundY = float.NegativeInfinity;
            return;
        }
        Low = float.PositiveInfinity;
        High = 0f;
        OverWater = !Hit(transform.position, out RaycastHit under) || under.point.GlobalY() < 0f;
        if (!OverWater) High = under.point.GlobalY();
        int fitted = 0;
        for (int i = 0; i < legs.Length; i++)
        {
            ref Leg leg = ref legs[i];
            leg.GroundY = float.NegativeInfinity;
            if (!Fitted(leg) || !Hit(transform.TransformPoint(leg.At), out RaycastHit hit)) continue;
            fitted++;
            leg.GroundY = hit.point.GlobalY();
            leg.Normal = hit.normal;
            Low = Mathf.Min(Low, leg.GroundY);
            High = Mathf.Max(High, leg.GroundY);
        }
        // One lost leg can be stood without, two at one corner cannot
        CanStand = !OverWater && fitted >= legs.Length - 1 && Hc90Domain.LegsReach(Low, High);
        if (Low > High) Low = High;
    }

    private static bool Hit(Vector3 from, out RaycastHit hit) => Physics.Raycast(from, Vector3.down, out hit, 400f,
        (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ShipsMask, QueryTriggerInteraction.Ignore);

    internal void Tick()
    {
        if (Time.time >= nextLook) Look();
    }

    private void LateUpdate()
    {
        if (ship == null) return;
        Tick();
        bool down = Down;
        float level = 0.5f * (Low + High), step = seeded ? Hc90Domain.LegRateMs * Time.deltaTime : float.PositiveInfinity;
        seeded = true;
        int standing = 0;
        float shortest = float.PositiveInfinity;
        for (int i = 0; i < legs.Length; i++)
        {
            ref Leg leg = ref legs[i];
            if (!Fitted(leg)) continue;
            bool seen = !float.IsNegativeInfinity(leg.GroundY);
            // Before touchdown each leg is already as long as its own ground asks, so all eight feet land together
            float want = !down ? 0f : seen && CanStand ? Hc90Domain.LegStandM + level - leg.GroundY : Hc90Domain.LegStandM;
            float room = seen ? transform.TransformPoint(leg.At).GlobalY() - leg.GroundY - Hc90Domain.LegStowedM : float.PositiveInfinity;
            if (down && Mathf.Abs(room - want) < ReachM) want = room; // the last bit is by feel: every foot presses on its own ground
            leg.Out = Mathf.MoveTowards(leg.Out, Mathf.Clamp(want, 0f, Hc90Domain.LegStrokeM), step);
            if (room <= leg.Out + 0.08f && leg.Out > 0.3f)
            {
                standing++;
                shortest = Mathf.Min(shortest, room);
            }
            leg.Out = Mathf.Clamp(leg.Out, 0f, Mathf.Max(0f, room));
            leg.Node.localPosition = leg.Rest + leg.Node.parent.InverseTransformDirection(-transform.up) * leg.Out;
            if (leg.Foot == null) continue;
            Vector3 up = transform.up;
            if (room - leg.Out < 1f) up = Vector3.RotateTowards(up, leg.Normal, FootTiltDeg * Mathf.Deg2Rad, 0f);
            leg.Foot.rotation = Quaternion.FromToRotation(transform.up, up) * (leg.Foot.parent.rotation * leg.FootRest);
        }
        OnGround = down && standing >= legs.Length - 2;
        Kneeling = OnGround && shortest < Hc90Domain.LegKneelM + 0.6f;
        BowGroundM = float.IsNegativeInfinity(legs[0].GroundY) ? 99f : transform.position.GlobalY() - legs[0].GroundY;
        bool lit = down && !ship.disabled && ship.radarAlt < LookBelowM;
        for (int i = 0; i < lamps.Length; i++)
            if (lamps[i] != null && lamps[i].enabled != lit) lamps[i].enabled = lit;
    }
}
