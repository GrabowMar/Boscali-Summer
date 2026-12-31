using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Immersion;

internal sealed class CockpitCameraOffset
{
    private Transform pivot;
    private Quaternion baseRotation;
    private Quaternion writtenRotation;
    private Vector3 basePosition, writtenPosition;
    private bool positionApplied;
    internal const float PlayerBodyEyeForwardMetres = .03f;
    public bool IsApplied { get; private set; }

    internal void Apply(Transform target, Quaternion offset, Vector3 worldPositionOffset = default)
    {
        Remove();
        if (target == null) return;
        pivot = target;
        baseRotation = pivot.localRotation;
        writtenRotation = baseRotation * offset;
        pivot.localRotation = writtenRotation;
        positionApplied = worldPositionOffset.sqrMagnitude > 0f;
        if (positionApplied)
        {
            basePosition = pivot.localPosition;
            Vector3 localOffset = pivot.parent != null ? pivot.parent.InverseTransformVector(worldPositionOffset) : worldPositionOffset;
            writtenPosition = basePosition + localOffset;
            pivot.localPosition = writtenPosition;
        }
        IsApplied = true;
    }

    internal void Remove()
    {
        if (IsApplied && pivot != null && SameWrite(pivot.localRotation, writtenRotation))
            pivot.localRotation = baseRotation;
        if (IsApplied && positionApplied && pivot != null && (pivot.localPosition - writtenPosition).sqrMagnitude < 1e-12f)
            pivot.localPosition = basePosition;
        IsApplied = false;
        positionApplied = false;
        pivot = null;
    }

    private static bool SameWrite(Quaternion current, Quaternion written)
    {
        float sign = Quaternion.Dot(current, written) < 0f ? -1f : 1f;
        return Mathf.Abs(current.x - written.x * sign) < 0.00001f &&
            Mathf.Abs(current.y - written.y * sign) < 0.00001f &&
            Mathf.Abs(current.z - written.z * sign) < 0.00001f &&
            Mathf.Abs(current.w - written.w * sign) < 0.00001f;
    }
}

/// <summary>
/// Turns gun recoil, touchdown, gear lock, runway roll, turbulence and Mach buffet of the followed aircraft into small
/// camera shake angles in the cockpit view.
/// </summary>
internal sealed class CockpitShake
{
    private readonly MotionEnvelope events = new MotionEnvelope();
    private Aircraft subscribed;
    private float lastVerticalSpeed;
    private float strength;
    private bool active;
    private bool primed;
    public Vector3 AnglesDeg { get; private set; }
    public int Shots { get; private set; }
    public int Touchdowns { get; private set; }
    public int GearLocks { get; private set; }

    public void Tick(Aircraft aircraft, bool cockpit, bool extra, bool machOn,
        float shakeStrength, float mach, float turbulence, float gust, float dt)
    {
        if (aircraft != subscribed) Follow(aircraft);
        active = cockpit && extra && aircraft != null;
        strength = shakeStrength;
        if (!cockpit || aircraft == null || aircraft.rb == null) { Release(); return; }
        lastVerticalSpeed = aircraft.rb.linearVelocity.y;
        primed = true;
        if (!extra) events.ClearExtra();
        LandingGear.GearState gear = aircraft.gearState;
        int gearDirection = gear == LandingGear.GearState.Extending || gear == LandingGear.GearState.LockedExtended ? 1 :
            gear == LandingGear.GearState.Retracting || gear == LandingGear.GearState.LockedRetracted ? -1 : 0;
        bool gearMoving = gear == LandingGear.GearState.Extending || gear == LandingGear.GearState.Retracting;
        if (events.GearTransition(gearDirection, gearMoving, active && strength > 0f, dt)) GearLocks++;
        if (machOn && strength > 0f) events.SonicCrossing(mach, Time.time);
        else events.ResetMach();
        events.Step(dt);

        float time = Time.time;
        float runway = extra && aircraft.radarAlt <= 0.3f ? Mathf.Clamp01((aircraft.speed - 2f) / 70f) * 0.14f : 0f;
        float transonic = machOn ? ImmersionMath.MachBuffet(mach, 1f) * 0.5f : 0f;
        float weather = extra ? Mathf.Clamp01(turbulence) * Mathf.Clamp01(gust / 20f) * 0.2f : 0f;
        float buzz = runway + transonic + weather;
        AnglesDeg = new Vector3(
            -events.Recoil * 0.32f - events.Landing * 0.55f + Mathf.Sin(time * 31f) * buzz,
            Mathf.Sin(time * 23f) * buzz * 0.4f,
            Mathf.Sin(time * 41f) * (buzz + events.Recoil * 0.11f) + events.Sonic * 0.35f) * strength;
        AnglesDeg += Vector3.right * Mathf.Clamp(events.GearLock * strength, -0.08f, 0.08f);
    }

