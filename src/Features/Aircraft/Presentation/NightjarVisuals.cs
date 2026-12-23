using System.Collections.Generic;
using System.IO.Compression;
using System.IO;
using System;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal static class NightjarVisuals
{
    // shortcut: the refit mesh (NightjarGear_ rig) ships beside the old one so main's code keeps loading
    // BoscaliSummer.Nightjar.Mesh; once this branch is merged, give the refit that name and drop the old file.
    private const string Resource = "BoscaliSummer.Nightjar.MeshRefit";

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
            name.StartsWith("pylon_", StringComparison.Ordinal);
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
        var skin = new List<Renderer>();
        var soot = new List<Renderer>();
        var far = new List<Renderer>();
        var damage = new List<NightjarDamage.Panel>();
        var assets = root.gameObject.AddComponent<NightjarVisualAssets>();
        var meshes = new List<Mesh>();
        using Stream bytes = AssetStore.Open(Resource);
        if (bytes == null) throw new InvalidDataException("Missing Nightjar flight mesh.");
        using var reader = new BinaryReader(new GZipStream(bytes, CompressionMode.Decompress));
        uint meshMagic = reader.ReadUInt32();
        bool quantizedMesh = meshMagic == 0x35524A4E; // "NJR5"
        if (!quantizedMesh && meshMagic != 0x34524A4E) throw new InvalidDataException("Unknown Nightjar mesh format.");
        int outletCount = reader.ReadInt32();
        var legs = new Dictionary<string, (Vector3 Position, Vector3 Scale)>();
        for (int i = 0; i < outletCount; i++)
        {
            string name = reader.ReadString();
            Vector3 position = ReadVector(reader), scale = ReadVector(reader);
            if (name.StartsWith("NightjarHinge_", StringComparison.Ordinal))
            {
                NightjarMechanism.Install(name, position, scale.x, root, nodes);
                continue;
            }
            if (name.StartsWith("NightjarGear_", StringComparison.Ordinal))
            {
                legs.Add(name, (position, scale));
                continue;
            }
            Transform exit = Child(name, name.StartsWith("Nozzle_", StringComparison.Ordinal) ? booster : root);
            exit.localPosition = position;
            exit.localScale = scale;
            nodes.Add(name, exit);
        }
        NightjarUndercarriage.Install(aircraft, legs, nodes);
        AlignJetEffects(aircraft, nodes, assets);
        int materialCount = reader.ReadInt32();
        var materials = new Material[materialCount];
        var finPaintMaterials = new bool[materialCount];
        var heatAtlasMaterials = new bool[materialCount];
        var lamps = new string[materialCount];
        var litLamps = new Dictionary<string, Material>();
        var lenses = new Dictionary<string, (MeshRenderer Lens, Vector3 Center)>();
        Texture2D coating = NightjarCoating.Load(out bool exteriorAtlas, out bool bakedAlbedo, out bool ownsCoating);
        assets.Bind(meshes, materials, coating, ownsCoating);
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
            int[] indices;
            if (quantizedMesh)
            {
                float minX = reader.ReadSingle(), minY = reader.ReadSingle(), minZ = reader.ReadSingle();
                float spanX = reader.ReadSingle(), spanY = reader.ReadSingle(), spanZ = reader.ReadSingle();
                CompactMeshCodec.ReadQuantizedPositions(reader, vertexCount, minX, minY, minZ, spanX, spanY, spanZ,
                    out float[] px, out float[] py, out float[] pz);
                CompactMeshCodec.ReadOctNormals(reader, vertexCount, out float[] nx, out float[] ny, out float[] nz);
                for (int v = 0; v < vertexCount; v++)
                {
                    vertices[v] = new Vector3(px[v], py[v], pz[v]);
                    coordinates[v] = NightjarCoating.Project(vertices[v], finPaint, exteriorAtlas && heatedAtlas);
                    normals[v] = new Vector3(nx[v], ny[v], nz[v]);
                }
                indices = CompactMeshCodec.ReadDeltaIndices(reader, indexCount);
            }
            else
            {
                for (int v = 0; v < vertexCount; v++)
                {
                    vertices[v] = ReadVector(reader);
                    coordinates[v] = NightjarCoating.Project(vertices[v], finPaint, exteriorAtlas && heatedAtlas);
                    normals[v] = ReadVector(reader);
                }
                indices = new int[indexCount];
                for (int j = 0; j < indices.Length; j++) indices[j] = reader.ReadInt32();
            }
            var mesh = new Mesh { name = "Nightjar " + parent, vertices = vertices, normals = normals, uv = coordinates, triangles = indices };
            meshes.Add(mesh);
            mesh.RecalculateBounds();
            if (normalMaterials != null && normalMaterials[materialIndex]) mesh.RecalculateTangents();
            // Vertices arrive in aircraft space. Reparent preserving this rest
            // pose so hinges, damage detachments and the seat hood carry them.
            if (!nodes.TryGetValue(parent, out Transform parentNode))
                throw new InvalidDataException("Nightjar mesh references unknown parent '" + parent + "'.");
            Transform fitting = Child((damaged ? "Nightjar damage " : "Nightjar ") + parent + " " + material.name, root);
            fitting.SetParent(parentNode, true);
            fitting.gameObject.layer = parentNode.gameObject.layer;
            fitting.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = fitting.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            skin.Add(renderer);
            if (parent == booster.name) continue;
            if (!damaged) soot.Add(renderer);
            // Keep the outermost lens of each kind: the wingtip or the nose strut pod pair.
            if (!damaged && lamps[materialIndex] is string lamp &&
                (!lenses.TryGetValue(lamp, out var known) || Mathf.Abs(mesh.bounds.center.x) > Mathf.Abs(known.Center.x)))
                lenses[lamp] = (renderer, mesh.bounds.center);
            if (!damaged && heatMaterials != null && heatMaterials[materialIndex]) heatedSurfaces.Add(renderer);
            if (damaged)
            {
                fitting.gameObject.SetActive(false);
                damage.Add(NightjarDamage.Prepare(renderer, parentNode, condition, nodes));
                if (detail) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            else if (!parent.StartsWith("NightjarGear_", StringComparison.Ordinal))
            {
                if (hasCleanBounds) cleanBounds.Encapsulate(mesh.bounds);
                else cleanBounds = mesh.bounds;
                hasCleanBounds = true;
            }
            near.Add(renderer);
            // Spall stays past LOD1; a panel draws nothing until its part is damaged.
            if (!detail || damaged) far.Add(renderer);
            // The stowed nose leg shares the cockpit volume, like the nose well around it.
            if (parent == "cockpit" || parent == "canopyHinge" || parent.StartsWith("NightjarGear_F_", StringComparison.Ordinal))
                exteriorView.Add(renderer);
        }
        assets.Own(litLamps.Values);
        RefitLights(aircraft, lenses, litLamps);
        NightjarMovingVisuals.Install(aircraft);
        aircraft.exteriorRenderers = exteriorView.ToArray();
        NightjarDamage.Install(aircraft, damage, soot);
        if (heatedSurfaces != null && heatedSurfaces.Count > 0) NightjarHeat.Install(root.gameObject, heatedSurfaces.ToArray());
        booster.gameObject.SetActive(false);

        // Keep the native LODGroups for working details. The separately controlled Nightjar LODGroups drop fine markings and
        // engine bands. One per owning part, all referenced to the hull centre: attached parts switch together, and a shot-off
        // piece switches on its own distance instead of the hull's.
        var farSet = new HashSet<Renderer>(far);
        var groups = new Dictionary<Transform, List<Renderer>>();
        foreach (Renderer renderer in near)
        {
            UnitPart owner = renderer.GetComponentInParent<UnitPart>(true);
            Transform key = owner != null ? owner.transform : root;
            if (!groups.TryGetValue(key, out List<Renderer> members)) groups[key] = members = new List<Renderer>();
            members.Add(renderer);
        }
        foreach (KeyValuePair<Transform, List<Renderer>> group in groups)
        {
            LODGroup lod = Child("Nightjar LOD", group.Key).gameObject.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(.065f, group.Value.ToArray()), new LOD(.00065f, group.Value.FindAll(farSet.Contains).ToArray()) });
            lod.localReferencePoint = lod.transform.InverseTransformPoint(root.TransformPoint(cleanBounds.center));
            lod.size = cleanBounds.size.z;
        }
        if (!GameManager.IsHeadless) NightjarCloakSkin.Install(root.gameObject, aircraft, skin.ToArray(), cleanBounds);
        // The donor vortex and wing-vapour points sit on the Ifrit's wing, in open air beside the Nightjar's.
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_L", "wingtip_L", new Vector3(.5f, .5f, 0f));
        AirframeEffects.RehomeVapour(aircraft, "wingtipvortex_R", "wingtip_R", new Vector3(.5f, .5f, 0f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_L", "wing1_L", new Vector3(.5f, 1f, .5f));
        AirframeEffects.RehomeVapour(aircraft, "wingVapor_R", "wing1_R", new Vector3(.5f, 1f, .5f));
        return cleanBounds;
    }

    // The donor records still light the KR-67's wingtips and nose strut lamp, which float off this
    // airframe. Hand the wingtip records the Nightjar lenses and move their glow objects onto those lenses.
    // The Nightjar nose leg carries no lamp, so the strut flare is switched off for good.
    private static void RefitLights(Aircraft aircraft, Dictionary<string, (MeshRenderer Lens, Vector3 Center)> lenses,
        Dictionary<string, Material> lit)
    {
        NavLights manager = aircraft.GetComponentInChildren<NavLights>(true);
        if (manager == null) return;
        Transform root = aircraft.transform;
        foreach (NavLights.NavLight record in manager.navLights)
        {
            if (record.renderer != null && record.renderer.name == "gearLight_F")
            {
                foreach (GameObject effect in record.objects) if (effect != null) effect.SetActive(false);
                record.objects = Array.Empty<GameObject>();
                continue;
            }
            string lamp = record.renderer == null ? null : record.renderer.name switch
            {
                "navlight_L" => "Nav red",
                "navlight_R" => "Nav green",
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

    private static void AlignJetEffects(Aircraft aircraft, Dictionary<string, Transform> nodes, NightjarVisualAssets assets)
    {
        // The Ifrit's round, ringed afterburner and its twin-petal glow never fit the Nightjar's single fixed slot, and
        // the petal glow lit the Apogee outlet below it. The stage keeps the sound, IR and fuel; its emitters stay hidden
        // and each slot drives a standardized AircraftThrustFx StealthSupersonic plume matched to the 1.410 x 0.331 m slot.
        // The slots are fixed, so the airframe also drops thrust vectoring.
        int slotIndex = 0;

        foreach (JetNozzle nozzle in aircraft.GetComponentsInChildren<JetNozzle>(true))
        {
            Transform thrust = nozzle.thrustTransform;
            if (thrust == null || nozzle.afterburners == null) continue;
            bool isLeft = aircraft.transform.InverseTransformPoint(thrust.position).x < 0f;
            string side = isLeft ? "L" : "R";
            Transform aperture = nodes["JetExit_" + side];
            foreach (JetNozzle.Afterburner stage in nozzle.afterburners)
            {
                if (stage == null) continue;
                HideEmitter(stage.flameRenderer);
                HideEmitter(stage.nozzleGlowRenderer);
            }
            if (nozzle.glow != null && nozzle.glow.TryGetComponent(out ParticleSystemRenderer glow))
                glow.enabled = false;
            // The authored nozzle skin and its effects must travel on the same damage part.
            Transform mount = nodes["nozzle_" + side];
            if (nozzle.heatHaze.system != null && nozzle.heatHaze.system.transform != thrust)
            {
                Transform haze = nozzle.heatHaze.system.transform;
                haze.SetParent(mount, true);
                haze.position += aperture.position - thrust.position;
            }
            // Stock pins the engine-failure smoke to the donor thrust point, inside the nacelle ahead of the slot. Hand it a
            // wrapper under the inactive template holder whose copy sits on the slot.
            if (nozzle.failureEffect != null && aircraft.transform.parent != null)
            {
                var wrapper = new GameObject(nozzle.failureEffect.name);
                wrapper.transform.SetParent(aircraft.transform.parent, false);
                Object.Instantiate(nozzle.failureEffect, wrapper.transform).transform.localPosition = thrust.InverseTransformPoint(aperture.position);
                nozzle.failureEffect = wrapper;
            }
            if (GameManager.IsHeadless) continue;

            // Anchor on a unit-scale pivot under the native nozzle so damage visibility carries the plume;
            // NightjarSlotPlume installs AircraftThrustFx in Start() on each live spawned aircraft.
            Transform slotPivot = Child("Nightjar slot plume " + side, mount);
            slotPivot.SetPositionAndRotation(aperture.position, aperture.rotation);
            float slotW = aperture.localScale.x > 0.05f ? aperture.localScale.x : 1.410f;
            float slotH = aperture.localScale.y > 0.05f ? aperture.localScale.y : 0.331f;
            NightjarSlotPlume.Install(aircraft, nozzle, slotPivot, slotIndex++, isLeft, slotW, slotH);
        }
        _ = assets;

        static void HideEmitter(Renderer renderer)
        {
            if (renderer == null) return;
            // The native stage enables its renderer on every light-up. Clearing the cloned filter also
            // survives prefab instantiation, where forceRenderingOff can revert to its default.
            renderer.forceRenderingOff = true;
            if (renderer.TryGetComponent(out MeshFilter filter)) filter.sharedMesh = null;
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
    private readonly HashSet<Texture2D> ownedTextures = new HashSet<Texture2D>();
    private List<Material> extraMaterials;
    private Object[] jet;

    internal void Bind(List<Mesh> meshList, Material[] materialList, Texture2D coatingTexture, bool ownsCoating = true)
    {
        meshes = meshList;
        materials = materialList;
        coating = coatingTexture;
        if (ownsCoating && coatingTexture != null) ownedTextures.Add(coatingTexture);
    }

    internal void Own(IEnumerable<Material> extra) => extraMaterials = new List<Material>(extra);

    internal void OwnJet(params Object[] generated) => jet = generated;

    internal Texture2D GetFinPaint()
    {
        if (finPaint == null)
        {
            finPaint = NightjarCoating.LoadFinPaint(out bool owned);
            if (owned && finPaint != null) ownedTextures.Add(finPaint);
        }
        return finPaint;
    }

    internal Texture2D LoadFinNormal()
    {
        finNormal = NightjarCoating.LoadFinNormal(GetFinPaint(), out bool owned);
        if (owned && finNormal != null) ownedTextures.Add(finNormal);
        return finNormal;
    }

    internal Texture2D LoadHeatMask()
    {
        heatMask = NightjarCoating.LoadHeatMask(out bool owned);
        if (owned && heatMask != null) ownedTextures.Add(heatMask);
        return heatMask;
    }

    internal Texture2D LoadCoatingNormal()
    {
        coatingNormal = NightjarCoating.LoadNormal(coating, out bool owned);
        if (owned && coatingNormal != null) ownedTextures.Add(coatingNormal);
        return coatingNormal;
    }

    internal void Release()
    {
        if (meshes != null)
            foreach (Mesh mesh in meshes) if (mesh != null) Object.Destroy(mesh);
        if (materials != null)
            foreach (Material material in materials) if (material != null) Object.Destroy(material);
        if (extraMaterials != null)
            foreach (Material material in extraMaterials) if (material != null) Object.Destroy(material);
        extraMaterials = null;
        if (jet != null)
            foreach (Object asset in jet) if (asset != null) Object.Destroy(asset);
        jet = null;
        foreach (Texture2D texture in ownedTextures)
            if (texture != null) Object.Destroy(texture);
        ownedTextures.Clear();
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
    internal const string TexturesBundle = "BoscaliSummer.Nightjar.Textures";
    internal const string FinPaintMaterial = "Flight fin paint";
    // The baked atlas replaces the old multiplicative coat with actual
    // albedo at the primary airframe paint's linear reflectance.
    internal const float BakedBaseReflectance = .032f;

    internal static Texture2D LoadFromBundle(string assetName)
    {
        AssetBundle bundle = AssetStore.Bundle(TexturesBundle, 64 * 1024 * 1024);
        if (bundle == null) return null;
        Texture2D texture = bundle.LoadAsset<Texture2D>("assets/textures/" + assetName + ".png");
        if (texture == null) texture = bundle.LoadAsset<Texture2D>(assetName);
        return texture;
    }

    internal static Texture2D Load(out bool exteriorAtlas, out bool bakedAlbedo, out bool owned)
    {
        Texture2D texture = Load("Coating", "nightjar-coating", "Nightjar satin coating", TextureWrapMode.Repeat, out owned);
        bakedAlbedo = (texture.width == 4096 && (texture.height == 4096 || texture.height == 2048))
            || (texture.width == 2048 && texture.height == 1024);
        exteriorAtlas = bakedAlbedo || (texture.width == 1536 && texture.height == 768);
        if (exteriorAtlas && owned) texture.wrapMode = TextureWrapMode.Clamp;
        return texture;
    }

    internal static Texture2D LoadFinPaint(out bool owned) =>
        Load("FinPaint", "nightjar-fin-paint", "Nightjar fin paint", TextureWrapMode.Clamp, out owned);

    internal static Texture2D LoadFinNormal(Texture2D finPaint, out bool owned)
    {
        owned = false;
        if (finPaint == null) return null;
        Texture2D texture = Load("FinNormal", "nightjar-fin-normal", "Nightjar fin normal", TextureWrapMode.Clamp, out owned, linear: true, required: false);
        if (texture == null || (texture.width == finPaint.width && texture.height == finPaint.height)) return texture;
        if (owned) Object.Destroy(texture);
        owned = false;
        return null;
    }

    internal static Texture2D LoadNormal(Texture2D coating, out bool owned)
    {
        Texture2D texture = Load("CoatingNormal", "nightjar-coating-normal", "Nightjar coating normal", TextureWrapMode.Clamp, out owned, linear: true, required: false);
        if (texture == null || (texture.width == coating.width && texture.height == coating.height)) return texture;
        if (owned) Object.Destroy(texture);
        owned = false;
        return null;
    }

    internal static Texture2D LoadHeatMask(out bool owned)
    {
        Texture2D texture = Load("HeatMask", "nightjar-heat-mask", "Nightjar heat mask", TextureWrapMode.Clamp, out owned, linear: true, required: false);
        if (texture == null || (texture.width == 768 && texture.height == 384) ||
            (texture.width == 1024 && texture.height == 512) ||
            (texture.width == 2048 && texture.height == 1024)) return texture;
        if (owned) Object.Destroy(texture);
        owned = false;
        return null;
    }

    private static Texture2D Load(string resource, string bundleAsset, string name, TextureWrapMode wrapMode, out bool owned, bool linear = false, bool required = true)
    {
        Texture2D bundled = LoadFromBundle(bundleAsset);
        if (bundled != null)
        {
            bundled.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            bundled.name = name;
            owned = false;
            return bundled;
        }
        owned = false;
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
        if (texture.LoadImage(png.ToArray(), true))
        {
            owned = true;
            return texture;
        }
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
    // The Apogee rocket burns blue-violet; the turbine afterburner in the main slots burns orange.
    internal static Texture2D Texture(bool afterburner = false)
    {
        const int width = 256, height = 128;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
        {
            name = afterburner ? "Nightjar afterburner emission" : "Apogee exhaust emission",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear
        };
        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float u = (x + .5f) / width, v = (y + .5f) / height;
                pixels[y * width + x] = v < ExitBand
                    ? Shear(u, 2f * v / ExitBand - 1f, afterburner)
                    : Aperture(2f * u - 1f, 2f * (v - ExitBand) / (1f - ExitBand) - 1f, afterburner);
            }
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        return texture;
    }

    private static Color Shear(float along, float across, bool afterburner)
    {
        float noise = Mathf.PerlinNoise(along * 5.2f + 2.73f, across * 1.65f + 7.1f);
        float centre = Mathf.Sin(7.8f * along) * .06f * along;
        float lateral = Mathf.Abs(across - centre);
        float edge = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.25f, .99f, lateral));
        float hot = Mathf.Exp(-lateral * lateral * 47f) * Mathf.Pow(1f - along, 2.4f);
        float gate = Mathf.Exp(-along * 13f);
        var gas = afterburner
            ? Color.Lerp(new Color(1f, .52f, .17f), new Color(.86f, .25f, .08f), along * .9f)
            : Color.Lerp(new Color(.29f, .64f, 1f), new Color(.48f, .35f, .97f), along * .75f + .2f);
        gas = Color.Lerp(gas, afterburner ? new Color(1f, .9f, .66f) : new Color(.76f, .91f, 1f), gate * .62f);
        gas = Color.Lerp(gas, afterburner ? new Color(1f, .97f, .86f) : new Color(1f, .68f, .38f), hot * .7f);
        // Uneven translucent shear and a pair of broad intensity variations. The flat afterburner adds faint
        // shock bands across the sheet near the slot; the rocket has no discrete shock rings.
        float ripple = .92f + .08f * Mathf.Cos(12.5f * along + noise * 2f);
        if (afterburner) ripple *= 1f - .3f * (1f - along) * Mathf.Pow(.5f - .5f * Mathf.Cos(along * 34f), 2f);
        float fade = Mathf.Pow(1f - along, 1.48f);
        gas.a = edge * ripple * fade * (.46f + .30f * noise + .23f * hot);
        return gas;
    }

    private static Color Aperture(float x, float y, bool afterburner)
    {
        float edge = Mathf.Pow(Mathf.Abs(x), 3f) + Mathf.Pow(Mathf.Abs(y), 3f);
        float core = Mathf.Exp(-3f * x * x - 5f * y * y);
        var color = afterburner
            ? Color.Lerp(new Color(1f, .5f, .16f), new Color(1f, .92f, .74f), core)
            : Color.Lerp(new Color(.57f, .79f, 1f), new Color(.82f, .88f, .98f), core);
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

// Feeds one fixed slot's standardized AircraftThrustFx emitter from the donor engine & afterburner stage,
// keeping donor sound, IR and fuel while dimming cleanly with NightjarCloakSkin.
internal sealed class NightjarSlotPlume : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private JetNozzle nozzle;
    [SerializeField] private int emitterIndex;
    [SerializeField] private bool isLeft;
    [SerializeField] private float slotW;
    [SerializeField] private float slotH;
    private AircraftThrustFx thrustFx;
    private NightjarCloakSkin cloak;
    private UnitPart ownerPart;
    private IEngine engine;
    private bool bound;

    internal static void Install(Aircraft aircraft, JetNozzle nozzle, Transform pivot, int index, bool isLeft, float slotW, float slotH)
    {
        var feeder = pivot.gameObject.AddComponent<NightjarSlotPlume>();
        feeder.aircraft = aircraft;
        feeder.nozzle = nozzle;
        feeder.emitterIndex = index;
        feeder.isLeft = isLeft;
        feeder.slotW = slotW;
        feeder.slotH = slotH;
    }

    private void Start()
    {
        if (aircraft == null || Application.isBatchMode || GameManager.IsHeadless) return;
        EnsureThrustFxInstalled();
    }

    private void EnsureThrustFxInstalled()
    {
        if (thrustFx != null) return;
        thrustFx = aircraft.GetComponent<AircraftThrustFx>();
        if (thrustFx != null) return;

        NightjarSlotPlume[] all = AircraftParts.Find<NightjarSlotPlume>(aircraft).ToArray();
        Array.Sort(all, (a, b) => a.emitterIndex.CompareTo(b.emitterIndex));
        AircraftThrustProfile baseSlot = AircraftThrustProfile.ForPreset(AircraftThrustPreset.StealthSupersonic);
        float diam = baseSlot.Radius * 2f;
        var specs = new AircraftThrustEmitterSpec[all.Length];
        for (int i = 0; i < all.Length; i++)
        {
            NightjarSlotPlume p = all[i];
            float w = p.slotW > 0.05f ? p.slotW : 1.410f;
            float h = p.slotH > 0.05f ? p.slotH : 0.331f;
            AircraftThrustProfile prof = baseSlot.WithAspect(w / diam, h / diam);
            specs[i] = AircraftThrustEmitterSpec.Create(p.transform, prof, groupId: p.emitterIndex, scale: 1f);
        }
        AircraftThrustFx fx = AircraftThrustFx.Install(aircraft, specs, autoSampleThrottle: false);
        for (int i = 0; i < all.Length; i++)
            all[i].thrustFx = fx;
    }

    private void BindRuntime()
    {
        if (bound) return;
        bound = true;
        ownerPart = GetComponentInParent<UnitPart>(true);
        if (aircraft == null) return;
        cloak = aircraft.GetComponent<NightjarCloakSkin>();
        if (aircraft.engineStates == null) return;
        foreach (IEngine candidate in aircraft.engineStates)
        {
            if (!(candidate is Object co) || co == null || candidate.transform == null) continue;
            bool candidateLeft = aircraft.transform.InverseTransformPoint(candidate.transform.position).x < 0f;
            if (candidateLeft == isLeft)
            {
                engine = candidate;
                break;
            }
        }
    }

    private void LateUpdate()
    {
        if (aircraft == null || Application.isBatchMode || GameManager.IsHeadless) return;
        if (thrustFx == null) EnsureThrustFxInstalled();
        if (thrustFx == null) return;
        if (!bound) BindRuntime();
        float abPower = 0f;
        if (nozzle != null && nozzle.afterburners != null)
        {
            for (int i = 0; i < nozzle.afterburners.Length; i++)
            {
                JetNozzle.Afterburner stage = nozzle.afterburners[i];
                if (stage != null && stage.afterburnerAmount > abPower)
                    abPower = stage.afterburnerAmount;
            }
        }
        bool engineAlive = engine is Object eo && eo != null;
        float rpm = engineAlive ? Mathf.Clamp01(engine.GetRPMRatio()) : 0f;
        float throttle = Mathf.Max(abPower > 0.01f ? Mathf.Lerp(0.85f, 1f, abPower) : 0f, rpm * 0.84f);
        float suppression = cloak != null ? Mathf.Lerp(1f, 0.25f, cloak.CloakProgress) : 1f;
        bool dead = aircraft.disabled || (ownerPart != null && ownerPart.IsDetached()) || (engine != null && (!engineAlive || engine.transform == null));
        var input = new AircraftThrustInput(
            throttle: throttle,
            afterburner: abPower,
            rpmRatio: rpm,
            airDensity: 0f, // AircraftThrustFx reads aircraft.airDensity / 1.225f automatically
            suppression: suppression,
            powerFactor: dead ? 0f : 1f,
            isShutDown: dead);
        thrustFx.SetInput(emitterIndex, in input);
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
    private const float SeaLevelDensity = 1.225f;
    [SerializeField] private MeshRenderer[] jets;
    [SerializeField] private AudioSource roar;
    private MaterialPropertyBlock tint;
    // The inactive template owns the shared GPU assets. Its spawned copies own only their property blocks & state.
    private Mesh templateMesh;
    private Texture2D templateTexture;
    private Material templateMaterial;
    private AircraftThrustProfile profile;
    private AircraftThrustState[] states;
    private Aircraft owner;
    private NightjarCloakSkin cloak;
    private float targetPower;
    private bool lit;
    private bool refsBound;
    private Color plumeColor;

    internal static void Install(Transform art, Aircraft aircraft)
    {
        if (GameManager.IsHeadless) return;
        var fx = art.gameObject.AddComponent<NightjarPlumes>();
        fx.templateMesh = NightjarJetMesh.Build();
        fx.templateTexture = NightjarJetMesh.Texture();
        fx.templateMaterial = new Material(GlowFx.Glow) { name = "Apogee jet emission", renderQueue = 3047 };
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

    private void OnTransformParentChanged() => refsBound = false;

    private void BindOwner()
    {
        refsBound = true;
        owner = AircraftParts.OwnerOf(this) as Aircraft;
        cloak = owner != null ? owner.GetComponent<NightjarCloakSkin>() : null;
        if (profile == null) profile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.OrbitalBooster);
        if (jets != null && (states == null || states.Length != jets.Length))
            states = new AircraftThrustState[jets.Length];
    }

    internal void SetTargetPower(float power)
    {
        targetPower = Mathf.Clamp01(power);
    }

    internal void SetPower(float power) => SetTargetPower(power);

    private void LateUpdate()
    {
        if (jets == null || jets.Length == 0) return;
        if (targetPower <= 0f && !lit) return;
        if (!refsBound) BindOwner();
        if (profile == null) profile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.OrbitalBooster);
        if (states == null || states.Length != jets.Length) states = new AircraftThrustState[jets.Length];
        if (tint == null) tint = new MaterialPropertyBlock();

        float dt = Time.deltaTime;
        float now = Time.time;
        float density = 1f;
        if (owner != null)
        {
            density = owner.airDensity > 0f
                ? AircraftThrustDomain.Clamp01(owner.airDensity / SeaLevelDensity)
                : AircraftThrustDomain.ComputeIsaAirDensity(owner.GlobalPosition().y);
        }
        float suppression = cloak != null ? Mathf.Lerp(1f, 0.35f, cloak.CloakProgress) : 1f;
        bool shutDown = owner != null && owner.disabled;
        var input = new AircraftThrustInput(targetPower, targetPower, targetPower, density, suppression, targetPower, shutDown);

        bool anyVisible = false;
        float peakDrive = 0f;
        for (int i = 0; i < jets.Length; i++)
        {
            MeshRenderer jet = jets[i];
            if (jet == null) continue;
            states[i].Step(profile, in input, dt, now, (i + 1) * 2.618f, out AircraftThrustOutput o);
            bool on = o.OuterVisible || o.CoreVisible;
            if (jet.enabled != on) jet.enabled = on;
            if (!on) continue;
            anyVisible = true;
            peakDrive = Mathf.Max(peakDrive, Mathf.Max(o.SmoothDry, o.SmoothAb));

            // Normalize OrbitalBooster flare & ignition burst back onto the 3.9 m Apogee mesh
            // while preserving exact aperture X/Y on the Nozzle_L/R parent (lossyScale for probe).
            float flareX = Mathf.Clamp(o.OuterRadiusX / Mathf.Max(0.01f, profile.Radius), 0.85f, 2.65f);
            float flareY = Mathf.Clamp(o.OuterRadiusY / Mathf.Max(0.01f, profile.Radius), 0.85f, 2.25f);
            float lenScale = Mathf.Clamp(o.OuterLength / 3.9f, 0.14f, 2.35f) * (1f + o.Flicker * 0.35f);
            jet.transform.localScale = new Vector3(Mathf.Lerp(1f, flareX, 0.35f), Mathf.Lerp(1f, flareY, 0.25f), lenScale);

            float intensity = (1.15f + 1.35f * o.SmoothAb + o.IgnitionBurst * 0.9f) * suppression;
            plumeColor.r = o.CoreColor.R * intensity;
            plumeColor.g = o.CoreColor.G * intensity;
            plumeColor.b = o.CoreColor.B * intensity;
            plumeColor.a = Mathf.Clamp01(Mathf.Max(o.OuterAlpha, o.CoreAlpha));
            tint.SetColor(ShaderIds.BaseColor, plumeColor);
            tint.SetColor(ShaderIds.Color, plumeColor);
            jet.SetPropertyBlock(tint);
        }

        if (roar != null)
        {
            roar.volume = Mathf.Clamp01(peakDrive) * .7f;
            if (anyVisible && !lit) roar.Play();
            if (!anyVisible && lit) roar.Stop();
        }
        lit = anyVisible;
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

// The donor LandingGear keeps the physics, timing, doors and break-off. Each Nightjar leg folds about its own
// trunnion, shortens, turns in its casing and swivels the axle so the wheel lies flat in its well. The authoring
// tools hold the same motion (landing_gear.pose), and gear_check.py sweeps it against the airframe.
internal sealed class NightjarUndercarriage : MonoBehaviour
{
    [SerializeField] private LandingGear gear;
    [SerializeField] private Transform slide, axle, wheel, nativeWheel;
    [SerializeField] private Quaternion rest, fold, turn, camber, nativeWheelRest;
    [SerializeField] private Vector3 slideRest, up, spinAxis, steeringAxis;
    [SerializeField] private bool nose;
    [SerializeField] private float pull, hand, rotationArm;

    internal static void Install(Aircraft aircraft, Dictionary<string, (Vector3 Position, Vector3 Scale)> markers,
        Dictionary<string, Transform> nodes)
    {
        Transform root = aircraft.transform;
        foreach (LandingGear gear in aircraft.GetComponentsInChildren<LandingGear>(true))
        {
            float x = root.InverseTransformPoint(gear.gearHinge.position).x;
            bool isNose = Mathf.Abs(x) < .5f;
            string key = "NightjarGear_" + (isNose ? "F" : x < 0f ? "L" : "R") + "_";
            if (!markers.TryGetValue(key + "pivot", out var pivot) || !markers.TryGetValue(key + "slide", out var end) ||
                !markers.TryGetValue(key + "axle", out var axle) || !markers.TryGetValue(key + "wheel", out var wheel) ||
                gear.wheels == null || gear.wheels.Length == 0)
                throw new InvalidDataException("Missing Nightjar undercarriage for " + key);
            if (isNose) gear.wheelRadius = .325f; // Twin tyres in landing_gear.LEGS.
            // The nose strut also slopes. Its contact must travel forward with the axle under load.
            Vector3 contact = wheel.Position - Vector3.up * gear.wheelRadius;
            Vector3 up = (pivot.Position - end.Position).normalized;
            Vector3 old = root.InverseTransformPoint(gear.castPoint.position);
            gear.gearHinge.position += root.TransformVector(new Vector3(contact.x - old.x, 0f, contact.z - old.z));
            gear.castPoint.position = root.TransformPoint(contact + up * gear.suspensionTravel);
            gear.castPoint.rotation = Quaternion.FromToRotation(gear.castPoint.up, root.TransformDirection(up)) *
                gear.castPoint.rotation;

            Transform Node(string part, Transform parent, Vector3 position)
            {
                Transform node = new GameObject(key + part).transform;
                node.SetParent(parent, false);
                node.gameObject.layer = parent.gameObject.layer;
                node.SetPositionAndRotation(root.TransformPoint(position), root.rotation);
                nodes.Add(node.name, node);
                return node;
            }
            Transform trunnion = Node("pivot", gear.gearHinge.parent, pivot.Position);
            var leg = trunnion.gameObject.AddComponent<NightjarUndercarriage>();
            leg.gear = gear;
            leg.nose = isNose;
            if (!isNose && x < 0f) leg.rotationArm = Mathf.Max(0f, old.z - contact.z); // one leg carries the assist
            if (leg.nose)
            {
                gear.steering = true;
                gear.steeringSpeed = 90f;
            }
            leg.slide = Node("slide", trunnion, end.Position);
            leg.axle = Node("axle", leg.slide, axle.Position);
            leg.wheel = Node("wheel", leg.axle, wheel.Position);
            leg.rest = trunnion.localRotation;
            leg.slideRest = leg.slide.localPosition;
            leg.nativeWheel = gear.wheels[0];
            leg.nativeWheelRest = leg.nativeWheel.localRotation;
            // The donor's starboard gear hangs under a mirrored parent, so every frame below is worked in the
            // trunnion's own axes. The nodes under it share those axes at rest.
            Vector3 Local(Vector3 point) => trunnion.InverseTransformPoint(root.TransformPoint(point));
            Vector3 Along(Vector3 direction) => trunnion.InverseTransformVector(root.TransformVector(direction));
            leg.spinAxis = trunnion.InverseTransformVector(leg.nativeWheel.TransformVector(Vector3.right)).normalized;
            // A positive turn in a mirrored frame is the opposite physical turn: match the donor's wheel spin and steering.
            leg.hand = Mathf.Sign(leg.nativeWheel.localToWorldMatrix.determinant * trunnion.localToWorldMatrix.determinant);
            leg.steeringAxis = Along(Vector3.up).normalized;

            // landing_gear.frames, redone in these axes. The markers carry the stowed offset (pivot),
            // the stowed axle direction (slide) and the axle (axle).
            Vector3 down = Local(end.Position) - Local(pivot.Position), axis = down.normalized, stow = Along(pivot.Scale);
            Vector3 axleDirection = Along(axle.Scale).normalized;
            leg.fold = Quaternion.FromToRotation(axis, stow.normalized);
            Vector3 target = Quaternion.Inverse(leg.fold) * Along(end.Scale).normalized;
            Vector3 square = Vector3.ProjectOnPlane(axleDirection, axis).normalized;
            float tilt = Vector3.Angle(target, axis) * Mathf.Deg2Rad;
            leg.camber = Quaternion.FromToRotation(axleDirection, axis * Mathf.Cos(tilt) + square * Mathf.Sin(tilt));
            Vector3 level = Vector3.ProjectOnPlane(target, axis).normalized;
            leg.turn = Quaternion.AngleAxis(Mathf.Atan2(Vector3.Dot(axis, Vector3.Cross(square, level)),
                Vector3.Dot(square, level)) * Mathf.Rad2Deg, axis);
            leg.pull = down.magnitude - stow.magnitude;
            leg.up = -axis;
        }
    }

    private void Awake()
    {
        if (gear != null) gear.onGearBreak += Break;
    }

    private void OnDestroy()
    {
        if (gear != null) gear.onGearBreak -= Break;
    }

    // The donor throws its hinge off as a loose rigidbody and removes it 20 s later; the fitted leg goes with it.
    private void Break(LandingGear broken)
    {
        broken.onGearBreak -= Break;
        // A stowed leg is hidden while the gear is up: show it falling, and keep later lever moves from hiding it.
        if (broken.aircraft != null && broken.aircraft.TryGetComponent(out NightjarMovingVisuals moving)) moving.Forget(transform);
        foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = false;
        transform.SetParent(broken.gearHinge, true);
        enabled = false;
    }

    // The main wheels sit 2.2 m further back than the donor's, so the elevators alone raise the nose only from about
    // 570 km/h. While the pilot pulls on the ground this gives back that extra weight moment, fading as the nose rises.
    private void AssistRotation()
    {
        Aircraft aircraft = gear.aircraft;
        float pullUp = aircraft != null ? -aircraft.GetInputs().pitch : 0f;
        if (pullUp <= 0f || gear.foldAmount > 0f || aircraft.radarAlt > 1f || (aircraft.remoteSim && aircraft.NetId != 0)) return;
        float noseUp = Mathf.Asin(Mathf.Clamp(aircraft.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        float moment = pullUp * Mathf.Clamp01((10f - noseUp) / 4f) * Mathf.InverseLerp(40f, 70f, aircraft.speed) *
            aircraft.GetMass() * 9.81f * rotationArm;
        aircraft.rb.AddTorque(-aircraft.transform.right * moment);
    }

    private void FixedUpdate()
    {
        if (gear == null || !gear.enabled) return;
        if (!nose)
        {
            if (rotationArm > 0f) AssistRotation();
            return;
        }
        // Limit cornering to about 0.5 g (as on the KR-37) on the Nightjar's 9.3 m wheelbase, with full travel at walking speed.
        gear.steeringLock = Mathf.Min(58f, Mathf.Atan2(4.9f * 9.3f, gear.groundSpeed * gear.groundSpeed) * Mathf.Rad2Deg);
    }

    private void LateUpdate()
    {
        if (gear == null) return;
        float t = Mathf.Clamp01(gear.foldAmount), swing = Smooth(.1f, .55f, t);
        transform.localRotation = rest * Quaternion.Slerp(Quaternion.identity, fold, Smooth(.2f, 1f, t));
        float lift = Mathf.Clamp(gear.compressionDistance, 0f, gear.suspensionTravel);
        slide.localPosition = slideRest + up * (pull * Smooth(0f, .35f, t) + lift);
        // Nose steering centres before the leg starts turning into its well.
        float steer = hand * gear.steeringAngle * (1f - Smooth(0f, .1f, t));
        Quaternion swivel = Quaternion.AngleAxis(steer, up);
        slide.localRotation = Quaternion.Slerp(Quaternion.identity, turn, swing) * swivel;
        axle.localRotation = Quaternion.Slerp(Quaternion.identity, camber, swing);
        if (nose)
            axle.localRotation = Quaternion.Inverse(swivel) * Quaternion.AngleAxis(steer, steeringAxis) * axle.localRotation;
        Quaternion spin = Quaternion.Inverse(nativeWheelRest) * nativeWheel.localRotation;
        wheel.localRotation = Quaternion.AngleAxis(hand * 2f * Mathf.Atan2(spin.x, spin.w) * Mathf.Rad2Deg, spinAxis);
    }

    private static float Smooth(float a, float b, float x)
    {
        float k = Mathf.Clamp01((x - a) / (b - a));
        return k * k * (3f - 2f * k);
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
            if (r is MeshRenderer && r.TryGetComponent(out MeshFilter mesh) && mesh.sharedMesh != null &&
                r.name.StartsWith("Nightjar NightjarGear_", StringComparison.Ordinal))
                gearList.Add(r);
        }
        visibility.ejectionSeat = seatList.ToArray();
        visibility.gear = gearList.ToArray();
    }

    private void LateUpdate()
    {
        CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
        bool inside = camera != null && camera.currentState == camera.cockpitState && camera.followingUnit == aircraft;
        // The seated Ifrit crew extends above the Nightjar outer skin. The stowed legs sit behind
        // closed doors, so they stop drawing. The native renderer.enabled flags still handle cockpit view,
        // LODs and ejection.
        bool ejected = aircraft.HasEjected();
        Apply(crew, !inside && !ejected, ref crewHidden);
        // The Nightjar pressure cell supplies its own seat while occupied.
        Apply(ejectionSeat, !ejected, ref seatHidden);
        Apply(gear, aircraft.gearState == LandingGear.GearState.LockedRetracted, ref gearHidden);
    }

    internal void Forget(Transform leg)
    {
        if (gear == null) return;
        for (int i = 0; i < gear.Length; i++)
            if (gear[i] != null && gear[i].transform.IsChildOf(leg)) gear[i] = null;
    }

    private static void Apply(Renderer[] renderers, bool hidden, ref bool? previous)
    {
        if (previous == hidden) return;
        foreach (Renderer renderer in renderers) if (renderer != null) renderer.forceRenderingOff = hidden;
        previous = hidden;
    }
}
