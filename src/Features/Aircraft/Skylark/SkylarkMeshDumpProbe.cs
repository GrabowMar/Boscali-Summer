#if !PUBLIC_RELEASE
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace BoscaliSummer.Features.Skylark
{
    // Sim hook: writes every visible renderer of a spawned Skylark to one OBJ in the aircraft's frame (Unity axes, metres), one
    // object per renderer named "<renderer>|<material>|<hierarchy path>", so the refit airframe can be inspected in Blender.
    public static class SkylarkMeshDumpProbe
    {
        public static object Dump(Dictionary<string, object> args)
        {
            Aircraft aircraft = args != null && args.TryGetValue("idUnit", out object unit) ? unit as Aircraft : null;
            string path = args != null && args.TryGetValue("path", out object p) ? p as string : null;
            if (aircraft == null || string.IsNullOrEmpty(path)) return new { ok = false };
            if (args.TryGetValue("gun", out object gun) && System.Convert.ToBoolean(gun) && aircraft.weaponStations.Count > 0)
                aircraft.weaponManager.SetActiveStation(0);
            if (args.TryGetValue("write", out object write) && !System.Convert.ToBoolean(write)) return new { ok = true };
            Transform root = aircraft.transform;
            var obj = new StringBuilder();
            int vertexBase = 1, objects = 0;
            // The game unparents an aircraft's parts at spawn, so gather the renderers of every part this aircraft owns.
            var renderers = new HashSet<Renderer>();
            foreach (UnitPart part in Object.FindObjectsOfType<UnitPart>())
                if (part.parentUnit == aircraft) renderers.UnionWith(part.GetComponentsInChildren<Renderer>(false));
            if (aircraft.cockpit != null) renderers.UnionWith(aircraft.cockpit.GetComponentsInChildren<Renderer>(false));
            foreach (Renderer renderer in renderers)
            {
                if (!renderer.enabled || renderer.GetComponentInParent<Camera>() != null) continue;
                Mesh mesh = null;
                bool baked = false;
                if (renderer is SkinnedMeshRenderer skinned) { mesh = new Mesh(); skinned.BakeMesh(mesh, true); baked = true; }
                else if (renderer.TryGetComponent(out MeshFilter filter)) mesh = filter.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                Matrix4x4 toRoot = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                if (baked) toRoot = root.worldToLocalMatrix * Matrix4x4.TRS(renderer.transform.position, renderer.transform.rotation, Vector3.one);
                string material = renderer.sharedMaterial != null ? renderer.sharedMaterial.name : "none";
                obj.Append("o ").Append(renderer.name).Append('|').Append(material).Append('|').Append(PathOf(renderer.transform, root)).Append('\n');
                Vector3[] vertices = mesh.vertices;
                foreach (Vector3 v in vertices)
                {
                    Vector3 w = toRoot.MultiplyPoint3x4(v);
                    obj.Append("v ").Append(F(w.x)).Append(' ').Append(F(w.y)).Append(' ').Append(F(w.z)).Append('\n');
                }
                // Every vertex gets a uv (zero when the mesh has none), so face indices serve both v and vt.
                Vector2[] uv = mesh.uv;
                for (int i = 0; i < vertices.Length; i++)
                {
                    Vector2 t = uv.Length == vertices.Length ? uv[i] : Vector2.zero;
                    obj.Append("vt ").Append(F(t.x)).Append(' ').Append(F(t.y)).Append('\n');
                }
                int[] triangles = mesh.triangles;
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    obj.Append('f');
                    for (int k = 0; k < 3; k++) obj.Append(' ').Append(vertexBase + triangles[i + k]).Append('/').Append(vertexBase + triangles[i + k]);
                    obj.Append('\n');
                }
                vertexBase += vertices.Length;
                objects++;
                if (baked) Object.Destroy(mesh);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, obj.ToString());
            return new { ok = true, path, objects, vertices = vertexBase - 1, levers = Levers(aircraft) };
        }

        // Each stick/throttle mesh: name, vertex count, local bounds and its axes in the aircraft frame (for grip tuning).
        private static object Levers(Aircraft aircraft)
        {
            var list = new List<object>();
            Transform root = aircraft.transform, pit = aircraft.cockpit != null ? aircraft.cockpit.transform : root;
            foreach (Transform lever in new[] { SkylarkTemplate.Node(pit, "SkylarkStickMotion"), SkylarkTemplate.Node(pit, "SkylarkThrottleMotion") })
                if (lever != null)
                    foreach (MeshFilter filter in lever.GetComponentsInChildren<MeshFilter>(true))
                    {
                        Mesh mesh = filter.sharedMesh;
                        if (mesh == null) continue;
                        Transform t = filter.transform;
                        list.Add(new { lever = lever.name, filter.name, mesh = mesh.name, mesh.vertexCount,
                            min = V(mesh.bounds.min), max = V(mesh.bounds.max), scale = V(t.lossyScale),
                            right = V(root.InverseTransformDirection(t.right)), up = V(root.InverseTransformDirection(t.up)),
                            forward = V(root.InverseTransformDirection(t.forward)), at = V(root.InverseTransformPoint(t.position)) });
                    }
            return list;
        }

        private static float[] V(Vector3 v) => new[] { v.x, v.y, v.z };

        // Aims the cockpit camera: pan (yaw, degrees right), tilt (pitch, degrees down) and fov, for close-ups of the pit.
        public static object Look(Dictionary<string, object> args)
        {
            CameraStateManager camera = CameraStateManager.i;
            if (camera == null || args == null) return new { ok = false };
            object state = camera.cockpitState;
            foreach (string key in new[] { "panView", "tiltView" })
                if (args.TryGetValue(key == "panView" ? "pan" : "tilt", out object value))
                    HarmonyLib.AccessTools.Field(state.GetType(), key).SetValue(state, System.Convert.ToSingle(value, CultureInfo.InvariantCulture));
            if (args.TryGetValue("fov", out object fov))
            {
                float f = System.Convert.ToSingle(fov, CultureInfo.InvariantCulture);
                camera.SetDesiredFoV(f, f);
            }
            if (args.TryGetValue("near", out object near)) camera.mainCamera.nearClipPlane = System.Convert.ToSingle(near, CultureInfo.InvariantCulture);
            // The eye in the followed unit's frame (the Dump frame), as of the last rendered frame.
            Unit unit = camera.followingUnit;
            return new { ok = true, eye = unit != null ? V(unit.transform.InverseTransformPoint(camera.mainCamera.transform.position)) : null,
                near = new[] { camera.mainCamera.nearClipPlane, camera.cockpitCamRender.nearClipPlane, camera.cockpitCamRender.farClipPlane } };
        }

        private static string F(float value) => value.ToString("0.#####", CultureInfo.InvariantCulture);

        private static string PathOf(Transform t, Transform root)
        {
            var parts = new List<string>();
            for (; t != null && t != root; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }
    }
}
#endif