    public void OnShot(Gun gun)
    {
        if (!active || strength <= 0f || gun == null || gun.info == null) return;
        events.AddGun(gun.info.massPerRound * gun.info.muzzleVelocity, 1f);
        Shots++;
    }

    private void Follow(Aircraft aircraft)
    {
        if (subscribed != null) subscribed.OnTouchdown -= OnTouchdown;
        subscribed = aircraft;
        if (subscribed != null) subscribed.OnTouchdown += OnTouchdown;
        events.Reset();
        primed = false;
        lastVerticalSpeed = aircraft != null && aircraft.rb != null ? aircraft.rb.linearVelocity.y : 0f;
    }

    private void OnTouchdown()
    {
        WorldFx.OnTouchdown(subscribed, lastVerticalSpeed);
        if (!active || !primed || strength <= 0f) return;
        events.AddLanding(Mathf.Min(0f, lastVerticalSpeed), 1f);
        Touchdowns++;
    }

    public void ResetMeasurements() { events.Reset(); primed = false; AnglesDeg = Vector3.zero; }
    public void Release() { Follow(null); active = false; AnglesDeg = Vector3.zero; }
}

/// <summary>
/// Measures the G-force on the cockpit in physics steps and lets the pilot's head lean, nod and breathe with it as a sprung
/// camera rotation; a teleport resets it.
/// </summary>
internal sealed class HeadMotion
{
    private const float MaxForceG = 15f;
    private const float FilterSeconds = 0.08f;

    private Rigidbody tracked;
    private Vector3 lastVelocity;
    private Vector3 lastGlobalPosition;
    private bool primed;
    private Vector3 force = Vector3.up;
    private Vector3 rateDeg;
    private float pitch, pitchVel, yaw, yawVel, roll, rollVel;

    public bool Discontinuity { get; private set; }
    public Quaternion Offset { get; private set; } = Quaternion.identity;
    public Vector3 ForceG => force;
    public Vector3 AnglesDeg => new Vector3(pitch, yaw, roll);

    public void Measure(Aircraft aircraft, float dt)
    {
        Discontinuity = false;
        Rigidbody rb = aircraft != null ? aircraft.CockpitRB() : null;
        if (rb == null || dt <= 0f)
        {
            tracked = null;
            primed = false;
            force = Vector3.up;
            rateDeg = Vector3.zero;
            return;
        }
        if (rb != tracked)
        {
            tracked = rb;
            primed = false;
            force = Vector3.up;
            rateDeg = Vector3.zero;
        }

        Transform frame = rb.transform;
        Vector3 velocity = rb.linearVelocity;
        GlobalPosition global = frame.GlobalPosition();
        Vector3 position = new Vector3(global.x, global.y, global.z);
        if (!primed)
        {
            lastVelocity = velocity;
            lastGlobalPosition = position;
            primed = true;
            return;
        }
        bool relocated = (position - (lastGlobalPosition + lastVelocity * dt)).sqrMagnitude > 250f * 250f;
        lastGlobalPosition = position;
        Vector3 accel = (velocity - lastVelocity) / dt;
        lastVelocity = velocity;

        Vector3 specific = frame.InverseTransformDirection(accel - Physics.gravity) / 9.81f;
        if (relocated || specific.magnitude > 100f || float.IsNaN(specific.sqrMagnitude))
        {
            force = Vector3.up;
            rateDeg = Vector3.zero;
            pitch = pitchVel = yaw = yawVel = roll = rollVel = 0f;
            Offset = Quaternion.identity;
            Discontinuity = true;
            return;
        }
        specific = Vector3.ClampMagnitude(specific, MaxForceG);
        Vector3 rates = frame.InverseTransformDirection(rb.angularVelocity) * Mathf.Rad2Deg;

        float k = Mathf.Clamp01(dt / FilterSeconds);
        force = Vector3.Lerp(force, specific, k);
        rateDeg = Vector3.Lerp(rateDeg, rates, k);
    }

