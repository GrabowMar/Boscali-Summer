using UnityEngine;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal sealed class MaldjEmitter : MonoBehaviour
    {
        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        private static MaterialPropertyBlock block;

        private Missile missile;
        private Transform mast;
        private Quaternion mastStowed;
        private float mastSign = -1f;
        private bool mastDone;
        private Transform wingL, wingR;
        private Quaternion wingLStowed, wingRStowed;
        private Vector3 wingLAxis, wingRAxis;
        private bool wingsDone;
        private Renderer[] glows;
        private Color glowBase = new Color(0.08f, 0.4f, 0.46f) * 0.8f;

        public static void Attach(Missile missile)
        {
            if (VanguardKeys.RoleOf(missile.definition.jsonKey) != VanguardRole.Jammer || missile.GetComponent<MaldjEmitter>() != null) return;
            var emitter = missile.gameObject.AddComponent<MaldjEmitter>();
            emitter.missile = missile;
            if (!MaldjField.Jammers.Contains(missile)) MaldjField.Jammers.Add(missile);
            VanguardStats.Bump("maldj.denied", 0);
            VanguardStats.Bump("maldj.launched", 0);
            Transform visual = missile.transform.Find("VanguardVisual");
            if (visual != null) emitter.FindParts(visual);
        }

        private void FindParts(Transform visual)
        {
            var found = new System.Collections.Generic.List<Renderer>();
            foreach (Renderer r in visual.GetComponentsInChildren<Renderer>(true))
                if (r.name.StartsWith("Glow", System.StringComparison.Ordinal)) found.Add(r);
            glows = found.ToArray();
            if (glows.Length > 0 && glows[0].sharedMaterial != null && glows[0].sharedMaterial.HasProperty(EmissionColor))
                glowBase = glows[0].sharedMaterial.GetColor(EmissionColor);
            foreach (Transform t in visual.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "Mast") mast = t;
                else if (t.name == "WingL") wingL = t;
                else if (t.name == "WingR") wingR = t;
            }
            if (wingL != null && wingR != null)
            {
                wingLStowed = wingL.localRotation;
                wingRStowed = wingR.localRotation;
                wingLAxis = wingL.parent.InverseTransformDirection(missile.transform.up);
                wingRAxis = wingR.parent.InverseTransformDirection(missile.transform.up);
            }
            else wingL = wingR = null;
            if (mast == null) return;
            Transform body = missile.transform;
            mastStowed = Quaternion.Inverse(body.rotation) * mast.rotation;

            MeshFilter mesh = mast.GetComponentInChildren<MeshFilter>(true);
            Vector3 tip = mesh != null && mesh.sharedMesh != null
                ? body.InverseTransformPoint(mesh.transform.TransformPoint(mesh.sharedMesh.bounds.center)) - body.InverseTransformPoint(mast.position)
                : Vector3.forward;
            mastSign = (Quaternion.AngleAxis(MaldjShadow.MastDegrees, Vector3.right) * tip).y >
                       (Quaternion.AngleAxis(-MaldjShadow.MastDegrees, Vector3.right) * tip).y ? 1f : -1f;
        }

        private void Update()
        {
            if (missile == null || missile.disabled)
            {
                MaldjField.Jammers.Remove(missile);
                enabled = false;
                return;
            }
            float age = missile.timeSinceSpawn;
            if (wingL != null && !wingsDone)
            {
                float sweep = MaldjShadow.WingSweepDegrees * MaldjShadow.WingDeploy(age);
                wingL.localRotation = Quaternion.AngleAxis(sweep, wingLAxis) * wingLStowed;
                wingR.localRotation = Quaternion.AngleAxis(-sweep, wingRAxis) * wingRStowed;
                wingsDone = age >= MaldjShadow.WingEnd;
            }
            if (mast != null && !mastDone)
            {
                mast.rotation = missile.transform.rotation *
                    Quaternion.AngleAxis(mastSign * MaldjShadow.MastAngle(age), Vector3.right) * mastStowed;
                mastDone = age >= MaldjShadow.MastEnd;
            }
            if (glows == null || glows.Length == 0) return;
            block ??= new MaterialPropertyBlock();
            block.SetColor(EmissionColor, glowBase * MaldjShadow.Glow(age, Time.time));
            for (int i = 0; i < glows.Length; i++)
                if (glows[i] != null) glows[i].SetPropertyBlock(block);
        }

        private void OnDestroy() => MaldjField.Jammers.Remove(missile);
    }
}
