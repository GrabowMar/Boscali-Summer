using System.Linq;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
    internal sealed class MegaplaneFlight : MonoBehaviour
    {
        internal const float MinSpeed = 70f, MaxSpeed = 180f;

        private const float MaxBank = 32f, MaxClimb = 22f;
        private const float RollRate = 8f, RollAccel = 8f, ClimbRamp = 3f;
        private const float SpeedGain = .28f, Accel = 2.4f, Decel = 1.2f;
        private const float VertGain = .9f, VertAccel = 3f, SideGain = 1f, LateralAccel = 7f;
        private const float AttitudeKp = 1.1f, AttitudeKd = 2.1f;
        private const float RudderRate = 2.5f, EnergyTrade = .5f;
        private const float CrashFade = 8f, SinkDrag = 9.81f / 3600f;
        internal const float LiftMinSpeed = 45f, LiftClimb = 20f;
        private const float LiftSpool = 1f / 4f, DoorOpen = -70f, VaneOpen = 60f;

        private Aircraft aircraft;
        private Rigidbody rb;
        private AeroPart[] podOwners;
        private bool[] portPod;
        private MegaplaneNoseFan[] noseFans;
        private Transform[] liftDoors, liftVanes, liftGlows;
        private Quaternion[] doorRest, vaneRest;
        private MegaplaneDamage damage;
        private MegaplaneReactor reactor;
        private bool holding;
        private float heading, altitude, bank, rollRate, climbCmd, crash;

        internal float Heading => heading;
        internal float HoldAltitude => altitude;
        internal float Thrust { get; private set; } = 1f;
        internal static float PodHealth(AeroPart owner) => owner == null || owner.IsDetached() ? 0f : Mathf.Clamp01(owner.hitPoints * .01f);
        internal float Lift { get; private set; }
        internal int LiftBanks => liftGlows?.Length ?? 0;
        internal float NoseAssist { get; private set; }
        internal float ForwardSpeed { get; private set; }
        private const float AssistPitch = 3f, AssistClimb = 3f;
        internal MegaplaneNoseFan[] NoseFans => noseFans;

        private void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            rb = GetComponent<Rigidbody>();
            reactor = GetComponent<MegaplaneReactor>();
            noseFans = GetComponentsInChildren<MegaplaneNoseFan>(true);
            Transform[] all = GetComponentsInChildren<Transform>(true);
            var pods = all.Where(t => t.name.StartsWith("Pod_") && !t.name.EndsWith("_Nozzle")).ToArray();
            podOwners = pods.Select(p => p.GetComponentInParent<AeroPart>(true)).ToArray();
            portPod = pods.Select(p => p.name.StartsWith("Pod_L")).ToArray();
            liftDoors = all.Where(t => t.name.StartsWith("LiftDoor_")).ToArray();
            liftVanes = all.Where(t => t.name.StartsWith("LiftVane_")).ToArray();
            liftGlows = all.Where(t => t.name.StartsWith("LiftGlow_")).ToArray();
            doorRest = liftDoors.Select(t => t.localRotation).ToArray();
            vaneRest = liftVanes.Select(t => t.localRotation).ToArray();
            foreach (Transform g in liftGlows) g.gameObject.SetActive(false);
        }

        private void Update()
        {
            if (aircraft == null) return;
            bool on = aircraft.NetworkgearDeployed && !aircraft.disabled && LiftBanks > 0;
            Lift = Mathf.MoveTowards(Lift, on ? 1f : 0f, LiftSpool * Time.deltaTime);
            float open = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Lift * 3f));
            for (int i = 0; i < liftDoors.Length; i++) if (liftDoors[i] != null) liftDoors[i].localRotation = doorRest[i] * Quaternion.AngleAxis(DoorOpen * open, Vector3.right);
            for (int i = 0; i < liftVanes.Length; i++) if (liftVanes[i] != null) liftVanes[i].localRotation = vaneRest[i] * Quaternion.AngleAxis(VaneOpen * open, Vector3.right);
            bool glow = Lift > .5f;
            foreach (Transform g in liftGlows) if (g != null && g.gameObject.activeSelf != glow) g.gameObject.SetActive(glow);

            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            ForwardSpeed = Vector3.Dot(rb.velocity, forward);
            ControlInputs input = aircraft.GetInputs();
            float speedWindow = Mathf.InverseLerp(30f, 45f, ForwardSpeed) * Mathf.InverseLerp(107f, 78f, ForwardSpeed);
            float demand = !aircraft.disabled && aircraft.NetworkgearDeployed
                ? speedWindow * Mathf.InverseLerp(.16f, .57f, input.throttle) * Mathf.InverseLerp(.08f, .55f, -input.pitch)
                : 0f;
            NoseAssist = 0f;
            foreach (MegaplaneNoseFan fan in noseFans)
            {
                if (fan == null) continue;
                fan.Step(demand, Time.deltaTime);
                NoseAssist += .5f * fan.Power;
            }
        }

        private void FixedUpdate()
        {
            if (aircraft == null || rb == null || !aircraft.LocalSim || rb.isKinematic) { holding = false; return; }
            if (damage == null) damage = GetComponent<MegaplaneDamage>();

            float airframeMass = damage != null ? damage.AirframeMass : aircraft.definition.mass;
            if (rb.mass != airframeMass) rb.mass = airframeMass;
            float dt = Time.fixedDeltaTime;
            float wingL = damage != null ? damage.LiftL : 1f, wingR = damage != null ? damage.LiftR : 1f;
            float pitchAuth = damage != null ? damage.PitchAuthority : 1f, yawAuth = damage != null ? damage.YawAuthority : 1f;
            Vector3 v = rb.velocity;
            float flatSpeed = Mathf.Max(new Vector2(v.x, v.z).magnitude, 30f);
            // Native aircraft keep flying until they hit the ground; an untrimmable hull falls the same way a dead one does.
            if (aircraft.disabled || damage != null && damage.Crippled) { Crash(dt, wingL, wingR, flatSpeed); return; }
            crash = 0f;
            if (!holding)
            {
                heading = transform.eulerAngles.y;
                altitude = aircraft.GlobalPosition().y;
                bank = Mathf.DeltaAngle(0f, -transform.eulerAngles.z);
                holding = true;
            }
            float left = 0f, right = 0f;
            int podsL = 0, podsR = 0;
            for (int i = 0; i < podOwners.Length; i++)
            {
                if (portPod[i]) { podsL++; left += PodHealth(podOwners[i]); }
                else { podsR++; right += PodHealth(podOwners[i]); }
            }
            Thrust = podOwners.Length == 0 ? 1f : (left + right) / podOwners.Length;
            if (reactor != null) Thrust *= reactor.AvailablePower;
            float asymThrust = (podsL > 0 ? left / podsL : 1f) - (podsR > 0 ? right / podsR : 1f);

            ControlInputs input = aircraft.GetInputs();
            float wing = (wingL + wingR) * .5f;
            float climbAuthority = Mathf.Clamp01(Thrust * 2f - .5f) * wing * wing * (.3f + .7f * pitchAuth);
            float lift = Lift * Thrust;
            float maxClimb = Mathf.Lerp(MaxClimb, LiftClimb, lift);
            float minSpeed = Mathf.Lerp(MinSpeed, LiftMinSpeed, lift) / Mathf.Sqrt(Mathf.Max(wing, .3f));
            if (Thrust < .5f) altitude -= (.5f - Thrust) * 24f * dt;
            if (wing < .98f) altitude -= (.98f - wing) * 45f * dt;

            float noseLift = NoseAssist * climbAuthority;
            float climbTarget = Mathf.Abs(input.pitch) > .05f ? -input.pitch * maxClimb * climbAuthority : 0f;
            if (input.pitch < -.05f) climbTarget += noseLift * AssistClimb;
            climbCmd = Mathf.MoveTowards(climbCmd, climbTarget, ClimbRamp * dt);
            altitude += climbCmd * dt;

            float list = damage != null ? damage.List : 0f;

            float wallow = (1f - yawAuth) * 10f * Sway(31f) + (1f - yawAuth) * 3f * Mathf.Sin(Time.time * 2f * Mathf.PI * .15f);
            float rollAuth = .4f + .6f * Mathf.Min(wingL, wingR);
            float targetBank = Mathf.Clamp(input.roll, -1f, 1f) * MaxBank * rollAuth + list + wallow;
            float rate = RollRate * rollAuth;
            rollRate = Mathf.MoveTowards(rollRate, Mathf.Clamp((targetBank - bank) * 1.2f, -rate, rate), RollAccel * dt);
            bank += rollRate * dt;
            float turn = 9.81f * Mathf.Tan(bank * Mathf.Deg2Rad) / flatSpeed * Mathf.Rad2Deg;
            turn += (input.yaw * RudderRate * yawAuth + asymThrust * 2.5f + (1f - yawAuth) * 2f * Sway(53f)) * Mathf.Clamp01(flatSpeed / 60f);
            if (damage != null) turn += damage.ForebodyYaw * Mathf.Clamp01(flatSpeed * flatSpeed / 14400f);

            float maxTurn = LateralAccel / flatSpeed * Mathf.Rad2Deg;
            turn = Mathf.Clamp(turn, -maxTurn, maxTurn);
            heading = Mathf.Repeat(heading + turn * dt, 360f);

            float topSpeed = MaxSpeed * (.3f + .7f * Thrust) * (.88f + .12f * yawAuth);
            if (damage != null) topSpeed *= 1f - damage.ForebodyDrag;
            float climb = Mathf.Clamp(climbCmd + (altitude - aircraft.GlobalPosition().y) * .1f, -maxClimb, maxClimb * Mathf.Max(climbAuthority, .05f) + noseLift * AssistClimb);
            // Trade height for speed in the target itself: an added acceleration would just be cancelled by the speed loop.
            float speed = Mathf.Lerp(minSpeed, Mathf.Max(topSpeed, minSpeed), Mathf.Clamp01(input.throttle));
            speed = Mathf.Clamp(speed - EnergyTrade * climb, minSpeed, Mathf.Max(MaxSpeed, minSpeed));
            Vector3 flat = Quaternion.Euler(0, heading, 0) * Vector3.forward;
            Vector3 error = flat * speed + Vector3.up * climb - v;

            float along = Mathf.Clamp(Vector3.Dot(error, flat) * SpeedGain, -Decel, Accel * Mathf.Max(Thrust, .2f));
            float up = Mathf.Clamp(error.y * VertGain, -VertAccel, VertAccel);
            Vector3 side = error - flat * Vector3.Dot(error, flat) - Vector3.up * error.y;
            Vector3 accel = flat * along + Vector3.up * up + Vector3.ClampMagnitude(side * SideGain, LateralAccel);
            rb.AddForce(accel - Physics.gravity, ForceMode.Acceleration);

            float slow = Mathf.InverseLerp(MaxSpeed, minSpeed, flatSpeed);
            float porpoise = (1f - pitchAuth) * 7f * Mathf.Sin(Time.time * 2f * Mathf.PI * .07f);
            float slip = (1f - yawAuth) * 9f * Sway(71f) + asymThrust * 4f;
            float pitch = -Mathf.Asin(Mathf.Clamp(v.y / Mathf.Max(v.magnitude, 1f), -1f, 1f)) * Mathf.Rad2Deg - Mathf.Lerp(1f, 5f, slow) + porpoise;
            Steer(pitch - noseLift * AssistPitch + Sway(0f) * .3f, heading + slip, bank + Sway(7f) * .6f, AttitudeKp, AttitudeKd);
        }

        private void Crash(float dt, float wingL, float wingR, float flatSpeed)
        {
            crash += dt;
            float support = Mathf.Clamp01(1f - crash / CrashFade) * .85f;
            Vector3 v = rb.velocity;
            rb.AddForce(-Physics.gravity * support + Vector3.up * (v.y < 0f ? v.y * v.y * SinkDrag : 0f), ForceMode.Acceleration);
            // The more lopsided the wreck, the harder it rolls into the dead wing and the steeper it noses over;
            // the attitude hold slackens as it goes, so a long fall ends tumbling rather than gliding.
            float asym = Mathf.Clamp01(Mathf.Abs(wingL - wingR) * 3f);
            float side = Mathf.Abs(wingL - wingR) > .02f ? (wingL < wingR ? -1f : 1f) : (aircraft.NetId & 1) == 0 ? 1f : -1f;
            bank = Mathf.MoveTowards(bank, side * Mathf.Min(Mathf.Lerp(55f, 135f, asym), 5f + crash * (2f + 10f * asym)), RollRate * (1f + asym) * dt);
            float turnBank = Mathf.Clamp(bank, -80f, 80f);
            heading = Mathf.Repeat(heading + Mathf.Clamp(9.81f * Mathf.Tan(turnBank * Mathf.Deg2Rad) / flatSpeed * Mathf.Rad2Deg, -3f, 3f) * dt, 360f);
            float pitch = Mathf.Lerp(0f, 25f + 35f * asym, crash / Mathf.Lerp(20f, 10f, asym)) + Sway(13f) * 6f;
            float slack = Mathf.Lerp(1f, .4f, crash / 15f);
            Steer(pitch, heading, bank, AttitudeKp * .6f * slack, AttitudeKd * .8f * slack);
        }

        private void Steer(float pitch, float yaw, float roll, float kp, float kd)
        {
            Quaternion error = Quaternion.Euler(pitch, yaw, -roll) * Quaternion.Inverse(rb.rotation);
            error.ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f) angle -= 360f;
            Vector3 torque = float.IsNaN(axis.x) ? Vector3.zero : axis * (angle * Mathf.Deg2Rad * kp);
            rb.AddTorque(torque - rb.angularVelocity * kd, ForceMode.Acceleration);
        }

        private static float Sway(float seed) => (Mathf.PerlinNoise(Time.time * .07f + seed, seed * 3.1f) - .5f) * 2f;
    }
}