    public void Step(float dt, float strength, bool active, float exertion01 = 0f, float breathLift01 = .5f, bool comfort = false)
    {
        float tp = 0f, ty = 0f, tr = 0f;
        if (active)
        {
            (tp, ty, tr) = ImmersionMath.HeadTarget(force.x, force.y, force.z, -rateDeg.z, rateDeg.y, strength);
            tp *= 0.28f;
            ty *= 0.28f;
            tr *= 0.28f;
            if (!comfort)
                tp += (Mathf.Clamp01(breathLift01) - .5f) * (.12f + .1f * Mathf.Clamp01(exertion01)) * strength;
        }
        (pitch, pitchVel) = ImmersionMath.SpringStep(pitch, pitchVel, tp, dt);
        (yaw, yawVel) = ImmersionMath.SpringStep(yaw, yawVel, ty, dt);
        (roll, rollVel) = ImmersionMath.SpringStep(roll, rollVel, tr, dt);
        Offset = Quaternion.Euler(pitch, yaw, -roll);
    }

    public void Reset()
    {
        tracked = null;
        lastGlobalPosition = Vector3.zero;
        primed = false;
        force = Vector3.up;
        rateDeg = Vector3.zero;
        pitch = pitchVel = yaw = yawVel = roll = rollVel = 0f;
        Offset = Quaternion.identity;
        Discontinuity = false;
    }
}

/// <summary>
/// Reads the followed pilot's state from the game: G, blood pressure and consciousness from its G-LOC model, missiles
/// inbound, hits taken and a crippled airframe.
/// </summary>
internal sealed class PilotVitals
{
    private readonly List<GLOC> found = new List<GLOC>(2);
    private Pilot pilot;
    private Aircraft aircraft;
    private GLOC gloc;
    private MissileWarning warning;
    private float resolveAt, checkAt, startHealth;
    private int hits, startParts;
    private bool blast, struck, critical;

    internal void AddHit(float blastDamage)
    {
        hits++;
        struck = true;
        if (blastDamage >= FoleyMath.WarheadBlast) blast = true;
    }

    internal void ConsumeHits() { hits = 0; blast = false; }

    internal PilotVitalsSample Read(Aircraft followed)
    {
        Pilot current = followed != null && followed.pilots != null && followed.pilots.Length > 0 ? followed.pilots[0] : null;
        if (followed != aircraft || current != pilot) Bind(followed, current);
        if (pilot != null && Time.unscaledTime >= resolveAt) Resolve();

        if (struck || (critical && Time.unscaledTime >= checkAt))
        {
            struck = false;
            checkAt = Time.unscaledTime + 2f;
            critical = Crippled();
        }
        var s = new PilotVitalsSample { G = pilot != null ? pilot.gForce : 1f, Hits = hits, Blast = blast, Critical = critical,
            Injury = pilot != null ? Mathf.Clamp01(1f - pilot.hitPoints / 100f) : 0f };
        if (gloc != null)
        {
            s.HasVanilla = true;
            s.BloodPressure = gloc.bloodPressure;
            s.Stamina = gloc.stamina;
            s.Conscious = gloc.conscious;
        }
        List<Missile> known = warning != null ? warning.knownMissiles : null;
        if (known != null)
            for (int i = 0; i < known.Count; i++)
                if (known[i] != null && !known[i].disabled) s.Threats++;
        return s;
    }

    internal void Reset() => Bind(null, null);

    private void Bind(Aircraft value, Pilot current)
    {
        aircraft = value; pilot = current; gloc = null; hits = 0; resolveAt = 0f;
        blast = critical = false;
        startParts = value != null && value.partLookup != null ? value.partLookup.Count : 0;
        startHealth = PartHealth(value, out _);
        struck = value != null;
        warning = value != null ? value.GetComponent<MissileWarning>() : null;
    }

    private bool Crippled()
    {
        if (aircraft == null) return false;
        if (aircraft.disabled) return true;
        float health = PartHealth(aircraft, out bool torn);
        return torn || (aircraft.partLookup != null && aircraft.partLookup.Count < startParts) || health < startHealth * .8f;
    }

    private static float PartHealth(Aircraft unit, out bool torn)
    {
        torn = false;
        float health = 0f;
        List<UnitPart> parts = unit != null ? unit.partLookup : null;
        if (parts == null) return 0f;
        for (int i = 0; i < parts.Count; i++)
        {
            UnitPart part = parts[i];
            if (part == null || part.IsDetached()) torn = true;
            else health += Mathf.Max(0f, part.hitPoints);
        }
        return health;
    }

    private void Resolve()
    {
        resolveAt = Time.unscaledTime + 2f;
        pilot.GetComponents(found);
        gloc = null;
        for (int i = found.Count - 1; i >= 0 && gloc == null; i--) if (found[i] != null && found[i].enabled) gloc = found[i];
        found.Clear();
        if (gloc == null) resolveAt = Time.unscaledTime + .25f;
    }
}
