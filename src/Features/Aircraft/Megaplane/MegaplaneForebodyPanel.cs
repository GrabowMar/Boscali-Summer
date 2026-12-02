using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
    internal sealed class MegaplaneForebodyPanel : MonoBehaviour
    {
        internal static readonly (string name, float share, Vector3 face)[] Sections = {
            ("foreCheek_L", .036f, new Vector3(-.94f, .09f, .32f)),
            ("foreCheek_R", .036f, new Vector3( .94f, .09f, .32f)),
            ("bridgeCrown", .027f, new Vector3(0f, .97f, .24f)),
            ("noseChin", .101f, new Vector3(0f, -.93f, .37f))
        };

        [SerializeField] private Vector3 face;
        private readonly List<Mesh> foldedMeshes = new List<Mesh>();
        private Rigidbody body;
        private AeroPart part;

        internal void SetFace(Vector3 normal) => face = normal.normalized;

        private void Awake()
        {
            part = GetComponent<AeroPart>();
            part.onPartDetached += OnDetach;
            enabled = false;
        }

        private void OnDetach(UnitPart _) => enabled = true;

        internal Vector3 ReleaseVelocity(Vector3 inherited)
        {
            float airflow = Mathf.Max(0f, Vector3.Dot(inherited, transform.forward));
            return inherited + transform.TransformDirection(face) * Mathf.Min(airflow * .039f, 6.5f);
        }

        private void FixedUpdate()
        {
            if (body == null)
            {
                body = GetComponent<Rigidbody>();
                if (body == null) return;
                body.drag = .045f;
                body.angularDrag = .17f;
                if (!GameManager.IsHeadless) FoldReleasedSkin();
            }
            if (body.isKinematic || body.IsSleeping()) return;

            Vector3 faceWorld = transform.TransformDirection(face);
            Vector3 pressurePoint = body.worldCenterOfMass - transform.forward * 1.35f;
            float across = Vector3.Dot(body.GetPointVelocity(pressurePoint), faceWorld);
            float deceleration = Mathf.Clamp(across * Mathf.Abs(across) * .0022f, -24f, 24f);
            body.AddForceAtPosition(-faceWorld * (deceleration * body.mass), pressurePoint, ForceMode.Force);
        }

        // The surviving pressure wall has its own mesh. Fold just the released cover
        // and its ribs about a common transverse crease, including both LODs.
        private void FoldReleasedSkin()
        {
            MegaplaneHitbox plate = GetComponentInChildren<MegaplaneHitbox>();
            if (plate == null || !plate.TryGetComponent(out MeshFilter outer) || outer.sharedMesh == null) return;
            Vector3 axis = Vector3.Cross(Vector3.forward, face).normalized;
            Vector3 hinge = transform.InverseTransformPoint(outer.transform.TransformPoint(outer.sharedMesh.bounds.center));
            hinge.z -= outer.sharedMesh.bounds.size.z * .16f;
            var rotation = Quaternion.AngleAxis(-32f, axis);
            foreach (MeshFilter filter in outer.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh source = filter.sharedMesh;
                if (source == null || !source.isReadable) continue;
                Matrix4x4 toPart = transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                Matrix4x4 toMesh = toPart.inverse;
                Vector3[] points = source.vertices;
                Vector3[] normals = source.normals;
                Vector4[] tangents = source.tangents;
                bool folded = false;
                for (int i = 0; i < points.Length; i++)
                {
                    Vector3 p = toPart.MultiplyPoint3x4(points[i]);
                    if (p.z >= hinge.z) continue;
                    points[i] = toMesh.MultiplyPoint3x4(hinge + rotation * (p - hinge));
                    if (normals.Length == points.Length)
                        normals[i] = toMesh.MultiplyVector(rotation * toPart.MultiplyVector(normals[i])).normalized;
                    if (tangents.Length == points.Length)
                    {
                        Vector3 t = toMesh.MultiplyVector(rotation * toPart.MultiplyVector(tangents[i])).normalized;
                        tangents[i] = new Vector4(t.x, t.y, t.z, tangents[i].w);
                    }
                    folded = true;
                }
                if (!folded) continue;
                Mesh bent = Instantiate(source);
                bent.vertices = points;
                if (normals.Length == points.Length) bent.normals = normals;
                if (tangents.Length == points.Length) bent.tangents = tangents;
                bent.RecalculateBounds();
                filter.sharedMesh = bent;
                foldedMeshes.Add(bent);
            }
        }

        private void OnDestroy()
        {
            if (part != null) part.onPartDetached -= OnDetach;
            foreach (Mesh mesh in foldedMeshes) Destroy(mesh);
        }
    }
}
