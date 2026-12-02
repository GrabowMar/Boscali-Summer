using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Nightjar
{
    internal static class NightjarVisuals
    {
        private const string Resource = "BoscaliSummer.Nightjar.Mesh";

        // The native skin and its LODs are hidden individually. The donor still
        // owns the animated undercarriage, bay doors, crew station and engine FX.
        private static bool KeepNative(Renderer renderer, HashSet<Renderer> cockpit)
        {
            if (!(renderer is MeshRenderer) || cockpit.Contains(renderer)) return true;
            string name = renderer.name;
            return name == "ladder" || name == "chocks" || name == "EjectionSeat" ||
                name == "joystick" || name == "throttle" || name == "tacScreen" ||
                name == "warningLights" || name == "gunMuzzle" ||
                name.StartsWith("wheel_", StringComparison.Ordinal) ||
                name.StartsWith("gear_", StringComparison.Ordinal) ||
                name.StartsWith("gearDoor_", StringComparison.Ordinal) ||
                name.StartsWith("gearLight_", StringComparison.Ordinal) ||
                name.StartsWith("sideBayDoor_", StringComparison.Ordinal) ||
                name.StartsWith("weaponDoor_", StringComparison.Ordinal) ||
                name.StartsWith("flareDoor_", StringComparison.Ordinal) ||
                name.StartsWith("pylon_", StringComparison.Ordinal) ||
                name.StartsWith("thrustTransform_", StringComparison.Ordinal) ||
                name.StartsWith("afterburner_glow_", StringComparison.Ordinal);
        }

        internal static void Release(GameObject prefab)
        {
            if (prefab != null && prefab.TryGetComponent(out NightjarVisualAssets assets)) assets.Release();
        }

        internal static Bounds Install(Aircraft aircraft)
        {
            Transform root = aircraft.transform;
            var nodes = root.GetComponentsInChildren<Transform>(true)
                .GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
            nodes["Root"] = root;
            var cockpit = new HashSet<Renderer>(aircraft.cockpitRenderers);
            var exteriorView = new List<Renderer>(aircraft.exteriorRenderers.Where(r => r != null && KeepNative(r, cockpit)));
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                if (!KeepNative(renderer, cockpit))
                {
                    renderer.forceRenderingOff = true;
                    // Removing the cloned filter mesh also survives native LOD toggles and Mirage prefab copies.
                    if (renderer.TryGetComponent(out MeshFilter filter))
                    {
                        renderer.TryGetComponent(out MeshCollider collider);
                        Mesh collisionShape = collider != null ? collider.sharedMesh : null;
                        filter.sharedMesh = null;
                        if (collider != null && collider.sharedMesh != collisionShape) collider.sharedMesh = collisionShape;
                    }
                }

            Transform booster = Child("NightjarBooster", root);
            nodes.Add(booster.name, booster);

            InstallControlPivots(root, nodes);
            NightjarMovingVisuals.Install(aircraft);
            Bounds cleanBounds = default;
            var near = new List<Renderer>();
            var far = new List<Renderer>();
            var assets = root.gameObject.AddComponent<NightjarVisualAssets>();
            var meshes = new List<Mesh>();
            using Stream bytes = typeof(NightjarVisuals).Assembly.GetManifestResourceStream(Resource);
            if (bytes == null) throw new InvalidDataException("Missing Nightjar flight mesh.");
            using var reader = new BinaryReader(new GZipStream(bytes, CompressionMode.Decompress));
            if (reader.ReadUInt32() != 0x34524A4E) throw new InvalidDataException("Unknown Nightjar mesh format.");
            int outletCount = reader.ReadInt32();
            for (int i = 0; i < outletCount; i++)
            {
                string name = reader.ReadString();
                Transform exit = Child(name, name.StartsWith("Nozzle_", StringComparison.Ordinal) ? booster : root);
                exit.localPosition = ReadVector(reader);
                exit.localScale = ReadVector(reader);
                nodes.Add(name, exit);
            }
            AlignJetEffects(aircraft, nodes);
            int materialCount = reader.ReadInt32();
            var materials = new Material[materialCount];
            Texture2D coating = NightjarCoating.Load();
            assets.Bind(meshes, materials, coating);
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) throw new InvalidOperationException("No lit shader available for Nightjar.");
            for (int i = 0; i < materials.Length; i++)
            {
                string materialName = reader.ReadString();
                var material = new Material(shader) { name = "Nightjar " + materialName };
                materials[i] = material;
                Color tint = new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()).gamma;
                material.color = tint;
                material.SetFloat("_Metallic", reader.ReadSingle());
                float smoothness = 1f - reader.ReadSingle();
                material.SetFloat(material.HasProperty("_Smoothness") ? "_Smoothness" : "_Glossiness", smoothness);
                NightjarCoating.Apply(material, materialName, coating, smoothness);
            }

            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                string parent = reader.ReadString();
                bool detail = reader.ReadBoolean();
                Material material = materials[reader.ReadByte()];
                int vertexCount = reader.ReadInt32(), indexCount = reader.ReadInt32();
                var vertices = new Vector3[vertexCount];
                var normals = new Vector3[vertexCount];
                var coordinates = new Vector2[vertexCount];
                for (int v = 0; v < vertexCount; v++)
                {
                    vertices[v] = ReadVector(reader);
                    coordinates[v] = NightjarCoating.Project(vertices[v]);
                    normals[v] = ReadVector(reader);
                }
                var indices = new int[indexCount];
                for (int j = 0; j < indices.Length; j++) indices[j] = reader.ReadInt32();
                var mesh = new Mesh { name = "Nightjar " + parent, vertices = vertices, normals = normals, uv = coordinates, triangles = indices };
                meshes.Add(mesh);
                mesh.RecalculateBounds();
                // Vertices arrive in aircraft space. Reparent preserving this rest
                // pose so hinges, damage detachments and the seat hood carry them.
                Transform fitting = Child("Nightjar " + parent + " " + material.name, root);
                fitting.SetParent(nodes[parent], true);
                fitting.gameObject.layer = nodes[parent].gameObject.layer;
                fitting.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer renderer = fitting.gameObject.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                if (parent == booster.name) continue;
                if (near.Count == 0) cleanBounds = mesh.bounds;
                else cleanBounds.Encapsulate(mesh.bounds);
                near.Add(renderer);
                if (!detail) far.Add(renderer);
                if (parent == "cockpit" || parent == "canopyHinge") exteriorView.Add(renderer);
            }
            aircraft.exteriorRenderers = exteriorView.ToArray();
            booster.gameObject.SetActive(false);

            // Keep the native LODGroups for working details. The separately
            // controlled Nightjar LODGroup drops fine markings and engine bands.
            LODGroup lod = Child("Nightjar exterior LOD", root).gameObject.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(.065f, near.ToArray()), new LOD(.00065f, far.ToArray()) });
            lod.localReferencePoint = cleanBounds.center;
            lod.size = cleanBounds.size.z;
            return cleanBounds;
        }

        private static void InstallControlPivots(Transform root, Dictionary<string, Transform> nodes)
        {
            ControlSurface[] controls = root.GetComponentsInChildren<ControlSurface>(true);
            foreach (var side in new[] { ("L", -1f), ("R", 1f) })
            {
                float sign = side.Item2;
                Vector3 wingAxis = new Vector3(1f, 0f, sign * -.11f);
                Follow("flap_upper_" + side.Item1 + "_visible", new Vector3(sign * 2.777f, .106f, -7.465f), wingAxis, 18f);
                Follow("aileron_" + side.Item1 + "_visible", new Vector3(sign * 4.152f, .106f, -7.617f), wingAxis, 20f);
                Follow("elevator_" + side.Item1 + "_visible", new Vector3(sign * 2.003f, .12f, -7.23f), new Vector3(sign * .048f, 1f, -.47f), 18f);
            }

            void Follow(string name, Vector3 position, Vector3 axis, float limit)
            {
                Transform source = nodes[name];
                AeroPart island = source.GetComponentInParent<AeroPart>(true);
                ControlSurface control = controls.FirstOrDefault(c => c.attachedSurface == island);
                if (control == null) throw new InvalidDataException("Missing Ifrit control surface for " + name);
                // The inboard surface is one solid elevon. The donor's upper split leaf
                // opens independently at zero throttle, even when the lift hinge is neutral.
                control.GetJobTransforms(out Transform lift, out _, out _);
                Transform pivot = Child("Nightjar hinge " + name, island.transform);
                pivot.SetPositionAndRotation(root.TransformPoint(position), root.rotation);
                if (Vector3.Dot(root.TransformDirection(axis), lift.right) < 0f) axis = -axis;
                pivot.gameObject.AddComponent<NightjarControlSurface>().Bind(lift, axis.normalized, limit);
                nodes[name] = pivot;
            }
        }

        private static void AlignJetEffects(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            foreach (JetNozzle nozzle in aircraft.GetComponentsInChildren<JetNozzle>(true))
            {
                Transform thrust = nozzle.thrustTransform;
                if (thrust == null || nozzle.afterburners == null) continue;
                string side = aircraft.transform.InverseTransformPoint(thrust.position).x < 0f ? "L" : "R";
                Vector3 outlet = nodes["JetExit_" + side].position;
                Vector3 displacement = outlet - thrust.position;
                foreach (JetNozzle.Afterburner stage in nozzle.afterburners)
                {
                    if (stage == null || stage.flameRenderer == null ||
                        !stage.flameRenderer.TryGetComponent(out MeshFilter filter)) continue;
                    // The force application lives on the donor transform. Give the flame its
                    // own renderer there, displaced to the authored exit; leave the force alone.
                    MeshRenderer original = stage.flameRenderer as MeshRenderer;
                    if (original == null) continue;
                    Transform pivot = Child("Nightjar jet flame", original.transform);
                    pivot.position += displacement;
                    pivot.gameObject.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                    MeshRenderer flame = pivot.gameObject.AddComponent<MeshRenderer>();
                    flame.sharedMaterials = original.sharedMaterials;
                    flame.shadowCastingMode = original.shadowCastingMode;
                    flame.receiveShadows = original.receiveShadows;
                    flame.enabled = original.enabled;
                    original.forceRenderingOff = true;
                    stage.flameRenderer = flame;
                    if (stage.nozzleGlowRenderer != null && stage.nozzleGlowRenderer.transform != thrust)
                        stage.nozzleGlowRenderer.transform.position += displacement;
                }
                if (nozzle.heatHaze.system != null && nozzle.heatHaze.system.transform != thrust)
                    nozzle.heatHaze.system.transform.position += displacement;
            }
        }
        private static Transform Child(string name, Transform parent)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            obj.layer = parent.gameObject.layer;
            return obj.transform;
        }

        private static Vector3 ReadVector(BinaryReader reader) =>
            new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    // Only the inactive template owns the generated assets. Unity clones do
    // not serialize these private fields and can be destroyed independently.
    internal sealed class NightjarVisualAssets : MonoBehaviour
    {
        private List<Mesh> meshes;
        private Material[] materials;
        private Texture2D coating;
        internal void Bind(List<Mesh> meshList, Material[] materialList, Texture2D coatingTexture)
        {
            meshes = meshList;
            materials = materialList;
            coating = coatingTexture;
        }

        internal void Release()
        {
            if (meshes != null)
                foreach (Mesh mesh in meshes) if (mesh != null) Object.Destroy(mesh);
            if (materials != null)
                foreach (Material material in materials) if (material != null) Object.Destroy(material);
            if (coating != null) Object.Destroy(coating);
            coating = null;
            meshes = null;
            materials = null;
        }
    }
}





