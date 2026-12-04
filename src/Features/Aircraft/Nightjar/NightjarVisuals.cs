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

        // The native skin and its LODs are hidden individually. Keep the donor's
        // pilots, unaffected undercarriage detail and effects.
        private static bool KeepNative(Renderer renderer, HashSet<Renderer> cockpit)
        {
            if (!(renderer is MeshRenderer) || cockpit.Contains(renderer)) return true;
            string name = renderer.name;
            return name == "ladder" || name == "chocks" || name == "EjectionSeat" ||
                name == "joystick" || name == "throttle" || name == "tacScreen" ||
                name == "warningLights" || name == "gunMuzzle" ||
                name.StartsWith("gear_arm_", StringComparison.Ordinal) ||
                name.StartsWith("gear_", StringComparison.Ordinal) && name.EndsWith("_arm", StringComparison.Ordinal) ||
                name.StartsWith("gearLight_", StringComparison.Ordinal) ||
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
            Bounds cleanBounds = default;
            bool hasCleanBounds = false;
            var near = new List<Renderer>();
            var far = new List<Renderer>();
            var damage = new List<NightjarDamage.Panel>();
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
                Vector3 position = ReadVector(reader), scale = ReadVector(reader);
                if (name.StartsWith("NightjarHinge_", StringComparison.Ordinal))
                {
                    NightjarMechanism.Install(name, position, scale.x, root, nodes);
                    continue;
                }
                Transform exit = Child(name, name.StartsWith("Nozzle_", StringComparison.Ordinal) ? booster : root);
                exit.localPosition = position;
                exit.localScale = scale;
                nodes.Add(name, exit);
            }
            AlignJetEffects(aircraft, nodes);
            int materialCount = reader.ReadInt32();
            var materials = new Material[materialCount];
            var finPaintMaterials = new bool[materialCount];
            var heatAtlasMaterials = new bool[materialCount];
            Texture2D coating = NightjarCoating.Load(out bool exteriorAtlas, out bool bakedAlbedo);
            assets.Bind(meshes, materials, coating);
            bool useAtlasEffects = exteriorAtlas && !GameManager.IsHeadless;
            Texture2D coatingNormal = useAtlasEffects ? assets.LoadCoatingNormal() : null;
            Texture2D finNormal = useAtlasEffects ? assets.LoadFinNormal() : null;
            var normalMaterials = coatingNormal != null || finNormal != null ? new bool[materialCount] : null;
            Texture2D heatMask = useAtlasEffects ? assets.LoadHeatMask() : null;
            var heatMaterials = heatMask != null ? new bool[materialCount] : null;
            var heatedSurfaces = heatMask != null ? new List<Renderer>() : null;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) throw new InvalidOperationException("No lit shader available for Nightjar.");
            for (int i = 0; i < materials.Length; i++)
            {
                string materialName = reader.ReadString();
                bool finPaint = materialName == NightjarCoating.FinPaintMaterial;
                finPaintMaterials[i] = finPaint;
                var material = new Material(shader) { name = "Nightjar " + materialName };
                materials[i] = material;
                bool coated = NightjarCoating.UsesCoating(materialName);
                bool heated = NightjarCoating.UsesHeat(materialName);
                heatAtlasMaterials[i] = heated;
                float coatingScale = bakedAlbedo && coated ? 1f / NightjarCoating.BakedBaseReflectance : 1f;
                Color tint = new Color(reader.ReadSingle() * coatingScale, reader.ReadSingle() * coatingScale,
                    reader.ReadSingle() * coatingScale).gamma;
                material.color = tint;
                material.SetFloat("_Metallic", reader.ReadSingle());
                float smoothness = 1f - reader.ReadSingle();
                material.SetFloat(material.HasProperty("_Smoothness") ? "_Smoothness" : "_Glossiness", smoothness);
                if (finPaint || coated)
                    NightjarCoating.Apply(material, finPaint ? assets.GetFinPaint() : coating, smoothness);
                if (materialName == "Formation strip" && !GameManager.IsHeadless)
                {
                    material.EnableKeyword("_EMISSION");
                    material.SetColor("_EmissionColor", new Color(.14f, .44f, .42f));
                }
                else if (materialName is "Nav red" or "Nav green" or "Taxi lamp" && !GameManager.IsHeadless)
                {
                    material.EnableKeyword("_EMISSION");
                    material.SetColor("_EmissionColor", tint * 1.4f);
                }
                if (normalMaterials != null)
                    normalMaterials[i] = finPaint
                        ? NightjarCoating.ApplyFinNormal(material, finNormal)
                        : NightjarCoating.ApplyNormal(material, materialName, coatingNormal);
                // The game build strips the URP Lit variant with _EMISSION + _NORMALMAP + albedo-alpha smoothness:
                // that material draws depth but no colour, so normal-mapped skin gets no heat glow.
                if (heated && heatMaterials != null && !(normalMaterials != null && normalMaterials[i]))
                    heatMaterials[i] = NightjarHeat.ApplyMask(material, heatMask);
            }

            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                bool damaged = NightjarDamage.Decode(reader.ReadString(), out string parent, out string condition);
                bool detail = reader.ReadBoolean();
                int materialIndex = reader.ReadByte();
                Material material = materials[materialIndex];
                bool finPaint = finPaintMaterials[materialIndex];
                bool heatedAtlas = heatAtlasMaterials[materialIndex];
                int vertexCount = reader.ReadInt32(), indexCount = reader.ReadInt32();
                var vertices = new Vector3[vertexCount];
                var normals = new Vector3[vertexCount];
                var coordinates = new Vector2[vertexCount];
                for (int v = 0; v < vertexCount; v++)
                {
                    vertices[v] = ReadVector(reader);
                    coordinates[v] = NightjarCoating.Project(vertices[v], finPaint, exteriorAtlas && heatedAtlas);
                    normals[v] = ReadVector(reader);
                }
                var indices = new int[indexCount];
                for (int j = 0; j < indices.Length; j++) indices[j] = reader.ReadInt32();
                var mesh = new Mesh { name = "Nightjar " + parent, vertices = vertices, normals = normals, uv = coordinates, triangles = indices };
                meshes.Add(mesh);
                mesh.RecalculateBounds();
                if (normalMaterials != null && normalMaterials[materialIndex]) mesh.RecalculateTangents();
                // Vertices arrive in aircraft space. Reparent preserving this rest
                // pose so hinges, damage detachments and the seat hood carry them.
                Transform fitting = Child((damaged ? "Nightjar damage " : "Nightjar ") + parent + " " + material.name, root);
                fitting.SetParent(nodes[parent], true);
                fitting.gameObject.layer = nodes[parent].gameObject.layer;
                fitting.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer renderer = fitting.gameObject.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                if (parent == booster.name) continue;
                if (!damaged && heatMaterials != null && heatMaterials[materialIndex]) heatedSurfaces.Add(renderer);
                if (damaged)
                {
                    fitting.gameObject.SetActive(false);
                    damage.Add(NightjarDamage.Prepare(renderer, nodes[parent], condition, nodes));
                    if (detail) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
                else if (!parent.StartsWith("wheel_", StringComparison.Ordinal) && !parent.StartsWith("gear_", StringComparison.Ordinal))
                {
                    if (hasCleanBounds) cleanBounds.Encapsulate(mesh.bounds);
                    else cleanBounds = mesh.bounds;
                    hasCleanBounds = true;
                }
                near.Add(renderer);
                if (!detail) far.Add(renderer);
                if (parent == "cockpit" || parent == "canopyHinge") exteriorView.Add(renderer);
            }
            NightjarMovingVisuals.Install(aircraft);
            aircraft.exteriorRenderers = exteriorView.ToArray();
            NightjarDamage.Install(aircraft, damage);
            if (heatedSurfaces != null && heatedSurfaces.Count > 0) NightjarHeat.Install(root.gameObject, heatedSurfaces.ToArray());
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
                Transform aperture = nodes["JetExit_" + side];
                Vector3 displacement = aperture.position - thrust.position;
                // The authored opening carries the new width and height in its scale.
                // Fit the stock emission that was seated in the original Nightjar slot.
                Vector3 fit = new Vector3(aperture.localScale.x / 1.155f, aperture.localScale.y / .218f, 1f);
                var replacements = new Dictionary<Renderer, MeshRenderer>();
                foreach (JetNozzle.Afterburner stage in nozzle.afterburners)
                {
                    if (stage == null) continue;
                    if (FitEmission(stage.flameRenderer, "Nightjar jet flame") is MeshRenderer flame)
                        stage.flameRenderer = flame;
                    if (FitEmission(stage.nozzleGlowRenderer, "Nightjar nozzle glow") is MeshRenderer glow)
                        stage.nozzleGlowRenderer = glow;
                    else if (stage.nozzleGlowRenderer != null && stage.nozzleGlowRenderer.transform != thrust)
                        stage.nozzleGlowRenderer.transform.position += displacement;
                }
                if (nozzle.heatHaze.system != null && nozzle.heatHaze.system.transform != thrust)
                    nozzle.heatHaze.system.transform.position += displacement;

                MeshRenderer FitEmission(Renderer source, string name)
                {
                    if (source is not MeshRenderer original || !original.TryGetComponent(out MeshFilter filter)) return null;
                    if (replacements.TryGetValue(original, out MeshRenderer cached)) return cached;
                    // Set the cross-section in aircraft coordinates and keep the emitter under
                    // the native nozzle so its motion and damage visibility still carry the art.
                    Transform frame = Child("Nightjar jet aperture", original.transform);
                    frame.SetPositionAndRotation(aperture.position, aircraft.transform.rotation);
                    Transform visual = Child(name, frame);
                    visual.SetPositionAndRotation(original.transform.position + displacement, original.transform.rotation);
                    frame.localScale = fit;
                    visual.gameObject.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                    MeshRenderer renderer = visual.gameObject.AddComponent<MeshRenderer>();
                    renderer.sharedMaterials = original.sharedMaterials;
                    renderer.shadowCastingMode = original.shadowCastingMode;
                    renderer.receiveShadows = original.receiveShadows;
                    renderer.enabled = original.enabled;
                    original.forceRenderingOff = true;
                    replacements.Add(original, renderer);
                    return renderer;
                }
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
        private Texture2D finPaint;
        private Texture2D finNormal;
        private Texture2D heatMask;
        private Texture2D coatingNormal;

        internal void Bind(List<Mesh> meshList, Material[] materialList, Texture2D coatingTexture)
        {
            meshes = meshList;
            materials = materialList;
            coating = coatingTexture;
        }

        internal Texture2D GetFinPaint()
        {
            if (finPaint == null) finPaint = NightjarCoating.LoadFinPaint();
            return finPaint;
        }

        internal Texture2D LoadFinNormal() => finNormal = NightjarCoating.LoadFinNormal(GetFinPaint());

        internal Texture2D LoadHeatMask() => heatMask = NightjarCoating.LoadHeatMask();

        internal Texture2D LoadCoatingNormal() => coatingNormal = NightjarCoating.LoadNormal(coating);

        internal void Release()
        {
            if (meshes != null)
                foreach (Mesh mesh in meshes) if (mesh != null) Object.Destroy(mesh);
            if (materials != null)
                foreach (Material material in materials) if (material != null) Object.Destroy(material);
            if (coating != null) Object.Destroy(coating);
            if (finPaint != null) Object.Destroy(finPaint);
            if (finNormal != null) Object.Destroy(finNormal);
            if (heatMask != null) Object.Destroy(heatMask);
            if (coatingNormal != null) Object.Destroy(coatingNormal);
            coating = null;
            finPaint = null;
            finNormal = null;
            heatMask = null;
            coatingNormal = null;
            meshes = null;
            materials = null;
        }
    }
}





