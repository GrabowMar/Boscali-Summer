using System.Collections.Generic;
using System.IO.Compression;
using System.IO;
using System;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Runtime;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal static class NightjarVisuals
{
    private const string Resource = "BoscaliSummer.Nightjar.Mesh";

    // The native skin and its LODs are hidden individually. Keep the donor's
    // pilots and effects. The authored undercarriage carries its own braces and lamps.
    private static bool KeepNative(Renderer renderer, HashSet<Renderer> cockpit)
    {
        if (!(renderer is MeshRenderer) || cockpit.Contains(renderer)) return true;
        string name = renderer.name;
        return name == "ladder" || name == "chocks" || name == "EjectionSeat" ||
            name == "joystick" || name == "throttle" || name == "tacScreen" ||
            name == "warningLights" || name == "gunMuzzle" ||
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
        var nodes = new Dictionary<string, Transform>();
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        nodes["Root"] = root;
        var cockpit = new HashSet<Renderer>(aircraft.cockpitRenderers);
        var exteriorView = new List<Renderer>(aircraft.exteriorRenderers.Length);
        for (int i = 0; i < aircraft.exteriorRenderers.Length; i++)
        {
            Renderer r = aircraft.exteriorRenderers[i];
            if (r != null && KeepNative(r, cockpit)) exteriorView.Add(r);
        }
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
        using Stream bytes = AssetStore.Open(Resource);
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
        var lamps = new string[materialCount];
        var litLamps = new Dictionary<string, Material>();
        var lenses = new Dictionary<string, (MeshRenderer Lens, Vector3 Center)>();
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
            else if (materialName is "Nav red" or "Nav green" or "Taxi lamp")
            {
                // The native NavLights record swaps this dark lens for the lit copy.
                var lit = new Material(material) { name = material.name + " lit" };
                lit.EnableKeyword("_EMISSION");
                lit.SetColor("_EmissionColor", tint * 1.4f);
                lamps[i] = materialName;
                litLamps[materialName] = lit;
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
            // Keep the outermost lens of each kind: the wingtip or the nose strut pod pair.
            if (!damaged && lamps[materialIndex] is string lamp &&
                (!lenses.TryGetValue(lamp, out var known) || Mathf.Abs(mesh.bounds.center.x) > Mathf.Abs(known.Center.x)))
                lenses[lamp] = (renderer, mesh.bounds.center);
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
        assets.Own(litLamps.Values);
        RefitLights(aircraft, lenses, litLamps);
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

    // The donor records still light the KR-67's wingtips and nose strut lamp, which float off this
    // airframe. Hand them the Nightjar lenses and move their glow objects onto those lenses.
    private static void RefitLights(Aircraft aircraft, Dictionary<string, (MeshRenderer Lens, Vector3 Center)> lenses,
        Dictionary<string, Material> lit)
    {
        NavLights manager = aircraft.GetComponentInChildren<NavLights>(true);
        if (manager == null) return;
        Transform root = aircraft.transform;
        foreach (NavLights.NavLight record in manager.navLights)
        {
            string lamp = record.renderer == null ? null : record.renderer.name switch
            {
                "navlight_L" => "Nav red",
                "navlight_R" => "Nav green",
                "gearLight_F" => "Taxi lamp",
                _ => null
            };
            if (lamp == null || !lenses.TryGetValue(lamp, out var fit)) continue;
            foreach (GameObject effect in record.objects)
            {
                if (effect == null) continue;
                effect.transform.SetParent(fit.Lens.transform, true);
                effect.transform.position = root.TransformPoint(fit.Center);
            }
            record.renderer = fit.Lens;
            record.litMaterial = lit[lamp];
            SkylarkLampMaterial cleanup = fit.Lens.gameObject.AddComponent<SkylarkLampMaterial>();
            cleanup.manager = manager;
            cleanup.lens = fit.Lens;
        }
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
            ControlSurface control = null;
            for (int i = 0; i < controls.Length; i++)
                if (controls[i].attachedSurface == island) { control = controls[i]; break; }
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
        // The Ifrit tilts thrustTransform and its petals for thrust vectoring. The Nightjar exits are fixed,
        // so the fitted flames hang above them and only the physics thrust keeps vectoring.
        var vectoring = new HashSet<Transform>();
        foreach (Turbojet engine in aircraft.GetComponentsInChildren<Turbojet>(true))
            if (engine.vectoringTransforms != null) vectoring.UnionWith(engine.vectoringTransforms);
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
            {
                Transform haze = nozzle.heatHaze.system.transform;
                haze.SetParent(Fixed(haze), true);
                haze.position += displacement;
            }

            Transform Fixed(Transform effect)
            {
                Transform mount = effect;
                for (Transform t = effect; t != null; t = t.parent)
                    if (vectoring.Contains(t)) mount = t.parent;
                return mount;
            }

            MeshRenderer FitEmission(Renderer source, string name)
            {
                if (source is not MeshRenderer original || !original.TryGetComponent(out MeshFilter filter)) return null;
                if (replacements.TryGetValue(original, out MeshRenderer cached)) return cached;
                // Set the cross-section in aircraft coordinates, then hang the emitter on the fixed
                // native nozzle so damage visibility still carries the art but vectoring does not.
                Transform frame = Child("Nightjar jet aperture", original.transform);
                frame.SetPositionAndRotation(aperture.position, aircraft.transform.rotation);
                Transform visual = Child(name, frame);
                visual.SetPositionAndRotation(original.transform.position + displacement, original.transform.rotation);
                frame.localScale = fit;
                frame.SetParent(Fixed(original.transform), true);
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
    private List<Material> extraMaterials;

    internal void Bind(List<Mesh> meshList, Material[] materialList, Texture2D coatingTexture)
    {
        meshes = meshList;
        materials = materialList;
        coating = coatingTexture;
    }

    internal void Own(IEnumerable<Material> extra) => extraMaterials = new List<Material>(extra);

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
        if (extraMaterials != null)
            foreach (Material material in extraMaterials) if (material != null) Object.Destroy(material);
        extraMaterials = null;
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

internal static class NightjarCoating
{
    internal const string FinPaintMaterial = "Flight fin paint";
    // The baked atlas replaces the old multiplicative coat with actual
    // albedo at the primary airframe paint's linear reflectance.
    internal const float BakedBaseReflectance = .032f;

    internal static Texture2D Load(out bool exteriorAtlas, out bool bakedAlbedo)
    {
        Texture2D texture = Load("Coating", "Nightjar satin coating", TextureWrapMode.Repeat);
        bakedAlbedo = (texture.width == 4096 && texture.height == 2048)
            || (texture.width == 2048 && texture.height == 1024);
        exteriorAtlas = bakedAlbedo || (texture.width == 1536 && texture.height == 768);
        if (exteriorAtlas) texture.wrapMode = TextureWrapMode.Clamp;
        return texture;
    }

    internal static Texture2D LoadFinPaint() => Load("FinPaint", "Nightjar fin paint", TextureWrapMode.Clamp);

    internal static Texture2D LoadFinNormal(Texture2D finPaint)
    {
        if (finPaint == null) return null;
        Texture2D texture = Load("FinNormal", "Nightjar fin normal", TextureWrapMode.Clamp, linear: true, required: false);
        if (texture == null || (texture.width == finPaint.width && texture.height == finPaint.height)) return texture;
        Object.Destroy(texture);
        return null;
    }

    internal static Texture2D LoadNormal(Texture2D coating)
    {
        Texture2D texture = Load("CoatingNormal", "Nightjar coating normal", TextureWrapMode.Clamp, linear: true, required: false);
        if (texture == null || (texture.width == coating.width && texture.height == coating.height)) return texture;
        Object.Destroy(texture);
        return null;
    }

    internal static Texture2D LoadHeatMask()
    {
        Texture2D texture = Load("HeatMask", "Nightjar heat mask", TextureWrapMode.Clamp, linear: true, required: false);
        if (texture == null || (texture.width == 768 && texture.height == 384)) return texture;
        Object.Destroy(texture);
        return null;
    }

    private static Texture2D Load(string resource, string name, TextureWrapMode wrapMode, bool linear = false, bool required = true)
    {
        using Stream bytes = AssetStore.Open("BoscaliSummer.Nightjar." + resource);
        if (bytes == null)
        {
            if (!required) return null;
            throw new InvalidDataException("Missing texture resource " + resource + ".");
        }
        using var png = new MemoryStream();
        bytes.CopyTo(png);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear)
        {
            name = name,
            wrapMode = wrapMode,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4,
        };
        if (texture.LoadImage(png.ToArray(), true)) return texture;
        Object.Destroy(texture);
        if (!required) return null;
        throw new InvalidDataException("Unreadable texture resource " + resource + ".");
    }

    internal static Vector2 Project(Vector3 point, bool finPaint, bool exteriorAtlas)
    {
        if (finPaint) return new Vector2((point.z + 10.6f) / 5.2f, point.y / 2.1f);
        if (exteriorAtlas) return new Vector2((point.z + 10.8f) / 21.6f, (point.x + 6.5f) / 13f);
        return new Vector2(.30f * point.x + .22f * point.y, .054f * point.x + .30f * point.z + .11f * point.y);
    }

    internal static bool UsesCoating(string name) => name is "Blue titanium" or "Graphite" or "Ceramic"
        or "Nozzle cheeks" or "Warm nozzle liner" or "Burnished ramp" or "Oxide ramp strips" or "Nozzle trailing edge";

    internal static bool UsesHeat(string name) => UsesCoating(name) || name == "Thermal RCC";

    internal static void Apply(Material material, Texture2D texture, float gloss)
    {
        material.mainTexture = texture;
        material.SetFloat("_SmoothnessTextureChannel", 1f);
        material.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
        if (material.HasProperty("_GlossMapScale")) material.SetFloat("_GlossMapScale", gloss);
    }

    internal static bool ApplyNormal(Material material, string name, Texture2D texture)
    {
        if (texture == null || name is not ("Blue titanium" or "Graphite" or "Ceramic") || !material.HasProperty("_BumpMap")) return false;
        material.SetTexture("_BumpMap", texture);
        if (material.HasProperty("_BumpScale")) material.SetFloat("_BumpScale", 1f);
        material.EnableKeyword("_NORMALMAP");
        return true;
    }

    internal static bool ApplyFinNormal(Material material, Texture2D texture)
    {
        if (texture == null || !material.HasProperty("_BumpMap")) return false;
        material.SetTexture("_BumpMap", texture);
        if (material.HasProperty("_BumpScale")) material.SetFloat("_BumpScale", 1f);
        material.EnableKeyword("_NORMALMAP");
        return true;
    }
}

internal static class NightjarJetMesh
{
    private const float Length = 3.9f;
    private const float ExitBand = .75f;

    // The lower atlas is the side view of the gas sheet. The upper band is the glowing
    // aperture seen looking directly up the nozzle. Both dissolve to transparent at the edge.
    internal static Texture2D Texture()
    {
        const int width = 256, height = 128;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
        {
            name = "Apogee exhaust emission",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear
        };
        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float u = (x + .5f) / width, v = (y + .5f) / height;
                pixels[y * width + x] = v < ExitBand
                    ? Shear(u, 2f * v / ExitBand - 1f)
                    : Aperture(2f * u - 1f, 2f * (v - ExitBand) / (1f - ExitBand) - 1f);
            }
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        return texture;
    }

    private static Color Shear(float along, float across)
    {
        float noise = Mathf.PerlinNoise(along * 5.2f + 2.73f, across * 1.65f + 7.1f);
        float centre = Mathf.Sin(7.8f * along) * .06f * along;
        float lateral = Mathf.Abs(across - centre);
        float edge = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.25f, .99f, lateral));
        float hot = Mathf.Exp(-lateral * lateral * 47f) * Mathf.Pow(1f - along, 2.4f);
        float gate = Mathf.Exp(-along * 13f);
        var gas = Color.Lerp(new Color(.29f, .64f, 1f), new Color(.48f, .35f, .97f), along * .75f + .2f);
        gas = Color.Lerp(gas, new Color(.76f, .91f, 1f), gate * .62f);
        gas = Color.Lerp(gas, new Color(1f, .68f, .38f), hot * .7f);
        // Uneven translucent shear and a pair of broad intensity variations, with no discrete shock rings.
        float ripple = .92f + .08f * Mathf.Cos(12.5f * along + noise * 2f);
        float fade = Mathf.Pow(1f - along, 1.48f);
        gas.a = edge * ripple * fade * (.46f + .30f * noise + .23f * hot);
        return gas;
    }

    private static Color Aperture(float x, float y)
    {
        float edge = Mathf.Pow(Mathf.Abs(x), 3f) + Mathf.Pow(Mathf.Abs(y), 3f);
        var color = Color.Lerp(new Color(.57f, .79f, 1f), new Color(.82f, .88f, .98f), Mathf.Exp(-3f * x * x - 5f * y * y));
        color.a = .71f * (1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(edge)));
        return color;
    }

    internal static Mesh Build()
    {
        var vertices = new List<Vector3>();
        var colors = new List<Color>();
        var uv = new List<Vector2>();
        var faces = new List<int>();
        // Several thin curved sheets give the flattened exhaust depth from above, beside and behind.
        // A scale of one on the parent represents the aperture's full width or height.
        AddSheet(-.47f, .32f, false);
        AddSheet(0f, .60f, false);
        AddSheet(.47f, .32f, false);
        AddSheet(0f, .46f, true);
        int face = vertices.Count;
        for (int corner = 0; corner < 4; corner++)
        {
            float x = (corner & 1) == 1 ? 1f : 0f, y = corner >= 2 ? 1f : 0f;
            vertices.Add(new Vector3((x - .5f) * .98f, (y - .5f) * .97f, -.028f));
            colors.Add(Color.white);
            uv.Add(new Vector2(x, Mathf.Lerp(ExitBand + .004f, .996f, y)));
        }
        AddQuad(face, face + 1, face + 2, face + 3);
        var mesh = new Mesh { name = "Apogee continuous jet" };
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(faces, 0);
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        return mesh;

        void AddSheet(float offset, float opacity, bool vertical)
        {
            const int axial = 15, transverse = 4;
            int first = vertices.Count;
            for (int i = 0; i <= axial; i++)
            {
                float t = (float)i / axial;
                float width = .94f * (1f - .54f * t + .055f * Mathf.Sin(6f * t));
                float height = .85f * (1f - .36f * t + .16f * Mathf.Sin(3.3f * t));
                for (int j = 0; j <= transverse; j++)
                {
                    float s = 2f * j / transverse - 1f;
                    float bow = offset + .075f * (1f - s * s) * Mathf.Sin(4.5f * t + offset);
                    float span = s * Mathf.Sqrt(1f - offset * offset);
                    float x = (vertical ? bow : span) * width * .5f;
                    float y = (vertical ? span : bow) * height * .5f;
                    vertices.Add(new Vector3(x, y, -Length * t));
                    colors.Add(new Color(1f, 1f, 1f, opacity));
                    uv.Add(new Vector2(t, Mathf.Lerp(.004f, ExitBand - .004f, (s + 1f) * .5f)));
                    if (i == 0 || j == 0) continue;
                    int d = first + i * (transverse + 1) + j;
                    AddQuad(d - transverse - 2, d - transverse - 1, d - 1, d);
                }
            }
        }

        void AddQuad(int a, int b, int c, int d)
        {
            faces.Add(a); faces.Add(b); faces.Add(c);
            faces.Add(c); faces.Add(b); faces.Add(d);
        }
    }
}

