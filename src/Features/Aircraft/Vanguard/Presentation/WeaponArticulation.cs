using UnityEngine;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal sealed class WeaponArticulation : MonoBehaviour
    {
        private const float DeployStart = 0.3f;
        private const float DeployEnd = 0.8f;
        private const float OrcaLatchStart = 0.05f;
        private const float OrcaLatchEnd = 0.28f;
        private const float OrcaLatchTravel = 0.025f;
        private Missile missile;
        private Transform left;
        private Transform right;
        private Transform wingLatches;
        private Vector3 latchRest;
        private Vector3 latchTravel;
        private Quaternion leftDeployed;
        private Quaternion rightDeployed;
        private Vector3 leftAxis;
        private Vector3 rightAxis;
        private float swing;
        private float sign = 1f;
        private const float MantaFold = 180f;

        public static void Attach(Missile missile)
        {
            VanguardRole role = VanguardKeys.RoleOf(missile.definition.jsonKey);

            if (role != VanguardRole.Decoy && role != VanguardRole.Torpedo && role != VanguardRole.Drone) return;
            if (missile.GetComponent<WeaponArticulation>() != null) return;
            Transform visual = missile.transform.Find("VanguardVisual");
            if (visual == null) return;
            Transform left = null, right = null;
            foreach (Transform joint in visual.GetComponentsInChildren<Transform>(true))
            {
                if (joint.name == "WingL") left = joint;
                else if (joint.name == "WingR") right = joint;
            }
            if (left == null || right == null) return;
            var animation = missile.gameObject.AddComponent<WeaponArticulation>();
            animation.missile = missile;
            animation.left = left;
            animation.right = right;

            animation.leftAxis = left.parent.InverseTransformDirection(missile.transform.up);
            animation.rightAxis = right.parent.InverseTransformDirection(missile.transform.up);
            if (role == VanguardRole.Torpedo)
            {
                animation.wingLatches = visual.Find("WingKit/Dark.001");
                if (animation.wingLatches != null)
                {
                    animation.latchRest = animation.wingLatches.localPosition;
                    animation.latchTravel = animation.wingLatches.parent.InverseTransformVector(-missile.transform.up * OrcaLatchTravel);
                }
            }

            if (missile.definition.jsonKey == VanguardKeys.Manta && Runtime.StoreArt.Prefab(Runtime.StoreArt.Manta) != null)
            {
                animation.leftAxis = left.parent.InverseTransformDirection(missile.transform.forward);
                animation.rightAxis = right.parent.InverseTransformDirection(missile.transform.forward);
                animation.swing = MantaFold;
                animation.sign = -1f;
                animation.leftDeployed = left.localRotation;
                animation.rightDeployed = right.localRotation;
                animation.Apply();
                return;
            }
            animation.swing = role == VanguardRole.Drone ? 68f : 90f;
            bool stowedRest = role != VanguardRole.Decoy;
            animation.leftDeployed = stowedRest ? Quaternion.AngleAxis(animation.swing, animation.leftAxis) * left.localRotation : left.localRotation;
            animation.rightDeployed = stowedRest ? Quaternion.AngleAxis(-animation.swing, animation.rightAxis) * right.localRotation : right.localRotation;
            animation.Apply();
        }

        private void Update()
        {
            if (missile == null || missile.disabled || left == null || right == null)
            {
                enabled = false;
                return;
            }
            if (wingLatches != null || missile.timeSinceSpawn >= DeployStart) Apply();
        }

        private void Apply()
        {
            float age = missile.timeSinceSpawn;
            if (wingLatches != null)
            {
                float retracted = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(OrcaLatchStart, OrcaLatchEnd, age));
                wingLatches.localPosition = latchRest + latchTravel * retracted;
            }
            float deployment = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(DeployStart, DeployEnd, age));

            float fold = swing * (1f - deployment);
            left.localRotation = Quaternion.AngleAxis(-fold * sign, leftAxis) * leftDeployed;
            right.localRotation = Quaternion.AngleAxis(fold * sign, rightAxis) * rightDeployed;
            if (deployment >= 1f) enabled = false;
        }

        public static void FoldManta(Transform model, Transform frame, float degrees)
        {
            foreach (Transform joint in model.GetComponentsInChildren<Transform>(true))
            {
                if (joint.name != "WingL" && joint.name != "WingR") continue;
                Vector3 axis = joint.parent.InverseTransformDirection(frame.forward);
                joint.localRotation = Quaternion.AngleAxis(joint.name == "WingL" ? degrees : -degrees, axis) * joint.localRotation;
            }
        }
    }

    internal struct RigJoint
    {
        public Transform Part;
        private Quaternion rest;
        private Vector3 axis;
        private float shown;

        public static RigJoint Find(Transform[] parts, string name, Vector3 worldAxis, ref string missing)
        {
            foreach (Transform part in parts)
                if (part.name == name && part.parent != null)
                    return new RigJoint { Part = part, rest = part.localRotation, axis = part.parent.InverseTransformDirection(worldAxis) };
            missing = missing == null ? name : missing + ", " + name;
            return default;
        }

        public void Turn(float degrees)
        {
            if (degrees == shown || Part == null) return;
            shown = degrees;
            Part.localRotation = Quaternion.AngleAxis(degrees, axis) * rest;
        }
    }
}
