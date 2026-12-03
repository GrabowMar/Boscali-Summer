using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal sealed class KestrelVisuals : MonoBehaviour
    {
        private const float TailFrom = .4f, TailTo = 1.4f, SwivelFrom = .9f, SwivelTo = 1.7f;
        private const float StarboardFrom = SwivelTo, StarboardTo = 2.35f, PortFrom = StarboardTo, PortTo = 3f;
        private const float PropFrom = 2.8f, PropTo = 3.8f;
        private const float TailRun = 1.3f;
        private const float PropRate = 3000f;
        private const float StowedStarboard = 9f;

        private const float YawLimit = 150f, PitchDown = -90f, PitchUp = 20f, RestSight = -25f, YawRate = 120f, PitchRate = 90f;
        private const float BeamWidth = .3f, DotSize = 2.5f, DotLift = 1.2f;
        public const int JointsWanted = 7;
        private static readonly Vector3 Lens = new Vector3(.026f, .05f, .05f) * .01f;
        private static Material beamMaterial;
        private static bool warned;
        private static Transform fittedSledWing;

        private Missile missile;
        private KestrelDrone drone;
        private Transform body, tail;
        private Vector3 tailRest, tailRun;
        private RigJoint wing, port, starboard, prop, turret, eye;
        private LineRenderer line, dot;
        private float tailShown, propAngle, yaw, pitch;

        internal static KestrelVisuals Attach(Missile missile, KestrelDrone drone)
        {
            if (missile.TryGetComponent<KestrelVisuals>(out var view)) return view;
            view = missile.gameObject.AddComponent<KestrelVisuals>();
            view.Bind(missile, drone);
            return view;
        }

        internal static void FitMountedModel(WeaponMount mount)
        {
            if (mount == null || mount.jsonKey != VanguardKeys.KestrelMount || mount.prefab == null) return;
            Transform root = mount.prefab.transform;
            Transform joint = StoreArt.Joint(root, "WingOuterR");
            if (joint == null || joint.parent == null || fittedSledWing == joint) return;
            Vector3 axis = joint.parent.InverseTransformDirection(root.up);
            joint.localRotation = Quaternion.AngleAxis(StowedStarboard, axis) * joint.localRotation;
            fittedSledWing = joint;
        }

        private void Bind(Missile glider, KestrelDrone brain)
        {
            missile = glider;
            drone = brain;
            body = glider.transform;
            Transform visual = body.Find("VanguardVisual");
            Transform[] parts = visual != null ? visual.GetComponentsInChildren<Transform>(true) : System.Array.Empty<Transform>();
            string missing = null;
            wing = RigJoint.Find(parts, "Wing", body.up, ref missing);
            port = RigJoint.Find(parts, "WingOuterL", body.up, ref missing);
            starboard = RigJoint.Find(parts, "WingOuterR", body.up, ref missing);
            prop = RigJoint.Find(parts, "Prop", body.forward, ref missing);
            turret = RigJoint.Find(parts, "Turret", body.up, ref missing);
            eye = RigJoint.Find(parts, "Eye", body.right, ref missing);
            foreach (Transform part in parts)
                if (part.name == "Tail" && part.parent != null)
                {
                    tail = part;
                    tailRest = part.localPosition;
                    tailRun = part.parent.InverseTransformVector(-body.forward * TailRun);
                    break;
                }
            if (tail == null) missing = missing == null ? "Tail" : missing + ", Tail";
            if (missing != null && !warned)
            {
                warned = true;
                Plugin.Logger?.LogWarning("[Vanguard] KESTREL rig has no " + missing + ": those parts stay still");
            }
            Unfold(missile.timeSinceSpawn);
        }

        private void LateUpdate()
        {
            if (missile == null || missile.disabled)
            {
                if (line != null) line.enabled = dot.enabled = false;
                enabled = false;
                return;
            }
            float age = missile.timeSinceSpawn, dt = Time.deltaTime;
            Unfold(age);
            Spin(age, dt);
            if (age >= PropTo) Aim(dt);
            Beam();
        }

        private static float Ease(float age, float from, float to) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, age));

        private void Unfold(float age)
        {
            float slide = Ease(age, TailFrom, TailTo);
            if (tail != null && slide != tailShown)
            {
                tailShown = slide;
                tail.localPosition = tailRest + tailRun * slide;
            }
            wing.Turn(90f * Ease(age, SwivelFrom, SwivelTo));
            // The sled holds the two packed panels staggered so the starboard winglet clears port.
            starboard.Turn(Mathf.Lerp(StowedStarboard, 180f, Ease(age, StarboardFrom, StarboardTo)));
            port.Turn(180f * Ease(age, PortFrom, PortTo));
        }

        private void Spin(float age, float dt)
        {
            float run = Ease(age, PropFrom, PropTo);
            if (run <= 0f) return;
            propAngle = (propAngle + PropRate * run * dt) % 360f;
            prop.Turn(propAngle);
        }

        private void Aim(float dt)
        {
            if (turret.Part == null || eye.Part == null) return;
            Vector3 to = drone.LookPoint.ToLocalPosition() - turret.Part.position;
            if (to.sqrMagnitude < 1f) return;
            Vector3 sight = body.InverseTransformDirection(to.normalized);
            float yawWant = Mathf.Clamp(Mathf.Atan2(sight.x, sight.z) * Mathf.Rad2Deg, -YawLimit, YawLimit);
            float pitchWant = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(sight.y, -1f, 1f)) * Mathf.Rad2Deg, PitchDown, PitchUp) - RestSight;
            yaw = Mathf.MoveTowards(yaw, yawWant, YawRate * dt);
            pitch = Mathf.MoveTowards(pitch, pitchWant, PitchRate * dt);
            turret.Turn(yaw);
            eye.Turn(-pitch);
        }

        private void Beam()
        {
            Unit target = drone.Lased;
            if (target == null || target.disabled || eye.Part == null || GameManager.IsHeadless || (line == null && !MakeBeam()))
            {
                if (line != null) line.enabled = dot.enabled = false;
                return;
            }
            Vector3 from = body.InverseTransformPoint(eye.Part.TransformPoint(Lens));
            Vector3 to = body.InverseTransformPoint(target.transform.position + Vector3.up * DotLift);
            line.SetPosition(0, from);
            line.SetPosition(1, to);
            dot.SetPosition(0, to);
            dot.SetPosition(1, to + new Vector3(.01f, .01f, .01f));
            line.enabled = dot.enabled = true;
        }

        private bool MakeBeam()
        {
            if (beamMaterial == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null) shader = Shader.Find("Sprites/Default");
                if (shader == null) return false;

                beamMaterial = new Material(shader) { color = new Color(.6f, .04f, .03f) };
                LanceFxPlayer.MakeAdditive(beamMaterial);
            }
            line = Strip("KestrelLaser", BeamWidth, 0);
            line.widthCurve = AnimationCurve.Linear(0f, .25f, 1f, 1f);
            dot = Strip("KestrelDot", DotSize, 8);
            return true;
        }

        private LineRenderer Strip(string name, float width, int caps)
        {
            var go = new GameObject(name);
            go.transform.SetParent(body, false);
            LineRenderer strip = go.AddComponent<LineRenderer>();
            strip.useWorldSpace = false;
            strip.positionCount = 2;
            strip.widthMultiplier = width;
            strip.numCapVertices = caps;
            strip.sharedMaterial = beamMaterial;
            strip.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            strip.receiveShadows = false;
            strip.enabled = false;
            return strip;
        }
    }
}