internal sealed class NightjarHeat : MonoBehaviour
{
    private const float Onset = .90f * NightjarTemplate.UnboostedTopSpeed;
    private const float FullHeat = .99f * NightjarTemplate.UnboostedTopSpeed;
    private const float SampleInterval = .10f;
    private const int Levels = 48;
    private static readonly Vector4 PeakEmission = new Vector4(.60f, .10f, .028f, 0f);

    // Unity remaps these child renderers when cloning the inactive template.
    [SerializeField] private Renderer[] surfaces;
    private Aircraft aircraft;
    private MaterialPropertyBlock block;
    private float sampledAt;
    private float heat;
    private int level;

    internal static bool ApplyMask(Material material, Texture2D mask)
    {
        if (!material.HasProperty(ShaderIds.EmissionMap) || !material.HasProperty(ShaderIds.EmissionColor)) return false;
        material.SetTexture(ShaderIds.EmissionMap, mask);
        material.SetColor(ShaderIds.EmissionColor, Color.black);
        material.EnableKeyword("_EMISSION");
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        return true;
    }

    internal static void Install(GameObject airframe, Renderer[] surfaces) =>
        airframe.AddComponent<NightjarHeat>().surfaces = surfaces;

    private void Awake() => aircraft = GetComponent<Aircraft>();

