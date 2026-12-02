using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
    /// <summary>
    /// Installs basegame <c>Shader Graphs/glass</c> exterior glazing and flipped-normal
    /// <c>Shader Graphs/canopy_int5</c> interior canopy glass cloned from the Darkreach donor.
    /// </summary>
    internal static class MegaplaneGlazing
    {
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int GrimeId = Shader.PropertyToID("_Grime_Intensity");
        private static readonly int ScratchesId = Shader.PropertyToID("_Scratches_Intensity");
        private static readonly int CrackedId = Shader.PropertyToID("_Cracked_Amount");

        internal static void Install(Aircraft aircraft, GameObject donorPrefab, Dictionary<string, Transform> nodes)
        {
            if (aircraft == null || donorPrefab == null || nodes == null) return;

            FindDonorShaders(donorPrefab, out Material donorExt, out Material donorInt);
            if (donorExt == null) return;

            var extGlass = new Material(donorExt)
            {
                name = "GrozaGlass_Ext",
                hideFlags = HideFlags.HideAndDontSave
            };

            if (nodes.TryGetValue("Glass_Canopy", out Transform canopy) && canopy != null &&
                canopy.TryGetComponent(out MeshRenderer canopyRenderer))
            {
                Material[] mats = canopyRenderer.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = extGlass;
                canopyRenderer.sharedMaterials = mats;
                aircraft.exteriorRenderers = new Renderer[] { canopyRenderer };

                Renderer interior = null;
                if (donorInt != null && canopy.TryGetComponent(out MeshFilter canopyFilter) && canopyFilter.sharedMesh != null)
                {
                    interior = CreateInteriorCanopy(canopy, canopyFilter.sharedMesh, donorInt);
                    if (interior != null)
                    {
                        var cockpit = new List<Renderer>(aircraft.cockpitRenderers ?? Array.Empty<Renderer>()) { interior };
                        aircraft.cockpitRenderers = cockpit.ToArray();
                    }
                }

                if (!GameManager.IsHeadless)
                {
                    MeshRenderer hullNear = null;
                    if (nodes.TryGetValue("Fuselage_Cockpit", out Transform hull) && hull != null)
                        hull.TryGetComponent(out hullNear);
                    MegaplaneCockpitViewSync.Attach(canopy.gameObject, aircraft, canopyRenderer, interior, hullNear);
                }
            }

            // Apply exterior glass to fuselage cabin portholes & hatch windows.
            foreach (KeyValuePair<string, Transform> pair in nodes)
            {
                if (!pair.Key.StartsWith("Detail_CrewAccess_", StringComparison.Ordinal) || pair.Value == null) continue;
                if (!pair.Value.TryGetComponent(out MeshRenderer accRenderer)) continue;
                Material[] accMats = accRenderer.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < accMats.Length; i++)
                {
                    if (accMats[i] != null && accMats[i].name.StartsWith("BS_Megaplane_Window", StringComparison.Ordinal))
                    {
                        accMats[i] = extGlass;
                        changed = true;
                    }
                }
                if (changed) accRenderer.sharedMaterials = accMats;
            }
        }

        private static Renderer CreateInteriorCanopy(Transform canopy, Mesh extMesh, Material donorInt)
        {
            var intMat = new Material(donorInt)
            {
                name = "GrozaCanopy_Int",
                hideFlags = HideFlags.HideAndDontSave
            };
            if (intMat.HasProperty(SmoothnessId)) intMat.SetFloat(SmoothnessId, 0.92f);
            if (intMat.HasProperty(GrimeId)) intMat.SetFloat(GrimeId, 0.08f);
            if (intMat.HasProperty(ScratchesId)) intMat.SetFloat(ScratchesId, 0.06f);
            if (intMat.HasProperty(CrackedId)) intMat.SetFloat(CrackedId, 0f);

            Mesh intMesh = BuildInvertedMesh(extMesh);
            var go = new GameObject("GrozaCanopy_Int") { layer = canopy.gameObject.layer };
            go.transform.SetParent(canopy, false);
            go.AddComponent<MeshFilter>().sharedMesh = intMesh;
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = intMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.enabled = false;
            return r;
        }

        private static Mesh BuildInvertedMesh(Mesh src)
        {
            Vector3[] verts = src.vertices;
            Vector3[] normals = src.normals;
            var shifted = new Vector3[verts.Length];
            var flippedNormals = new Vector3[normals.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 n = i < normals.Length && normals[i].sqrMagnitude > 1e-6f ? normals[i].normalized : Vector3.up;
                shifted[i] = verts[i] - n * 0.008f;
                if (i < flippedNormals.Length) flippedNormals[i] = -n;
            }

            var mesh = new Mesh
            {
                name = src.name + "_Int",
                indexFormat = src.indexFormat,
                vertices = shifted,
                normals = flippedNormals,
                uv = src.uv,
                subMeshCount = src.subMeshCount
            };
            for (int s = 0; s < src.subMeshCount; s++)
            {
                int[] tris = src.GetTriangles(s);
                for (int i = 0; i < tris.Length; i += 3)
                {
                    int tmp = tris[i + 1];
                    tris[i + 1] = tris[i + 2];
                    tris[i + 2] = tmp;
                }
                mesh.SetTriangles(tris, s, false);
            }
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void FindDonorShaders(GameObject donorPrefab, out Material extMat, out Material intMat)
        {
            extMat = null;
            intMat = null;
            foreach (Renderer r in donorPrefab.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null) continue;
                    string sname = m.shader.name;
                    if (extMat == null && sname == "Shader Graphs/glass") extMat = m;
                    else if (intMat == null && sname == "Shader Graphs/canopy_int5") intMat = m;
                    if (extMat != null && intMat != null) return;
                }
            }
        }
    }

    [DefaultExecutionOrder(1000)]
    internal sealed class MegaplaneCockpitViewSync : MonoBehaviour
    {
        private const float CockpitNearClip = .2f;
        [SerializeField] private Aircraft aircraft;
        [SerializeField] private Renderer extCanopy;
        [SerializeField] private Renderer intCanopy;
        [SerializeField] private Renderer hullNear;
        private bool synced;
        private bool lastInCockpit;

        internal static void Attach(GameObject host, Aircraft aircraft, Renderer extCanopy, Renderer intCanopy, Renderer hullNear)
        {
            if (host == null) return;
            var sync = host.AddComponent<MegaplaneCockpitViewSync>();
            sync.aircraft = aircraft;
            sync.extCanopy = extCanopy;
            sync.intCanopy = intCanopy;
            sync.hullNear = hullNear;
        }

        private void LateUpdate()
        {
            if (aircraft == null) return;
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            bool inCockpit = cam != null && CameraStateManager.cameraMode == CameraMode.cockpit && cam.followingUnit == aircraft;
            bool showExt = !inCockpit && (hullNear == null || hullNear.enabled);
            if (extCanopy != null && extCanopy.enabled != showExt) extCanopy.enabled = showExt;
            if (intCanopy != null && intCanopy.enabled != inCockpit) intCanopy.enabled = inCockpit;
            if (inCockpit && cam.mainCamera != null && cam.mainCamera.nearClipPlane > CockpitNearClip)
                cam.mainCamera.nearClipPlane = CockpitNearClip;

            if (synced && inCockpit == lastInCockpit) return;
            synced = true;
            lastInCockpit = inCockpit;

            if (aircraft.cockpitRenderers != null)
            {
                for (int i = 0; i < aircraft.cockpitRenderers.Length; i++)
                {
                    Renderer r = aircraft.cockpitRenderers[i];
                    if (r != null && r.enabled != inCockpit) r.enabled = inCockpit;
                }
            }
            if (aircraft.exteriorRenderers != null)
            {
                for (int i = 0; i < aircraft.exteriorRenderers.Length; i++)
                {
                    Renderer r = aircraft.exteriorRenderers[i];
                    if (r == null) continue;
                    bool visible = r == extCanopy ? showExt : !inCockpit;
                    if (r.enabled != visible) r.enabled = visible;
                }
            }
            if (inCockpit)
            {
                if (cam.cockpitCamRender != null && !cam.cockpitCamRender.enabled) cam.cockpitCamRender.enabled = true;
                if (aircraft.pilots != null)
                {
                    for (int i = 0; i < aircraft.pilots.Length; i++)
                    {
                        Pilot p = aircraft.pilots[i];
                        if (p != null) p.TogglePilotVisibility(false);
                    }
                }
            }
        }
    }
}