    private void OnEnable() => sampledAt = Time.time;

    private void Update()
    {
        float now = Time.time;
        float dt = now - sampledAt;
        if (dt < SampleInterval) return;
        sampledAt = now;
        float speed = aircraft != null ? aircraft.speed : 0f;
        if (!(speed > Onset) && heat == 0f) return;

        float target = speed > Onset ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Onset, FullHeat, speed)) : 0f;
        float timeConstant = target > heat ? .85f : 1.8f;
        heat = Mathf.LerpUnclamped(heat, target, 1f - Mathf.Exp(-dt / timeConstant));
        int next = Mathf.RoundToInt(heat * Levels);
        if (next != level) SetLevel(next);
        if (target == 0f && next == 0) heat = 0f;
    }

    private void OnDisable()
    {
        heat = 0f;
        if (level != 0) SetLevel(0);
    }

    private void SetLevel(int next)
    {
        if (block == null) block = new MaterialPropertyBlock();
        Vector4 emission = PeakEmission * (next / (float)Levels);
        foreach (Renderer surface in surfaces)
        {
            if (surface == null) continue;
            surface.GetPropertyBlock(block);
            // The authored values are linear shader values already.
            block.SetVector(ShaderIds.EmissionColor, emission);
            surface.SetPropertyBlock(block);
        }
        level = next;
    }
}

internal sealed class NightjarPlumes : MonoBehaviour
{
    [SerializeField] private MeshRenderer[] jets;
    [SerializeField] private AudioSource roar;
    private MaterialPropertyBlock tint;
    // The inactive template owns the shared GPU assets. Its spawned copies own only their property blocks.
    private Mesh templateMesh;
    private Texture2D templateTexture;
    private Material templateMaterial;
    private bool lit;

    internal static void Install(Transform art, Aircraft aircraft)
    {
        if (GameManager.IsHeadless) return;
        var fx = art.gameObject.AddComponent<NightjarPlumes>();
        fx.templateMesh = NightjarJetMesh.Build();
        fx.templateTexture = NightjarJetMesh.Texture();
        fx.templateMaterial = new Material(GlowFx.Glow) { name = "Apogee jet emission" };
        foreach (string key in new[] { "_BaseMap", "_MainTex" })
            if (fx.templateMaterial.HasProperty(key)) fx.templateMaterial.SetTexture(key, fx.templateTexture);
        fx.jets = new[] { fx.MakeJet(art, "Nozzle_L"), fx.MakeJet(art, "Nozzle_R") };

        JetNozzle.Afterburner stage = null;
        foreach (JetNozzle n in aircraft.GetComponentsInChildren<JetNozzle>(true))
        {
            if (n.afterburners == null) continue;
            for (int i = 0; i < n.afterburners.Length; i++)
            {
                JetNozzle.Afterburner s = n.afterburners[i];
                if (s != null && s.source != null && s.source.clip != null) { stage = s; break; }
            }
            if (stage != null) break;
        }
        if (stage == null) return;
        AudioSource source = stage.source;
        fx.roar = art.gameObject.AddComponent<AudioSource>();
        fx.roar.clip = source.clip;
        fx.roar.outputAudioMixerGroup = source.outputAudioMixerGroup;
        fx.roar.playOnAwake = false;
        fx.roar.spatialBlend = 1f;
        fx.roar.rolloffMode = source.rolloffMode;
        fx.roar.minDistance = source.minDistance;
        fx.roar.maxDistance = source.maxDistance;
        fx.roar.loop = true;
        fx.roar.pitch = .76f;
    }

    private MeshRenderer MakeJet(Transform art, string nozzleName)
    {
        Transform nozzle = art.Find(nozzleName);
        if (nozzle == null) throw new InvalidOperationException("Apogee artwork is missing " + nozzleName);
        var emitter = new GameObject("Apogee exhaust");
        emitter.transform.SetParent(nozzle, false);
        emitter.layer = nozzle.gameObject.layer;
        emitter.AddComponent<MeshFilter>().sharedMesh = templateMesh;
        var renderer = emitter.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = templateMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.enabled = false;
        return renderer;
    }

    internal void SetPower(float power)
    {
        if (power <= 0f && !lit) return;
        bool on = power > 0f;
        for (int i = 0; i < jets.Length; i++)
        {
            MeshRenderer jet = jets[i];
            jet.enabled = on;
            if (!on) continue;
            float phase = Time.time * 17f + i * 2.6f;
            float flicker = Mathf.Sin(phase) * .023f + Mathf.Sin(phase * 1.71f) * .017f;
            jet.transform.localScale = new Vector3(1f, 1f, (.13f + .87f * power) * (1f + flicker));
            if (tint == null) tint = new MaterialPropertyBlock();
            float intensity = (2.12f + flicker * 2f) * Mathf.Sqrt(power);
            var white = new Color(intensity, intensity, intensity, .92f * power);
            tint.SetColor(ShaderIds.BaseColor, white);
            tint.SetColor(ShaderIds.Color, white);
            jet.SetPropertyBlock(tint);
        }
        if (roar != null)
        {
            roar.volume = power * .7f;
            if (on && !lit) roar.Play();
            if (!on && lit) roar.Stop();
        }
        lit = on;
    }

    internal void Release()
    {
        if (templateMesh != null) Destroy(templateMesh);
        if (templateTexture != null) Destroy(templateTexture);
        if (templateMaterial != null) Destroy(templateMaterial);
        templateMesh = null;
        templateTexture = null;
        templateMaterial = null;
    }
}

internal sealed class NightjarControlSurface : MonoBehaviour
{
    [SerializeField] private Transform source;
    [SerializeField] private Quaternion sourceRest, rest;
    [SerializeField] private Vector3 axis;
    [SerializeField] private float limit;

    internal void Bind(Transform lift, Vector3 hingeAxis, float maxAngle)
    {
        source = lift;
        sourceRest = source.localRotation;
        rest = transform.localRotation;
        axis = hingeAxis;
        limit = maxAngle;
    }

    private void LateUpdate()
    {
        if (source == null) return;
        // The game's ControlSurfaceJob applies all three inputs as a local X rotation.
        Quaternion delta = Quaternion.Inverse(sourceRest) * source.localRotation;
        float angle = Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(delta.x, delta.w) * Mathf.Rad2Deg);
        transform.localRotation = rest * Quaternion.AngleAxis(Mathf.Clamp(angle, -limit, limit), axis);
    }
}

internal sealed class NightjarMovingVisuals : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Renderer[] crew, gear, ejectionSeat;
    private bool? crewHidden, gearHidden, seatHidden;

    internal static void Install(Aircraft aircraft)
    {
        var visibility = aircraft.gameObject.AddComponent<NightjarMovingVisuals>();
        visibility.aircraft = aircraft;
        Renderer[] renderers = aircraft.GetComponentsInChildren<Renderer>(true);
        Pilot[] pilots = aircraft.GetComponentsInChildren<Pilot>(true);
        var crewList = new List<Renderer>(pilots.Length);
        for (int i = 0; i < pilots.Length; i++)
        {
            Renderer r = pilots[i].skinnedMeshRenderer;
            if (r != null && !crewList.Contains(r)) crewList.Add(r);
        }
        visibility.crew = crewList.ToArray();
        var seatList = new List<Renderer>();
        var gearList = new List<Renderer>();
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r.name == "EjectionSeat") seatList.Add(r);
            if (r is MeshRenderer && r.TryGetComponent(out MeshFilter mesh) && mesh.sharedMesh != null && (
                r.name.StartsWith("Nightjar wheel_", StringComparison.Ordinal) ||
                r.name.StartsWith("Nightjar gear_", StringComparison.Ordinal)))
                gearList.Add(r);
        }
        visibility.ejectionSeat = seatList.ToArray();
        visibility.gear = gearList.ToArray();
    }

    private void LateUpdate()
    {
        CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
        bool inside = camera != null && camera.currentState == camera.cockpitState && camera.followingUnit == aircraft;
        // The seated Ifrit crew and folded wheels extend above the Nightjar outer skin.
        // The native renderer.enabled flags still handle cockpit view, LODs and ejection.
        bool ejected = aircraft.HasEjected();
        Apply(crew, !inside && !ejected, ref crewHidden);
        // The Nightjar pressure cell supplies its own seat while occupied.
        Apply(ejectionSeat, !ejected, ref seatHidden);
        Apply(gear, aircraft.gearState == LandingGear.GearState.LockedRetracted, ref gearHidden);
    }

    private static void Apply(Renderer[] renderers, bool hidden, ref bool? previous)
    {
        if (previous == hidden) return;
        foreach (Renderer renderer in renderers) if (renderer != null) renderer.forceRenderingOff = hidden;
        previous = hidden;
    }
}
